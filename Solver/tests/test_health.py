from threading import Event
from time import monotonic, sleep
from unittest.mock import patch

from fastapi.testclient import TestClient

from app.main import app
from app.solver.runner import SolverRunner
from app.solver.states import SolverRunState


def shared_payload(instance_id: str = "M-01") -> dict[str, object]:
    return {
        "horizonId": "H-01",
        "solverId": "greedy",
        "timeLimitSec": 5,
        "instance": {
            "instanceId": instance_id,
            "horizon": {"start": "2026-03-01", "days": 1},
            "shiftTypes": [{"code": "D", "start": "08:00", "durationMin": 480}],
            "skills": [],
            "employees": [{"id": "E001", "contractHoursPerWeek": 40}],
            "demand": [{"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1, "max": 1}],
            "requests": [],
            "rules": [],
        },
    }


def test_health() -> None:
    with TestClient(app) as client:
        response = client.get("/health")
    assert response.status_code == 200
    assert response.json() == {"status": "ok"}


def test_solve_returns_queued_status() -> None:
    with patch.object(SolverRunner, "schedule", autospec=True) as schedule:
        with TestClient(app) as client:
            response = client.post("/solve", json=shared_payload())
            run_id = response.json()["runId"]
            status = client.get(f"/solver-runs/{run_id}").json()

    assert response.status_code == 202
    assert response.json()["status"] == "QUEUED"
    assert status["status"] == "QUEUED"
    assert schedule.call_count == 1


def test_solve_invalid_request() -> None:
    payload = {"horizonId": "", "solverId": "greedy", "instance": {}}
    with TestClient(app) as client:
        response = client.post("/solve", json=payload)
    assert response.status_code == 422


def test_solve_rejects_unknown_solver() -> None:
    payload = shared_payload()
    payload["solverId"] = "unknown"
    with TestClient(app) as client:
        response = client.post("/solve", json=payload)
    assert response.status_code == 422


def test_solve_duplicate_active_run() -> None:
    with patch.object(SolverRunner, "schedule", autospec=True):
        with TestClient(app) as client:
            first = client.post("/solve", json=shared_payload("M-01"))
            second = client.post("/solve", json=shared_payload("M-02"))
    assert first.status_code == 202
    assert second.status_code == 409


def test_runner_lifecycle() -> None:
    original_close = SolverRunner.close
    with patch.object(SolverRunner, "close", autospec=True, side_effect=original_close) as close_mock:
        with TestClient(app):
            runner = app.state.runner
            assert isinstance(runner, SolverRunner)
            close_mock.assert_not_called()
        close_mock.assert_called_once_with(runner)


def test_get_solver_run_unknown_id() -> None:
    with TestClient(app) as client:
        response = client.get("/solver-runs/unknown")
    assert response.status_code == 404


def test_get_solver_run_accepted_reports_queue() -> None:
    with TestClient(app) as client:
        runner: SolverRunner = app.state.runner
        run_id = runner.submit("horizon-1", "greedy", "instance-1")
        response = client.get(f"/solver-runs/{run_id}")

    body = response.json()
    assert response.status_code == 200
    assert body["status"] == "QUEUED"
    assert body["startedAt"] is None
    assert body["finishedAt"] is None


def test_get_solver_run_during_and_after_execution() -> None:
    engine_started = Event()
    release_engine = Event()

    def controlled_engine() -> list[dict[str, str]]:
        engine_started.set()
        if not release_engine.wait(timeout=5):
            raise TimeoutError("Test engine was not released")
        return [{"employeeId": "E001"}]

    def schedule_legacy(runner, run_id, engine, instance=None, time_limit=300, warm_start=True):
        runner._legacy_executor.submit(runner._execute_legacy, run_id, controlled_engine)

    with patch.object(SolverRunner, "schedule", autospec=True, side_effect=schedule_legacy):
        with TestClient(app) as client:
            try:
                response = client.post("/solve", json=shared_payload())
                assert response.status_code == 202
                assert engine_started.wait(timeout=5)
                run_id = response.json()["runId"]

                running_body = client.get(f"/solver-runs/{run_id}").json()
                assert running_body["status"] == "RUNNING"
                assert running_body["startedAt"] is not None
                assert running_body["finishedAt"] is None

                release_engine.set()
                deadline = monotonic() + 5
                while True:
                    completed_body = client.get(f"/solver-runs/{run_id}").json()
                    if completed_body["status"] == "COMPLETED":
                        break
                    assert monotonic() < deadline
                    sleep(0.01)
                assert completed_body["finishedAt"] is not None
            finally:
                release_engine.set()

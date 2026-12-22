
from time import monotonic, sleep

from fastapi.testclient import TestClient

from app.main import app
from app.solver.runner import SolverRunner


def test_result_unknown_run_returns_404() -> None:
    """An unknown run ID must produce HTTP 404.

    The API must not invent or implicitly create a missing run.
    """
    with TestClient(app) as client:
        response = client.get("/solver-runs/unknown/result")

    assert response.status_code == 404
    assert response.json()["detail"] == "Solver run not found"


def test_delete_cancels_accepted_run() -> None:
    with TestClient(app) as client:
        runner: SolverRunner = app.state.runner
        run_id = runner.submit(
            horizon_id="H-CANCEL",
            engine_type="dummy",
            instance_id="M-CANCEL",
        )

        response = client.delete(f"/solver-runs/{run_id}")
        status_response = client.get(f"/solver-runs/{run_id}")

    assert response.status_code == 204
    assert status_response.json()["status"] == "CANCELLED"


def test_delete_unknown_run_returns_404() -> None:
    with TestClient(app) as client:
        response = client.delete("/solver-runs/unknown")

    assert response.status_code == 404


def test_result_accepted_run_has_no_result() -> None:
    """An admitted but not yet scheduled run has no result.

    Its lifecycle is ACCEPTED, with no start/finish timestamps.
    Result retrieval must not trigger execution.
    """

    with TestClient(app) as client:
        runner: SolverRunner = app.state.runner

        run_id = runner.submit(
            horizon_id="H-001",
            engine_type="dummy",
            instance_id="M-001",
        )

        response = client.get(f"/solver-runs/{run_id}/result")

    assert response.status_code == 200

    body = response.json()

    assert body["runId"] == run_id
    assert body["horizonId"] == "H-001"
    assert body["instanceId"] == "M-001"
    assert body["engineType"] == "dummy"
    assert body["status"] == "QUEUED"
    assert body["result"] is None
    assert body["startedAt"] is None
    assert body["finishedAt"] is None


def test_completed_run_returns_engine_result() -> None:
    """A completed run exposes its stored Engine result.
    The result endpoint returns assignments and lifecycle metadata.
    The status endpoint must not include assignments.
    """

    assignments = [
        {
            "employeeId": "E001",
            "date": "2026-03-02",
            "shiftType": "D",
        }
    ]

    with TestClient(app) as client:
        runner: SolverRunner = app.state.runner

        run_id = runner.submit(
            horizon_id="H-002",
            engine_type="dummy",
            instance_id="M-002",
        )

        runner.schedule(run_id, lambda: assignments)
        runner.close()

        response = client.get(f"/solver-runs/{run_id}/result")
        status_response = client.get(f"/solver-runs/{run_id}")

    assert response.status_code == 200

    body = response.json()

    assert body["runId"] == run_id
    assert body["status"] == "COMPLETED"
    assert body["result"] == assignments
    assert body["startedAt"] is not None
    assert body["finishedAt"] is not None

    assert status_response.status_code == 200
    assert status_response.json()["status"] == "COMPLETED"
    assert "result" not in status_response.json()


def test_http_solve_to_completed_result() -> None:
    payload = {
        "horizonId": "H-INTEGRATION-001",
        "solverId": "greedy",
        "timeLimitSec": 5,
        "instance": {
            "instanceId": "M-INTEGRATION-001",
            "horizon": {
                "start": "2026-03-02",
                "days": 1,
            },
            "shiftTypes": [
                {"code": "D", "start": "08:00", "durationMin": 480, "night": False}
            ],
            "skills": [],
            "employees": [
                {"id": "E001", "contractHoursPerWeek": 40, "skills": [], "allowedShiftTypes": [], "unavailable": []}
            ],
            "demand": [
                {"date": "2026-03-02", "shiftType": "D", "skill": None, "min": 1, "max": 1}
            ],
            "requests": [],
            "rules": [],
        },
    }

    with TestClient(app) as client:
        response = client.post("/solve", json=payload)

        assert response.status_code == 202
        run_id = response.json()["runId"]

        deadline = monotonic() + 2.0

        while True:
            status_response = client.get(
                f"/solver-runs/{run_id}"
            )

            assert status_response.status_code == 200
            status = status_response.json()["status"]

            if status == "DONE":
                break

            assert status in ("QUEUED", "RUNNING")
            assert monotonic() < deadline
            sleep(0.01)

        result_response = client.get(
            f"/solver-runs/{run_id}/result"
        )

    assert result_response.status_code == 200

    body = result_response.json()

    assert body["runId"] == run_id
    assert body["status"] == "FEASIBLE"
    assert body["result"]["assignments"] == [
        {"employeeId": "E001", "date": "2026-03-02", "shiftType": "D"}
    ]
    assert body["startedAt"] is not None
    assert body["finishedAt"] is not None
    assert "result" not in status_response.json()

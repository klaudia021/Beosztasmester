from threading import Event

from app.solver.runner import SolverRunner
from app.solver.states import SolverRunState


def test_scheduled_run_completes_and_stores_result() -> None:
    runner = SolverRunner()
    run_id = runner.submit("horizon-1", "greedy", "instance-1")
    result = [{"employeeId": "E1", "date": "2026-03-01", "shiftType": "D"}]

    runner.schedule(run_id, lambda: result)
    runner.close()

    retrieved = runner.get_run_with_result(run_id)
    assert retrieved is not None
    snapshot, stored = retrieved
    assert snapshot.state is SolverRunState.COMPLETED
    assert stored == result


def test_solver_callback_failure_marks_run_failed() -> None:
    runner = SolverRunner()
    run_id = runner.submit("horizon-1", "greedy", "instance-1")

    def failing_solver() -> list[dict[str, str]]:
        raise ValueError("solver failed")

    runner.schedule(run_id, failing_solver)
    runner.close()

    snapshot = runner.get_run(run_id)
    assert snapshot is not None
    assert snapshot.state is SolverRunState.FAILED
    assert runner.get_run_details(run_id)["error"] == "solver failed"


def test_second_callback_waits_for_the_serialized_test_worker() -> None:
    runner = SolverRunner()
    first_started = Event()
    release_first = Event()

    def first_solver() -> list[dict[str, str]]:
        first_started.set()
        if not release_first.wait(timeout=5):
            raise TimeoutError("Test worker was not released")
        return []

    first_id = runner.submit("horizon-1", "greedy", "instance-1")
    second_id = runner.submit("horizon-2", "greedy", "instance-2")
    runner.schedule(first_id, first_solver)
    assert first_started.wait(timeout=5)
    runner.schedule(second_id, lambda: [])
    assert runner.get_run(second_id).state is SolverRunState.ACCEPTED

    release_first.set()
    runner.close()
    assert runner.get_run(first_id).state is SolverRunState.COMPLETED
    assert runner.get_run(second_id).state is SolverRunState.COMPLETED


def test_result_storage_is_copied_for_callers() -> None:
    runner = SolverRunner()
    run_id = runner.submit("horizon-1", "greedy", "instance-1")
    runner.schedule(run_id, lambda: [{"employeeId": "E1"}])
    runner.close()

    first = runner.get_run_with_result(run_id)
    assert first is not None and first[1] is not None
    first[1][0]["employeeId"] = "mutated"
    second = runner.get_run_with_result(run_id)
    assert second is not None
    assert second[1] == [{"employeeId": "E1"}]

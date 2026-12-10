from collections.abc import Callable
from datetime import datetime, timezone

from app.solver.state_machine import SolverRunStateMachine
from app.solver.states import SolverRunState


class SolverRun:
    def __init__(self, run_id: str) -> None:
        self._run_id = run_id
        self._state_machine = SolverRunStateMachine()
        self._accepted_at = datetime.now(timezone.utc)
        self._started_at: datetime | None = None
        self._finished_at: datetime | None = None

    @property
    def run_id(self) -> str:
        return self._run_id

    @property
    def state(self) -> SolverRunState:
        return self._state_machine.state

    @property
    def accepted_at(self) -> datetime:
        return self._accepted_at

    @property
    def started_at(self) -> datetime | None:
        return self._started_at

    @property
    def finished_at(self) -> datetime | None:
        return self._finished_at

    def _finish(self, transition: Callable[[], None]) -> None:
        transition()
        self._finished_at = datetime.now(timezone.utc)

    def start(self) -> None:
        self._state_machine.start()
        self._started_at = datetime.now(timezone.utc)

    def complete(self) -> None:
        self._finish(self._state_machine.complete)

    def cancel(self) -> None:
        self._finish(self._state_machine.cancel)

    def cancel_before_start(self) -> None:
        self._finish(self._state_machine.cancel_before_start)

    def time_limit_reached(self) -> None:
        self._finish(self._state_machine.time_limit_reached)

    def infeasibility_proven(self) -> None:
        self._finish(self._state_machine.infeasibility_proven)

    def fail(self) -> None:
        self._finish(self._state_machine.fail)

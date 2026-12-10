from collections.abc import Callable
from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
from threading import RLock

from app.solver.run import SolverRun
from app.solver.snapshot import SolverRunSnapshot
from app.solver.states import SolverRunState

TERMINAL_STATES = frozenset(
    {
        SolverRunState.COMPLETED,
        SolverRunState.CANCELLED,
        SolverRunState.TIMED_OUT,
        SolverRunState.INFEASIBLE,
        SolverRunState.FAILED,
    }
)


class DuplicateActiveRunError(RuntimeError):
    pass


class SolverRunner:
    def __init__(self) -> None:
        self._lock = RLock()
        self._runs: dict[str, SolverRun] = {}
        self._run_context: dict[str, tuple[str, str, str]] = {}
        self._executor = ThreadPoolExecutor(max_workers=1)
        self._scheduled: set[str] = set()
        self._results: dict[str, list[dict[str, str]]] = {}


    def submit(
        self, horizon_id: str, engine_type: str, instance_id: str,
    ) -> str:

        if not horizon_id:
            raise ValueError("horizon_id must not be empty")

        if not engine_type:
            raise ValueError("engine_type must not be empty")

        if not instance_id:
            raise ValueError("instance_id must not be empty")

        with self._lock:
            for run_id, (registered_horizon, registered_engine, _) in (
                self._run_context.items()
            ):
                if (
                    registered_horizon == horizon_id
                    and registered_engine == engine_type
                    and self._runs[run_id].state not in TERMINAL_STATES
                ):
                    raise DuplicateActiveRunError(
                        f"Active run already exists: {run_id}"
                    )

            run_id = instance_id

            if run_id in self._runs:
                raise RuntimeError(f"Duplicate run ID: {run_id}")

            run = SolverRun(run_id)

            self._runs[run_id] = run
            self._run_context[run_id] = (
                horizon_id,
                engine_type,
                instance_id,
            )

            return run_id

    def _make_snapshot(self, run_id: str) -> SolverRunSnapshot:
        run = self._runs[run_id]
        horizon_id, engine_type, instance_id = self._run_context[run_id]

        return SolverRunSnapshot(
            run_id=run.run_id,
            horizon_id=horizon_id,
            instance_id=instance_id,
            engine_type=engine_type,
            state=run.state,
            accepted_at=run.accepted_at,
            started_at=run.started_at,
            finished_at=run.finished_at,
        )

    def get_run(self, run_id: str) -> SolverRunSnapshot | None:
        with self._lock:
            if run_id not in self._runs:
                return None

            return self._make_snapshot(run_id)

    def cancel(self, run_id: str) -> SolverRunSnapshot | None:
        with self._lock:
            run = self._runs.get(run_id)
            if run is None:
                return None

            if run.state is SolverRunState.ACCEPTED:
                run.cancel_before_start()
            elif run.state not in TERMINAL_STATES:
                run.cancel()

            return self._make_snapshot(run_id)

    def get_run_with_result(
        self,
        run_id: str,
    ) -> tuple[SolverRunSnapshot, list[dict[str, str]] | None] | None:
        with self._lock:
            if run_id not in self._runs:
                return None

            snapshot = self._make_snapshot(run_id)
            result = self._results.get(run_id)

            return (
                snapshot,
                deepcopy(result) if result is not None else None,
            )

    def schedule(
        self,
        run_id: str,
        engine: Callable[[], list[dict[str, str]]],
    ) -> None:
        with self._lock:
            if run_id not in self._runs:
                raise KeyError(f"Unknown run ID: {run_id}")

            if self._runs[run_id].state is not SolverRunState.ACCEPTED:
                raise RuntimeError(f"Run cannot be scheduled: {run_id}")

            if run_id in self._scheduled:
                raise RuntimeError(f"Run already scheduled: {run_id}")

            self._scheduled.add(run_id)

            try:
                self._executor.submit(self._execute, run_id, engine)
            except RuntimeError:
                self._scheduled.remove(run_id)
                raise

    def _execute(
        self,
        run_id: str,
        engine: Callable[[], list[dict[str, str]]],
    ) -> None:
        with self._lock:
            if self._runs[run_id].state is not SolverRunState.ACCEPTED:
                return
            self._runs[run_id].start()

        try:
            result = engine()
        except Exception:
            with self._lock:
                if self._runs[run_id].state is SolverRunState.RUNNING:
                    self._runs[run_id].fail()
            return

        with self._lock:
            self._results[run_id] = deepcopy(result)
            if self._runs[run_id].state is SolverRunState.RUNNING:
                self._runs[run_id].complete()

    def close(self) -> None:
        self._executor.shutdown(wait=True)

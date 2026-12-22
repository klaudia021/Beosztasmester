from __future__ import annotations

import logging
import multiprocessing
import os
import queue
from collections.abc import Callable
from concurrent.futures import Future, ProcessPoolExecutor, ThreadPoolExecutor
from copy import deepcopy
from threading import RLock, Thread
from typing import Any

from app.api.models import SolverInstance
from app.solver.engines.dispatch import select_engine
from app.solver.run import SolverRun
from app.solver.snapshot import SolverRunSnapshot
from app.solver.states import SolverRunState

logger = logging.getLogger(__name__)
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


class RunQueueFullError(RuntimeError):
    pass


def _process_solver(
    solver_id: str,
    instance_data: dict[str, Any],
    time_limit: float,
    cancel_event: Any,
    progress_queue: Any,
    warm_start: bool,
) -> dict[str, Any]:
    from app.api.models import SolverInstance

    progress_queue.put({"event": "started"})

    def report(progress: dict[str, Any]) -> None:
        progress_queue.put({"event": "progress", **progress})

    solver = select_engine(solver_id)
    instance = SolverInstance.model_validate(instance_data)
    solution = solver.solve(
        instance,
        time_limit,
        report,
        cancel_event,
        warm_start=warm_start,
    )
    return solution.model_dump(by_alias=True, mode="json")


class SolverRunner:
    def __init__(
        self,
        max_workers: int | None = None,
        max_queue_size: int | None = None,
    ) -> None:
        self._lock = RLock()
        self._runs: dict[str, SolverRun] = {}
        self._run_context: dict[str, tuple[str, str, str]] = {}
        self._results: dict[str, Any] = {}
        self._errors: dict[str, str] = {}
        self._progress: dict[str, dict[str, Any]] = {}
        self._scheduled: set[str] = set()
        self._worker_limit = max_workers or max(1, int(os.getenv("SOLVER_MAX_CONCURRENT_RUNS", "2")))
        self._queue_limit = max_queue_size if max_queue_size is not None else int(os.getenv("SOLVER_MAX_QUEUE_SIZE", "100"))
        self._mp_context = multiprocessing.get_context("spawn")
        self._manager: Any | None = None
        self._process_pool = ProcessPoolExecutor(max_workers=self._worker_limit, mp_context=self._mp_context)
        self._legacy_executor = ThreadPoolExecutor(max_workers=1)
        self._executor = self._legacy_executor
        self._process_events: dict[str, Any] = {}
        self._process_futures: dict[str, Future[dict[str, Any]]] = {}
        self._progress_queues: dict[str, Any] = {}
        self._monitor_threads: list[Thread] = []

    def submit(self, horizon_id: str, engine_type: str, instance_id: str) -> str:
        if not horizon_id:
            raise ValueError("horizon_id must not be empty")
        if not engine_type:
            raise ValueError("solver_id must not be empty")
        if not instance_id:
            raise ValueError("instance_id must not be empty")

        with self._lock:
            active = sum(run.state not in TERMINAL_STATES for run in self._runs.values())
            if active >= self._worker_limit + self._queue_limit:
                raise RunQueueFullError("The solver queue is full.")
            for run_id, (registered_horizon, registered_solver, _) in self._run_context.items():
                if (
                    registered_horizon == horizon_id
                    and registered_solver == engine_type
                    and self._runs[run_id].state not in TERMINAL_STATES
                ):
                    raise DuplicateActiveRunError(f"Active run already exists: {run_id}")

            if instance_id in self._runs:
                raise RuntimeError(f"Duplicate run ID: {instance_id}")
            run_id = instance_id
            run = SolverRun(run_id)
            self._runs[run_id] = run
            self._run_context[run_id] = (horizon_id, engine_type, instance_id)
            self._progress[run_id] = {
                "status": "QUEUED",
                "bestObjective": None,
                "lowerBound": None,
                "elapsedSec": 0.0,
            }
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
            return self._make_snapshot(run_id) if run_id in self._runs else None

    def get_progress(self, run_id: str) -> dict[str, Any] | None:
        with self._lock:
            progress = self._progress.get(run_id)
            return deepcopy(progress) if progress is not None else None

    def cancel(self, run_id: str) -> SolverRunSnapshot | None:
        with self._lock:
            run = self._runs.get(run_id)
            if run is None:
                return None

            if run.state is SolverRunState.ACCEPTED:
                future = self._process_futures.get(run_id)
                if future is None or future.cancel():
                    run.cancel_before_start()
                    self._progress[run_id] = {**self._progress.get(run_id, {}), "status": "CANCELLED"}
                    return self._make_snapshot(run_id)

            event = self._process_events.get(run_id)
            if event is not None:
                event.set()
            return self._make_snapshot(run_id)

    def get_run_with_result(self, run_id: str) -> tuple[SolverRunSnapshot, Any] | None:
        with self._lock:
            if run_id not in self._runs:
                return None
            return self._make_snapshot(run_id), deepcopy(self._results.get(run_id))

    def get_run_details(self, run_id: str) -> dict[str, Any] | None:
        with self._lock:
            if run_id not in self._runs:
                return None
            return {
                "progress": deepcopy(self._progress.get(run_id, {})),
                "error": self._errors.get(run_id),
            }

    def schedule(
        self,
        run_id: str,
        engine: Callable[[], list[dict[str, str]]] | object,
        instance: SolverInstance | None = None,
        time_limit: float = 300,
        warm_start: bool = True,
    ) -> None:
        with self._lock:
            if run_id not in self._runs:
                raise KeyError(f"Unknown run ID: {run_id}")
            if self._runs[run_id].state is not SolverRunState.ACCEPTED:
                raise RuntimeError(f"Run cannot be scheduled: {run_id}")
            if run_id in self._scheduled:
                raise RuntimeError(f"Run already scheduled: {run_id}")
            self._scheduled.add(run_id)

            if instance is None:
                self._legacy_executor.submit(self._execute_legacy, run_id, engine)
                return

            _, solver_id, _ = self._run_context[run_id]
            if self._manager is None:
                self._manager = self._mp_context.Manager()
            cancel_event = self._manager.Event()
            progress_queue = self._manager.Queue()
            future = self._process_pool.submit(
                _process_solver,
                solver_id,
                instance.model_dump(by_alias=True, mode="json"),
                time_limit,
                cancel_event,
                progress_queue,
                warm_start,
            )
            self._process_events[run_id] = cancel_event
            self._process_futures[run_id] = future
            self._progress_queues[run_id] = progress_queue
            monitor = Thread(
                target=self._monitor_process,
                args=(run_id, future, progress_queue),
                name=f"solver-monitor-{run_id}",
                daemon=True,
            )
            self._monitor_threads.append(monitor)
            monitor.start()

    def _monitor_process(self, run_id: str, future: Future[dict[str, Any]], progress_queue: Any) -> None:
        try:
            while not future.done():
                try:
                    event = progress_queue.get(timeout=0.1)
                except queue.Empty:
                    continue
                self._apply_process_event(run_id, event)
            while True:
                try:
                    self._apply_process_event(run_id, progress_queue.get_nowait())
                except queue.Empty:
                    break
            if future.cancelled():
                with self._lock:
                    run = self._runs[run_id]
                    if run.state is SolverRunState.ACCEPTED:
                        run.cancel_before_start()
                return

            result = future.result()
            status = str(result.get("status", "UNKNOWN")).upper()
            with self._lock:
                self._results[run_id] = result
                run = self._runs[run_id]
                if run.state is SolverRunState.ACCEPTED:
                    run.start()
                if run.state is SolverRunState.RUNNING:
                    if status in {"OPTIMAL", "FEASIBLE"}:
                        run.complete()
                    elif status == "INFEASIBLE":
                        run.infeasibility_proven()
                    elif status == "CANCELLED":
                        run.cancel()
                    elif status == "TIMEOUT":
                        run.time_limit_reached()
                    else:
                        self._errors[run_id] = "Solver returned no feasible solution."
                        run.fail()
                self._progress[run_id] = {
                    "status": status,
                    "bestObjective": result.get("objective"),
                    "lowerBound": result.get("lowerBound"),
                    "elapsedSec": result.get("runtimeSec", 0.0),
                }
        except Exception as exc:
            logger.exception("Solver process failed for run %s", run_id)
            with self._lock:
                self._errors[run_id] = str(exc)
                run = self._runs[run_id]
                if run.state is SolverRunState.ACCEPTED:
                    run.start()
                if run.state is SolverRunState.RUNNING:
                    run.fail()

    def _apply_process_event(self, run_id: str, event: dict[str, Any]) -> None:
        with self._lock:
            run = self._runs[run_id]
            if event.get("event") == "started":
                if run.state is SolverRunState.ACCEPTED:
                    run.start()
                self._progress[run_id]["status"] = "RUNNING"
            elif event.get("event") == "progress":
                self._progress[run_id] = {
                    "status": event.get("status", "RUNNING"),
                    "bestObjective": event.get("bestObjective"),
                    "lowerBound": event.get("lowerBound"),
                    "elapsedSec": event.get("elapsedSec", 0.0),
                }

    def _execute_legacy(self, run_id: str, engine: object) -> None:
        with self._lock:
            if self._runs[run_id].state is not SolverRunState.ACCEPTED:
                return
            self._runs[run_id].start()
        try:
            result = engine()  # type: ignore[operator]
        except Exception as exc:
            logger.exception("Legacy solver callback failed for run %s", run_id)
            with self._lock:
                self._errors[run_id] = str(exc)
                if self._runs[run_id].state is SolverRunState.RUNNING:
                    self._runs[run_id].fail()
            return
        with self._lock:
            self._results[run_id] = deepcopy(result)
            if self._runs[run_id].state is SolverRunState.RUNNING:
                self._runs[run_id].complete()

    def close(self) -> None:
        self._process_pool.shutdown(wait=True, cancel_futures=False)
        self._legacy_executor.shutdown(wait=True)
        for monitor in self._monitor_threads:
            monitor.join(timeout=1)
        if self._manager is not None:
            self._manager.shutdown()
            self._manager = None

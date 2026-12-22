from collections.abc import AsyncIterator
from contextlib import asynccontextmanager

from fastapi import FastAPI, HTTPException, Request

from app.api.models import SolveRequest
from app.solver.engines.dispatch import (
    UnsupportedEngineTypeError,
    select_engine,
)
from app.solver.runner import DuplicateActiveRunError, RunQueueFullError, SolverRunner


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncIterator[None]:
    runner = SolverRunner()
    app.state.runner = runner

    try:
        yield
    finally:
        runner.close()


app = FastAPI(lifespan=lifespan)


@app.get("/health")
def health() -> dict[str, str]:
    return {"status": "ok"}


def _lifecycle_status(snapshot, result: object) -> str:
    if snapshot.state.value == "accepted":
        return "QUEUED"
    if snapshot.state.value == "completed":
        # A completed solver run found a usable roster, whether it was proven
        # optimal or only feasible. Only a run that actually hit its time limit
        # is reported as FEASIBLE_TIMEOUT. The legacy callback path (no solver
        # result object) keeps its historical COMPLETED label.
        return "DONE" if isinstance(result, dict) else "COMPLETED"
    if snapshot.state.value == "timed_out":
        return "FEASIBLE_TIMEOUT"
    return snapshot.state.value.upper()


@app.post("/solve", status_code=202)
def solve(payload: SolveRequest, request: Request) -> dict[str, str]:
    runner: SolverRunner = request.app.state.runner

    try:
        engine = select_engine(payload.solver_id)
    except UnsupportedEngineTypeError as exc:
        raise HTTPException(
            status_code=422,
            detail=str(exc),
        ) from exc

    try:
        run_id = runner.submit(
            horizon_id=payload.horizon_id,
            engine_type=payload.solver_id,
            instance_id=payload.instance.instance_id,
        )
    except DuplicateActiveRunError as exc:
        raise HTTPException(
            status_code=409,
            detail="Active Solver run already exists",
        ) from exc
    except RunQueueFullError as exc:
        raise HTTPException(
            status_code=429,
            detail=str(exc),
            headers={"Retry-After": "5"},
        ) from exc

    runner.schedule(
        run_id,
        engine,
        payload.instance,
        payload.time_limit_sec,
        payload.warm_start,
    )

    return {"runId": run_id, "status": "QUEUED"}



@app.get("/solver-runs/{run_id}")
def get_solver_run(run_id: str, request: Request) -> dict[str, object]:
    runner: SolverRunner = request.app.state.runner
    snapshot = runner.get_run(run_id)

    if snapshot is None:
        raise HTTPException(
            status_code=404,
            detail="Solver run not found",
        )

    details = runner.get_run_details(run_id) or {}
    progress = runner.get_progress(run_id) or {}
    run_result = runner.get_run_with_result(run_id)
    result = run_result[1] if run_result is not None else None
    progress.pop("status", None)
    return {
        "runId": snapshot.run_id,
        "horizonId": snapshot.horizon_id,
        "instanceId": snapshot.instance_id,
        "engineType": snapshot.engine_type,
        "solverId": snapshot.engine_type,
        "status": _lifecycle_status(snapshot, result),
        "acceptedAt": snapshot.accepted_at.isoformat(),
        "startedAt": (
            snapshot.started_at.isoformat()
            if snapshot.started_at is not None
            else None
        ),
        "finishedAt": (
            snapshot.finished_at.isoformat()
            if snapshot.finished_at is not None
            else None
        ),
        **progress,
        "error": details.get("error"),
    }


@app.get("/solver-runs/{run_id}/result")
def get_solver_run_result(
    run_id: str,
    request: Request,
) -> dict[str, object]:
    runner: SolverRunner = request.app.state.runner

    run_with_result = runner.get_run_with_result(run_id)

    if run_with_result is None:
        raise HTTPException(
            status_code=404,
            detail="Solver run not found",
        )

    snapshot, result = run_with_result

    details = runner.get_run_details(run_id) or {}
    progress = runner.get_progress(run_id) or {}
    progress.pop("status", None)
    return {
        "runId": snapshot.run_id,
        "horizonId": snapshot.horizon_id,
        "instanceId": snapshot.instance_id,
        "engineType": snapshot.engine_type,
        "solverId": snapshot.engine_type,
        "status": str(result.get("status", _lifecycle_status(snapshot, result)))
        if isinstance(result, dict) else _lifecycle_status(snapshot, result),
        "acceptedAt": snapshot.accepted_at.isoformat(),
        "startedAt": (
            snapshot.started_at.isoformat()
            if snapshot.started_at is not None
            else None
        ),
        "finishedAt": (
            snapshot.finished_at.isoformat()
            if snapshot.finished_at is not None
            else None
        ),
        "result": result,
        **progress,
        "error": details.get("error"),
    }


@app.delete("/solver-runs/{run_id}", status_code=204)
def cancel_solver_run(run_id: str, request: Request) -> None:
    runner: SolverRunner = request.app.state.runner
    snapshot = runner.cancel(run_id)

    if snapshot is None:
        raise HTTPException(
            status_code=404,
            detail="Solver run not found",
        )

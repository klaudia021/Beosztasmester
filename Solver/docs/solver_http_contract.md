# Solver HTTP Contract

**Status:** Implemented
**Primary source:** `requirements.md`, section 7
**Updated:** 2026-12-12

## Input and execution selection

`POST /solve` accepts the shared section 7.1 instance plus execution options:

```json
{
  "horizonId": "horizon-guid",
  "solverId": "cpsat",
  "timeLimitSec": 120,
  "warmStart": true,
  "instance": {
    "instanceId": "M-01",
    "horizon": { "start": "2026-03-01", "days": 28 },
    "shiftTypes": [],
    "skills": [],
    "employees": [],
    "demand": [],
    "requests": [],
    "rules": [],
    "lockedAssignments": [],
    "previousAssignments": []
  }
}
```

The shared fields follow section 7.1. `lockedAssignments` and `previousAssignments`
are optional extensions used for fixed cells and published-roster stability.
`solverId` accepts `greedy` or `cpsat`; `cpsat` is the default.

The API responds `202 Accepted` with `{ "runId": "...", "status": "QUEUED" }`.
Admission returns `409` for an active run with the same horizon and solver,
`422` for invalid input, and `429` when the configured worker-plus-queue cap is full.

## Status and result

`GET /solver-runs/{runId}` returns lifecycle state, timing, objective and bound
when known. `QUEUED` means the process-pool worker has not started the run yet.
Progress callbacks update `bestObjective`, `lowerBound`, and `elapsedSec`.
Lifecycle statuses are `QUEUED`, `RUNNING`, `DONE`, `FEASIBLE_TIMEOUT`,
`INFEASIBLE`, `CANCELLED`, or `FAILED`. A run that returns `OPTIMAL` or
`FEASIBLE` reports `DONE`; `FEASIBLE_TIMEOUT` is reserved for a search that
actually reached its time limit and only has a best-so-far solution.

`GET /solver-runs/{runId}/result` returns the lifecycle metadata and a `result`
object conforming to section 7.2. The solution status distinguishes `OPTIMAL`,
`FEASIBLE`, `INFEASIBLE`, `CANCELLED`, `TIMEOUT`, and `UNKNOWN`. A cancelled or
timed-out solve retains its best available assignment. A proven infeasible
instance includes `conflicts` with rule/cell/employee details. Locked cells and
unavailable employee-days are guarded by separate assumption literals, so the
conflict core names the specific lock, employee, and date rather than only the
rule. The backend persists those conflicts on the run and returns them beside a
human-readable `infeasibilityReasons`/`suggestedFixes` explanation from the
status endpoint, together with the matching configured rule and the covering
unavailability records used by the UI's links.

The roster UI can select either engine (`greedy` or `cpsat`); the selected
`solverId` is sent through the backend start-run request.

`DELETE /solver-runs/{runId}` cancels queued or active work. CP-SAT receives the
cancellation event and stops search through its solution callback and watcher.
`404` is returned for unknown run IDs.

## Solver behavior

- `GreedySolver` fills the scarcest demand first and chooses the least-loaded
  eligible employee while observing assignments, availability, skills, rest,
  consecutive-day/night, and contract-hour limits. It runs a small deterministic
  multi-start over shift orderings and repairs remaining coverage gaps with
  chain swaps (moving a blocking assignment to another eligible employee), so
  the baseline produces a complete roster on the seeded instances instead of
  stopping at the first dead end.
- `CpSatSolver` builds hard constraints first, runs a feasibility pass, then
  adds weighted S1–S7 objective terms from the instance rules. It supports
  optional greedy hints, fixed assignments, limits, cancellation, progress,
  lower bounds, and infeasibility assumption cores.
- Runs execute in a bounded `ProcessPoolExecutor`; waiting jobs remain
  `QUEUED`. `SOLVER_MAX_CONCURRENT_RUNS` controls workers and
  `SOLVER_MAX_QUEUE_SIZE` controls queued capacity.
- The backend assembles the instance from persisted horizon, employee,
  competency, unavailability, demand, request, rule, locked-assignment, and
  published-assignment data. It does not expose database access to the Solver.

Night shifts belong to the calendar date on which they start. Rest is elapsed
time from shift start and duration, so a night shift ending after midnight is
accounted for when checking the following shift.

## Deterministic fixtures and benchmark

`python scripts/generate_instances.py` writes five seeded instances per size
(`S`: 15 employees × 14 days; `M`: 40 × 28; `L`: 120 × 28 with four shifts)
at different constraint densities, plus an infeasible coverage case, under
`instances/`.

`python scripts/benchmark.py instances/*.json --repetitions 3 --time-limit 30`
compares greedy, CP-SAT with greedy warm start, and CP-SAT without it. It writes
raw repetitions to CSV and per-instance medians and standard deviations to
JSON, including first hard-feasibility and first-objective times.

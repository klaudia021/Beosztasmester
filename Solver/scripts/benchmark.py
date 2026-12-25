from __future__ import annotations

import argparse
import csv
import json
import statistics
import sys
from pathlib import Path
from threading import Event
from time import monotonic
from typing import Any

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from app.api.models import SolverInstance  # noqa: E402
from app.solver.engines.cpsat import CpSatSolver  # noqa: E402
from app.solver.engines.greedy import GreedySolver  # noqa: E402


def benchmark(instances: list[Path], repetitions: int, time_limit: float) -> list[dict[str, Any]]:
    rows: list[dict[str, Any]] = []
    for path in instances:
        instance = SolverInstance.model_validate_json(path.read_text(encoding="utf-8"))
        for solver_id, solver, warm_start in (
            ("greedy", GreedySolver(), False),
            ("cpsat-warm", CpSatSolver(), True),
            ("cpsat-cold", CpSatSolver(), False),
        ):
            for repetition in range(1, repetitions + 1):
                started = monotonic()
                progress_events: list[dict[str, float | str | None]] = []
                solution = solver.solve(
                    instance,
                    time_limit,
                    progress_events.append,
                    Event(),
                    warm_start=warm_start,
                )
                first_hard_feasible = next(
                    (
                        float(event["elapsedSec"])
                        for event in progress_events
                        if event.get("status") == "RUNNING" and event.get("bestObjective") is None
                    ),
                    None,
                )
                first_objective = next(
                    (
                        float(event["elapsedSec"])
                        for event in progress_events
                        if event.get("bestObjective") is not None
                    ),
                    None,
                )
                rows.append({
                    "instanceId": instance.instance_id,
                    "instanceFile": path.name,
                    "solverId": solver_id,
                    "repetition": repetition,
                    "runtimeSec": monotonic() - started,
                    "firstHardFeasibleSec": first_hard_feasible,
                    "firstObjectiveSec": first_objective,
                    "status": solution.status,
                    "objective": solution.objective,
                    "lowerBound": solution.lower_bound,
                    "hardViolations": solution.hard_violations,
                })
    return rows


def summarize(rows: list[dict[str, Any]]) -> list[dict[str, Any]]:
    grouped: dict[tuple[str, str], list[dict[str, Any]]] = {}
    for row in rows:
        grouped.setdefault((row["instanceId"], row["solverId"]), []).append(row)
    summary = []
    for (instance_id, solver_id), group in sorted(grouped.items()):
        runtimes = [float(row["runtimeSec"]) for row in group]
        objectives = [float(row["objective"]) for row in group if row["objective"] is not None]
        summary.append({
            "instanceId": instance_id,
            "solverId": solver_id,
            "repetitions": len(group),
            "runtimeMedianSec": statistics.median(runtimes),
            "runtimeStdDevSec": statistics.stdev(runtimes) if len(runtimes) > 1 else 0.0,
            "objectiveMedian": statistics.median(objectives) if objectives else None,
            "objectiveStdDev": statistics.stdev(objectives) if len(objectives) > 1 else 0.0,
            "statuses": sorted({str(row["status"]) for row in group}),
            "maxHardViolations": max(int(row["hardViolations"]) for row in group),
        })
    return summary


def main() -> None:
    parser = argparse.ArgumentParser(description="Compare greedy and CP-SAT on shared JSON instances.")
    parser.add_argument("instances", nargs="+", type=Path)
    parser.add_argument("--repetitions", type=int, default=3)
    parser.add_argument("--time-limit", type=float, default=30)
    parser.add_argument("--output", type=Path, default=Path("benchmark-results"))
    arguments = parser.parse_args()
    if arguments.repetitions < 1:
        parser.error("--repetitions must be positive")

    rows = benchmark(arguments.instances, arguments.repetitions, arguments.time_limit)
    summary = summarize(rows)
    arguments.output.mkdir(parents=True, exist_ok=True)
    with (arguments.output / "raw.csv").open("w", newline="", encoding="utf-8") as file:
        writer = csv.DictWriter(file, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    (arguments.output / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()

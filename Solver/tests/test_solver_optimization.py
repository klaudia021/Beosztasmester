from __future__ import annotations

from datetime import date
from threading import Event

import pytest

from app.api.models import SolverInstance
from app.solver.engines.cpsat import CpSatSolver
from app.solver.engines.greedy import GreedySolver
from app.solver.instance_generator import generate_instance, generate_infeasible_instance


def instance(
    *,
    days: int = 1,
    employees: list[dict[str, object]] | None = None,
    shifts: list[dict[str, object]] | None = None,
    demand: list[dict[str, object]] | None = None,
    rules: list[dict[str, object]] | None = None,
    requests: list[dict[str, object]] | None = None,
) -> SolverInstance:
    data = {
        "instanceId": "tiny",
        "horizon": {"start": "2026-03-01", "days": days},
        "shiftTypes": shifts or [{"code": "D", "start": "08:00", "durationMin": 480}],
        "employees": employees or [{"id": "E1", "contractHoursPerWeek": 40}],
        "demand": demand or [],
        "rules": rules or [],
        "requests": requests or [],
    }
    return SolverInstance.model_validate(data)


def solve(instance_: SolverInstance, warm_start: bool = False):
    return CpSatSolver().solve(instance_, 5, lambda _: None, Event(), warm_start=warm_start)


def test_greedy_fills_scarce_skill_coverage_without_double_booking() -> None:
    schedule = instance(
        employees=[
            {"id": "E1", "contractHoursPerWeek": 40, "skills": ["RN"]},
            {"id": "E2", "contractHoursPerWeek": 40, "skills": ["RN", "SENIOR"]},
        ],
        demand=[
            {"date": "2026-03-01", "shiftType": "D", "skill": "SENIOR", "min": 1},
            {"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 2},
        ],
    )

    result = GreedySolver().solve(schedule, 3, lambda _: None, Event())

    assert result.status == "FEASIBLE"
    assert result.hard_violations == 0
    assert len(result.assignments) == 2
    assert {item.employee_id for item in result.assignments} == {"E1", "E2"}


def test_cpsat_finds_hand_verified_optimum_and_regression_objective() -> None:
    schedule = instance(
        demand=[{"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1, "max": 1}],
        requests=[
            {"employeeId": "E1", "date": "2026-03-01", "type": "DAY_OFF", "priority": 2}
        ],
        rules=[{"type": "EMPLOYEE_REQUESTS", "hard": False, "weight": 3, "params": {}}],
    )

    result = solve(schedule)

    assert result.status == "OPTIMAL"
    assert result.hard_violations == 0
    assert [(item.employee_id, item.date, item.shift_type) for item in result.assignments] == [
        ("E1", date(2026, 3, 1), "D")
    ]
    assert result.objective == 6
    assert result.soft_breakdown["S1"] == 6


def test_cpsat_reports_infeasible_midnight_rest_conflict() -> None:
    schedule = instance(
        days=2,
        shifts=[
            {"code": "D", "start": "06:00", "durationMin": 480, "night": False},
            {"code": "N", "start": "22:00", "durationMin": 480, "night": True},
        ],
        demand=[
            {"date": "2026-03-01", "shiftType": "N", "skill": None, "min": 1},
            {"date": "2026-03-02", "shiftType": "D", "skill": None, "min": 1},
        ],
        rules=[{"type": "MIN_REST_HOURS", "hard": True, "params": {"hours": 11}}],
    )

    result = solve(schedule)

    assert result.status == "INFEASIBLE"
    assert result.hard_violations > 0
    assert result.conflicts
    assert any(conflict.get("rule") in {"MIN_REST_HOURS", "COVERAGE"} for conflict in result.conflicts)


def test_cpsat_honors_locked_assignment() -> None:
    schedule = SolverInstance.model_validate({
        **instance(
            demand=[{"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1, "max": 1}]
        ).model_dump(by_alias=True, mode="json"),
        "lockedAssignments": [
            {"employeeId": "E1", "date": "2026-03-01", "shiftType": "D"}
        ],
    })

    result = solve(schedule)

    assert result.status == "OPTIMAL"
    assert [(item.employee_id, item.shift_type) for item in result.assignments] == [("E1", "D")]


def test_cpsat_penalizes_shift_pattern_changes_separately_from_previous_version() -> None:
    schedule = instance(
        days=2,
        employees=[
            {"id": "E1", "contractHoursPerWeek": 40},
            {"id": "E2", "contractHoursPerWeek": 40},
        ],
        shifts=[
            {"code": "D", "start": "06:00", "durationMin": 480},
            {"code": "A", "start": "14:00", "durationMin": 480},
        ],
        demand=[
            {"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1},
            {"date": "2026-03-02", "shiftType": "A", "skill": None, "min": 1},
        ],
        rules=[{"type": "S5", "hard": False, "weight": 4, "params": {}}],
    )

    result = solve(schedule)

    assert result.status == "OPTIMAL"
    assert result.soft_breakdown["S5"] == 0


def test_soft_minimum_days_off_is_penalized_without_becoming_a_hard_violation() -> None:
    schedule = instance(
        days=3,
        demand=[
            {"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1},
            {"date": "2026-03-02", "shiftType": "D", "skill": None, "min": 1},
        ],
        rules=[{"type": "H9", "hard": False, "weight": 5, "params": {"days": 2}}],
    )

    result = solve(schedule)

    assert result.status == "OPTIMAL"
    assert result.hard_violations == 0
    assert result.soft_breakdown["H9"] == 5
    assert result.objective == sum(result.soft_breakdown.values())


def test_cpsat_returns_cancelled_status_when_cancel_event_is_set() -> None:
    cancel = Event()
    cancel.set()
    schedule = instance(
        demand=[{"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1}]
    )

    result = CpSatSolver().solve(schedule, 5, lambda _: None, cancel, warm_start=False)

    assert result.status == "CANCELLED"
    assert result.runtime_sec >= 0


def test_generated_infeasible_instance_exposes_coverage_conflict() -> None:
    from app.api.models import SolverInstance

    generated = SolverInstance.model_validate(generate_infeasible_instance())
    result = solve(generated)

    assert result.status == "INFEASIBLE"
    assert result.conflicts
    assert result.conflicts[0]["rule"] in {"COVERAGE", "HARD_CONSTRAINTS"}


@pytest.mark.parametrize("size", ["S", "M", "L"])
def test_instance_generation_is_seed_deterministic(size: str) -> None:
    assert generate_instance(size, seed=17, constraint_density=0.2) == generate_instance(
        size, seed=17, constraint_density=0.2
    )

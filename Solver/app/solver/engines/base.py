from __future__ import annotations

import re
from abc import ABC, abstractmethod
from collections.abc import Callable
from threading import Event

from app.api.models import SolverInstance, SolverSolution

ProgressCallback = Callable[[dict[str, float | str | None]], None]

_RULE_NAMES = {
    "H1": "COVERAGE",
    "H2": "MAX_ONE_SHIFT_PER_DAY",
    "H3": "MIN_REST_HOURS",
    "H4": "COMPETENCY_AND_ALLOWED_SHIFT",
    "H5": "RESPECT_UNAVAILABILITY",
    "H6": "MAX_HOURS",
    "H7": "MAX_CONSECUTIVE_WORK_DAYS",
    "H8": "MAX_CONSECUTIVE_NIGHTS",
    "H9": "MIN_DAYS_OFF",
    "S1": "EMPLOYEE_REQUESTS",
    "S2": "WORKLOAD_EVENNESS",
    "S3": "FAIR_NIGHT_DISTRIBUTION",
    "S4": "FAIR_WEEKEND_DISTRIBUTION",
    "S5": "PATTERN_STABILITY",
    "S6": "OVER_COVERAGE",
    "S7": "PREVIOUS_VERSION_DEVIATION",
}

# Rule codes created by the backend's rule catalog or legacy seeds are not
# always identical to the canonical solver names. Normalize them before
# comparing so configured parameters and weights are not silently ignored.
_RULE_ALIASES = {
    "REQUESTS": "EMPLOYEE_REQUESTS",
    "SHIFT_PREFERENCE": "EMPLOYEE_REQUESTS",
    "PREVIOUS_PUBLISHED_DEVIATION": "PREVIOUS_VERSION_DEVIATION",
}

# Legacy seeder rules use a numeric suffix, e.g. MAX_CONSECUTIVE_NIGHTS_2.
_LEGACY_SUFFIX = re.compile(r"_\d+$")


def _canonical_rule_name(rule_type: str) -> str:
    normalized = _LEGACY_SUFFIX.sub("", rule_type.strip().upper())
    canonical = _RULE_NAMES.get(normalized, normalized)
    return _RULE_ALIASES.get(canonical, canonical)


def _matches_type(rule_type: str, names: set[str]) -> bool:
    canonical = _canonical_rule_name(rule_type)
    return canonical in {_canonical_rule_name(name) for name in names}


class Solver(ABC):
    solver_id: str

    @abstractmethod
    def solve(
        self,
        instance: SolverInstance,
        time_limit: float,
        progress_callback: ProgressCallback,
        cancel_event: Event,
        warm_start: bool = True,
    ) -> SolverSolution:
        raise NotImplementedError


def hard_rule_params(instance: SolverInstance, rule_type: str, defaults: dict[str, object]) -> dict[str, object]:
    result = dict(defaults)
    names = {rule_type.upper(), _RULE_NAMES.get(rule_type.upper(), rule_type.upper())}
    for rule in instance.rules:
        if rule.hard and _matches_type(rule.type, names):
            result.update(rule.params)
    return result


def soft_rule_params(instance: SolverInstance, rule_type: str, defaults: dict[str, object]) -> dict[str, object]:
    result = dict(defaults)
    names = {rule_type.upper(), _RULE_NAMES.get(rule_type.upper(), rule_type.upper())}
    for rule in instance.rules:
        if not rule.hard and _matches_type(rule.type, names):
            result.update(rule.params)
    return result


def rule_weight(instance: SolverInstance, *types: str) -> int:
    type_set = {item.upper() for item in types}
    return sum(rule.weight for rule in instance.rules if not rule.hard and _matches_type(rule.type, type_set))


def allowed_employee_for_shift(employee, shift) -> bool:
    allowed = employee.allowed_shift_types
    if allowed and shift.code not in allowed:
        return False
    return set(shift.required_skills).issubset(employee.skills)


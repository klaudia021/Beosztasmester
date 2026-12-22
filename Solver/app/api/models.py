from __future__ import annotations

from datetime import date, time
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, Field, model_validator


class SharedModel(BaseModel):
    model_config = ConfigDict(populate_by_name=True, extra="forbid")


class Horizon(SharedModel):
    start: date
    days: int = Field(gt=0, le=366)


class ShiftType(SharedModel):
    code: str = Field(min_length=1)
    start: time
    duration_min: int = Field(alias="durationMin", gt=0)
    night: bool = False
    required_skills: list[str] = Field(default_factory=list, alias="requiredSkills")


class UnavailablePeriod(SharedModel):
    start: date = Field(alias="from")
    end: date = Field(alias="to")

    @model_validator(mode="after")
    def valid_range(self) -> UnavailablePeriod:
        if self.end < self.start:
            raise ValueError("unavailable.to must not be before unavailable.from")
        return self


class Employee(SharedModel):
    id: str = Field(min_length=1)
    contract_hours_per_week: float = Field(alias="contractHoursPerWeek", ge=0)
    skills: list[str] = Field(default_factory=list)
    allowed_shift_types: list[str] = Field(default_factory=list, alias="allowedShiftTypes")
    unavailable: list[UnavailablePeriod] = Field(default_factory=list)


class Demand(SharedModel):
    date: date
    shift_type: str = Field(alias="shiftType", min_length=1)
    skill: str | None = None
    minimum: int = Field(alias="min", ge=0)
    maximum: int | None = Field(default=None, alias="max", ge=0)

    @model_validator(mode="after")
    def max_not_below_min(self) -> Demand:
        if self.maximum is not None and self.maximum < self.minimum:
            raise ValueError("demand.max must be greater than or equal to demand.min")
        return self


class EmployeeRequest(SharedModel):
    employee_id: str = Field(alias="employeeId", min_length=1)
    date: date
    type: str = Field(min_length=1)
    priority: int = Field(default=1, ge=0)
    shift_type: str | None = Field(default=None, alias="shiftType")


class Rule(SharedModel):
    type: str = Field(min_length=1)
    hard: bool = True
    weight: int = Field(default=0, ge=0)
    params: dict[str, Any] = Field(default_factory=dict)


class Assignment(SharedModel):
    employee_id: str = Field(alias="employeeId", min_length=1)
    date: date
    shift_type: str = Field(alias="shiftType", min_length=1)


class SolverInstance(SharedModel):
    instance_id: str = Field(alias="instanceId", min_length=1)
    horizon: Horizon
    shift_types: list[ShiftType] = Field(alias="shiftTypes", min_length=1)
    skills: list[str] = Field(default_factory=list)
    employees: list[Employee] = Field(min_length=1)
    demand: list[Demand] = Field(default_factory=list)
    requests: list[EmployeeRequest] = Field(default_factory=list)
    rules: list[Rule] = Field(default_factory=list)
    locked_assignments: list[Assignment] = Field(default_factory=list, alias="lockedAssignments")
    previous_assignments: list[Assignment] = Field(default_factory=list, alias="previousAssignments")
    model_config = ConfigDict(populate_by_name=True, extra="allow")

    @model_validator(mode="after")
    def validate_references(self) -> SolverInstance:
        employee_ids = [employee.id for employee in self.employees]
        shift_codes = [shift.code for shift in self.shift_types]
        if len(set(employee_ids)) != len(employee_ids):
            raise ValueError("employee IDs must be unique")
        if len(set(shift_codes)) != len(shift_codes):
            raise ValueError("shift type codes must be unique")
        known_shifts = set(shift_codes)
        known_employees = set(employee_ids)
        horizon_end = date.fromordinal(self.horizon.start.toordinal() + self.horizon.days - 1)
        horizon_dates = (self.horizon.start, horizon_end)
        if any(set(employee.allowed_shift_types) - known_shifts for employee in self.employees):
            raise ValueError("employee.allowedShiftTypes contains an unknown shift type")
        for demand in self.demand:
            if demand.shift_type not in known_shifts:
                raise ValueError(f"Unknown shift type in demand: {demand.shift_type}")
            if not horizon_dates[0] <= demand.date <= horizon_dates[1]:
                raise ValueError(f"Demand date is outside the horizon: {demand.date}")
        for assignment in self.locked_assignments:
            if assignment.employee_id not in known_employees:
                raise ValueError(f"Unknown employee in locked assignment: {assignment.employee_id}")
            if assignment.shift_type not in known_shifts:
                raise ValueError(f"Unknown shift in locked assignment: {assignment.shift_type}")
            if not horizon_dates[0] <= assignment.date <= horizon_dates[1]:
                raise ValueError(f"Locked assignment date is outside the horizon: {assignment.date}")
        for request in self.requests:
            if request.employee_id not in known_employees:
                raise ValueError(f"Unknown employee in request: {request.employee_id}")
            if request.shift_type is not None and request.shift_type not in known_shifts:
                raise ValueError(f"Unknown shift in request: {request.shift_type}")
        for assignment in self.previous_assignments:
            if assignment.employee_id not in known_employees:
                raise ValueError(f"Unknown employee in previous assignment: {assignment.employee_id}")
            if assignment.shift_type not in known_shifts:
                raise ValueError(f"Unknown shift in previous assignment: {assignment.shift_type}")
        return self

    def horizon_dates(self) -> list[date]:
        from datetime import timedelta

        return [self.horizon.start + timedelta(days=index) for index in range(self.horizon.days)]


class SolveRequest(SharedModel):
    horizon_id: str = Field(alias="horizonId", min_length=1)
    solver_id: Literal["greedy", "cpsat"] = Field(default="cpsat", alias="solverId")
    instance: SolverInstance
    time_limit_sec: int = Field(default=300, alias="timeLimitSec", gt=0, le=3600)
    warm_start: bool = Field(default=True, alias="warmStart")

    @model_validator(mode="before")
    @classmethod
    def support_legacy_engine_name(cls, values: Any) -> Any:
        if isinstance(values, dict) and "solverId" not in values and "solver_id" not in values:
            if values.get("engineType") in ("greedy", "cpsat"):
                values = {**values, "solverId": values["engineType"]}
        return values


class SolutionAssignment(SharedModel):
    employee_id: str = Field(alias="employeeId")
    date: date
    shift_type: str = Field(alias="shiftType")


class SolverSolution(SharedModel):
    instance_id: str = Field(alias="instanceId")
    solver_id: str = Field(alias="solverId")
    status: Literal["OPTIMAL", "FEASIBLE", "INFEASIBLE", "CANCELLED", "TIMEOUT", "UNKNOWN"]
    runtime_sec: float = Field(alias="runtimeSec", ge=0)
    objective: float | None = None
    lower_bound: float | None = Field(default=None, alias="lowerBound")
    hard_violations: int = Field(alias="hardViolations", ge=0)
    soft_breakdown: dict[str, float] = Field(alias="softBreakdown")
    assignments: list[SolutionAssignment]
    conflicts: list[dict[str, Any]] = Field(default_factory=list)


class SolveResponse(SharedModel):
    run_id: str = Field(alias="runId")
    status: str

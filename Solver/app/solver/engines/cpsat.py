from __future__ import annotations

from collections import defaultdict
from datetime import datetime, timedelta
from threading import Event, Thread
from time import monotonic
from typing import Any

from app.api.models import SolverInstance, SolverSolution, SolutionAssignment
from app.solver.engines.base import (
    ProgressCallback,
    Solver,
    _matches_type,
    allowed_employee_for_shift,
    hard_rule_params,
    rule_weight,
    soft_rule_params,
)


class CpSatSolver(Solver):
    solver_id = "cpsat"

    def solve(
        self,
        instance: SolverInstance,
        time_limit: float,
        progress_callback: ProgressCallback,
        cancel_event: Event,
        warm_start: bool = True,
    ) -> SolverSolution:
        try:
            from ortools.sat.python import cp_model
        except ImportError as exc:
            raise RuntimeError("OR-Tools is required for solverId='cpsat'.") from exc

        started = monotonic()
        model = cp_model.CpModel()
        dates = instance.horizon_dates()
        employees = {employee.id: employee for employee in instance.employees}
        shifts = {shift.code: shift for shift in instance.shift_types}
        variables = {
            (employee.id, day, shift.code): model.NewBoolVar(f"x_{ei}_{di}_{si}")
            for ei, employee in enumerate(instance.employees)
            for di, day in enumerate(dates)
            for si, shift in enumerate(instance.shift_types)
        }

        hard_literals: dict[tuple[Any, ...], Any] = {}
        conflict_labels: dict[int, dict[str, Any]] = {}
        best: dict[str, Any] = {}
        watcher_done = Event()
        active_solver: dict[str, Any] = {}

        def watch_cancellation() -> None:
            while not watcher_done.wait(0.05):
                if cancel_event.is_set():
                    current_solver = active_solver.get("solver")
                    if current_solver is not None:
                        current_solver.StopSearch()
                    return

        cancellation_watcher = Thread(target=watch_cancellation, daemon=True)
        cancellation_watcher.start()

        def stop_cancellation_watcher() -> None:
            watcher_done.set()
            cancellation_watcher.join(timeout=0.2)

        def assumption(label: dict[str, Any]) -> Any:
            # The key must include the identifying details (not just the rule
            # name), otherwise several locks or unavailable days would share
            # one assumption literal and the conflict core would only name the
            # first one.
            key = (
                str(label.get("rule", "HARD")),
                str(label.get("date")),
                str(label.get("shift")),
                tuple(str(item) for item in label.get("employees", [])),
            )
            literal = hard_literals.get(key)
            if literal is None:
                literal = model.NewBoolVar(f"assume_{len(hard_literals)}")
                model.AddAssumption(literal)
                hard_literals[key] = literal
                conflict_labels[literal.Index()] = label
            return literal

        def guarded(expr, label: dict[str, Any]) -> None:
            expr.OnlyEnforceIf(assumption(label))

        hard_rules = {
            "H2": {"rule": "MAX_ONE_SHIFT_PER_DAY"},
            "H3": {"rule": "MIN_REST_HOURS"},
            "H4": {"rule": "COMPETENCY_AND_ALLOWED_SHIFT"},
            "H6": {"rule": "MAX_HOURS"},
            "H7": {"rule": "MAX_CONSECUTIVE_WORK_DAYS"},
            "H8": {"rule": "MAX_CONSECUTIVE_NIGHTS"},
            "H9": {"rule": "MIN_DAYS_OFF"},
        }

        # H1 coverage is separately assumed per demand cell for useful conflict cores.
        for demand_index, demand in enumerate(instance.demand):
            qualified = [
                variables[(employee.id, demand.date, demand.shift_type)]
                for employee in instance.employees
                if demand.skill is None or demand.skill in employee.skills
            ]
            label = {
                "rule": "COVERAGE",
                "date": demand.date.isoformat(),
                "shift": demand.shift_type,
                "skill": demand.skill,
                "minimum": demand.minimum,
                "employees": [
                    employee.id for employee in instance.employees
                    if demand.skill is None or demand.skill in employee.skills
                ],
            }
            lower = model.NewBoolVar(f"assume_coverage_{demand_index}")
            model.AddAssumption(lower)
            conflict_labels[lower.Index()] = label
            model.Add(sum(qualified) >= demand.minimum).OnlyEnforceIf(lower)
            if demand.maximum is not None:
                upper = model.NewBoolVar(f"assume_coverage_max_{demand_index}")
                model.AddAssumption(upper)
                conflict_labels[upper.Index()] = {
                    **label,
                    "rule": "COVERAGE_MAX",
                    "maximum": demand.maximum,
                }
                model.Add(sum(qualified) <= demand.maximum).OnlyEnforceIf(upper)

        # H2: at most one assignment per employee per start-date.
        h2 = assumption(hard_rules["H2"])
        for employee in instance.employees:
            for day in dates:
                model.Add(sum(variables[(employee.id, day, shift.code)] for shift in instance.shift_types) <= 1).OnlyEnforceIf(h2)

        # Locked cells are fixed constraints. Lock conflicts are diagnosed separately.
        for lock in instance.locked_assignments:
            lock_assumption = assumption({
                "rule": "LOCKED_ASSIGNMENT",
                "date": lock.date.isoformat(),
                "shift": lock.shift_type,
                "employees": [lock.employee_id],
            })
            for shift in instance.shift_types:
                value = int(shift.code == lock.shift_type)
                model.Add(variables[(lock.employee_id, lock.date, shift.code)] == value).OnlyEnforceIf(lock_assumption)

        # H4: employee shift permissions, shift skill requirements, and explicit rule declarations.
        h4 = assumption(hard_rules["H4"])
        eligibility_rule = _params_for(instance, "COMPETENCY_AND_ALLOWED_SHIFT", "ALLOWED_SHIFT_TYPES")
        for employee in instance.employees:
            for day in dates:
                for shift in instance.shift_types:
                    allowed_codes = eligibility_rule.get("allowedShiftTypes")
                    required_skills = set(shift.required_skills) | set(eligibility_rule.get("requiredSkills", []))
                    allowed = allowed_employee_for_shift(employee, shift)
                    if allowed_codes is not None and shift.code not in allowed_codes:
                        allowed = False
                    if not required_skills.issubset(employee.skills):
                        allowed = False
                    if not allowed:
                        model.Add(variables[(employee.id, day, shift.code)] == 0).OnlyEnforceIf(h4)

        # H5: unavailable dates cannot receive assignments. A separate
        # assumption per employee/day lets the conflict core identify the
        # blocking unavailability.
        for employee in instance.employees:
            unavailable = {
                day for period in employee.unavailable for day in dates
                if period.start <= day <= period.end
            }
            for day in sorted(unavailable):
                h5 = assumption({
                    "rule": "RESPECT_UNAVAILABILITY",
                    "date": day.isoformat(),
                    "employees": [employee.id],
                })
                model.Add(
                    sum(variables[(employee.id, day, shift.code)] for shift in instance.shift_types) == 0
                ).OnlyEnforceIf(h5)

        # H3: elapsed rest is computed from shift start and duration. Night shifts stay
        # attached to their start date; their duration naturally crosses midnight.
        rest_hours = int(hard_rule_params(instance, "MIN_REST_HOURS", {"hours": 11})["hours"])
        h3 = assumption(hard_rules["H3"])
        for employee in instance.employees:
            for first_day_index, first_day in enumerate(dates):
                for first_shift in instance.shift_types:
                    first_start = datetime.combine(first_day, first_shift.start)
                    first_end = first_start + timedelta(minutes=first_shift.duration_min)
                    max_gap_days = (first_shift.duration_min + rest_hours * 60 + 1439) // 1440 + 1
                    for second_day in dates[first_day_index:first_day_index + max_gap_days]:
                        for second_shift in instance.shift_types:
                            if second_day == first_day and second_shift.code == first_shift.code:
                                continue
                            second_start = datetime.combine(second_day, second_shift.start)
                            if second_start < first_start:
                                continue
                            if second_start - first_end < timedelta(hours=rest_hours):
                                model.Add(
                                    variables[(employee.id, first_day, first_shift.code)] +
                                    variables[(employee.id, second_day, second_shift.code)] <= 1
                                ).OnlyEnforceIf(h3)

        # H6 weekly/monthly contract-hour caps.
        h6_params = hard_rule_params(instance, "MAX_HOURS", {})
        period = str(h6_params.get("period", "week")).lower()
        contract_factor = float(h6_params.get("contractFactor", 1))
        explicit_max = h6_params.get("maxHours")
        h6 = assumption(hard_rules["H6"])
        buckets: dict[tuple[str, tuple[int, int]], list[Any]] = defaultdict(list)
        for employee in instance.employees:
            for day in dates:
                key = day.isocalendar()[:2] if period == "week" else (day.year, day.month)
                for shift in instance.shift_types:
                    buckets[(employee.id, key)].append(
                        variables[(employee.id, day, shift.code)] * shift.duration_min
                    )
        for employee in instance.employees:
            for key in {key for person, key in buckets if person == employee.id}:
                bucket_days = [
                    day for day in dates
                    if (day.isocalendar()[:2] if period == "week" else (day.year, day.month)) == key
                ]
                if explicit_max is not None:
                    maximum_minutes = int(float(explicit_max) * 60)
                elif period == "month":
                    maximum_minutes = int(employee.contract_hours_per_week * (52 / 12) * contract_factor * 60)
                else:
                    maximum_minutes = int(employee.contract_hours_per_week * contract_factor * 60)
                expression = sum(buckets[(employee.id, key)])
                model.Add(expression <= maximum_minutes).OnlyEnforceIf(h6)

        # H7/H8 consecutive-work windows.
        max_work = int(hard_rule_params(instance, "MAX_CONSECUTIVE_WORK_DAYS", {"max": 6})["max"])
        h7 = assumption(hard_rules["H7"])
        for employee in instance.employees:
            for offset in range(max(0, len(dates) - max_work)):
                window = dates[offset:offset + max_work + 1]
                model.Add(
                    sum(variables[(employee.id, day, shift.code)] for day in window for shift in instance.shift_types)
                    <= max_work
                ).OnlyEnforceIf(h7)

        max_nights = int(hard_rule_params(instance, "MAX_CONSECUTIVE_NIGHTS", {"max": 3})["max"])
        h8 = assumption(hard_rules["H8"])
        night_shifts = [shift for shift in instance.shift_types if shift.night]
        for employee in instance.employees:
            for offset in range(max(0, len(dates) - max_nights)):
                window = dates[offset:offset + max_nights + 1]
                model.Add(
                    sum(variables[(employee.id, day, shift.code)] for day in window for shift in night_shifts)
                    <= max_nights
                ).OnlyEnforceIf(h8)

        # H9 minimum days off over this instance horizon.
        hard_h9 = any(rule.hard and _matches_type(rule.type, {"H9", "MIN_DAYS_OFF"}) for rule in instance.rules)
        min_days_off = int(hard_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
        if hard_h9:
            h9 = assumption(hard_rules["H9"])
            for employee in instance.employees:
                model.Add(
                    sum(variables[(employee.id, day, shift.code)] for day in dates for shift in instance.shift_types)
                    <= max(0, len(dates) - min_days_off)
                ).OnlyEnforceIf(h9)

        hard_model = model.Clone()
        hard_solver = cp_model.CpSolver()
        hard_solver.parameters.max_time_in_seconds = min(max(0.01, time_limit * 0.15), 10.0)
        hard_solver.parameters.num_search_workers = 8
        active_solver["solver"] = hard_solver
        hard_status = hard_solver.Solve(hard_model)
        hard_feasible = hard_status in (cp_model.OPTIMAL, cp_model.FEASIBLE)
        if hard_status == cp_model.INFEASIBLE:
            conflicts = self._conflicts(instance, hard_solver, hard_status, cp_model, conflict_labels)
            elapsed = monotonic() - started
            stop_cancellation_watcher()
            result = SolverSolution(
                instance_id=instance.instance_id,
                solver_id=self.solver_id,
                status="INFEASIBLE",
                runtime_sec=elapsed,
                objective=None,
                lower_bound=None,
                hard_violations=len(conflicts) or 1,
                soft_breakdown={f"S{index}": 0.0 for index in range(1, 8)},
                assignments=[],
                conflicts=conflicts,
            )
            progress_callback({
                "status": "INFEASIBLE",
                "bestObjective": None,
                "lowerBound": None,
                "elapsedSec": elapsed,
            })
            return result
        if hard_feasible:
            best["assignments"] = [
                (employee_id, day, shift_code)
                for (employee_id, day, shift_code), variable in variables.items()
                if hard_solver.Value(variable)
            ]
            best["breakdown"] = self._evaluate_breakdown(instance, best["assignments"])
            best["objective"] = sum(best["breakdown"].values())
            best["bound"] = 0.0
            progress_callback({
                "status": "RUNNING",
                "bestObjective": None,
                "lowerBound": None,
                "elapsedSec": monotonic() - started,
            })
        if cancel_event.is_set():
            chosen = best.get("assignments", [])
            elapsed = monotonic() - started
            stop_cancellation_watcher()
            return SolverSolution(
                instance_id=instance.instance_id,
                solver_id=self.solver_id,
                status="CANCELLED",
                runtime_sec=elapsed,
                objective=None,
                lower_bound=None,
                hard_violations=0 if hard_feasible else 1,
                soft_breakdown={f"S{index}": 0.0 for index in range(1, 8)},
                assignments=[
                    SolutionAssignment(employee_id=employee_id, date=day, shift_type=shift_code)
                    for employee_id, day, shift_code in chosen
                ],
            )

        penalty_terms: dict[str, list[Any]] = defaultdict(list)
        weights = {
            "S1": rule_weight(instance, "EMPLOYEE_REQUESTS", "REQUESTS"),
            "S2": rule_weight(instance, "WORKLOAD_EVENNESS"),
            "S3": rule_weight(instance, "FAIR_NIGHT_DISTRIBUTION"),
            "S4": rule_weight(instance, "FAIR_WEEKEND_DISTRIBUTION"),
            "S5": rule_weight(instance, "PATTERN_STABILITY"),
            "S6": rule_weight(instance, "OVER_COVERAGE"),
            "S7": rule_weight(instance, "PREVIOUS_VERSION_DEVIATION"),
            "H9": rule_weight(instance, "MIN_DAYS_OFF"),
        }
        if not hard_h9 and weights["H9"] > 0:
            soft_min_days_off = int(soft_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
            for employee_index, employee in enumerate(instance.employees):
                assigned_count = sum(
                    variables[(employee.id, day, shift.code)]
                    for day in dates for shift in instance.shift_types
                )
                shortfall = model.NewIntVar(0, soft_min_days_off, f"min_days_off_{employee_index}")
                model.Add(shortfall >= soft_min_days_off - (len(dates) - assigned_count))
                penalty_terms["H9"].append(shortfall)

        # S1: penalty for each unfulfilled weighted request.
        for request_index, request in enumerate(instance.requests):
            request_type = request.type.upper()
            penalty = model.NewBoolVar(f"request_penalty_{request_index}")
            if request_type in {"DAY_OFF", "OFF", "TIME_OFF"}:
                model.Add(
                    sum(variables[(request.employee_id, request.date, shift.code)] for shift in instance.shift_types) <= penalty
                )
            elif request_type in {"SHIFT", "SHIFT_TYPE", "PREFERRED_SHIFT"} and request.shift_type in shifts:
                model.Add(variables[(request.employee_id, request.date, request.shift_type)] + penalty >= 1)
            elif request_type in {"AVOID_SHIFT", "AVOID_SHIFT_TYPE"} and request.shift_type in shifts:
                model.Add(variables[(request.employee_id, request.date, request.shift_type)] <= penalty)
            else:
                model.Add(penalty == 1)
            penalty_terms["S1"].append(max(1, request.priority) * penalty)

        # S2: contract-relative workload evenness (absolute deviation in minutes).
        for employee_index, employee in enumerate(instance.employees):
            total = sum(
                variables[(employee.id, day, shift.code)] * shift.duration_min
                for day in dates for shift in instance.shift_types
            )
            target = int(employee.contract_hours_per_week * 60 * len(dates) / 7)
            deviation = model.NewIntVar(0, max(1, len(dates) * 24 * 60), f"workload_dev_{employee_index}")
            model.AddAbsEquality(deviation, total - target)
            penalty_terms["S2"].append(deviation)

        # S3/S4: spread between the most and least allocated nights/weekend shifts.
        for is_night, rule_code, shift_list in (
            (True, "S3", night_shifts),
            (False, "S4", instance.shift_types),
        ):
            counts = []
            for employee_index, employee in enumerate(instance.employees):
                relevant = [
                    (day, shift) for day in dates for shift in shift_list
                    if (shift.night if is_night else day.weekday() >= 5)
                ]
                count = model.NewIntVar(0, len(relevant), f"{rule_code}_count_{employee_index}")
                model.Add(count == sum(variables[(employee.id, day, shift.code)] for day, shift in relevant))
                counts.append(count)
            if counts:
                maximum = model.NewIntVar(0, len(dates) * len(instance.shift_types), f"{rule_code}_max")
                minimum = model.NewIntVar(0, len(dates) * len(instance.shift_types), f"{rule_code}_min")
                model.AddMaxEquality(maximum, counts)
                model.AddMinEquality(minimum, counts)
                penalty_terms[rule_code].append(maximum - minimum)

        # S5 penalizes adjacent-day shift changes; S7 preserves published cells.
        if weights["S5"] > 0:
            for employee_index, employee in enumerate(instance.employees):
                for day_index in range(1, len(dates)):
                    day_before, day = dates[day_index - 1], dates[day_index]
                    changed = model.NewBoolVar(f"pattern_change_{employee_index}_{day_index}")
                    for first_shift in instance.shift_types:
                        for second_shift in instance.shift_types:
                            if first_shift.code != second_shift.code:
                                model.Add(
                                    changed >=
                                    variables[(employee.id, day_before, first_shift.code)] +
                                    variables[(employee.id, day, second_shift.code)] - 1
                                )
                    penalty_terms["S5"].append(changed)

        previous = {
            (item.employee_id, item.date): item.shift_type
            for item in instance.previous_assignments
        }
        for index, ((employee_id, day), shift_code) in enumerate(previous.items()):
            changed = model.NewBoolVar(f"previous_change_{index}")
            if shift_code in shifts and day in dates:
                model.Add(variables[(employee_id, day, shift_code)] + changed >= 1)
            else:
                model.Add(changed == 1)
            penalty_terms["S7"].append(changed)

        # S6: reward avoiding unnecessary assignments above demand minima; hard maxima
        # still apply whenever supplied by the shared instance.
        for demand_index, demand in enumerate(instance.demand):
            qualified = [
                variables[(employee.id, demand.date, demand.shift_type)]
                for employee in instance.employees
                if demand.skill is None or demand.skill in employee.skills
            ]
            over = model.NewIntVar(0, len(instance.employees), f"over_{demand_index}")
            model.Add(over >= sum(qualified) - demand.minimum)
            penalty_terms["S6"].append(over)

        objective_terms = [
            term * weights[rule_code] * (1 if rule_code == "S2" else 60)
            for rule_code, terms in penalty_terms.items()
            for term in terms
            if weights[rule_code] > 0
        ]
        if objective_terms:
            model.Minimize(sum(objective_terms))

        hints: set[tuple[str, Any, str]] | None = None
        if warm_start and not cancel_event.is_set():
            try:
                from app.solver.engines.greedy import GreedySolver

                greedy_result = GreedySolver().solve(
                    instance,
                    min(time_limit * 0.1, 3.0),
                    lambda _: None,
                    Event(),
                )
                # Only hint with the greedy roster when it is actually feasible;
                # on dense instances the heuristic leaves coverage gaps and the
                # hint would be discarded by the hard constraints anyway.
                if greedy_result.hard_violations == 0:
                    hints = {
                        (item.employee_id, item.date, item.shift_type)
                        for item in greedy_result.assignments
                    }
            except (ValueError, KeyError):
                pass

        # A hard-feasible seed from the feasibility pass is always a valid
        # fallback when the greedy baseline could not satisfy the hard rules.
        if hints is None and hard_feasible:
            hints = set(best["assignments"])

        if hints is not None:
            for key, variable in variables.items():
                model.AddHint(variable, int(key in hints))

        solver = cp_model.CpSolver()
        solver.parameters.max_time_in_seconds = max(0.01, time_limit - (monotonic() - started))
        solver.parameters.num_search_workers = 8
        active_solver["solver"] = solver

        class Progress(cp_model.CpSolverSolutionCallback):
            def on_solution_callback(self) -> None:
                if cancel_event.is_set():
                    self.StopSearch()
                    return
                best["objective"] = self.ObjectiveValue() / 60
                best["bound"] = self.BestObjectiveBound() / 60
                best["assignments"] = [
                    (employee_id, day, shift_code)
                    for (employee_id, day, shift_code), variable in variables.items()
                    if self.Value(variable)
                ]
                best["breakdown"] = {
                    **{
                        rule_code: float(
                            sum(self.Value(term) for term in penalty_terms.get(rule_code, [])) *
                            weights[rule_code] /
                            (60 if rule_code == "S2" else 1)
                        )
                        for rule_code in [*(f"S{index}" for index in range(1, 8)), "H9"]
                    }
                }
                progress_callback({
                    "status": "RUNNING",
                    "bestObjective": float(self.ObjectiveValue() / 60),
                    "lowerBound": float(self.BestObjectiveBound() / 60),
                    "elapsedSec": monotonic() - started,
                })

        progress = Progress()
        try:
            status_code = solver.Solve(model, progress)
        finally:
            stop_cancellation_watcher()
        elapsed = monotonic() - started
        has_solution = status_code in (cp_model.OPTIMAL, cp_model.FEASIBLE)
        if has_solution:
            chosen = [
                (employee_id, day, shift_code)
                for (employee_id, day, shift_code), variable in variables.items()
                if solver.Value(variable)
            ]
            objective = float(solver.ObjectiveValue() / 60) if objective_terms else 0.0
            bound = float(solver.BestObjectiveBound() / 60) if objective_terms else 0.0
            status = "CANCELLED" if cancel_event.is_set() else "OPTIMAL" if status_code == cp_model.OPTIMAL else "FEASIBLE"
        elif best.get("assignments") is not None:
            chosen = best["assignments"]
            objective = float(best["objective"])
            bound = float(best["bound"])
            status = "CANCELLED" if cancel_event.is_set() else "TIMEOUT"
        else:
            chosen = []
            objective = None
            bound = float(solver.BestObjectiveBound()) if status_code == cp_model.UNKNOWN else None
            status = "CANCELLED" if cancel_event.is_set() else "INFEASIBLE" if status_code == cp_model.INFEASIBLE else "TIMEOUT"

        result_assignments = [
            SolutionAssignment(employee_id=employee_id, date=day, shift_type=shift_code)
            for employee_id, day, shift_code in sorted(chosen, key=lambda item: (item[1], item[0], item[2]))
        ]
        breakdown = self._breakdown(penalty_terms, weights, solver, status_code, cp_model, best)
        conflicts = self._conflicts(instance, solver, status_code, cp_model, conflict_labels)
        result = SolverSolution(
            instance_id=instance.instance_id,
            solver_id=self.solver_id,
            status=status,
            runtime_sec=elapsed,
            objective=objective,
            lower_bound=bound,
            hard_violations=0 if has_solution else len(conflicts),
            soft_breakdown=breakdown,
            assignments=result_assignments,
            conflicts=conflicts,
        )
        progress_callback({
            "status": status,
            "bestObjective": objective,
            "lowerBound": bound,
            "elapsedSec": elapsed,
        })
        return result

    @staticmethod
    def _breakdown(terms, weights, solver, status_code, cp_model, best):
        if status_code not in (cp_model.OPTIMAL, cp_model.FEASIBLE) and best.get("assignments") is None:
            return {f"S{index}": 0.0 for index in range(1, 8)}
        if status_code not in (cp_model.OPTIMAL, cp_model.FEASIBLE):
            return best.get("breakdown", {f"S{index}": 0.0 for index in range(1, 8)})
        # Return the weighted penalty values in the same objective units used by CP-SAT.
        result: dict[str, float] = {}
        for rule_code, rule_terms in terms.items():
            if not rule_terms or weights[rule_code] == 0:
                result[rule_code] = 0.0
            else:
                try:
                    result[rule_code] = float(
                        sum(solver.Value(term) for term in rule_terms) *
                        weights[rule_code] /
                        (60 if rule_code == "S2" else 1)
                    )
                except (RuntimeError, ValueError):
                    result[rule_code] = 0.0
        return {
            **{f"S{index}": result.get(f"S{index}", 0.0) for index in range(1, 8)},
            "H9": result.get("H9", 0.0),
        }

    @staticmethod
    def _evaluate_breakdown(instance, chosen):
        employees = {employee.id: employee for employee in instance.employees}
        shifts = {shift.code: shift for shift in instance.shift_types}
        assignments = {(employee_id, day): shift for employee_id, day, shift in chosen}
        weights = {
            "S1": rule_weight(instance, "EMPLOYEE_REQUESTS", "REQUESTS"),
            "S2": rule_weight(instance, "WORKLOAD_EVENNESS"),
            "S3": rule_weight(instance, "FAIR_NIGHT_DISTRIBUTION"),
            "S4": rule_weight(instance, "FAIR_WEEKEND_DISTRIBUTION"),
            "S5": rule_weight(instance, "PATTERN_STABILITY"),
            "S6": rule_weight(instance, "OVER_COVERAGE"),
            "S7": rule_weight(instance, "PREVIOUS_VERSION_DEVIATION"),
        }
        requests = 0
        for request in instance.requests:
            shift = assignments.get((request.employee_id, request.date))
            kind = request.type.upper()
            satisfied = (
                kind in {"DAY_OFF", "OFF", "TIME_OFF"} and shift is None
                or kind in {"SHIFT", "SHIFT_TYPE", "PREFERRED_SHIFT"} and shift == request.shift_type
                or kind in {"AVOID_SHIFT", "AVOID_SHIFT_TYPE"} and shift != request.shift_type
            )
            if not satisfied:
                requests += max(1, request.priority)
        workload_deviation = 0
        night_counts = []
        weekend_counts = []
        for employee in instance.employees:
            assigned = [(day, shift) for (employee_id, day), shift in assignments.items() if employee_id == employee.id]
            worked_minutes = sum(shifts[shift].duration_min for _, shift in assigned)
            target = int(employee.contract_hours_per_week * 60 * instance.horizon.days / 7)
            workload_deviation += abs(worked_minutes - target)
            night_counts.append(sum(1 for _, shift in assigned if shifts[shift].night))
            weekend_counts.append(sum(1 for day, _ in assigned if day.weekday() >= 5))

        previous = {(item.employee_id, item.date): item.shift_type for item in instance.previous_assignments}
        changes = sum(assignments.get(key) != shift for key, shift in previous.items())
        pattern_changes = sum(
            assignments.get((employee.id, day)) != assignments.get((employee.id, day - timedelta(days=1)))
            for employee in instance.employees
            for day in instance.horizon_dates()[1:]
            if assignments.get((employee.id, day)) is not None
            and assignments.get((employee.id, day - timedelta(days=1))) is not None
        )
        overage = 0
        for demand in instance.demand:
            assigned_count = sum(
                1 for employee in instance.employees
                if assignments.get((employee.id, demand.date)) == demand.shift_type
                and (demand.skill is None or demand.skill in employee.skills)
            )
            overage += max(0, assigned_count - demand.minimum)
        soft_min_days_off = int(soft_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
        h9_shortfall = sum(
            max(
                0,
                soft_min_days_off - (
                    instance.horizon.days -
                    sum(1 for employee_id, day in assignments if employee_id == employee.id)
                ),
            )
            for employee in instance.employees
        )

        return {
            "S1": float(requests * weights["S1"]),
            "S2": float(workload_deviation / 60 * weights["S2"]),
            "S3": float((max(night_counts, default=0) - min(night_counts, default=0)) * weights["S3"]),
            "S4": float((max(weekend_counts, default=0) - min(weekend_counts, default=0)) * weights["S4"]),
            "S5": float(pattern_changes * weights["S5"]),
            "S6": float(overage * weights["S6"]),
            "S7": float(changes * weights["S7"]),
            "H9": float(h9_shortfall * rule_weight(instance, "MIN_DAYS_OFF")),
        }

    @staticmethod
    def _conflicts(instance, solver, status_code, cp_model, labels):
        if status_code != cp_model.INFEASIBLE:
            return []
        try:
            core = set(solver.SufficientAssumptionsForInfeasibility())
            result = [labels[index] for index in core if index in labels]
        except (AttributeError, RuntimeError):
            result = []
        if result:
            return result
        return [
            {
                "rule": "HARD_CONSTRAINTS",
                "details": "No feasible assignment satisfies the configured hard rules.",
                "employees": [employee.id for employee in instance.employees],
            }
        ]


def _params_for(instance: SolverInstance, *types: str) -> dict[str, Any]:
    result: dict[str, Any] = {}
    accepted = {item.upper() for item in types}
    for rule in instance.rules:
        if rule.hard and _matches_type(rule.type, accepted):
            result.update(rule.params)
    return result


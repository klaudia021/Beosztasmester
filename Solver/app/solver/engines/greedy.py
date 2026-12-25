from __future__ import annotations

from collections import defaultdict
from datetime import date, datetime, timedelta
from itertools import combinations
from threading import Event
from time import monotonic

from app.api.models import SolverInstance, SolverSolution, SolutionAssignment
from app.solver.engines.base import (
    ProgressCallback,
    Solver,
    allowed_employee_for_shift,
    hard_rule_params,
    rule_weight,
    soft_rule_params,
)


class GreedySolver(Solver):
    solver_id = "greedy"

    def solve(
        self,
        instance: SolverInstance,
        time_limit: float,
        progress_callback: ProgressCallback,
        cancel_event: Event,
        warm_start: bool = True,
    ) -> SolverSolution:
        started = monotonic()
        employees = {employee.id: employee for employee in instance.employees}
        shifts = {shift.code: shift for shift in instance.shift_types}
        dates = instance.horizon_dates()
        max_nights = int(hard_rule_params(instance, "MAX_CONSECUTIVE_NIGHTS", {"max": 3})["max"])
        max_work = int(hard_rule_params(instance, "MAX_CONSECUTIVE_WORK_DAYS", {"max": 6})["max"])
        rest_hours = int(hard_rule_params(instance, "MIN_REST_HOURS", {"hours": 11})["hours"])
        max_hours = hard_rule_params(instance, "MAX_HOURS", {})
        hour_period = str(max_hours.get("period", "week")).lower()
        hard_min_days_off = int(hard_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
        unavailable = {
            employee.id: {
                day for period in employee.unavailable
                for day in dates if period.start <= day <= period.end
            }
            for employee in instance.employees
        }
        locked = {(item.employee_id, item.date): item.shift_type for item in instance.locked_assignments}

        def period_key(day: date) -> tuple[int, int]:
            return day.isocalendar()[:2] if hour_period == "week" else (day.year, day.month)

        def maximum_minutes(employee_id: str) -> float:
            explicit = max_hours.get("maxHours")
            if explicit is not None:
                return float(explicit) * 60
            hours = employees[employee_id].contract_hours_per_week
            if hour_period == "month":
                hours *= 52 / 12
            return hours * float(max_hours.get("contractFactor", 1)) * 60

        def employee_schedule_ok(selected: dict[tuple[str, date], str], employee_id: str) -> bool:
            days = {day for (person, day) in selected if person == employee_id}
            for day in days:
                code = selected[(employee_id, day)]
                if day in unavailable[employee_id]:
                    return False
                if not allowed_employee_for_shift(employees[employee_id], shifts[code]):
                    return False
            if self._would_exceed_consecutive(days, max_work):
                return False
            nights = {day for day in days if shifts[selected[(employee_id, day)]].night}
            if self._would_exceed_consecutive(nights, max_nights):
                return False
            ordered = sorted(days)
            for index, day in enumerate(ordered):
                for other in ordered[index + 1:]:
                    if not self._rest_ok(
                        day,
                        shifts[selected[(employee_id, day)]],
                        other,
                        shifts[selected[(employee_id, other)]],
                        rest_hours,
                    ):
                        return False
            minutes: dict[tuple[int, int], int] = defaultdict(int)
            for day in days:
                minutes[period_key(day)] += shifts[selected[(employee_id, day)]].duration_min
            if any(value > maximum_minutes(employee_id) for value in minutes.values()):
                return False
            return instance.horizon.days - len(days) >= hard_min_days_off

        def cell_meets_minimum(selected: dict[tuple[str, date], str], day: date, code: str) -> bool:
            for demand in instance.demand:
                if demand.date != day or demand.shift_type != code:
                    continue
                count = sum(
                    1 for (person, assigned_day), assigned_code in selected.items()
                    if assigned_day == day
                    and assigned_code == code
                    and (demand.skill is None or demand.skill in employees[person].skills)
                )
                if count < demand.minimum:
                    return False
            return True

        demand_scarcity = [
            sum(
                1 for employee in instance.employees
                if (demand.skill is None or demand.skill in employee.skills)
                and allowed_employee_for_shift(employee, shifts[demand.shift_type])
                and demand.date not in unavailable[employee.id]
            )
            for demand in instance.demand
        ]

        def construct(
            shift_rank: dict[str, int],
            deadline: float,
            reverse_dates: bool = False,
        ) -> tuple[dict[tuple[str, date], str], bool]:
            selected: dict[tuple[str, date], str] = {}
            workload_minutes: dict[str, int] = defaultdict(int)
            period_minutes: dict[tuple[str, tuple[int, int]], int] = defaultdict(int)
            for key, shift_code in locked.items():
                selected[key] = shift_code
                workload_minutes[key[0]] += shifts[shift_code].duration_min
                period_minutes[(key[0], period_key(key[1]))] += shifts[shift_code].duration_min

            def assigned_to(employee_id: str, day: date, shift_code: str) -> bool:
                return selected.get((employee_id, day)) == shift_code

            def within_hours(employee_id: str, day: date, shift) -> bool:
                return (
                    period_minutes[(employee_id, period_key(day))] + shift.duration_min
                    <= maximum_minutes(employee_id)
                )

            def employee_can_work(employee_id: str, day: date, shift_code: str) -> bool:
                employee = employees[employee_id]
                shift = shifts[shift_code]
                if (employee_id, day) in selected:
                    return assigned_to(employee_id, day, shift_code)
                if day in unavailable[employee_id] or not allowed_employee_for_shift(employee, shift):
                    return False
                if any(
                    selected.get((employee_id, prior_day)) == prior_shift.code
                    for prior_day in dates if abs((day - prior_day).days) <= 1
                    for prior_shift in instance.shift_types
                    if not self._rest_ok(prior_day, prior_shift, day, shift, rest_hours)
                ):
                    return False
                work_days = {item_day for item_day in dates if (employee_id, item_day) in selected}
                if self._would_exceed_consecutive(work_days | {day}, max_work):
                    return False
                if shift.night:
                    nights = {
                        item_day for item_day in dates
                        if (employee_id, item_day) in selected and shifts[selected[(employee_id, item_day)]].night
                    }
                    if self._would_exceed_consecutive(nights | {day}, max_nights):
                        return False
                return within_hours(employee_id, day, shift)

            slots = sorted(
                enumerate(instance.demand),
                key=lambda pair: (
                    demand_scarcity[pair[0]],
                    -pair[1].date.toordinal() if reverse_dates else pair[1].date.toordinal(),
                    shift_rank.get(pair[1].shift_type, 0),
                    pair[1].skill or "",
                ),
            )
            for _, slot in slots:
                if cancel_event.is_set() or monotonic() >= deadline:
                    return selected, False
                current = sum(
                    1 for employee in instance.employees
                    if assigned_to(employee.id, slot.date, slot.shift_type)
                    and (slot.skill is None or slot.skill in employee.skills)
                )
                while current < slot.minimum:
                    if cancel_event.is_set() or monotonic() >= deadline:
                        return selected, False
                    candidates = [
                        employee for employee in instance.employees
                        if (slot.skill is None or slot.skill in employee.skills)
                        and employee_can_work(employee.id, slot.date, slot.shift_type)
                    ]
                    candidates.sort(key=lambda employee: (workload_minutes[employee.id], employee.id))
                    if not candidates:
                        break
                    chosen = candidates[0]
                    selected[(chosen.id, slot.date)] = slot.shift_type
                    workload_minutes[chosen.id] += shifts[slot.shift_type].duration_min
                    period_minutes[(chosen.id, period_key(slot.date))] += shifts[slot.shift_type].duration_min
                    current += 1
            return selected, True

        def replace_removed(
            candidate: dict[tuple[str, date], str],
            employee_id: str,
            removed: list[tuple[date, str]],
        ) -> bool:
            for day, code in removed:
                if cell_meets_minimum(candidate, day, code):
                    continue
                skills = {
                    demand.skill
                    for demand in instance.demand
                    if demand.date == day
                    and demand.shift_type == code
                    and demand.skill is not None
                }
                placed = False
                for other in instance.employees:
                    other_id = other.id
                    if other_id == employee_id or (other_id, day) in candidate:
                        continue
                    if day in unavailable[other_id]:
                        continue
                    if not allowed_employee_for_shift(other, shifts[code]):
                        continue
                    if any(skill not in other.skills for skill in skills):
                        continue
                    trial = dict(candidate)
                    trial[(other_id, day)] = code
                    if employee_schedule_ok(trial, other_id):
                        candidate.clear()
                        candidate.update(trial)
                        placed = True
                        break
                if not placed:
                    return False
            return True

        def repair_slot(
            selected: dict[tuple[str, date], str],
            slot,
            deadline: float,
        ) -> bool:
            for employee in instance.employees:
                if cancel_event.is_set() or monotonic() >= deadline:
                    return False
                employee_id = employee.id
                if slot.skill is not None and slot.skill not in employee.skills:
                    continue
                if not allowed_employee_for_shift(employee, shifts[slot.shift_type]):
                    continue
                if slot.date in unavailable[employee_id]:
                    continue
                if selected.get((employee_id, slot.date)) == slot.shift_type:
                    continue

                own = selected.get((employee_id, slot.date))
                removable = sorted(
                    (
                        (day, code)
                        for (person, day), code in selected.items()
                        if person == employee_id and day != slot.date
                    ),
                    key=lambda item: (abs((item[0] - slot.date).days), item[0]),
                )[:8]

                for size in range(0, 3):
                    for combo in combinations(removable, size):
                        removed = list(combo)
                        if own is not None:
                            removed.append((slot.date, own))
                        candidate = dict(selected)
                        for day, _ in removed:
                            candidate.pop((employee_id, day), None)
                        candidate[(employee_id, slot.date)] = slot.shift_type
                        if not employee_schedule_ok(candidate, employee_id):
                            continue
                        if replace_removed(candidate, employee_id, removed):
                            selected.clear()
                            selected.update(candidate)
                            return True
            return False

        def repair(selected: dict[tuple[str, date], str], deadline: float) -> bool:
            while not cancel_event.is_set() and monotonic() < deadline:
                missing = self._unmet_demand(instance, selected)
                if not missing:
                    return True
                improved = False
                for slot in missing:
                    if cancel_event.is_set() or monotonic() >= deadline:
                        return False
                    if repair_slot(selected, slot, deadline):
                        improved = True
                        break
                if not improved:
                    return False
            return not self._unmet_demand(instance, selected)

        # The constructive heuristic is order-dependent: the shift visited first
        # can consume the employees needed by a later shift. Multi-start over a
        # few deterministic orderings removes most dead ends without making the
        # baseline unpredictable.
        codes = [shift.code for shift in instance.shift_types]
        order_candidates = [
            sorted(codes),
            sorted(codes, key=lambda code: (not shifts[code].night, code)),
            sorted(codes, key=lambda code: (shifts[code].night, code)),
            list(reversed(codes)),
        ]
        for index in range(1, len(codes)):
            order_candidates.append(codes[index:] + codes[:index])

        orders: list[list[str]] = []
        seen_orders: set[tuple[str, ...]] = set()
        for order in order_candidates:
            key = tuple(order)
            if key not in seen_orders:
                seen_orders.add(key)
                orders.append(order)

        progress_callback({
            "status": "RUNNING",
            "bestObjective": None,
            "lowerBound": None,
            "elapsedSec": 0.0,
        })

        deadline = started + time_limit
        best_complete: tuple[int, float, dict[tuple[str, date], str], dict[str, float], list] | None = None
        best_partial: tuple[int, float, dict[tuple[str, date], str], dict[str, float], list] | None = None

        for order in orders:
            for reverse_dates in (False, True):
                if cancel_event.is_set() or monotonic() >= deadline:
                    break
                selected, complete = construct(
                    {code: index for index, code in enumerate(order)},
                    deadline,
                    reverse_dates,
                )
                missing = self._unmet_demand(instance, selected)
                hard_violations = len(missing) + self._count_rule_violations(
                    instance,
                    selected,
                    shifts,
                    unavailable,
                    rest_hours,
                    max_work,
                    max_nights,
                )
                if complete and hard_violations and monotonic() < deadline:
                    repaired = dict(selected)
                    if repair(repaired, deadline):
                        selected = repaired
                        missing = self._unmet_demand(instance, selected)
                        hard_violations = len(missing) + self._count_rule_violations(
                            instance,
                            selected,
                            shifts,
                            unavailable,
                            rest_hours,
                            max_work,
                            max_nights,
                        )
                breakdown = self._soft_penalties(instance, selected, shifts, dates, employees)
                objective_value = sum(breakdown.values())
                candidate = (hard_violations, objective_value, selected, breakdown, missing)

                if best_partial is None or (
                    hard_violations, objective_value
                ) < (best_partial[0], best_partial[1]):
                    best_partial = candidate
                if complete and (
                    best_complete is None
                    or (hard_violations, objective_value) < (best_complete[0], best_complete[1])
                ):
                    best_complete = candidate

                progress_callback({
                    "status": "RUNNING",
                    "bestObjective": float(objective_value),
                    "lowerBound": None,
                    "elapsedSec": monotonic() - started,
                })
                if complete and hard_violations == 0:
                    break
            else:
                continue
            if best_complete is not None and best_complete[0] == 0:
                break

        chosen = best_complete or best_partial
        if chosen is None:
            chosen = (0, 0.0, {}, {}, [])
        hard_violations, objective_value, selected, breakdown, missing = chosen
        objective = float(objective_value)

        if hard_violations and not cancel_event.is_set():
            repaired = dict(selected)
            if repair(repaired, deadline):
                selected = repaired
                missing = self._unmet_demand(instance, selected)
                hard_violations = len(missing) + self._count_rule_violations(
                    instance,
                    selected,
                    shifts,
                    unavailable,
                    rest_hours,
                    max_work,
                    max_nights,
                )
                breakdown = self._soft_penalties(instance, selected, shifts, dates, employees)
                objective = float(sum(breakdown.values()))

        assignments = [
            SolutionAssignment(employee_id=employee_id, date=day, shift_type=shift)
            for (employee_id, day), shift in sorted(selected.items(), key=lambda item: (item[0][1], item[0][0]))
        ]
        elapsed = monotonic() - started
        if cancel_event.is_set():
            status = "CANCELLED"
        elif hard_violations and elapsed >= time_limit:
            status = "TIMEOUT"
        elif hard_violations:
            status = "UNKNOWN"
        else:
            status = "FEASIBLE"
        progress_callback({
            "status": status,
            "bestObjective": float(objective),
            "lowerBound": None,
            "elapsedSec": elapsed,
        })
        conflicts = [
            {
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
            for demand in missing
        ]
        return SolverSolution(
            instance_id=instance.instance_id,
            solver_id=self.solver_id,
            status=status,
            runtime_sec=elapsed,
            objective=objective,
            lower_bound=None,
            hard_violations=hard_violations,
            soft_breakdown=breakdown,
            assignments=assignments,
            conflicts=conflicts,
        )

    @staticmethod
    def _rest_ok(day_a, shift_a, day_b, shift_b, minimum_hours: int) -> bool:
        start_a = datetime.combine(day_a, shift_a.start)
        start_b = datetime.combine(day_b, shift_b.start)
        if start_b < start_a:
            start_a, start_b = start_b, start_a
            shift_a, shift_b = shift_b, shift_a
        rest = (start_b - start_a).total_seconds() / 3600 - shift_a.duration_min / 60
        return rest >= minimum_hours

    @staticmethod
    def _would_exceed_consecutive(days: set[date], maximum: int) -> bool:
        ordered = sorted(days)
        run = 0
        previous: date | None = None
        for day in ordered:
            run = run + 1 if previous is not None and day == previous + timedelta(days=1) else 1
            if run > maximum:
                return True
            previous = day
        return False

    @staticmethod
    def _unmet_demand(instance, assignments):
        return [
            demand for demand in instance.demand
            if sum(
                1 for employee in instance.employees
                if assignments.get((employee.id, demand.date)) == demand.shift_type
                and (demand.skill is None or demand.skill in employee.skills)
            ) < demand.minimum
        ]

    @staticmethod
    def _count_rule_violations(instance, assignments, shifts, unavailable, rest_hours, max_work, max_nights):
        violations = 0
        min_days_off = int(hard_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
        hour_params = hard_rule_params(instance, "MAX_HOURS", {})
        period = str(hour_params.get("period", "week")).lower()
        explicit_max = hour_params.get("maxHours")
        contract_factor = float(hour_params.get("contractFactor", 1))
        for demand in instance.demand:
            if demand.maximum is not None:
                assigned_count = sum(
                    1 for employee in instance.employees
                    if assignments.get((employee.id, demand.date)) == demand.shift_type
                    and (demand.skill is None or demand.skill in employee.skills)
                )
                violations += max(0, assigned_count - demand.maximum)
        for employee in instance.employees:
            days = {day for person, day in assignments if person == employee.id}
            nights = {day for day in days if shifts[assignments[(employee.id, day)]].night}
            violations += int(GreedySolver._would_exceed_consecutive(days, max_work))
            violations += int(GreedySolver._would_exceed_consecutive(nights, max_nights))
            violations += int(instance.horizon.days - len(days) < min_days_off)
            buckets: dict[tuple[int, int], int] = defaultdict(int)
            for day in days:
                key = day.isocalendar()[:2] if period == "week" else (day.year, day.month)
                buckets[key] += shifts[assignments[(employee.id, day)]].duration_min
            for _, minutes in buckets.items():
                if explicit_max is not None:
                    maximum = float(explicit_max)
                elif period == "month":
                    maximum = employee.contract_hours_per_week * (52 / 12) * contract_factor
                else:
                    maximum = employee.contract_hours_per_week * contract_factor
                violations += int(minutes > maximum * 60)
            for day in days:
                code = assignments[(employee.id, day)]
                shift = shifts[code]
                violations += int(day in unavailable[employee.id])
                violations += int(not allowed_employee_for_shift(employee, shift))
                for other_day in days:
                    if other_day > day:
                        violations += int(not GreedySolver._rest_ok(day, shift, other_day, shifts[assignments[(employee.id, other_day)]], rest_hours))
        for lock in instance.locked_assignments:
            violations += int(assignments.get((lock.employee_id, lock.date)) != lock.shift_type)
        return violations

    @staticmethod
    def _soft_penalties(instance, assignments, shifts, dates, employees):
        breakdown: dict[str, float] = {}
        weights = {
            "S1": rule_weight(instance, "EMPLOYEE_REQUESTS", "REQUESTS"),
            "S2": rule_weight(instance, "WORKLOAD_EVENNESS"),
            "S3": rule_weight(instance, "FAIR_NIGHT_DISTRIBUTION"),
            "S4": rule_weight(instance, "FAIR_WEEKEND_DISTRIBUTION"),
            "S5": rule_weight(instance, "PATTERN_STABILITY"),
            "S6": rule_weight(instance, "OVER_COVERAGE"),
            "S7": rule_weight(instance, "PREVIOUS_VERSION_DEVIATION"),
        }
        requests_penalty = 0
        for request in instance.requests:
            assigned = assignments.get((request.employee_id, request.date))
            request_type = request.type.upper()
            satisfied = (
                request_type in {"DAY_OFF", "OFF", "TIME_OFF"} and assigned is None
                or request_type in {"SHIFT", "SHIFT_TYPE", "PREFERRED_SHIFT"} and assigned == request.shift_type
                or request_type in {"AVOID_SHIFT", "AVOID_SHIFT_TYPE"} and assigned != request.shift_type
            )
            if not satisfied:
                requests_penalty += max(1, request.priority)
        breakdown["S1"] = requests_penalty * weights["S1"]
        counts = defaultdict(int)
        for (employee_id, _), code in assignments.items():
            counts[employee_id] += shifts[code].duration_min
        targets = {employee.id: employee.contract_hours_per_week * 60 * len(dates) / 7 for employee in employees.values()}
        breakdown["S2"] = sum(abs(counts[employee_id] - targets[employee_id]) for employee_id in employees) / 60 * weights["S2"]
        night_counts = [
            sum(1 for (employee_id, _), code in assignments.items() if employee_id == employee.id and shifts[code].night)
            for employee in employees.values()
        ]
        breakdown["S3"] = (max(night_counts, default=0) - min(night_counts, default=0)) * weights["S3"]
        weekend_counts = [
            sum(1 for (employee_id, day), _ in assignments.items() if employee_id == employee.id and day.weekday() >= 5)
            for employee in employees.values()
        ]
        breakdown["S4"] = (max(weekend_counts, default=0) - min(weekend_counts, default=0)) * weights["S4"]
        previous = {(item.employee_id, item.date): item.shift_type for item in instance.previous_assignments}
        changed = sum(
            assignments.get(key) != shift for key, shift in previous.items()
        )
        shifts_by_employee: dict[str, dict[date, str]] = defaultdict(dict)
        for (employee_id, day), shift_code in assignments.items():
            shifts_by_employee[employee_id][day] = shift_code
        pattern_changes = sum(
            shifts_by_employee[employee.id][day] != shifts_by_employee[employee.id][day - timedelta(days=1)]
            for employee in employees.values()
            for day in dates
            if day in shifts_by_employee[employee.id] and day - timedelta(days=1) in shifts_by_employee[employee.id]
        )
        breakdown["S5"] = pattern_changes * weights["S5"]
        breakdown["S7"] = changed * weights["S7"]
        overage = sum(
            max(
                0,
                sum(
                    1 for employee in employees.values()
                    if assignments.get((employee.id, demand.date)) == demand.shift_type
                    and (demand.skill is None or demand.skill in employee.skills)
                ) - demand.minimum,
            )
            for demand in instance.demand
        )
        breakdown["S6"] = overage * weights["S6"]
        min_days_off = int(soft_rule_params(instance, "MIN_DAYS_OFF", {"days": 0})["days"])
        h9_weight = rule_weight(instance, "MIN_DAYS_OFF")
        breakdown["H9"] = sum(
            max(
                0,
                min_days_off - (
                    len(dates) - sum(
                        1 for (employee_id, _) in assignments
                        if employee_id == employee.id
                    )
                ),
            )
            for employee in employees.values()
        ) * h9_weight
        return breakdown

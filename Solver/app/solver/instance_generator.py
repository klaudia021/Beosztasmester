from __future__ import annotations

import json
import random
from datetime import date, timedelta
from pathlib import Path
from typing import Any


SIZE = {
    "S": (15, 14, 3),
    "M": (40, 28, 3),
    "L": (120, 28, 4),
}


def generate_instance(
    size: str,
    seed: int,
    constraint_density: float = 0.15,
    instance_id: str | None = None,
) -> dict[str, Any]:
    if size not in SIZE:
        raise ValueError(f"Unknown instance size: {size}")
    if not 0 <= constraint_density <= 1:
        raise ValueError("constraint_density must be between 0 and 1")
    employee_count, days, shift_count = SIZE[size]
    randomizer = random.Random(seed)
    start = date(2026, 3, 1)
    shift_definitions = [
        ("D", "06:00", False),
        ("A", "14:00", False),
        ("N", "22:00", True),
        ("X", "00:00", False),
    ][:shift_count]
    shift_types = [
        {
            "code": code,
            "start": shift_start,
            "durationMin": 480,
            "night": night,
        }
        for code, shift_start, night in shift_definitions
    ]
    employees: list[dict[str, Any]] = []
    for index in range(employee_count):
        employee_skills = ["RN"]
        if randomizer.random() < 0.3:
            employee_skills.append("SENIOR")
        if size == "L" and randomizer.random() < 0.2:
            employee_skills.append("ICU")
        allowed_shifts = [shift["code"] for shift in shift_types]
        if constraint_density >= 0.2 and randomizer.random() < constraint_density:
            allowed_shifts.remove(randomizer.choice(allowed_shifts))
        unavailable: list[dict[str, str]] = []
        number_unavailable = round(days * constraint_density * 0.1)
        for _ in range(number_unavailable):
            unavailable_start = start + timedelta(days=randomizer.randrange(days))
            unavailable_end = min(start + timedelta(days=days - 1), unavailable_start + timedelta(days=randomizer.randrange(1, 3)))
            unavailable.append({"from": unavailable_start.isoformat(), "to": unavailable_end.isoformat()})
        employees.append({
            "id": f"{size}{seed:02d}-E{index + 1:03d}",
            "contractHoursPerWeek": randomizer.choice([32, 36, 40]),
            "skills": employee_skills,
            "allowedShiftTypes": allowed_shifts,
            "unavailable": unavailable,
        })

    demand = []
    base_minimum = {"S": 1, "M": 4, "L": 8}[size]
    for day_index in range(days):
        day = start + timedelta(days=day_index)
        for shift in shift_types:
            minimum = max(1, base_minimum + randomizer.choice([-1, 0, 0, 1]))
            demand.append({
                "date": day.isoformat(),
                "shiftType": shift["code"],
                "skill": None,
                "min": minimum,
                "max": minimum + max(1, round(base_minimum * 0.2)),
            })
            if size != "S" and shift["code"] in {"D", "N"}:
                demand.append({
                    "date": day.isoformat(),
                    "shiftType": shift["code"],
                    "skill": "SENIOR",
                    "min": 1,
                    "max": None,
                })

    requests = []
    request_count = round(employee_count * days * constraint_density * 0.04)
    for _ in range(request_count):
        employee = randomizer.choice(employees)
        request_date = start + timedelta(days=randomizer.randrange(days))
        requests.append({
            "employeeId": employee["id"],
            "date": request_date.isoformat(),
            "type": "DAY_OFF",
            "priority": randomizer.randint(1, 5),
        })

    return {
        "instanceId": instance_id or f"{size}-{seed:02d}",
        "horizon": {"start": start.isoformat(), "days": days},
        "shiftTypes": shift_types,
        "skills": ["RN", "SENIOR"] + (["ICU"] if size == "L" else []),
        "employees": employees,
        "demand": demand,
        "requests": requests,
        "rules": [
            {"type": "MAX_CONSECUTIVE_NIGHTS", "hard": True, "params": {"max": 3}},
            {"type": "MIN_REST_HOURS", "hard": True, "params": {"hours": 11}},
            {"type": "MAX_CONSECUTIVE_WORK_DAYS", "hard": True, "params": {"max": 6}},
            {"type": "MAX_HOURS", "hard": True, "params": {"period": "week", "contractFactor": 1}},
            {"type": "EMPLOYEE_REQUESTS", "hard": False, "weight": 4, "params": {}},
            {"type": "WORKLOAD_EVENNESS", "hard": False, "weight": 1, "params": {}},
            {"type": "FAIR_NIGHT_DISTRIBUTION", "hard": False, "weight": 3, "params": {}},
            {"type": "FAIR_WEEKEND_DISTRIBUTION", "hard": False, "weight": 2, "params": {}},
            {"type": "OVER_COVERAGE", "hard": False, "weight": 1, "params": {}},
        ],
    }


def generate_infeasible_instance() -> dict[str, Any]:
    instance = generate_instance("S", seed=999, constraint_density=0, instance_id="INFEASIBLE-01")
    instance["employees"] = instance["employees"][:1]
    instance["demand"] = [{
        "date": instance["horizon"]["start"],
        "shiftType": instance["shiftTypes"][0]["code"],
        "skill": None,
        "min": 2,
        "max": None,
    }]
    instance["rules"] = []
    return instance


def write_standard_instances(directory: Path) -> list[Path]:
    directory.mkdir(parents=True, exist_ok=True)
    generated: list[Path] = []
    densities = (0.05, 0.1, 0.15, 0.2, 0.25)
    for size in SIZE:
        for index, density in enumerate(densities, start=1):
            instance = generate_instance(size, seed=index, constraint_density=density)
            path = directory / f"{size.lower()}-{index:02d}.json"
            path.write_text(json.dumps(instance, indent=2) + "\n", encoding="utf-8")
            generated.append(path)
    infeasible_path = directory / "infeasible-01.json"
    infeasible_path.write_text(json.dumps(generate_infeasible_instance(), indent=2) + "\n", encoding="utf-8")
    generated.append(infeasible_path)
    return generated


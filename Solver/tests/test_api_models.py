import pytest
from pydantic import ValidationError

from app.api.models import SolveRequest, SolverInstance


def test_solve_request_valid() -> None:
    payload = {
        "horizonId": "H-01",
        "solverId": "greedy",
        "instance": {
            "instanceId": "M-01",
            "horizon": {"start": "2026-03-01", "days": 1},
            "shiftTypes": [{"code": "D", "start": "08:00", "durationMin": 480}],
            "employees": [{"id": "E001", "contractHoursPerWeek": 40}],
            "demand": [],
        },
    }
    request = SolveRequest.model_validate(payload)

    assert request.solver_id == "greedy"
    assert request.instance.instance_id == "M-01"


def test_solve_request_accepts_shared_instance_contract() -> None:
    payload = {
        "horizonId": "H-01",
        "solverId": "cpsat",
        "timeLimitSec": 45,
        "instance": {
            "instanceId": "M-01",
            "horizon": {"start": "2026-03-01", "days": 1},
            "shiftTypes": [{"code": "D", "start": "08:00", "durationMin": 480}],
            "employees": [{"id": "E001", "contractHoursPerWeek": 40}],
            "demand": [{"date": "2026-03-01", "shiftType": "D", "skill": None, "min": 1, "max": 1}],
        },
    }

    request = SolveRequest.model_validate(payload)

    assert isinstance(request, SolveRequest)
    assert isinstance(request.instance, SolverInstance)
    assert request.solver_id == "cpsat"
    assert request.time_limit_sec == 45
    assert request.instance.instance_id == "M-01"
    assert request.instance.employees[0].allowed_shift_types == []


@pytest.mark.parametrize(
    "payload",
    [
        {
            "horizonId": "",
            "engineType": "dummy",
            "instance": {"instanceId": "M-01"},
        },
        {
            "horizonId": "H-01",
            "solverId": "greedy",
            "instance": {},
        },
        {
            "horizonId": "H-01",
            "solverId": "greedy",
            "instance": {
                "instanceId": "M",
                "horizon": {"start": "2026-03-01", "days": 1},
                "shiftTypes": [{"code": "D", "start": "08:00", "durationMin": 480}],
                "employees": [{"id": "E", "contractHoursPerWeek": 40}],
                "demand": [{"date": "2026-03-01", "shiftType": "N", "min": 1}],
            },
        },
    ],
)
def test_solve_request_invalid(payload: dict[str, object]) -> None:
    with pytest.raises(ValidationError):
        SolveRequest.model_validate(payload)

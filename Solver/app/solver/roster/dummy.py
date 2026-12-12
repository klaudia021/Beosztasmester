from collections.abc import Sequence
from datetime import date, timedelta


def get_dummy_assignments(
    employee_ids: Sequence[str] | None = None,
    start_date: date | None = None,
    end_date: date | None = None,
    shift_types: Sequence[str] | None = None,
) -> list[dict[str, str]]:
    """Return a deterministic demo roster using the supplied horizon context.

    No arguments retains the original fixture for local solver tests.
    """
    if (
        employee_ids is None
        and start_date is None
        and end_date is None
        and shift_types is None
    ):
        employee_ids = (
            "a0000000-0000-4000-8000-000000000001",
            "a0000000-0000-4000-8000-000000000002",
            "a0000000-0000-4000-8000-000000000003",
            "a0000000-0000-4000-8000-000000000004",
            "a0000000-0000-4000-8000-000000000005",
        )
        start_date = date(2026, 3, 1)
        end_date = date(2026, 3, 7)
        shift_types = ("D", "A", "N", "OFF")

    if (
        not employee_ids
        or start_date is None
        or end_date is None
        or not shift_types
        or start_date > end_date
    ):
        return []

    day_count = (end_date - start_date).days + 1
    return [
        {
            "employeeId": employee_id,
            "date": (start_date + timedelta(days=day_offset)).isoformat(),
            "shiftType": shift_types[(employee_index + day_offset) % len(shift_types)],
        }
        for employee_index, employee_id in enumerate(employee_ids)
        for day_offset in range(day_count)
    ]

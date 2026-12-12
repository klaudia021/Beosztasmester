import json
import unittest
from datetime import date

from app.solver.roster.dummy import get_dummy_assignments


class DummyRosterTests(unittest.TestCase):
    def test_contract_and_coverage(self) -> None:
        assignments = get_dummy_assignments()
        self.assertEqual(len(assignments), 35)
        self.assertEqual(json.loads(json.dumps(assignments)), assignments)
        expected_pairs = {
            (
                f"a0000000-0000-4000-8000-{employee:012d}",
                f"2026-03-{day:02d}",
            )
            for employee in range(1, 6)
            for day in range(1, 8)
        }
        self.assertEqual(
            {(row["employeeId"], row["date"]) for row in assignments},
            expected_pairs,
        )
        for row in assignments:
            self.assertEqual(set(row), {"employeeId", "date", "shiftType"})
            self.assertTrue(all(isinstance(value, str) for value in row.values()))
            self.assertIn(row["shiftType"], {"D", "A", "N", "OFF"})
            self.assertEqual(date.fromisoformat(row["date"]).isoformat(), row["date"])

    def test_deterministic_and_independent_results(self) -> None:
        first = get_dummy_assignments()
        second = get_dummy_assignments()
        self.assertEqual(first, second)
        first[0]["employeeId"] = "changed"
        first.pop()
        self.assertEqual(get_dummy_assignments(), second)

    def test_representative_assignments(self) -> None:
        assignments = get_dummy_assignments()
        self.assertEqual(
            assignments[0],
            {
                "employeeId": "a0000000-0000-4000-8000-000000000001",
                "date": "2026-03-01",
                "shiftType": "D",
            },
        )
        self.assertEqual(
            assignments[7],
            {
                "employeeId": "a0000000-0000-4000-8000-000000000002",
                "date": "2026-03-01",
                "shiftType": "A",
            },
        )
        self.assertEqual(
            assignments[-1],
            {
                "employeeId": "a0000000-0000-4000-8000-000000000005",
                "date": "2026-03-07",
                "shiftType": "N",
            },
        )

    def test_assignments_follow_supplied_horizon_context(self) -> None:
        employee_ids = ("employee-1", "employee-2")
        shift_types = ("D", "N")
        assignments = get_dummy_assignments(
            employee_ids=employee_ids,
            start_date=date(2026, 12, 14),
            end_date=date(2026, 12, 15),
            shift_types=shift_types,
        )

        self.assertEqual(len(assignments), 4)
        self.assertEqual(
            {(row["employeeId"], row["date"]) for row in assignments},
            {
                ("employee-1", "2026-12-14"),
                ("employee-1", "2026-12-15"),
                ("employee-2", "2026-12-14"),
                ("employee-2", "2026-12-15"),
            },
        )
        self.assertTrue(all(row["shiftType"] in shift_types for row in assignments))

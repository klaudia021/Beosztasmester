from collections.abc import Callable

from app.api.models import SolverInstance
from app.solver.engines.dummy import DummySolverEngine
from app.solver.roster.dummy import get_dummy_assignments

type EngineCallable = Callable[[], list[dict[str, str]]]


class UnsupportedEngineTypeError(ValueError):
    pass


def select_engine(
    engine_type: str,
    instance: SolverInstance | None = None,
) -> EngineCallable:
    if engine_type == "dummy":
        if instance is not None and instance.startDate and instance.endDate:
            return DummySolverEngine(
                roster_provider=lambda: get_dummy_assignments(
                    employee_ids=instance.employeeIds,
                    start_date=instance.startDate,
                    end_date=instance.endDate,
                    shift_types=instance.shiftTypes,
                )
            ).run
        return DummySolverEngine().run

    raise UnsupportedEngineTypeError(
        f"Unsupported engine type: {engine_type}"
    )

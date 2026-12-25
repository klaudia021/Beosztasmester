import pytest

from app.solver.engines.dispatch import (
    UnsupportedEngineTypeError,
    select_engine,
)


def test_select_greedy_solver() -> None:
    engine = select_engine("greedy")

    assert engine.solver_id == "greedy"
    assert callable(engine.solve)


def test_select_cpsat_solver() -> None:
    engine = select_engine("cpsat")

    assert engine.solver_id == "cpsat"
    assert callable(engine.solve)


def test_reject_unsupported_engine_type() -> None:
    with pytest.raises(
        UnsupportedEngineTypeError,
        match="Unsupported solverId: unknown",
    ):
        select_engine("unknown")

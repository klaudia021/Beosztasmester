from app.solver.engines.base import Solver
from app.solver.engines.cpsat import CpSatSolver
from app.solver.engines.greedy import GreedySolver


class UnsupportedEngineTypeError(ValueError):
    pass


def select_engine(solver_id: str) -> Solver:
    if solver_id == "greedy":
        return GreedySolver()
    if solver_id == "cpsat":
        return CpSatSolver()
    raise UnsupportedEngineTypeError(f"Unsupported solverId: {solver_id}")

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from app.solver.instance_generator import write_standard_instances  # noqa: E402


if __name__ == "__main__":
    root = Path(__file__).resolve().parents[1]
    for generated in write_standard_instances(root / "instances"):
        print(generated.relative_to(root))

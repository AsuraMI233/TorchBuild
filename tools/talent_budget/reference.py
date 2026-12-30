"""Create/check deterministic fixtures and optionally verify the release DLL."""

import argparse
import ctypes as c
from pathlib import Path

FIXTURE = Path(__file__).with_name("golden.csv")
MAX_I32 = (1 << 31) - 1
CASES = (
    ("empty", 115, (0, 0, 0, 0), (0, 115, 1)),
    ("exact", 115, (32, 40, 31, 12), (115, 0, 0)),
    ("refund", 115, (32, 40, 31, 11), (114, 1, 1)),
    ("migrated", 120, (60, 60, 0, 0), (120, 0, 0)),
    ("over_limit", 115, (60, 60, 0, 0), (120, -5, 0)),
    ("zero", 0, (0, 0, 0, 0), (0, 0, 0)),
    ("max_i32", 0, (MAX_I32, 0, 0, 0), (MAX_I32, -MAX_I32, 0)),
)


class BudgetInput(c.Structure):
    _fields_ = [("budget", c.c_int32), ("panels", c.c_int32 * 4)]


class BudgetOutput(c.Structure):
    _fields_ = [("spent", c.c_int32), ("remaining", c.c_int32), ("can_add", c.c_int32)]

    def values(self):
        return self.spent, self.remaining, self.can_add


def fixture_bytes():
    lines = ["case,budget,panel1,panel2,panel3,panel4,spent,remaining,can_add"]
    for name, budget, panels, expected in CASES:
        spent = sum(panels)
        remaining = budget - spent
        assert (spent, remaining, int(remaining > 0)) == expected, name
        lines.append(",".join(map(str, (name, budget, *panels, *expected))))
    return ("\n".join(lines) + "\n").encode("ascii")


def check_dll(path):
    dll = c.CDLL(str(path.resolve(strict=True)))
    for field, expected in [
        ("abi_version", 1), ("input_size", c.sizeof(BudgetInput)), ("output_size", c.sizeof(BudgetOutput))
    ]:
        query = getattr(dll, f"tli_talent_budget_{field}_v1")
        query.argtypes = []
        query.restype = c.c_uint32
        assert query() == expected, field
    batch = dll.tli_talent_budget_batch_v1
    batch.argtypes = [c.POINTER(BudgetInput), c.c_size_t, c.POINTER(BudgetOutput), c.c_size_t]
    batch.restype = c.c_int32
    inputs = (BudgetInput * len(CASES))(
        *(BudgetInput(budget, (c.c_int32 * 4)(*panels)) for _, budget, panels, _ in CASES)
    )
    outputs = (BudgetOutput * len(CASES))()
    assert batch(inputs, len(inputs), outputs, len(outputs)) == 0
    assert [row.values() for row in outputs] == [case[-1] for case in CASES]
    assert batch(None, 0, None, 0) == 0
    assert batch(inputs, 1, outputs, 2) == 2
    assert batch(inputs, 1, c.cast(inputs, c.POINTER(BudgetOutput)), 1) == 1
    invalid = (BudgetInput * 2)(inputs[0], BudgetInput(-1, (c.c_int32 * 4)()))
    untouched = (BudgetOutput * 2)(BudgetOutput(-1, -1, -1), BudgetOutput(-1, -1, -1))
    assert batch(invalid, 2, untouched, 2) == 3
    assert [row.values() for row in untouched] == [(-1, -1, -1)] * 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="regenerate golden.csv")
    parser.add_argument("--dll", type=Path, help="verify the built DLL using ctypes")
    args = parser.parse_args()
    expected = fixture_bytes()
    if args.write:
        FIXTURE.write_bytes(expected)
    if FIXTURE.read_bytes().replace(b"\r\n", b"\n") != expected:
        raise SystemExit("golden.csv is stale. Run reference.py --write and review the diff.")
    if args.dll:
        check_dll(args.dll)
    print(f"OK Python: {len(CASES)} golden cases" + (", DLL ABI/batch/errors" if args.dll else ""))


if __name__ == "__main__":
    main()

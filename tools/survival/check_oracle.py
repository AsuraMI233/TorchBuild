"""Reproduce the normalized ABI fixtures using the supplied Starter."""
from argparse import ArgumentParser
import ctypes
import math
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).parent
sys.path.insert(0, str(ROOT / "oracle"))
from tli_survival.engine import TYPES, analyze, simulate

INPUTS, OUTPUTS = 33, 22


def types(value=0, **overrides):
    return {kind: overrides.get(kind, value) for kind in TYPES}


def scenario(name, damage, defender=None, *, dot=False, odds=None, defense=None):
    pools = dict(max_life=1000, life=1000, max_shield=500, shield=500,
                 barrier_capacity=0, barrier=0, barrier_fraction=.5,
                 shield_bypass=types(), recovery=dict(life_per_second=0, shield_per_second=0,
                                                     charge_delay=2, charge_per_second=100))
    incoming = dict(id=name, form="dot" if dot else "hit", damage=damage, enemy_level=90,
                    evade_chance=0, avoid_chance=0, block_chance=0, block_ratio=0)
    return dict(schema=1, name=name, patch="SS14", defender=pools | (defender or {}),
                threat=incoming | (odds or {}), model=dict(mode="manual", multipliers=defense or types(1)))


def cases():
    barrier = dict(barrier_capacity=300, barrier=300)
    bare = dict(max_shield=0, shield=0)
    yield scenario("pools", {"physical": 1500}), 6, 3, False, 1500
    yield scenario("barrier", {"physical": 1800}, barrier), 6, 3, False, 1800
    yield scenario("armor", {"physical": 3800}, barrier, defense=types(1, physical=9/19)), 6, 3, False, 3800
    yield scenario("mixed", {"physical": 650, "fire": 1100}, barrier | dict(shield_bypass=types(fire=.25)),
                   odds=dict(evade_chance=.2, avoid_chance=.1, block_chance=.3, block_ratio=.4),
                   defense=types(1, physical=9/19, fire=.6)), 8, 2, True, None
    bypass = dict(shield_bypass=types(erosion=1))
    yield scenario("bypass", {"erosion": 1000}, bypass), 6, 2, False, 1000
    yield scenario("charge", {"physical": 100}, dict(shield=100)), 6, 3, False, 1100
    yield scenario("charge-interrupted", {"physical": 100}, dict(shield=100)), 6, 1, False, 1100
    yield scenario("dot-retains-barrier", {"erosion": 1000}, barrier | bypass, dot=True), 6, .5, False, 1000
    yield scenario("dot-regens", {"cold": 30}, barrier | dict(shield=0, recovery=dict(
        life_per_second=12, shield_per_second=8, charge_delay=0, charge_per_second=200)), dot=True), 6, .2, False, 1000
    yield scenario("finite-none", {"physical": 400}, defense=types(0)), 5, 1, False, None
    yield scenario("cap80", {"fire": 500}, bare | dict(max_life=100, life=100),
                   defense=types(1, fire=.2)), 8, 1, False, 500
    yield scenario("fractional", {"physical": 1000}, bare | dict(
        max_life=1000.00000001, life=1000.00000001)), 4, 2, False, 1000.00000001


def optional(v):
    return -1 if v is None else v


def fixtures():
    for doc, duration, interval, blocked, exact in cases():
        report = analyze(doc)
        stress = simulate(doc, duration=duration, interval=interval, branch="blocked" if blocked else "unblocked")
        if doc["name"] == "dot-retains-barrier":
            assert stress["remaining"]["barrier"] == 300
        d, t = doc["defender"], doc["threat"]
        r = d["recovery"]
        dot = t["form"] == "dot"
        mix = report["mixed"]
        hit = mix["unblocked"]
        threshold = mix["unblocked_lethal_threshold"]
        if exact is not None:
            assert math.isclose(threshold, exact, rel_tol=1e-14)
            threshold = exact
        safe = optional(None if dot or threshold is None or threshold <= 0 else math.ceil(threshold) - 1)
        yield doc["name"], (
            d["max_life"], d["life"], d["max_shield"], d["shield"], d["barrier"], d["barrier_fraction"],
            r["life_per_second"], r["shield_per_second"], r["charge_delay"], r["charge_per_second"],
            t["evade_chance"], t["avoid_chance"], t["block_chance"], t["block_ratio"],
            int(dot), duration, interval, int(blocked),
            *(t["damage"].get(k, 0) for k in TYPES),
            *(report["mitigation"][k]["multiplier"] for k in TYPES), *(d["shield_bypass"][k] for k in TYPES),
            optional(threshold), safe, optional(mix["no_barrier_unblocked_ehp"]),
            optional(mix["average_pool_equivalent_no_barrier"]), optional(mix["blocked_lethal_threshold"]),
            optional(mix["lethal_probability_one_attempt"]), hit["after_mitigation_block"], hit["barrier_absorbed"],
            *(hit["remaining"][k] for k in ("life", "shield", "barrier")), int(hit["lethal"]),
            optional(stress["time_to_death_estimate"]), stress["events_processed"],
            *(stress["remaining"][k] for k in ("life", "shield", "barrier")),
            *(optional(report["by_type"][k]["unblocked_lethal_threshold"]) for k in TYPES),
        )


def dll_check(path, rows):
    dll = ctypes.CDLL(str(path.resolve(strict=True)))
    assert dll.tli_survival_abi_version_v1() == 1
    assert dll.tli_survival_input_size_v1() == 8 * INPUTS
    assert dll.tli_survival_output_size_v1() == 8 * OUTPUTS
    run = dll.tli_survival_batch_v1
    run.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_void_p, ctypes.c_size_t]
    run.restype = ctypes.c_int32
    count = len(rows)
    inputs = (ctypes.c_double * (count * INPUTS))(*(x for _, row in rows for x in row[:INPUTS]))
    outputs = (ctypes.c_double * (count * OUTPUTS))()
    assert run(inputs, count, outputs, count) == 0
    for i, (name, row) in enumerate(rows):
        for field, a in enumerate(outputs[i * OUTPUTS:(i + 1) * OUTPUTS]):
            b = row[INPUTS + field]
            assert math.isclose(a, b, rel_tol=1e-12, abs_tol=1e-10), (name, field, a, b)
    assert run(inputs, 1, inputs, 1) == 1
    assert run(inputs, 1, outputs, 0) == 2
    assert run(None, 0, None, 0) == 0
    inputs[-1] = math.nan
    outputs[0] = -999
    assert run(inputs, count, outputs, count) == 3 and outputs[0] == -999


def main():
    parser = ArgumentParser()
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--test-oracle", action="store_true")
    parser.add_argument("--dll", type=Path)
    args = parser.parse_args()
    if args.test_oracle:
        suite = unittest.defaultTestLoader.discover(str(ROOT / "oracle" / "tests"))
        if not unittest.TextTestRunner().run(suite).wasSuccessful():
            raise SystemExit(1)
    rows = list(fixtures())
    text = "".join(name + "," + ",".join(format(v, ".17g") for v in values) + "\n" for name, values in rows)
    golden = ROOT / "golden.csv"
    if args.write:
        golden.write_bytes(text.encode("ascii"))
    assert golden.read_text(encoding="ascii") == text
    if args.dll:
        dll_check(args.dll, rows)
    print(f"OK survival Python oracle: {len(rows)} scenarios" + (", Rust ABI and status codes" if args.dll else ""))


if __name__ == "__main__":
    main()

"""Exercise the provided Python oracle and check the same packets through Rust."""
from argparse import ArgumentParser
import ctypes
import math
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).parent
sys.path.insert(0, str(ROOT / "oracle"))
from tli_damage import calculate

FIXTURES = ROOT / "golden.csv"


def component(base, **values):
    return dict(id="hit", form="hit", base=base, skill_multiplier=1, actions_per_second=1,
                hits_per_action=1, hit_chance=1, crit_chance=0, crit_multiplier=1.5,
                double_chance=0, uptime=1, overlap=1) | values


def scenario(name, hit, defense, **values):
    return dict(schema=1, name=name, patch="SS14", target=dict(id="control", armor_model="none") | defense,
                components=[hit]) | values


def mod(id, value, kind="increased", **values):
    return dict(id=id, source="control", evidence="assumed", kind=kind, value=value) | values


def convert(id, source, target, fraction):
    return dict(id=id, source="control", evidence="documented", to=target, fraction=fraction) | {"from": source}


def fixtures():
    sword = scenario("sweep", component({"physical": [6, 6]}, skill_multiplier=1.13,
                                      actions_per_second=3, crit_chance=.05),
                     {"resistance": {"physical": 0}})
    split = scenario("split", component({"physical": [100, 100]}),
                     {"resistance": {"fire": .5, "cold": 0}, "penetration": {"fire": .2}},
                     conversions=[convert("fire", "physical", "fire", .6), convert("cold", "physical", "cold", .6)],
                     modifiers=[mod("root", .2, damage_types=["physical", "fire"]),
                                mod("fire", .3, damage_types=["fire"]), mod("cold", .1, damage_types=["cold"])])
    chain = scenario("chain", component({"physical": [10, 30]}, actions_per_second=2),
                     {"resistance": {"cold": -.2}},
                     conversions=[convert("first", "physical", "lightning", 1), convert("second", "lightning", "cold", 1)],
                     modifiers=[mod("path", .5, damage_types=["physical", "lightning", "cold"]),
                                mod("one", .2, "more", group="a"), mod("two", .3, "more", group="a"),
                                mod("other", .4, "more", group="b"),
                                mod("unknown", 1, condition="state")], conditions={"state": None})
    extra = scenario("rates", component({"erosion": [50, 70]}, crit_chance=.25, crit_multiplier=2,
                                       double_chance=.1, hits_per_action=2, actions_per_second=3,
                                       hit_chance=.8, uptime=.5, overlap=.9),
                     {"resistance": {"erosion": .2}, "penetration": {"erosion": .2}})
    for doc, known in [(sword, 20.8485), (split, 117.5), (chain, 151.2), (extra, 178.2)]:
        hit = doc["components"][0]
        report = calculate(doc)
        assert math.isclose(report["modeled_dps"], known, rel_tol=1e-12), doc["name"]
        for row in report["components"][0]["packets"]:
            factors = row["factors"]
            fields = (
                row["base_min"], row["base_max"], row["skill_multiplier"], factors["increased"] - 1,
                math.prod(v for k, v in factors.items() if k != "increased"), row["mitigation_multiplier"],
                hit["crit_chance"], hit["crit_multiplier"], hit["double_chance"], hit["actions_per_second"],
                hit["hits_per_action"], hit["hit_chance"], hit["uptime"], hit["overlap"],
                row["average_before_crit"],
                row["average_before_crit"] * row["crit_expected_multiplier"] * row["double_expected_multiplier"],
                row["effective_rate"], row["dps"],
            )
            yield doc["name"] + "-".join(row["conversion_path"]), fields


def dll_check(path, rows):
    dll = ctypes.CDLL(str(path.resolve(strict=True)))
    assert dll.tli_damage_abi_version_v1() == 1
    assert dll.tli_damage_input_size_v1() == 112
    assert dll.tli_damage_output_size_v1() == 32
    batch = dll.tli_damage_hit_batch_v1
    batch.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_void_p, ctypes.c_size_t]
    batch.restype = ctypes.c_int32
    inputs = (ctypes.c_double * (len(rows) * 14))(*(v for _, row in rows for v in row[:14]))
    outputs = (ctypes.c_double * (len(rows) * 4))()
    assert batch(inputs, len(rows), outputs, len(rows)) == 0
    assert all(math.isclose(a, b, rel_tol=1e-12) for a, b in zip(outputs, (v for _, row in rows for v in row[14:])))
    assert batch(inputs, 1, inputs, 1) == 1
    assert batch(inputs, 1, outputs, 0) == 2
    inputs[0] = math.nan
    assert batch(inputs, 1, outputs, 1) == 3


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
    if args.write:
        FIXTURES.write_bytes(text.encode("ascii"))
    assert FIXTURES.read_text(encoding="ascii") == text, "Run --write and review the new fixtures."
    if args.dll:
        dll_check(args.dll, rows)
    print(f"OK DPS Python oracle: {len(rows)} packets" + (", Rust ABI and status codes" if args.dll else ""))


if __name__ == "__main__":
    main()

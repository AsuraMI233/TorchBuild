"""Build the offline SS14 Pactspirit projection from the two pinned snapshots."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
from typing import Any


PACT_URL = "https://tlicompanion.com/api/data/v1/categories/pacts?lang=ru"
STATS_URL = "https://tlicompanion.com/api/data/v1/download/stats.json?lang=ru"
PATCH_NOTES = "https://torchlight.xd.com/ss14pn/?lang=en"
CARDS = {
    1110: "https://tlidb.com/en/Awooawoo_-_Violet",
    1120: "https://tlidb.com/en/Traveling_Lizard_-_Green_Leaf",
    1130: "https://tlidb.com/en/Red_Umbrella",
    21210: "https://tlidb.com/en/Ripplepop",
    21220: "https://tlidb.com/en/Heartbloom",
}
DIGESTS = (
    "2dbb851e42abf7f85712d69cc561fa3f71a06f7b619ef9f8090ae614d472e84e",
    "620d5da04473263af6c3486a17190e304cb0ec01a61657d2cd0342f53b168072",
)
DIRECT = {
    101010002: ("attackSpeed", 6001, 3, "rate", None),
    101010076: ("lightning", 5727, 3, "increased", "lightning"),
    101010116: ("erosion", 5402, 3, "increased", "erosion"),
    101010030: ("coldPen", 5106, 1, "penetration", "cold"),
    101010319: ("lightningPen", 5105, 1, "penetration", "lightning"),
    101010557: ("fireMore", 5107, 4, "additional", "fire"),
}
ORDER = [1, 2, 7, 3, 4, 8, 5, 6, 9, 10]


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def read_snapshot(path: Path, digest: str) -> dict[str, Any]:
    raw = path.read_bytes()
    require(hashlib.sha256(raw).hexdigest() == digest, f"Unexpected SHA-256 for {path.name}")
    data = json.loads(raw)
    require(data["patch"] == "SS14" and data["license"] == "CC0-1.0", "Unexpected snapshot metadata")
    return data


def direct_effects(stats: dict[int, dict[str, Any]]) -> dict[int, str]:
    result = {}
    for stat_id, (kind, attribute, mode, bucket, damage_type) in DIRECT.items():
        stat = stats[stat_id]
        signature = (stat["attributeId"], stat["mode"], stat["bucket"], stat.get("damageType"))
        require(signature == (attribute, mode, bucket, damage_type), f"Stat semantics changed: {stat_id}")
        require(
            stat["values"] == [{"param": 0}] and stat["sign"] == 1
            and all(not tags for tags in stat["tags"].values()),
            f"Parameters or filters changed: {stat_id}",
        )
        result[stat_id] = kind
    return result


def card_effect(pet: int, tier: int, node: int, stat: int, values: list[float]) -> str | None:
    if pet not in CARDS:
        return None
    spell_pet = pet in (21210, 21220)
    if spell_pet and stat == 101010059:
        if tier == 0:
            expected = ({1: 12, 2: 12, 7: 24} if pet == 21220 else {1: 12, 2: 12}).get(node)
        else:
            expected = ((12, 12, 24, 24, 24) if pet == 21220 else (6, 6, 12, 12, 12))[tier - 1] if node == 10 else None
        if expected is not None and values == [expected]:
            return "spellDamage"
    if spell_pet and stat == 101010041 and tier == 0:
        expected = ({5: 4, 6: 4, 9: 8} if pet == 21220 else {5: 4, 6: 4}).get(node)
        if expected is not None and values == [expected]:
            return "castSpeed"
    if stat == 332988 and pet != 1130 and node == 10 and values == ([7, 7] if tier == 5 else [5, 5]):
        return "playerAndMinionMore"
    first_tier, second_tier = (2, 4) if spell_pet else (1, 3)
    if stat == 101010117 and node == 10 and tier >= first_tier and values == ([2] if tier < second_tier else [4]):
        return "playerMore"
    return None


def project_affix(
    pet: int, tier: int, node: int, affix: dict[str, Any], direct: dict[int, str]
) -> dict[str, Any]:
    stat, params = affix["statId"], affix.get("parameters", [])
    result = {"stat": stat, "values": params}
    kind = card_effect(pet, tier, node, stat, params)
    if kind:
        result.update(kind=kind, source=CARDS[pet])
    elif pet == 21130 and node == 10 and stat == 1010456061 and not params:
        result.update(kind="lootCopy", amount=(18, 18, 18, 18, 18, 28)[tier], source=PATCH_NOTES)
    elif stat in direct and len(params) == 1 and not affix.get("reason"):
        result.update(kind=direct[stat], source=STATS_URL)
    elif affix.get("reason"):
        result["reason"] = affix["reason"]
    return result


def project_pet(row: dict[str, Any], direct: dict[int, str]) -> dict[str, Any]:
    data = row["data"]
    pet, category = data["id"], data["category"]
    require(str(pet) == row["id"] and bool(row["name"]), f"Invalid named pet {pet}")
    require(category in (1, 2) and data["rarity"] in (2, 3, 100), f"Unknown category or rarity: {pet}")
    length = 16 if category == 1 else 10
    for slot in (1, 2, 3) if category == 1 else (4, 5, 6):
        chain = sorted((s for s in data["slots"] if s["slot"] == slot), key=lambda s: s["order"])
        require(len(chain) == length, f"Invalid slot layout for {pet}, slot {slot}")
        require([node["order"] for node in chain] == list(range(1, length + 1)), f"Invalid order: {pet}")
        require([node["previous"] for node in chain] == [0] + [node["id"] for node in chain[:-1]], f"Broken chain: {pet}")
        order = [node["id"] % 100 for node in chain]
        require(sorted(order) == list(range(1, length + 1)), f"Invalid node IDs: {pet}")
        if category == 1:
            require(order == ORDER + list(range(11, 17)), f"Unexpected combat order: {pet}")
    tiers = sorted(data["tiers"], key=lambda item: item["tier"])
    require([item["tier"] for item in tiers] == list(range(6)), f"Invalid ranks: {pet}")
    pages = []
    for item in tiers:
        tier = item["tier"]
        nodes = sorted(item["points"], key=lambda entry: entry["point"])
        require([entry["point"] for entry in nodes] == (list(range(1, length + 1)) if tier == 0 else [10]),
                f"Invalid rank page: {pet}, C{tier + 1}")
        pages.append([
            [project_affix(pet, tier, node["point"], affix, direct) for affix in node["affixes"]]
            or [{"values": [], "reason": node.get("reason", "Missing indexed effect")}]
            for node in nodes
        ])
    return {"id": pet, "name": row["name"], "category": category, "rarity": data["rarity"],
            "order": order, "baseNodes": pages[0], "promotions": [page[0] for page in pages[1:]]}


def project(pacts_path: Path, stats_path: Path) -> dict[str, Any]:
    pacts = read_snapshot(pacts_path, DIGESTS[0])
    stats = read_snapshot(stats_path, DIGESTS[1])
    require(pacts["revision"] == 515 and pacts["lang"] == "ru" and stats["table"] == "stats"
            and pacts["namesNotice"] == stats["namesNotice"], "Unexpected catalog or names notice")
    table, = pacts["tables"]
    require(table["id"] == "pactspirits" and len(table["rows"]) == 186, "Unexpected pact table")
    by_stat = {int(row["id"]): row["data"] for row in stats["rows"]}
    direct = direct_effects(by_stat)
    for stat_id, attribute in {101010059: 5719, 101010041: 6002, 101010117: 5719}.items():
        require(by_stat[stat_id]["attributeId"] == attribute, f"Card stat changed: {stat_id}")
    pets = [
        project_pet(row, direct)
        for row in table["rows"] if row["id"] not in ("10110", "10120")
    ]
    require(len({pet["id"] for pet in pets}) == 184 and sum(pet["category"] == 1 for pet in pets) == 114,
            "Expected 114 combat and 70 loot Pactspirits")
    return {
        "schema": 1, "patch": "SS14", "revision": 515, "lang": "ru", "license": pacts["license"],
        "namesNotice": pacts["namesNotice"], "sources": [
            {"url": PACT_URL, "sha256": DIGESTS[0], "origin": table["source"]["url"]},
            {"url": STATS_URL, "sha256": DIGESTS[1], "origin": stats["source"]["url"]},
        ],
        "pets": sorted(pets, key=lambda pet: pet["id"]),
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pacts", type=Path)
    parser.add_argument("stats", type=Path)
    parser.add_argument("--out", type=Path, default=Path(__file__).resolve().parents[2] / "native/pactspirits.gz")
    args = parser.parse_args()
    data = project(args.pacts, args.stats)
    raw = json.dumps(data, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode("utf-8")
    # An empty filename and timestamp make the checked-in gzip reproducible.
    with args.out.open("wb") as target, gzip.GzipFile(filename="", fileobj=target, mode="wb", mtime=0) as archive:
        archive.write(raw)
    print(f"SS14 rev 515: {len(data['pets'])} Pactspirits")


if __name__ == "__main__":
    main()

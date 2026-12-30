"""Project the SS14 game IDs used by the local Steam journal importer."""
import argparse
import gzip
import json
import re
from collections import Counter
from pathlib import Path
from typing import Any


def read(path: Path) -> Any:
    return json.loads(gzip.decompress(path.read_bytes()) if path.suffix == ".gz" else path.read_bytes())


def slug(value: str) -> str:
    return re.sub(r"[^a-z0-9]", "", value.lower())


def companion(research: Path, table: str) -> list[dict[str, Any]]:
    data = read(research / f"companion-{table}.json")
    if data["patch"] != "SS14" or data["table"] != table:
        raise ValueError(f"Unexpected {table} snapshot")
    return data["rows"]


def item_maps(research: Path, catalog: dict[str, Any]) -> dict[str, Any]:
    ids = read(research / "item_ids.json")
    source_bases = {row["id"]: row["data"] for row in companion(research, "item-bases")}
    bases = {slug(item["id"]): item["id"] for item in catalog["bases"]}
    mapped_bases = {key: bases[slug(value["name"])] for key, value in ids["bases"].items()
                    if key in source_bases and slug(value["name"]) in bases}
    source_uniques = {row["id"]: row["data"] for row in companion(research, "legendaries")}
    uniques = {slug(item["id"]): item for item in catalog["unique"]}
    mapped_uniques = {}
    for key, value in ids["legendaries"].items():
        local = uniques.get(slug(value["name"]))
        if local and key in source_uniques and mapped_bases.get(str(source_uniques[key]["baseId"])) == local["base"]:
            mapped_uniques[key] = local["id"]
    implicits = {key: [str(value) for value in source_bases[key]["implicitRefs"] + source_bases[key]["baseAttributes"]]
                 for key in mapped_bases}
    # Each tuple is a normal modifier ID and its verified enhanced ID and text.
    # 52420650 has unverified journal parameters.
    lines = {
        "113281": [
            ("51528111", "51528110", "+(40–50) ко всем параметрам"),
            ("51528121", "51528120", "На каждый пустой слот для активного навыка дает +2 к уровню пассивного навыка"),
            ("51528131", "51528130", "На каждый пустой слот для пассивного навыка дает +2 к уровню основного навыка"),
        ],
        "112123": [
            ("51412311", "51412310", "+(80–90)% к максимальной жизни"),
            ("51412321", "51412320", "(-25–-20)% доп. получаемого урона при полной жизни"),
            ("51412331", "51412330", "+(100–120) к максимальной мане"),
            ("51412341", "51412340", "+(40–45) ко всем параметрам"),
            ("51412351", "51412350", "+(24–28)% к смягчению травм"),
        ],
        "113313": [
            ("51531321", "51531320", "+(90–96)% к максимальной мане"),
            ("51531331", "51531330", "+(110–120)% к скорости регенерации маны"),
            ("55531371", "55531370", "+(7–12)% к урону заклинаний за каждые 100 маны, израсходованной недавно, вплоть до 432%"),
            ("55531351", "55531350", "+(5–6)% к скорости восполнения маны за недавние траты 100 маны, до 540%"),
            ("55531341", "55531340", "При неполной мане вы обладаете (35–40) ур. Усиления заклинаний"),
        ],
        "112206": [
            ("51420611", "51420610", "+(800–1000) к уклонению от предмета"),
            ("51420631", "51420630", "+(80–100) к максимальной жизни"),
            ("52420651",),
            ("52420661", "52420660",
             "Враги поблизости дополнительно наносят +(10–20)% урона · Враги поблизости дополнительно +(35–40)% к получаемому урону"),
        ],
    }
    numbers = re.compile(r"-?\d+(?:\.\d+)?")
    layouts = {}
    for key, groups in lines.items():
        local = uniques[slug(ids["legendaries"][key]["name"])]
        if key not in mapped_uniques or len(local["lines"]) != len(groups):
            raise ValueError(f"Unverified unique layout: {key}")
        source = ids["legendaries"][key]["lines"]
        tiers = {str(tier): row["group"] for group in source_uniques[key]["lines"]
                 for row in group if "tiers" in row for tier in row["tiers"]}
        rows = {}
        for index, group in enumerate(groups):
            normal = group[0]
            if normal not in source or normal not in tiers:
                raise ValueError(f"Missing unique modifier: {normal}")
            rows[normal] = {"line": index}
            if len(group) > 1:
                _, enhanced, text = group
                if (enhanced not in source or tiers.get(enhanced) != tiers[normal] or
                        numbers.findall(text) != numbers.findall(source[enhanced])):
                    raise ValueError(f"Unverified enhanced modifier: {enhanced}")
                rows[enhanced] = {"line": index, "text": text}
        layouts[key] = rows
    for key, cap in (("55531371", 216), ("55531370", 432), ("55531351", 360), ("55531350", 540)):
        layouts["113313"][key].update(parameter=1, constants=[100, cap])
    return {"bases": mapped_bases, "uniques": mapped_uniques, "implicits": implicits, "uniqueLayouts": layouts}


def talent_maps(research: Path, catalog: dict[str, Any]) -> dict[str, Any]:
    rows = companion(research, "talents")
    boards = read(research / "talent_boards.json")
    result = {}
    for index, tree in enumerate(catalog["trees"]):
        major = tree["major"]
        counts = Counter(row["data"]["tree"] for row in rows
                         if row["data"].get("tree") and row["names"].get("ru") in major
                         and row["data"].get("gate") in (12, 24))
        if len(counts) != 1:
            raise ValueError(f"Ambiguous career for {tree['name']}")
        career = next(iter(counts))
        board = {(node["col"], node["row"]): node for node in boards[index]["nodes"]}
        coords = {(node["x"], node["y"]): pos for pos, node in enumerate(tree["nodes"])}
        nodes, cores = {}, {}
        for row in rows:
            data = row["data"]
            if data.get("tree") != career:
                continue
            name, key = row["names"].get("ru"), row["id"]
            if name in major:
                slot = major.index(name) // 3 if index < 6 else 0
                gate = 12 if index < 6 and slot == 0 else 24
                if data.get("gate") == gate:
                    cores[key] = {"name": name, "slot": slot, "gate": gate}
                continue
            match = re.fullmatch(r"\d{2}(\d{2})(\d{2})\d{2}", key)
            if not match:
                continue
            x, y = (int(value) - 1 for value in match.groups())
            if (x, y) not in coords or (x, y) not in board:
                continue
            pos = coords[x, y]
            local = tree["nodes"][pos]
            if data.get("maxPoints") != local["max"] or data.get("gate") != 3 * x or board[x, y]["max_points"] != local["max"]:
                continue
            parent = tree["nodes"][local["parent"]] if local.get("parent", -1) >= 0 else None
            expected = [] if parent is None else [(parent["x"], parent["y"])]
            related = [re.fullmatch(r"\d{2}(\d{2})(\d{2})\d{2}", str(p)) for p in data.get("requires", [])]
            if any(part is None for part in related):
                continue
            actual = [tuple(int(value) - 1 for value in part.groups()) for part in related]
            if actual == expected:
                nodes[key] = pos
        result[str(career)] = {"id": index, "nodes": nodes, "cores": cores}
    return result


def memory_maps(research: Path, native: Path) -> dict[str, Any]:
    # These three cross-ID base rolls have identical numeric meaning in both catalogs.
    base_mapping = {"403102411": (1, "402150201", 101010063, 90),
                    "403106411": (2, "402150401", 101010011, 330),
                    "403111411": (3, "402150901", 101010002, 36)}
    by_id = {row["id"]: row for row in read(native / "hero.gz")["mods"]}
    result = {}
    for row in companion(research, "memories"):
        data = row["data"]
        families = {str(tier["id"]): str(tier["id"]) for tier in data["tiers"]
                    if str(tier["id"]) in by_id and by_id[str(tier["id"])]["type"] in (0, data["family"])}
        for tier in data["tiers"]:
            old = str(tier["id"])
            if old not in base_mapping:
                continue
            family, key, stat, value = base_mapping[old]
            if (family == data["family"] and key in by_id and tier["ranges"] == [[value, value]]
                    and [effect["statId"] for effect in tier["effects"]] == [stat]):
                families[old] = key
        result[row["id"]] = {
            "type": data["family"], "rolls": families,
            "levels": {entry["rarity"]: {"cap": entry["cap"],
                "traits": [step["level"] for step in entry["milestones"] for _ in range(step["trait"])]}
                for entry in data["levels"]},
        }
    return result


def project(research: Path, native: Path) -> dict[str, Any]:
    catalog = read(native / "catalog.gz")
    paths = read(native / "hero.gz")["paths"]
    heroes = read(research / "hero_ids_owner.json")["heroes"]
    trait_slugs = {paths[trait]["source"] for hero in catalog["heroes"] for trait in hero[2:]}
    if len(heroes) != 28 or len(trait_slugs) != 28 or set(heroes.values()) != trait_slugs:
        raise ValueError("Expected 28 one-to-one hero specializations")

    mechanics = read(native / "mechanics.json")["definitions"]
    source_skills = read(research / "skills.json").values()
    skill_maps = {}
    for kind, field in (("active", "skills"), ("passive", "passives"), ("support", "supports")):
        names = {skill["name"] for skill in catalog[kind]}
        by_slug = {skill["id"] for skill in mechanics if skill["category"] == kind and
                   (skill["name"] in names or skill["id"] == "Blazing_Bullet_Dual_Resonance_Noble")}
        pairs = {(int(row["id"]), row["slug"]) for row in source_skills if row.get("slug") in by_slug and row.get("id")}
        if len({number for number, _ in pairs}) != len(by_slug) or {s for _, s in pairs} != by_slug:
            raise ValueError(f"Non-unique or missing {kind} skills")
        skill_maps[field] = dict(sorted(pairs))
    for key, slug_id in (("7416", "Extended_Duration"),):
        if skill_maps["supports"].get(int(key)) != slug_id:
            raise ValueError("Support ID mismatch")
    return {"season": "SS14", "heroes": heroes, **skill_maps, **item_maps(research,catalog),
            "talents": talent_maps(research, catalog), "memories": memory_maps(research, native)}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("research", type=Path)
    parser.add_argument("--native", type=Path, default=Path(__file__).resolve().parents[2] / "native")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    result = project(args.research, args.native)
    output = args.out or args.native / "steam-ids.json"
    output.write_bytes((json.dumps(result, sort_keys=True, separators=(",", ":"), ensure_ascii=False) + "\n").encode())
    print("SS14: " + ", ".join(f"{len(value)} {key}" for key, value in result.items() if isinstance(value, dict)))


if __name__ == "__main__":
    main()

"""Restricted, numeric projection of the public RU heroes category."""
import hashlib
import json
import re
from graphlib import TopologicalSorter
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

SOURCE = "https://tlicompanion.com/api/data/v1/categories/heroes?lang=ru"
HOMEPAGE = "https://tlicompanion.com/data"
LICENSE = "CC0-1.0"
MAX_BYTES = 8 * 1024 * 1024


def check(ok, label):
    if not ok:
        raise ValueError(f"Недопустимые данные: {label}")


def pairs(items):
    result = {}
    for key, value in items:
        check(key not in result, f"повтор ключа {key!r}")
        result[key] = value
    return result


def read_json(raw):
    check(len(raw) <= MAX_BYTES, "размер документа")
    def reject_constant(value):
        raise ValueError(f"Недопустимое число: {value}")
    return json.loads(raw.decode("utf-8"), object_pairs_hook=pairs, parse_constant=reject_constant)


def download():
    request = Request(SOURCE, headers={"Accept": "application/json", "User-Agent": "TorchBuild/2.5 heroes catalog"})
    with urlopen(request, timeout=25) as response:
        check(response.geturl() == SOURCE, "неожиданный адрес ответа")
        return response.read(MAX_BYTES + 1)


def canonical(obj):
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def integer(v, lo=1, hi=2147483647):
    check(type(v) is int and lo <= v <= hi, f"число вне диапазона {lo}–{hi}")
    return v


def words(value, limit):
    check(isinstance(value, str) and 0 < len(value) <= limit and value.isprintable(), "метаданные источника")
    return value


def sequence(value, cap):
    check(isinstance(value, list) and len(value) <= cap, "длина списка")
    return value


def ordered(items, key):
    ids = [row[key] for row in items]
    check(len(ids) == len(set(ids)), f"дубликаты {key}")
    return sorted(items, key=lambda row: row[key])


def ids(items, cap):
    values = [integer(v) for v in sequence(items, cap)]
    check(len(values) == len(set(values)), "дубликаты ID")
    return sorted(values)


def url(value):
    parsed = urlsplit(words(value, 2048))
    check(parsed.scheme == "https" and bool(parsed.hostname) and parsed.username is None, "ссылка атрибуции")
    return value


def trait(item):
    levels = [integer(x, 1, 100) for x in sequence(item["levels"], 100)]
    check(bool(levels) and sorted(levels) == list(range(1, len(levels) + 1)), "ранги черты")
    return {
        "id": integer(item["id"]), "tree": integer(item["tree"]),
        "unlockLevel": integer(item["unlockLevel"], 1, 100),
        "requires": ids(item["requires"], 32), "levels": sorted(levels),
    }


def memory(item):
    def grade(entry):
        rarity, cap = integer(entry["rarity"], 1, 5), integer(entry["cap"], 1, 100)
        milestones = [
            {"level": integer(m["level"], 1, cap), "trait": integer(m["trait"], 0, 100),
             "random": integer(m["random"], 0, 100)}
            for m in sequence(entry["milestones"], 100)
        ]
        return {"rarity": rarity, "cap": cap, "milestones": ordered(milestones, "level")}

    def pool(entry):
        rarities = ids(entry["rarities"], 5)
        drop = [integer(v, 1, 10000) for v in sequence(entry["dropLevel"], 2)]
        groups = ids(entry["groups"], 100)
        check(bool(groups) and bool(rarities) and rarities[-1] <= 5, "группы и редкости памяти")
        check(len(drop) == 2 and drop[0] <= drop[1], "уровни выпадения памяти")
        return {"rarities": rarities, "dropLevel": drop, "groups": groups}

    grades = ordered([grade(v) for v in sequence(item["levels"], 5)], "rarity")
    pools = sorted([pool(v) for v in sequence(item["basePools"], 128)],
                   key=lambda row: (row["rarities"], row["dropLevel"], row["groups"]))
    check([g["rarity"] for g in grades] == [1, 2, 3, 4, 5], "полнота уровней редкости")
    check({n for p in pools for n in p["rarities"]} == {1, 2, 3, 4, 5}, "полнота пулов")
    check(len({canonical(p) for p in pools}) == len(pools), "дубликаты пулов")
    return {"id": integer(item["id"]), "family": integer(item["family"], 1, 3),
            "levels": grades, "basePools": pools}


def check_relations(traits):
    known = {row["id"]: row for row in traits}
    trees = {row["tree"] for row in traits}
    roots = [row["tree"] for row in traits if row["unlockLevel"] == 1 and not row["requires"]]
    check(set(roots) == trees and len(roots) == len(trees), "базовые черты деревьев")
    graph = {}
    for row in traits:
        parents = row["requires"]
        check(all(parent in known and known[parent]["tree"] == row["tree"] and
                  known[parent]["unlockLevel"] <= row["unlockLevel"] for parent in parents), "ссылки черт")
        graph[row["id"]] = parents
    tuple(TopologicalSorter(graph).static_order())


def source_info(meta):
    check(meta["license"] == LICENSE, "лицензия источника")
    return {"id": words(meta["id"], 128), "label": words(meta["label"], 250), "url": url(meta["url"]),
            "license": LICENSE}


def validate_projection(p):
    check(integer(p["schema"], 1, 1) == 1 and p["source"] == SOURCE and p["homepage"] == HOMEPAGE and
          p["lang"] == "ru" and p["license"] == LICENSE, "версия проекции, источник или лицензия")
    check(re.fullmatch(r"SS[0-9]{1,6}", words(p["patch"], 16)), "патч")
    integer(p["revision"])
    check(re.fullmatch(r"[a-zA-Z0-9._-]+", words(p["sourceVersion"], 64)), "версия API")
    words(p["namesNotice"], 2048)
    check(set(p["tables"]) == {"hero-traits", "memories"}, "полный набор таблиц")
    check(set(p) == {"schema", "source", "homepage", "lang", "license", "patch", "revision", "sourceVersion",
                     "namesNotice", "tables", "credits"}, "поля проекции")
    credits = ordered([source_info(item) for item in sequence(p["credits"], 64)], "id")
    check(p["credits"] == credits, "поля атрибуции")
    for kind, normal, cap in [("hero-traits", trait, 4096), ("memories", memory, 3)]:
        table = p["tables"][kind]
        check(set(table) == {"version", "source", "count", "rows"} and table["source"] == source_info(table["source"]),
              "поля таблицы")
        check(table["source"]["id"] in {c["id"] for c in credits}, "атрибуция таблицы")
        integer(table["version"])
        rows = ordered([normal(x) for x in sequence(table["rows"], cap)], "id")
        check(table["rows"] == rows and len(rows) == integer(table["count"], 1, cap), "число и поля записей")
    traits = p["tables"]["hero-traits"]["rows"]
    check_relations(traits)
    check({row["family"] for row in p["tables"]["memories"]["rows"]} == {1, 2, 3}, "три семейства памяти")
    if p["patch"] == "SS14" and p["revision"] == 515:
        check(len(traits) == 196 and len({row["tree"] for row in traits}) == 28, "полнота снимка SS14 rev 515")
    return p


def project(raw):
    d = read_json(raw)
    check(d["format"] == "tlicompanion-gamedata-category" and d["formatVersion"] == 1 and
          d["category"]["id"] == "heroes" and d["category"]["status"] == "available", "формат heroes API")
    tables = {}
    for table in sequence(d["tables"], 2):
        kind = table["id"]
        check(kind in ("hero-traits", "memories") and kind not in tables and
              table["patch"] == d["patch"] and table["group"] == "heroes", "категория и патч таблицы")
        rows = []
        for record in sequence(table["rows"], 4096):
            row = record["data"]
            check(record["id"] == str(integer(row["id"])), "несовпадающий ID")
            if kind == "hero-traits":
                row = {**row, "levels": [x["level"] for x in sequence(row["levels"], 100)]}
            rows.append((trait if kind == "hero-traits" else memory)(row))
        tables[kind] = {"version": table["version"], "source": source_info(table["source"]),
                        "count": table["rowCount"], "rows": ordered(rows, "id")}
    used = {table["source"]["id"] for table in tables.values()}
    p = {
        "schema": 1, "source": SOURCE, "homepage": d["homepage"], "lang": d["lang"], "license": d["license"],
        "patch": d["patch"], "revision": d["revision"], "sourceVersion": d["version"],
        "namesNotice": d["namesNotice"], "tables": tables,
        "credits": ordered([source_info(x) for x in sequence(d["credits"], 64) if x["id"] in used], "id"),
    }
    return make_snapshot(validate_projection(p), sha(raw))


def make_snapshot(projection, raw_hash):
    return {"id": sha(canonical(projection).encode("utf-8")), "rawSha256": raw_hash, "projection": projection}


def validate_snapshot(snapshot):
    check(set(snapshot) == {"id", "rawSha256", "projection"}, "поля снимка")
    check(re.fullmatch(r"[0-9a-f]{64}", snapshot["rawSha256"]), "SHA-256 ответа")
    expected = make_snapshot(validate_projection(snapshot["projection"]), snapshot["rawSha256"])
    check(snapshot["id"] == expected["id"], "SHA-256 проекции")
    return snapshot

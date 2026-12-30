"""Extract factual SS14 Destiny metadata from the pinned TLIDB Russian listing."""

import argparse
import gzip
import hashlib
import json
import re
from collections import Counter
from html.parser import HTMLParser
from pathlib import Path
from typing import Any


SOURCE = "https://tlidb.com/ru/Destiny"
SOURCE_SHA256 = "9e85213267e4b90772cc738113132b9989b422c10e1d79f72144408ad3694138"
UNDETERMINED = "https://tlidb.com/en/Undetermined_Fate"
RANGE = re.compile(r"\((-?\d+(?:\.\d+)?)–(-?\d+(?:\.\d+)?)\)")
KINDS = {"Micro": 1, "Medium": 2, "Kismet": 3, "Dual": 4, "Undetermined": 5}
COUNTS = {1: 51, 2: 42, 3: 46, 4: 53, 5: 1}

# Exact card families and their existing TorchBuild stat pools. For paired player/minion
# text the first published parameter belongs to the player. Minion effects stay separate.
STATS = {
    "Fire_Resistance": ("fire", ""), "Cold_Resistance": ("cold", ""),
    "Lightning_Resistance": ("light", ""), "Erosion_Resistance": ("decay", ""),
    "Attack_Damage": ("inc", "Атака"), "Spell_Damage": ("inc", "Заклинание"),
    "Strength": ("str", ""), "Dexterity": ("dex", ""), "Intelligence": ("int", ""),
    "Armor": ("armorPct", ""), "Evade": ("evadePct", ""), "Energy_Shield": ("esPct", ""),
    "Critical_Strike_Rating": ("critInc", ""), "Critical_Strike_Damage": ("multi", ""),
    "Attack_Cast_Speed": ("speed", "Атака|Заклинание"), "Mana%25": ("manaPct", ""),
    "Seal_Compensation": ("sealComp", ""),
}


class Cards(HTMLParser):
    def __init__(self) -> None:
        super().__init__(convert_charrefs=True)
        self.depth = 0
        self.card: dict[str, Any] | None = None
        self.anchor = False
        self.spans = 0
        self.rows: list[dict[str, Any]] = []

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        attr = dict(attrs)
        if tag == "div":
            if self.card is not None:
                self.depth += 1
            elif set((attr.get("class") or "").split()) == {"d-flex", "border-top", "rounded"}:
                self.card = {"name": "", "text": "", "ids": []}
                self.depth = 1
        if self.card is None:
            return
        if tag == "a" and "slug" not in self.card:
            self.card["slug"] = attr.get("href", "")
            self.anchor = True
        if tag == "span":
            if attr.get("data-modifier-id") is not None:
                self.card["ids"].append(int(attr["data-modifier-id"]))
                self.spans = 1
            elif self.spans:
                self.spans += 1

    def handle_endtag(self, tag: str) -> None:
        if self.card is None:
            return
        if tag == "a":
            self.anchor = False
        elif tag == "span" and self.spans:
            self.spans -= 1
        elif tag == "div":
            self.depth -= 1
            if not self.depth:
                self.rows.append(self.card)
                self.card = None

    def handle_data(self, data: str) -> None:
        if self.card is not None:
            if self.anchor:
                self.card["name"] += data
            if self.spans:
                self.card["text"] += data


def project(raw: bytes) -> dict[str, Any]:
    if hashlib.sha256(raw).hexdigest() != SOURCE_SHA256:
        raise ValueError("Unexpected SS14 listing SHA-256")
    parser = Cards()
    parser.feed(raw.decode("utf-8-sig"))
    rows = []
    for card in parser.rows:
        slug = card.get("slug", "")
        kind = KINDS.get(slug.split("_", 1)[0])
        if kind is None:
            continue
        if kind == KINDS["Undetermined"]:
            if slug != "Undetermined_Fate" or card["ids"]:
                raise ValueError(f"Unexpected special Destiny: {slug}")
            identifier = 350900
        else:
            if len(card["ids"]) != 1:
                raise ValueError(f"Expected one modifier ID in {slug}")
            identifier = card["ids"][0]
        ranges = [[float(v) for v in pair] for pair in RANGE.findall(card["text"])]
        if any(low > high for low, high in ranges):
            raise ValueError(f"Invalid parameter range in {slug}")
        row = dict(id=identifier, slug=slug, name=card["name"].strip(), kind=kind, ranges=ranges)
        rule = STATS.get(slug.split("_Fate_", 1)[-1]) if kind in (KINDS["Micro"], KINDS["Medium"]) else None
        if rule is not None:
            if not ranges:
                raise ValueError(f"Known stat without a published roll: {slug}")
            row.update(pool=rule[0], tags=rule[1])
        rows.append(row)
    if Counter(row["kind"] for row in rows) != COUNTS or len({row["id"] for row in rows}) != sum(COUNTS.values()):
        raise ValueError("Unexpected Destiny counts or duplicate IDs")
    if any(not row["name"] for row in rows):
        raise ValueError("A Destiny card has no localized name")
    return dict(patch="SS14", source=SOURCE, sourceSha256=SOURCE_SHA256,
                undeterminedSource=UNDETERMINED, cards=sorted(rows, key=lambda row: row["id"]))


def main() -> None:
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("html", type=Path)
    cli.add_argument("--out", type=Path, default=Path(__file__).resolve().parents[2] / "native" / "destinies.gz")
    args = cli.parse_args()
    data = project(args.html.read_bytes())
    encoded = json.dumps(data, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode("utf-8")
    args.out.write_bytes(gzip.compress(encoded, mtime=0))
    print(f"{len(data['cards'])} Destiny cards, source SHA-256 {data['sourceSha256']}")


if __name__ == "__main__":
    main()

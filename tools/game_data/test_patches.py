import copy
from contextlib import closing
from pathlib import Path
import sqlite3
import tempfile
import unittest

import patches


class PatchTests(unittest.TestCase):
    def test_pinned_numbers_changes_and_namespaces(self):
        manifest = patches.read_json(patches.PINNED.read_bytes())
        first, second = patches.projections().values()
        def facts(rows, field):
            entries = [patches.json.loads(data) for kind, _, data in rows if kind == "fact"]
            return {item["level"]: item["value"] for item in entries if item["field"] == field}
        self.assertEqual(facts(first, "basePhysicalDamage"), {1: [7, 11], 20: [529, 881]})
        physical = facts(second, "basePhysicalDamage")
        self.assertEqual(set(physical), set(range(1, 21)))
        self.assertEqual((physical[1], physical[20]), ([6, 11], [498, 831]))
        self.assertEqual(facts(second, "overlapPercent"), {None: 80})
        self.assertEqual(facts(second, "projectileCountBaseAffix"), {None: None})
        self.assertEqual((manifest["entities"][0]["id"], manifest["entities"][0]["damageRowId"],
                          manifest["entities"][0]["skillItemId"]), ("1120", 41, 7007))
        self.assertEqual({row["operation"] for row in manifest["snapshots"][1]["changes"]}, {"set", "remove"})

    def test_supplement_priority_and_conflict(self):
        manifest = patches.read_json(patches.PINNED.read_bytes())
        later = manifest["snapshots"][1]["changes"][0]
        earlier = dict(later, id="01-test-earlier", new=[8, 12], published="2026-10-13")
        later.update(old=[8, 12], supersedes=earlier["id"])
        manifest["snapshots"][1]["changes"].append(earlier)
        _, revised = list(patches.project(manifest))
        rows = [patches.json.loads(data) for kind, _, data in revised[1] if kind == "fact"]
        self.assertEqual(next(row["value"] for row in rows if row["field"] == "basePhysicalDamage" and row["level"] == 1), [6, 11])
        conflict = copy.deepcopy(manifest)
        conflict["snapshots"][1]["changes"][0]["published"] = earlier["published"]
        with self.assertRaisesRegex(ValueError, "приоритетом"):
            list(patches.project(conflict))
        later["old"] = [5, 6]
        with self.assertRaisesRegex(ValueError, "supersedes"):
            list(patches.project(manifest))

    def test_synthetic_replace_move_only(self):
        entities = {("test", "a"), ("test", "b")}
        fact = dict(id="old", kind="test", entityId="a", field="test", level=None, condition=None, value="a")
        change = dict(fact, id="replacement", supersedes="old", operation="replace", old="a", new="b",
                      source="https://example.com", coverage="synthetic test")
        key = patches.key(fact)
        current = {key: fact}
        patches.overlay(current, change, entities)
        self.assertEqual(current[key]["value"], "b")
        move = dict(change, id="move", supersedes="replacement", operation="move", old="b", new="slot-2")
        patches.overlay(current, move, entities)
        self.assertEqual(current[key]["value"], "slot-2")
        with self.assertRaisesRegex(ValueError, "supersedes"):
            patches.overlay(current, change, entities)

    def test_immutable_catalog_and_transactional_rollback(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "patches.sqlite"
            original = patches.package(path)
            before, after = original["snapshots"]
            self.assertEqual(original, patches.package(path))
            self.assertEqual(original["active"], after)
            self.assertEqual(patches.rollback(path), before)
            self.assertEqual(patches.verify(path)["history"][-1], (3, before, "rollback"))
            with self.assertRaisesRegex(ValueError, "предыдущей"):
                patches.rollback(path)
            patches.activate(path, after)
            with closing(sqlite3.connect(path)) as conn, conn:
                conn.execute("UPDATE records SET data_json='{}' WHERE snapshot_id=? AND kind='meta'", (before,))
            with self.assertRaisesRegex(ValueError, "повреждён"):
                patches.rollback(path)
            with self.assertRaisesRegex(ValueError, "повреждён"):
                patches.activate(path, before)
            with closing(sqlite3.connect(path)) as conn:
                self.assertEqual(patches.current(conn)[:2], (4, after))
                self.assertEqual(conn.execute("SELECT COUNT(*) FROM activation").fetchone()[0], 4)

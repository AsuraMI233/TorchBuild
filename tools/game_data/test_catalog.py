from contextlib import closing
from copy import deepcopy
from pathlib import Path
from tempfile import TemporaryDirectory
import sqlite3
import unittest
from unittest.mock import patch

from catalog import PINNED, activate, listing, package, publish_new, rollback, stage, verify
from heroes import check_relations, make_snapshot, read_json, validate_snapshot


class StoreTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.db = self.root / "heroes.sqlite"
        self.snapshot = validate_snapshot(read_json(PINNED.read_bytes()))
        self.sid = self.snapshot["id"]

    def staged(self):
        stage(self.db, self.snapshot)

    def test_real_snapshot_and_repeatable_package(self):
        expected = {"hero-traits": 196, "memories": 3}
        self.assertEqual(package(self.db, self.snapshot)["counts"], expected)
        another = self.root / "repeat.sqlite"
        package(another, self.snapshot)
        self.assertEqual(self.db.read_bytes(), another.read_bytes())
        with closing(sqlite3.connect(self.db)) as conn:
            self.assertEqual(conn.execute("SELECT id,group_id,unlock_level FROM records WHERE id=310011").fetchone(),
                             (310011, 1001, 45))
            self.assertEqual(conn.execute("SELECT id,group_id FROM records WHERE kind='memories' ORDER BY id").fetchall(),
                             [(71001, 1), (71002, 2), (71003, 3)])
        rows = self.snapshot["projection"]["tables"]
        self.assertEqual(rows["hero-traits"]["rows"][0]["requires"], [])
        self.assertEqual(set(rows["hero-traits"]["rows"][0]), {"id", "tree", "unlockLevel", "levels", "requires"})
        self.assertEqual(set(rows["memories"]["rows"][0]), {"id", "family", "levels", "basePools"})

    def test_staged_not_active_and_idempotent(self):
        self.staged()
        self.assertIsNone(verify(self.db)["active"])
        activate(self.db, self.sid)
        before = self.db.read_bytes()
        self.staged()
        activate(self.db, self.sid)
        self.assertEqual(self.db.read_bytes(), before)
        with self.assertRaises(ValueError):
            rollback(self.db)

    def test_switch_and_restore_previous_snapshot(self):
        self.staged()
        activate(self.db, self.sid)
        # Second version exists only in this test's temporary database.
        projection = deepcopy(self.snapshot["projection"])
        projection["revision"] += 1
        row = next(r for r in projection["tables"]["hero-traits"]["rows"] if r["id"] == 310011)
        row["unlockLevel"] += 1
        test_snap = make_snapshot(projection, "0" * 64)
        second = stage(self.db, test_snap)
        with self.assertRaises(ValueError):
            package(self.db, self.snapshot)
        self.assertEqual(verify(self.db)["active"], self.sid)
        activate(self.db, second)
        def read_level():
            with closing(sqlite3.connect(self.db)) as conn:
                return conn.execute("""SELECT unlock_level FROM records WHERE id=310011 AND
                    snapshot_id=(SELECT snapshot_id FROM activation ORDER BY seq DESC LIMIT 1)""").fetchone()[0]
        self.assertEqual(read_level(), 46)
        self.assertEqual(rollback(self.db), self.sid)
        self.assertEqual(read_level(), 45)
        self.assertEqual(len(listing(self.db)), 2)
        with self.assertRaises(ValueError):
            rollback(self.db)

    def test_bad_update_and_activation_leave_database_unchanged(self):
        self.staged()
        activate(self.db, self.sid)
        before = self.db.read_bytes()
        p = deepcopy(self.snapshot["projection"])
        p["tables"]["hero-traits"]["rows"].pop()
        with self.assertRaises(ValueError):
            stage(self.db, make_snapshot(p, "0" * 64))
        with self.assertRaises(ValueError):
            activate(self.db, "f" * 64)
        self.assertEqual(self.db.read_bytes(), before)

    def test_names_and_bad_links_rejected(self):
        p = deepcopy(self.snapshot["projection"])
        row = p["tables"]["hero-traits"]["rows"][0]
        row["name"] = "Excluded string"
        with self.assertRaises(ValueError):
            validate_snapshot(make_snapshot(p, "0" * 64))
        row.pop("name")
        row["requires"] = [2147483647]
        with self.assertRaises(ValueError):
            validate_snapshot(make_snapshot(p, "0" * 64))
        with self.assertRaises(ValueError):
            check_relations([{"id": 1, "tree": 1, "unlockLevel": 1, "requires": []},
                             {"id": 2, "tree": 1, "unlockLevel": 45, "requires": [3]},
                             {"id": 3, "tree": 1, "unlockLevel": 45, "requires": [2]}])

    def test_detects_altered_records_and_does_not_activate(self):
        self.staged()
        with closing(sqlite3.connect(self.db)) as conn, conn:
            conn.execute("UPDATE records SET unlock_level=99 WHERE id=310011")
        with self.assertRaises(ValueError):
            verify(self.db)
        with self.assertRaises(ValueError):
            activate(self.db, self.sid)
        self.assertFalse(listing(self.db)[0]["active"])

    def test_refuses_unrelated_files(self):
        save = self.root / "builds-v4.json"
        save.write_bytes(b'{"builds":[]}')
        with self.assertRaises(ValueError):
            stage(save, self.snapshot)
        with self.assertRaises(ValueError):
            package(save, self.snapshot)
        self.assertEqual(save.read_bytes(), b'{"builds":[]}')
        with closing(sqlite3.connect(self.db)) as conn:
            conn.execute("CREATE TABLE unrelated(a INTEGER)")
        with self.assertRaises(ValueError):
            stage(self.db, self.snapshot)

    def test_create_only_publication_and_repeated_build(self):
        package(self.db, self.snapshot)
        original = self.db.stat().st_mtime_ns
        package(self.db, self.snapshot)
        self.assertEqual(self.db.stat().st_mtime_ns, original)
        updated = self.root / "updated.sqlite"
        changed = deepcopy(self.snapshot["projection"])
        changed["revision"] += 1
        later = make_snapshot(changed, "0" * 64)

        def concurrent_update(staging, target):
            stage(target, later)
            activate(target, later["id"])
            publish_new(staging, target)

        with patch("catalog.publish_new", side_effect=concurrent_update):
            with self.assertRaises(ValueError):
                package(updated, self.snapshot)
        self.assertEqual(verify(updated)["active"], later["id"])


if __name__ == "__main__":
    unittest.main()

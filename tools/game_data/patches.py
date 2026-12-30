"""Build, verify and roll back the offline rules catalog."""

import argparse
from contextlib import closing
from datetime import date
from hashlib import sha256
import json
from pathlib import Path
import sqlite3
import tempfile

from catalog import connect, publish_new, transaction
from heroes import canonical, check, read_json


APPLICATION_ID = 0x544C5031
PINNED = Path(__file__).with_name("patches-ss13-ss14.json")
SCHEMA = (
    "CREATE TABLE snapshots(id TEXT PRIMARY KEY, sha256 TEXT NOT NULL)",
    """CREATE TABLE records(snapshot_id TEXT REFERENCES snapshots(id), kind TEXT, id TEXT, data_json TEXT NOT NULL,
       PRIMARY KEY(snapshot_id,kind,id)) WITHOUT ROWID""",
    """CREATE TABLE activation(seq INTEGER PRIMARY KEY, snapshot_id TEXT NOT NULL REFERENCES snapshots(id),
       action TEXT NOT NULL CHECK(action IN ('activate','rollback')), parent_seq INTEGER REFERENCES activation(seq),
       CHECK(parent_seq IS NULL OR parent_seq<seq))""",
)


def key(record):
    return (record["kind"], record["entityId"], record["field"], record["level"], record["condition"])


def overlay(facts, change, entities):
    field = key(change)
    previous = facts.get(field)
    old, new, operation = change["old"], change["new"], change["operation"]
    check(previous is not None and previous["id"] == change["supersedes"] and previous["value"] == old,
          "конфликт старого значения или supersedes: " + change["id"])
    check(operation in ("set", "remove", "replace", "move") and (new is None) == (operation == "remove"),
          "неверная операция: " + change["id"])
    if operation == "replace":
        check(all(isinstance(value, str) and (change["kind"], value) in entities for value in (old, new)) and old != new,
              "замена требует два известных ID")
    if operation == "move":
        check(all(isinstance(value, str) and value for value in (old, new)) and old != new,
              "перенос требует два разных места")
    facts[field] = {k: change[k] for k in ("id", "kind", "entityId", "field", "level", "condition", "source", "coverage")}
    facts[field]["value"] = new


def digest(sid, rows):
    content = sid + "\n" + "\n".join("\t".join(row) for row in rows)
    return sha256(content.encode("utf-8")).hexdigest()


def project(manifest):
    check(manifest["version"] == 1, "формат манифеста")
    entities = manifest["entities"]
    entity_keys = {(entry["kind"], entry["id"]) for entry in entities}
    check(len(entity_keys) == len(entities), "дубли сущностей")
    previous_id, previous_effective = None, {}
    seen = set()
    for snapshot in manifest["snapshots"]:
        sid = snapshot["id"]
        check(sid != previous_id and snapshot["previous"] == previous_id, "порядок снимков")
        live = dict(previous_effective)
        declared = set()
        changes = sorted(snapshot["changes"], key=lambda row: (row["effective"], row["published"] or "", row["id"]))
        for row in snapshot["facts"] + changes:
            check(row["id"] not in seen and (row["kind"], row["entityId"]) in entity_keys and
                  (row["level"] is None or type(row["level"]) is int and 1 <= row["level"] <= 20) and
                  row["source"].startswith("https://") and row["coverage"], "неверная запись " + row["id"])
            seen.add(row["id"])
        for fact in snapshot["facts"]:
            field = key(fact)
            check(field not in live and field not in declared, "конфликт подтверждённых фактов: " + fact["id"])
            live[field] = fact
            declared.add(field)
        applied = {}
        for change in changes:
            check(change["from"] == previous_id and change["to"] == sid and
                  (change["published"] is None or date.fromisoformat(change["published"]) <= date.fromisoformat(change["effective"])),
                  "дата или направление правки")
            effective = date.fromisoformat(change["effective"])
            field = key(change)
            priority = (effective, date.fromisoformat(change["published"]) if change["published"] else date.min)
            check(field not in applied or priority > applied[field], "конфликт правок с одинаковым приоритетом")
            overlay(live, change, entity_keys)
            applied[field] = priority
        meta = {k: snapshot[k] for k in ("season", "previous", "coverage", "effective", "sources")}
        rows = [("meta", sid, canonical(meta))]
        rows += [("entity", entry["kind"] + ":" + entry["id"], canonical(entry)) for entry in entities]
        rows += [("fact", row["id"], canonical(row)) for row in live.values()]
        rows += [("change", row["id"], canonical(row)) for row in changes]
        rows.sort()
        previous_id, previous_effective = sid, live
        yield sid, rows


def projections():
    manifest = read_json(PINNED.read_bytes())
    expected = {snapshot["id"]: snapshot["sha256"] for snapshot in manifest["snapshots"]}
    result = dict(project(manifest))
    check(len(result) == len(expected) == 2, "ожидались два закреплённых снимка")
    for sid, rows in result.items():
        check(digest(sid, rows) == expected[sid], "хеш манифеста не совпадает: " + sid)
    return result


def check_schema(conn):
    check(conn.execute("PRAGMA application_id").fetchone()[0] == APPLICATION_ID and
          conn.execute("PRAGMA user_version").fetchone()[0] == 1, "формат каталога патчей")


def verify_one(conn, sid, expected):
    check(sid in expected, "снимок не закреплён: " + sid)
    stored = conn.execute("SELECT sha256 FROM snapshots WHERE id=?", (sid,)).fetchone()
    rows = conn.execute("SELECT kind,id,data_json FROM records WHERE snapshot_id=? ORDER BY kind,id", (sid,)).fetchall()
    check(stored is not None and stored[0] == digest(sid, rows) and rows == expected[sid],
          "повреждён снимок: " + sid)


def current(conn):
    return conn.execute("SELECT seq,snapshot_id,parent_seq FROM activation ORDER BY seq DESC LIMIT 1").fetchone()


def activate(path, sid):
    expected = projections()
    with closing(connect(path, True)) as conn, transaction(conn, True):
        check_schema(conn)
        verify_one(conn, sid, expected)
        head = current(conn)
        if head is None or head[1] != sid:
            conn.execute("INSERT INTO activation(snapshot_id,action,parent_seq) VALUES(?,'activate',?)",
                         (sid, head[0] if head else None))
        return sid


def rollback(path):
    expected = projections()
    with closing(connect(path, True)) as conn, transaction(conn, True):
        check_schema(conn)
        head = current(conn)
        check(head is not None and head[2] is not None, "нет предыдущей активации")
        target = conn.execute("SELECT snapshot_id,parent_seq FROM activation WHERE seq=?", (head[2],)).fetchone()
        check(target is not None, "повреждена история активации")
        sid, parent = target
        verify_one(conn, sid, expected)
        conn.execute("INSERT INTO activation(snapshot_id,action,parent_seq) VALUES(?,'rollback',?)", (sid, parent))
        return sid


def verify(path):
    expected = projections()
    with closing(connect(path)) as conn, transaction(conn):
        check_schema(conn)
        check(conn.execute("PRAGMA quick_check").fetchall() == [("ok",)] and
              conn.execute("PRAGMA foreign_key_check").fetchone() is None, "целостность SQLite")
        ids = {row[0] for row in conn.execute("SELECT id FROM snapshots")}
        check(ids == expected.keys(), "состав снимков отличается от манифеста")
        for sid in ids:
            verify_one(conn, sid, expected)
        history = conn.execute("SELECT seq,snapshot_id,action FROM activation ORDER BY seq").fetchall()
        check(bool(history), "нет активированного снимка")
        return {"active": history[-1][1], "snapshots": sorted(ids), "history": history}


def package(path):
    if path.exists():
        info = verify(path)
        check(info["history"] == [(i, sid, "activate") for i, sid in enumerate(projections(), 1)],
              "существующий каталог уже активировали вручную")
        return info
    expected = projections()
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".patches-", dir=path.parent) as temp:
        db = Path(temp) / "patches.sqlite"
        with closing(connect(db, True, create=True)) as conn, transaction(conn, True):
            conn.execute(f"PRAGMA application_id={APPLICATION_ID}")
            conn.execute("PRAGMA user_version=1")
            for statement in SCHEMA:
                conn.execute(statement)
            for sid, rows in expected.items():
                conn.execute("INSERT INTO snapshots VALUES(?,?)", (sid, digest(sid, rows)))
                conn.executemany("INSERT INTO records VALUES(?,?,?,?)", ((sid, *row) for row in rows))
        for sid in expected:
            activate(db, sid)
        info = verify(db)
        publish_new(db, path)
        return info


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--db", type=Path, default=Path("data/patches.sqlite"))
    cmd = parser.add_subparsers(dest="command", required=True)
    for name in ("package", "verify", "rollback"):
        cmd.add_parser(name)
    cmd.add_parser("activate").add_argument("id")
    args = parser.parse_args()
    try:
        if args.command == "activate":
            result = {"active": activate(args.db, args.id)}
        elif args.command == "rollback":
            result = {"active": rollback(args.db)}
        else:
            result = {"package": package, "verify": verify}[args.command](args.db)
        print(json.dumps(result, ensure_ascii=False))
    except (ValueError, KeyError, TypeError, OSError, sqlite3.Error) as error:
        parser.exit(1, str(error) + "\n")

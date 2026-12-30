"""Versioned SQLite storage, adapted from the supplied Game Data Engine Starter."""
import argparse
from contextlib import contextmanager, closing
import json
import os
from pathlib import Path
import sqlite3
import tempfile

from heroes import MAX_BYTES, canonical, check, download, project, read_json, validate_snapshot

APPLICATION_ID = 0x544C4931
SCHEMA = Path(__file__).with_name("schema.sql")
PINNED = Path(__file__).with_name("heroes-ss14-515-ru.json")


def read(path):
    with path.open("rb") as stream:
        return stream.read(MAX_BYTES + 1)


def connect(path, writable=False, create=False):
    check(path.suffix.lower() == ".sqlite", "файл каталога должен иметь расширение .sqlite")
    if create:
        path.parent.mkdir(parents=True, exist_ok=True)
    mode = "rwc" if create else "rw" if writable else "ro"
    conn = sqlite3.connect(path.resolve().as_uri() + "?mode=" + mode,
                           uri=True, isolation_level=None, timeout=5)
    conn.execute("PRAGMA foreign_keys=ON")
    return conn


def check_schema(conn):
    check(conn.execute("PRAGMA application_id").fetchone()[0] == APPLICATION_ID and
          conn.execute("PRAGMA user_version").fetchone()[0] == 1, "формат файла каталога")


@contextmanager
def transaction(conn, write=False):
    conn.execute("BEGIN IMMEDIATE" if write else "BEGIN")
    try:
        yield
        conn.execute("COMMIT")
    except BaseException:
        conn.rollback()
        raise


def initialize(conn):
    if conn.execute("PRAGMA application_id").fetchone()[0] == 0:
        check(conn.execute("SELECT COUNT(*) FROM sqlite_master").fetchone()[0] == 0 and
              conn.execute("PRAGMA user_version").fetchone()[0] == 0, "файл уже содержит другую базу")
        for statement in SCHEMA.read_text(encoding="utf-8").split(";"):
            if statement.strip():
                conn.execute(statement)
        conn.execute(f"PRAGMA application_id={APPLICATION_ID}")
        conn.execute("PRAGMA user_version=1")
    check_schema(conn)


def rows(snapshot):
    for kind, table in sorted(snapshot["projection"]["tables"].items()):
        for row in table["rows"]:
            yield (kind, row["id"], row.get("tree", row.get("family")), row.get("unlockLevel"), canonical(row))


def metadata(snapshot):
    p = snapshot["projection"]
    return (p["patch"], p["revision"], p["lang"], p["source"], p["license"], p["namesNotice"],
            snapshot["rawSha256"], canonical(snapshot))


def stage(path, snapshot):
    s = validate_snapshot(snapshot)
    with closing(connect(path, True, create=True)) as conn, transaction(conn, True):
        initialize(conn)
        if conn.execute("SELECT 1 FROM snapshots WHERE id=?", (s["id"],)).fetchone():
            verify_snapshot(conn, s["id"])
            return s["id"]
        conn.execute("INSERT INTO snapshots VALUES(?,?,?,?,?,?,?,?,?)", (s["id"], *metadata(s)))
        conn.executemany("INSERT INTO records VALUES(?,?,?,?,?,?)", ((s["id"], *r) for r in rows(s)))
    return s["id"]


def active(conn):
    row = conn.execute("SELECT seq,snapshot_id FROM activation ORDER BY seq DESC LIMIT 1").fetchone()
    return row if row else (None, None)


def verify_snapshot(conn, sid):
    stored = conn.execute("""SELECT patch,revision,lang,source,license,names_notice,raw_sha256,snapshot_json
                           FROM snapshots WHERE id=?""", (sid,)).fetchone()
    check(stored is not None, "снимок не найден")
    snapshot = validate_snapshot(read_json(stored[-1].encode("utf-8")))
    check(snapshot["id"] == sid and metadata(snapshot) == stored, "метаданные SQLite не совпадают")
    entries = conn.execute("""SELECT kind,id,group_id,unlock_level,data_json
                            FROM records WHERE snapshot_id=? ORDER BY kind,id""", (sid,)).fetchall()
    check(entries == list(rows(snapshot)), "записи SQLite не совпадают с проекцией")
    return snapshot


def activate(path, sid):
    with closing(connect(path, True)) as conn, transaction(conn, True):
        check_schema(conn)
        verify_snapshot(conn, sid)
        if active(conn)[1] != sid:
            conn.execute("INSERT INTO activation(snapshot_id) VALUES(?)", (sid,))


def rollback(path):
    with closing(connect(path, True)) as conn, transaction(conn, True):
        check_schema(conn)
        history = conn.execute("SELECT seq,snapshot_id FROM activation ORDER BY seq DESC LIMIT 2").fetchall()
        check(len(history) == 2, "нет предыдущей активации")
        verify_snapshot(conn, history[1][1])
        conn.execute("DELETE FROM activation WHERE seq=?", (history[0][0],))
        return history[1][1]


def verify(path, raw=None):
    with closing(connect(path)) as conn, transaction(conn):
        check_schema(conn)
        check(conn.execute("PRAGMA quick_check").fetchall() == [("ok",)], "целостность SQLite")
        check(conn.execute("PRAGMA foreign_key_check").fetchone() is None, "ссылки SQLite")
        ids = [row[0] for row in conn.execute("SELECT id FROM snapshots ORDER BY id")]
        snapshots = [verify_snapshot(conn, sid) for sid in ids]
        current = active(conn)[1]
        if raw is not None:
            check(project(raw) in snapshots, "каталог не соответствует полученному ответу API")
        return {"active": current, "snapshots": len(snapshots),
                "counts": {kind: table["count"] for s in snapshots if s["id"] == current
                           for kind, table in s["projection"]["tables"].items()}}


def listing(path):
    with closing(connect(path)) as conn, transaction(conn):
        check_schema(conn)
        sid = active(conn)[1]
        return [{"id": a, "patch": b, "revision": c, "lang": d, "active": a == sid}
                for a, b, c, d in conn.execute("SELECT id,patch,revision,lang FROM snapshots ORDER BY revision DESC,id")]


def publish_new(staging, path):
    if os.name == "nt":
        os.rename(staging, path)  # On Windows rename fails if the destination exists.
    else:
        os.link(staging, path)    # On POSIX a hard link also guarantees create-only.


def existing_package(path, snapshot):
    info = verify(path)
    check(info["snapshots"] == 1 and info["active"] == snapshot["id"], "в каталоге уже есть другой снимок")
    return info


def package(path, snapshot):
    check(path.suffix.lower() == ".sqlite", "файл каталога должен иметь расширение .sqlite")
    if path.exists():
        return existing_package(path, snapshot)
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".heroes-", dir=path.parent) as temp:
        staging = Path(temp) / "heroes.sqlite"
        sid = stage(staging, snapshot)
        activate(staging, sid)
        result = verify(staging)
        try:
            publish_new(staging, path)
        except FileExistsError:
            return existing_package(path, snapshot)
        return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--db", type=Path, default=Path("data/heroes.sqlite"))
    sub = parser.add_subparsers(dest="command", required=True)
    update = sub.add_parser("update", help="проверить полный снимок и добавить без активации")
    src = update.add_mutually_exclusive_group()
    src.add_argument("--input", type=Path, help="локальная копия ответа API для проверки")
    src.add_argument("--projection", type=Path, help="проверенная числовая проекция")
    update.add_argument("--save-projection", type=Path, help="записать только проверенную проекцию")
    sub.add_parser("activate").add_argument("id")
    sub.add_parser("rollback")
    sub.add_parser("list")
    sub.add_parser("verify").add_argument("--against-raw", type=Path)
    sub.add_parser("package", help="собрать отдельный каталог из закреплённой проекции")
    args = parser.parse_args()
    try:
        if args.command == "update":
            snapshot = (validate_snapshot(read_json(read(args.projection))) if args.projection
                        else project(read(args.input) if args.input else download()))
            result = {"staged": stage(args.db, snapshot)}
            if args.save_projection:
                with args.save_projection.open("xb") as stream:
                    stream.write((canonical(snapshot) + "\n").encode("utf-8"))
        elif args.command == "activate":
            activate(args.db, args.id)
            result = {"active": args.id}
        elif args.command == "rollback":
            result = {"active": rollback(args.db)}
        elif args.command == "list":
            result = listing(args.db)
        elif args.command == "verify":
            result = verify(args.db, read(args.against_raw) if args.against_raw else None)
        else:
            result = package(args.db, validate_snapshot(read_json(read(PINNED))))
        print(json.dumps(result, ensure_ascii=True))
    except (OSError, sqlite3.Error, ValueError, KeyError, TypeError, RecursionError) as error:
        parser.exit(1, f"Каталог: {error}\n")


if __name__ == "__main__":
    main()

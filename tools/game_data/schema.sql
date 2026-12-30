CREATE TABLE snapshots (
  id TEXT PRIMARY KEY,
  patch TEXT NOT NULL,
  revision INTEGER NOT NULL,
  lang TEXT NOT NULL,
  source TEXT NOT NULL,
  license TEXT NOT NULL,
  names_notice TEXT NOT NULL,
  raw_sha256 TEXT NOT NULL,
  snapshot_json TEXT NOT NULL
);
CREATE TABLE records (
  snapshot_id TEXT NOT NULL REFERENCES snapshots(id),
  kind TEXT NOT NULL CHECK(kind IN ('hero-traits','memories')),
  id INTEGER NOT NULL,
  group_id INTEGER NOT NULL,
  unlock_level INTEGER,
  data_json TEXT NOT NULL,
  PRIMARY KEY(snapshot_id,kind,id)
);
CREATE INDEX record_groups ON records(snapshot_id,kind,group_id,id);
CREATE TABLE activation (
  seq INTEGER PRIMARY KEY,
  snapshot_id TEXT NOT NULL REFERENCES snapshots(id)
);

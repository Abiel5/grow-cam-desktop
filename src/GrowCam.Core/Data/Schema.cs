namespace GrowCam.Core.Data;

/// <summary>The definition of dataset.db. Anything else that reads the file follows this.</summary>
public static class Schema
{
    /// <summary>2 added the boxes table. A version 1 database only lacks it, so creating it upgrades.</summary>
    public const int Version = 2;

    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS photos (
            photo_id    TEXT PRIMARY KEY,
            tent_id     TEXT NOT NULL,
            camera_id   TEXT,
            ts          REAL NOT NULL,
            light_day   TEXT NOT NULL,
            file        TEXT,
            status      TEXT NOT NULL,
            error       TEXT,
            focus       INTEGER,
            exposure_us INTEGER,
            gain        REAL,
            width       INTEGER,
            height      INTEGER,
            brightness  REAL,
            light_seen  INTEGER,
            usable      TEXT,
            raw_json    TEXT NOT NULL,
            ingested_ts REAL NOT NULL
        );

        CREATE TABLE IF NOT EXISTS labels (
            label_id   INTEGER PRIMARY KEY AUTOINCREMENT,
            photo_id   TEXT NOT NULL REFERENCES photos(photo_id),
            kind       TEXT NOT NULL,
            value      TEXT NOT NULL,
            labeled_ts REAL NOT NULL,
            source     TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS boxes (
            box_id     INTEGER PRIMARY KEY AUTOINCREMENT,
            photo_id   TEXT NOT NULL REFERENCES photos(photo_id),
            kind       TEXT NOT NULL,
            x          INTEGER NOT NULL,
            y          INTEGER NOT NULL,
            width      INTEGER NOT NULL,
            height     INTEGER NOT NULL,
            created_ts REAL NOT NULL
        );

        CREATE VIEW IF NOT EXISTS current_labels AS
            SELECT l.* FROM labels l
            WHERE l.label_id = (SELECT MAX(label_id) FROM labels
                                WHERE photo_id = l.photo_id AND kind = l.kind);

        CREATE INDEX IF NOT EXISTS idx_photos_day ON photos (light_day, ts);
        CREATE INDEX IF NOT EXISTS idx_labels_photo ON labels (photo_id, kind);
        CREATE INDEX IF NOT EXISTS idx_boxes_photo ON boxes (photo_id);
        """;
}

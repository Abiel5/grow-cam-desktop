# Data model

- Timestamps are epoch seconds (REAL) in UTC. Dates without a time are ISO text (`YYYY-MM-DD`).
- IDs are opaque strings. Never parse a time or a tent out of one.
- A "day" is one light period. It is recorded as `light_day`, the local date it started.

## Folders

```text
D:\grow-cam\
  dataset.db
  archive\<tent>\<light_day>\<photo_id>.jpg and .json
  backups\dataset-YYYY-MM-DD.db     the newest 30 are kept
  cache\thumbs\                     <photo_id>-thumb.jpg (320 px), <photo_id>-large.jpg (1600 px)
  cache\context-<light_day>.json
  models\
  logs\
```

The app's own two settings are in `%APPDATA%\grow-cam-desktop\settings.json`, written only when
they are changed.

## Photo record

Written by the camera, one per photo; see the
[grow-cam data model](https://github.com/Abiel5/grow-cam/blob/main/docs/data-model.md).
Ingest requires `photo_id`, `tent_id`, `ts`, `light_day` and `status` (`ok` or `failed`); an
`ok` record needs its photo beside it. The whole text is kept in `photos.raw_json`.

## dataset.db

`PRAGMA user_version = 3`, foreign keys on. Opening the app, `growcam init` and a sync upgrade an
older database, after copying it to `backups\before-upgrade-from-vN.db` (N is the old version).
Other commands refuse an older database, and everything refuses a newer one. Version 2 added
`boxes`, version 3 `plant_areas` and `measurements`.
The definition is `src/GrowCam.Core/Data/Schema.cs`.

```sql
CREATE TABLE IF NOT EXISTS photos (
    photo_id    TEXT PRIMARY KEY,
    tent_id     TEXT NOT NULL,
    camera_id   TEXT,
    ts          REAL NOT NULL,
    light_day   TEXT NOT NULL,
    file        TEXT,                   -- relative to the archive folder; null if failed
    status      TEXT NOT NULL,          -- 'ok' or 'failed'
    error       TEXT,
    focus       INTEGER,
    exposure_us INTEGER,
    gain        REAL,
    width       INTEGER,
    height      INTEGER,
    brightness  REAL,
    light_seen  INTEGER,
    usable      TEXT,                   -- null until reviewed, then 'ok' or 'bad'
    raw_json    TEXT NOT NULL,          -- the original JSON, unchanged
    ingested_ts REAL NOT NULL
);

CREATE TABLE IF NOT EXISTS labels (
    label_id   INTEGER PRIMARY KEY AUTOINCREMENT,
    photo_id   TEXT NOT NULL REFERENCES photos(photo_id),
    kind       TEXT NOT NULL,           -- 'health', 'stress_type', 'old_damage', 'note'
    value      TEXT NOT NULL,
    labeled_ts REAL NOT NULL,
    source     TEXT NOT NULL            -- 'single', 'bulk_day' or 'selected'
);

CREATE TABLE IF NOT EXISTS boxes (
    box_id     INTEGER PRIMARY KEY AUTOINCREMENT,
    photo_id   TEXT NOT NULL REFERENCES photos(photo_id),
    kind       TEXT NOT NULL,           -- 'stressed' or 'old_damage'
    x          INTEGER NOT NULL,        -- left edge, in pixels of the full photo
    y          INTEGER NOT NULL,        -- top edge
    width      INTEGER NOT NULL,
    height     INTEGER NOT NULL,
    created_ts REAL NOT NULL
);

CREATE TABLE IF NOT EXISTS plant_areas (
    area_id    INTEGER PRIMARY KEY AUTOINCREMENT,
    tent_id    TEXT NOT NULL,
    name       TEXT NOT NULL,           -- 'Plant 1', 'Plant 2', ...
    x          INTEGER NOT NULL,        -- left edge, in pixels of the full photo
    y          INTEGER NOT NULL,        -- top edge
    width      INTEGER NOT NULL,
    height     INTEGER NOT NULL,
    from_ts    REAL NOT NULL,           -- the set applies to photos taken from this time on
    created_ts REAL NOT NULL
);

CREATE TABLE IF NOT EXISTS measurements (
    photo_id    TEXT NOT NULL REFERENCES photos(photo_id),
    area_id     INTEGER NOT NULL REFERENCES plant_areas(area_id),
    canopy      REAL NOT NULL,          -- share of the area's pixels that are leaf, 0 to 1
    yellow      REAL NOT NULL,          -- share of the leaf pixels that are yellow, 0 to 1
    method      INTEGER NOT NULL,       -- version of the color rules
    measured_ts REAL NOT NULL,
    PRIMARY KEY (photo_id, area_id)
);

CREATE VIEW IF NOT EXISTS current_labels AS
    SELECT l.* FROM labels l
    WHERE l.label_id = (SELECT MAX(label_id) FROM labels
                        WHERE photo_id = l.photo_id AND kind = l.kind);
```

Relabeling adds a row, so history is kept; read labels through `current_labels`. Taking a label
off (unticking it, or undo) deletes its rows. A photo that stops being `stressed` loses its
`stress_type`. `source` is `single` for one photo, `selected` for several picked by hand and
`bulk_day` for a whole light day.

| Kind | Values |
|---|---|
| `health` | `healthy`, `stressed`, `unsure` (`unsure` is left out of training) |
| `stress_type` | `nutrient`, `light`, `heat`, `pest`, `other` |
| `old_damage` | `yes`, `no` |
| `note` | free text |

A box marks where on a photo something is. Removing one deletes its row. A stress box goes with a
`stressed` health label and an old damage box with `old_damage = yes`; taking that label away
removes the boxes of that kind. The reverse does not hold: a photo can have the label and no box,
and the parts of a photo outside its boxes are not thereby known to be healthy.

A **plant area** is the part of the frame one plant fills. The areas of a tent with the same
`from_ts` form a set, which applies to the photos taken from `from_ts` until the next set of that
tent starts: a new set is drawn when the camera moves or the plants change. Removing an area
deletes its measurements.

**Measurements** are made from the photos, so they can always be made again. Each photo that was
taken, is not dark and is not marked bad gets one row per area of its set. A pixel is leaf when its
hue is 65 to 150 degrees with saturation at least 0.20 and value at least 0.12, and yellow when its
hue is 40 to 65 degrees with saturation at least 0.30 and value at least 0.25; everything else
(silver walls, black tubs, cardboard, the support stake) is neither. Photos are measured at about
1200 pixels on the longer side. When these rules change, `method` goes up and older rows are
measured again. A rebuild drops measurements whose photo is gone.

The trend flags are worked out when they are shown and not stored. A plant is compared with itself
only, and only with photos taken within an hour of the same time of day on earlier light days:

| Flag | When |
|---|---|
| canopy smaller | more than 10 % below the median of the last 3 such photos (at least 2) |
| no growth | at most 2 % above the photo 3 or more days earlier, while canopy is under 60 % |
| yellowing up | at least 2 points above, and at least twice, the median of the last 5 (at least 2) |

The numbers are in `src/GrowCam.Core/Measuring/Trends.cs`.

A photo **needs a label** when `status = 'ok'`, `usable` is not `bad` and it has no current
`health` label.

## Export

`growcam export` writes UTF-8 CSV with `\n` line endings: `path,label,light_day`, one row for each
`ok`, not-bad photo currently labeled `healthy` or `stressed`, oldest first, with the absolute
path of the photo. Training code reads this. Boxes are not in the export; read them from `boxes`.

# Architecture

## Projects

| Project | Target | Role |
|---|---|---|
| `GrowCam.Core` | `net10.0` | Every rule: data, sync, labeling, context, imaging, settings. No UI. |
| `GrowCam.Cli` | `net10.0` | `growcam`. Parses arguments, calls Core, prints. |
| `GrowCam.App` | `net10.0-windows` | WPF. View-models call Core directly; views only draw and forward keys. |

## Core

| Namespace | Holds |
|---|---|
| `Settings` | The data folder and the rule that it is never on the Windows drive; app settings |
| `Data` | Schema, version check, photo and label repositories |
| `Ingest` | Reading the archive's JSON records; ingest and rebuild |
| `Backup`, `Stats`, `Export`, `Gaps` | One job each |
| `Sync` | The engine, the SSH transport, and the session that ingests and backs up afterwards |
| `Labeling` | The lists, the labels, undo, whole-day labeling, comparisons |
| `Context` | Read-only queries on the history database, with a file cache |
| `Imaging` | Focus and color scores; cached reduced photos |

## Boundaries

Two interfaces separate Core from the network, so tests need no machine to talk to:

- `IRemote` is the camera's outbox: list, hash, read, fetch, delete. `SshRemote` implements it
  with the system's `ssh` and `scp`.
- `IRemoteQuery` runs one `SELECT` on the history database. `SshSqliteQuery` uses
  `sqlite3 -readonly` and refuses anything but a single plain `SELECT`.

## The sync

1. List the outbox. Names with anything but letters, digits, `_ . -` are reported and left.
2. Read and check each JSON record. It chooses the archive folder, so its parts are checked.
3. Check the free space, and ask the Pi for the SHA-256 of every file to be moved.
4. Compare with what is archived. Any file that differs stops the run here, with nothing changed.
5. For each record: copy to a `.part` file, verify the hash, flush to disk, rename. When every
   file of the record is verified, delete the JSON and then the photo from the Pi.

Stopping at any point is safe: the Pi still holds whatever is not verified, and the next run
clears the `.part` files. Deleting the JSON first means an interruption can leave a photo without
a record, which the next run recognizes by its archived hash, but never a record without its photo.

## The contract with the camera

The camera repository and this one share data formats, not code: the JSON record the camera
writes for each photo, and nothing else. The database and the exported CSV are defined here
([data model](data-model.md)).

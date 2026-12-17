# grow-cam-desktop

[![CI](https://github.com/Abiel5/grow-cam-desktop/actions/workflows/ci.yml/badge.svg)](https://github.com/Abiel5/grow-cam-desktop/actions/workflows/ci.yml)

The PC side of a plant-health camera. It moves photos off a Raspberry Pi without losing any,
keeps them in a small SQLite dataset, and provides a desktop app for labeling them as training
data. The camera itself lives in [grow-cam](https://github.com/Abiel5/grow-cam).

C# on .NET 10: a class library, a command-line tool and a WPF app.

![The labeling screen](docs/images/main.png)

*The screenshots show drawn demo data, not real photos.*

## What it does

- **Syncs safely.** A photo is deleted from the Pi only after the copy on the PC has the same
  SHA-256. An interrupted run can simply be run again. A file that differs from one already
  archived stops the run before anything is copied or deleted.
- **Boxes.** Drag on a photo to mark where the stress or old damage is.
- **Measures each plant.** Mark where each plant is once; every photo then gets a canopy share
  (how much of its area is leaf) and a yellow share (how much of the leaf is yellow). A chart per
  plant shows them by day, and a photo is flagged when a plant shrinks, stops growing or yellows
  compared with its own last few days at the same time of day.
- **Labels with checkboxes.** Health, cause, marks and a note beside the photo. Select several in
  the day grid and label them together, or label a whole uniform day. Finished photos move to
  a separate **Labeled** view, every change can be undone, and there are keyboard shortcuts.
- **Compares.** The same time of day one, two, three and seven days earlier (or whichever of a day
  to two months back are chosen in Settings), side by side with linked zoom, to tell new damage
  from old.
- **Gives context.** Sensor readings, doses and logged events for the day, read only from the
  grow's history database.
- **Exports** the training list as CSV, and scores focus and color steadiness.

| Several labeled at once | Side-by-side comparison |
|---|---|
| ![Day grid](docs/images/grid.png) | ![Comparison](docs/images/compare.png) |

## How it fits together

```text
 camera Pi                      PC, external drive
 outbox/*.jpg + *.json  --ssh-->  archive\<tent>\<day>\  -->  dataset.db  -->  export.csv
                                              ^                   ^
                                   GrowCam.Cli (growcam)    GrowCam.App (WPF)
                                              \_________ GrowCam.Core ________/
```

`GrowCam.Core` holds every rule and has no user interface. The Pi is behind an interface, so
all of the sync logic is tested against a folder that can corrupt a copy, drop the connection
or fill the disk. See [docs/architecture.md](docs/architecture.md).

## Build and run

Needs Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for syncing, an SSH
host named `growcam` in your SSH configuration.

```powershell
dotnet build GrowCam.sln -c Release
dotnet test  GrowCam.sln -c Release

# the app
dotnet run --project src/GrowCam.App -c Release
# the command line
dotnet run --project src/GrowCam.Cli -c Release -- stats
```

All data lives in one folder, `D:\grow-cam` unless set otherwise. The programs never create it
and refuse one on the Windows drive, so an unplugged disk cannot send photos somewhere else.

## Documentation

- [Runbook](docs/runbook.md): everyday use
- [Command line](docs/cli.md)
- [Data model](docs/data-model.md): the database, the photo record and the CSV
- [Architecture](docs/architecture.md)

## Tests

xUnit, run by CI on every push. The results of ingest, statistics, export, sync and image
scoring are also checked against reference files in `tests/golden`, recorded from the Python
tools this project replaces.

## Limits

- Built for one person and one camera. There is no installer and no update mechanism.
- The desktop app runs on Windows only.
- Image scores of JPEG files can differ very slightly between decoders.
- No model yet: this collects and labels the data one will be trained on.
- The measurements are a flat view from above: once leaves overlap heavily, the canopy share levels
  off while the plant keeps growing. Pruning, training or moving a plant changes them too.

## License

[MIT](LICENSE)

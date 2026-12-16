# Command line

```text
growcam <command> [options]
```

From the source folder: `dotnet run --project src/GrowCam.Cli -c Release -- <command>`, or run
`src\GrowCam.Cli\bin\Release\net10.0\growcam.exe` after a build.

`--root DIR` chooses the data folder (default `D:\grow-cam`). Results go to standard output,
errors to standard error. Exit codes: `0` success, `1` a handled failure, `2` bad arguments.

| Command | What it does |
|---|---|
| `init` | Creates the database and subfolders in an existing data folder |
| `ingest` | Loads the archive's records into the database; safe to repeat |
| `rebuild` | Recreates the photo table from the archive, keeping labels and bad marks, in one transaction |
| `backup` | Dated copy of the database; keeps the newest 30 |
| `stats` | Per light day: photos, failed, bad, labeled, to label |
| `export [--out FILE]` | The training CSV |
| `sync` | Verified copy from the camera, then ingest, backup, measuring and gap report |
| `context --day YYYY-MM-DD` | Sensors, doses and events for a light day, as JSON |
| `measure [--again]` | Measures the plant areas of photos not yet measured; `--again` measures all of them |
| `trends` | Each plant's daily canopy and yellow share, and its flagged photos |
| `sharpness [--crop x0,y0,x1,y1] [--best] photos...` | Focus score; higher is sharper |
| `color-stats [--crop x0,y0,x1,y1] photos...` | Luminance and red and blue share, with their spread |

## sync options

| Option | Meaning |
|---|---|
| `--dry-run` | Show what would happen; change nothing on either side |
| `--host NAME` | The SSH host of the camera (default `growcam`) |
| `--expected N` | Photos expected per light day, for the gap report (default 5) |
| `--no-ingest` | Only move the files |
| `--json` | One JSON object per line: `{"event":"log",...}` lines, then one `{"event":"result",...}` |

A sync exits with `1` if anything had to be left on the Pi.

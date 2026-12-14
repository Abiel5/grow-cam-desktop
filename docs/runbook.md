# Runbook

The external drive must be connected.

## Start the app

Use the **Grow cam** shortcut, or run `publish\GrowCam.exe`. On a new data folder it creates the
database; press **Y** to get photos.

## Update after pulling changes

Close the app, then:

```powershell
cd C:\code\grow-cam-desktop
dotnet publish src/GrowCam.App -p:PublishProfile=desktop   # the app, as publish\GrowCam.exe
dotnet build GrowCam.sln -c Release                        # also builds growcam
```

The exe uses the .NET installed on the computer. The `growcam` command line is
`src\GrowCam.Cli\bin\Release\net10.0\growcam.exe`.

## Get new photos

Press **Y** (or **Sync**). The panel first shows how many records are waiting on the camera and
changes nothing. **Sync now** copies, verifies and deletes from the Pi, ingests, backs up the
database and lists the gaps. From the command line: `growcam sync --dry-run`, then `growcam sync`.

## Label

Tick the boxes in the panel on the left. Each tick is saved at once; unticking takes the label off.

The two buttons at the top of the panel are the buckets: **To label** and **Labeled**. Ticking
healthy, unsure, bad photo or a cause moves the photo to **Labeled** at once, so set old damage and
the note first. A stressed photo waits for its cause, or for **Next** (in the grid, **Done**).
**Undo** brings the last one back. To change an old label, open **Labeled** and tick again.

- **Health:** healthy, stressed or unsure, one at a time.
- **Cause:** open once a photo is stressed. Optional.
- **Marks:** old damage, bad photo.
- **Note:** type and press Enter, or just click elsewhere. Empty it to remove the note.

**Previous** and **Next** move between photos. **Apply to rest of day** gives the day's unlabeled
photos this photo's health label, after asking. **Undo** takes back the last change.

### Several at once

Press **Grid**, click the photos to select them (shift-click for a range, or **Select all**), then
tick. All the selected photos get the label as one step, so one **Undo** brings them all back. A box shows
a mixed mark when the selected photos differ, and you are asked before a different health label is
replaced. Double-click a photo to open it.

### Looking closer

Mouse wheel zooms, dragging pans, a double click switches between the whole photo and 100 %. Click a
photo in the strip under it to compare side by side.

### Keys, if you prefer

| Key | |
|---|---|
| `H` / `U` | healthy / unsure, and move on |
| `S`, then `1`-`5` | stressed, then the cause |
| `B`, `O`, `N` | bad photo, old damage, note |
| `←` `→`, space | move |
| `Z`, `D` | undo, apply to the rest of the day |
| `G`, `?`, `I`, `Y` | day grid, labeling guide, context, sync |

In the grid the label keys act on the selected photos.

## The earlier Python tools

They are retired and kept in `grow-cam\pc\` for reference. They write the same `dataset.db`, so if one is
ever run, close the app and `growcam` first.

## Focus and color

```powershell
growcam sharpness photo1.jpg photo2.jpg photo3.jpg   # the highest score is the sharpest
growcam color-stats photo1.jpg photo2.jpg            # a small spread means steady color
```

Compare only photos of the same scene, size and light.

## When something is wrong

| Message or symptom | What to do |
|---|---|
| "does not exist. Is the external drive connected?" | Connect the drive, then **Try again** |
| "is on the internal disk" | Choose a data folder on the external drive in **Settings** |
| "has schema version ..." | The database is from another version of the program; nothing was changed |
| Sync stops: "already exists with different content" | Compare the two files by hand. Nothing was copied or deleted |
| "a sync is already running" | Wait for the other window or command line to finish |
| "could not start ssh" or "ssh failed" | Check that `ssh growcam` works and the camera Pi is on |
| No sensor data in the context panel | Check that `ssh doser` works |

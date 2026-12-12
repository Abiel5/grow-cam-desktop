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

| Key | |
|---|---|
| `H` / `U` | healthy / unsure, and move on |
| `S`, then `1`-`5` | stressed: nutrient, light, heat, pest, other |
| `B` | bad photo (press again to take it back) |
| `O`, `N` | old damage, note |
| `←` `→`, space | move |
| `Z` | undo |
| `D` | give the last chosen label to the rest of the day (asks first) |
| `G`, `?`, `I`, `Y` | day grid, labeling guide, context, sync |

Mouse wheel zooms, dragging pans, a double click switches between the whole photo and 100 %.
Click a photo in the strip to compare side by side.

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

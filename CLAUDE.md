# CLAUDE.md

## Purpose

The PC side of the grow camera: sync from the camera Pi, the labeling dataset, and a desktop app.
The camera code is in the `grow-cam` repository. The two share data formats, not code.

## Layout

- `src/GrowCam.Core` — all rules, no UI (`Data`, `Ingest`, `Sync`, `Labeling`, `Context`, `Imaging`, ...)
- `src/GrowCam.Cli` — `growcam`
- `src/GrowCam.App` — WPF; logic in `ViewModels`, views only draw and forward input. Buttons and
  checkboxes never take keyboard focus, so the shortcut keys keep working
- `tests/` — xUnit; `tests/golden` is reference data recorded from the earlier Python tools
- `docs/` — runbook, CLI, data model (the schema is defined here), architecture

## Commands

```powershell
dotnet build GrowCam.sln -c Release
dotnet test  GrowCam.sln -c Release
```

Visual check without a person:

```powershell
GrowCam.exe --root <folder> --screenshot out.png --view main|grid|labeled|guide|context|sync|compare|areas|trends
```

Use synthetic data for it, in a folder off the Windows drive. The `sync` and `context` views
read the real camera and history database (read only).

## Rules

- **The sync must never lose a photo.** A file leaves the Pi only after its copy has the same
  SHA-256. Any change to `Sync` needs a test for the way it could go wrong.
- The camera Pi is only read, apart from deleting verified files. The hydroponics Pi is only read.
- All project data stays on the external drive. The data folder is never created by the programs.
- The schema is defined in `Data/Schema.cs`. Change its version with any change to it, and update
  `docs/data-model.md`.
- Warnings are errors. Keep logic out of code-behind so it can be tested.
- Tests never construct `App`: that would run its startup against the real data folder.
- Test data is synthetic. No real photos, credentials or IP addresses in the repository.

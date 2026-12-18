# SCM Glass Door

Glass rabbet + four side profile app for the SCM machines. Talks to PanelMac through
`Supervisor.dll`, converts `.xxl` to `.pgm` with Winxiso, and loads the program on the table.

## Files
- `src/GlassDoorApp.cs` — the app
- `src/Updater.cs` — the tiny helper that swaps files after the app closes
- `version.txt` — what the in-app updater reads (line 1 = version, line 2 = zip URL)
- `SCM-Glass-Door.zip` — the payload the updater downloads: `SCM Glass Door.exe`, `Supervisor.dll`, `GlassDoor.xxl`
- `SCM-Glass-Door-install.zip` — first-time hand-install bundle: the three files above **plus `Updater.exe`** (for setting up a machine that doesn't have the app yet, or one running a build older than the updater)

No passwords or machine config live here — only the app. The admin tab (updater + machine testing toggle) is revealed in the app by double-clicking the version number; that's an extra guard so an operator can't update mid-cycle by accident (updates are also blocked while connected to PanelMac).

## Publishing a new version
No GitHub release needed — the zip lives in this folder and the updater pulls it by raw URL.

1. Build the new `SCM Glass Door.exe`, bumping the version in the source (e.g. `1.2.0`).
2. Rebuild **`SCM-Glass-Door.zip`** containing the three deploy files:
   `SCM Glass Door.exe`, `Supervisor.dll`, `GlassDoor.xxl`.
3. Replace `SCM-Glass-Door.zip` in this folder.
4. Edit `version.txt`: line 1 = the new version (must match the version built into the exe).
   Leave line 2 as-is (the raw URL never changes).
5. Commit and push.
6. At each machine, open the app's updater and run the update check.
   (Close PanelMac first — updates are blocked while connected.)

# Machine Selector

Lets one PC run Xilog Plus for several SCM machines (M100, M400, Accord 20) by switching
which machine's config is active. Self-updates from this repo.

## Files
- `src/MachineSelector.cs` — the Selector
- `src/Updater.cs` — the helper that swaps files after it closes (installed once; not updated over the air)
- `version.txt` — what the self-updater reads (line 1 = version, line 2 = zip URL)
- `SCM-Machine-Selector.zip` — the payload the updater downloads (`Machine Selector.exe`, `PaddleStub.exe`)
- `SCM-Machine-Selector-install.zip` — first-time hand-install bundle (adds `Updater.exe`, `selector.ico`)

The machine **config packs** and the **Xilog Plus base installer** are NOT here — those live in
the private `SCM` repo. This public repo holds only the Selector program and its updates.

## Updating
Open the Selector → **Check for update**. It reads `version.txt`, and if a newer version exists,
downloads it and swaps the files on restart. Updates are blocked while PanelMac or any Xilog
program is running, so an update can't interrupt a job or a switch.

## Publishing a new version
1. Build `Machine Selector.exe`, bumping the version in the source.
2. Rebuild `SCM-Machine-Selector.zip` (`Machine Selector.exe` + `PaddleStub.exe`).
3. Replace the zip here; set `version.txt` line 1 to the new version (must match the exe).
4. Commit and push.

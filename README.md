# scm-shop-tools

Custom software for the shop's SCM Xilog Plus CNC machines (M100, M400, Accord 20).

**No machine configuration or passwords live here.** Those are backed up privately in
Dropbox. This repo holds only the apps, and is the source the in-app updater pulls from.

## Tools
- **glass-door/** — SCM Glass Door (glass rabbet + four side profile), with a built-in updater.

## How updating works
Each app has a built-in updater that reads that tool's `version.txt` here, compares it to
the installed version, and if a newer one exists downloads the zip and swaps the files when
the app restarts. Updates are blocked while the app is connected to PanelMac or while a
program is loaded or running on the table, so an update can never interrupt a job.

# Native Windows acceptance checklist

This preview is not the stable release. Test on Windows 10/11 with no separately installed Node.js or .NET runtime.

## Before starting

1. Keep the stable 1.2.1 installation or Portable folder available.
2. Extract this ZIP to a new writable folder; do not overwrite the stable installation.
3. Confirm that `ZapretControl.exe` and `zapret/` are beside each other.
4. Exit any running stable Zapret Control instance.

## Required checks

- Start `ZapretControl.exe`, approve elevation, and confirm only one instance can run.
- Confirm existing `app/data/settings.json`, profiles and user lists are detected when testing over a copy of an existing installation.
- Switch Dark, Light and System themes, all accent colors and all three interface scales.
- Enable and disable Windows startup, then sign out/in and confirm startup-to-tray behavior.
- Start and stop one winws2 strategy; switch strategies while active.
- If migrated from an older installation, test classic winws without changing the original data.
- Run Strategy Tests, cancel once, and confirm the previously active strategy is restored.
- Edit and save Lists and Hosts; verify backups and DNS refresh.
- Create, run, export, import and delete a `custom - *.bat` strategy.
- Run Diagnostics and selective Integrity recovery against a deliberately missing non-user file.
- Confirm an intentionally removed optional strategy is not restored automatically.
- Close to tray, reopen, and use full Exit. Confirm `winws.exe`, `winws2.exe`, `zapret` and `GoodbyeDPI` are stopped and WinDivert is released.
- Reopen stable 1.2.1 and confirm shared settings and user-owned data are still usable.

Report the Windows version, installation type, selected engine, failed step, Event Log entry and relevant screenshot. Do not include private list contents in reports.

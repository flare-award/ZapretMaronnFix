# Native Zapret Control migration

This directory contains the in-progress native Windows client built with **C# / .NET 8 / WPF**.
It is developed alongside the released 1.2.1 application, not in place of it.

## Safety and compatibility contract

- The existing React, Node.js, PowerShell fallback, launcher, installer and release workflow remain intact while feature parity is incomplete.
- Native and legacy clients use the same `app/data/*.json`, `zapret/lists` and strategy files.
- JSON updates preserve properties unknown to the native client. This allows users to return to the legacy client without losing newer settings.
- Before the native client first uses shared data, it creates `app/data/native-migration-backup` containing settings, profiles, problem-fix state, events and user lists.
- Both clients use the existing `Local\ZapretControlSingleInstanceMutex`, so they cannot modify shared data concurrently.
- The native client never invokes `service_install`; strategies are launched directly through their BAT entry point.
- A full native-client exit stops `winws`, `winws2`, `zapret` and `GoodbyeDPI` so WinDivert is released.

## Current migration stage

The native shell, tray lifecycle, shared-settings compatibility, one-time migration backup, engine selection, strategy discovery and direct start/stop are implemented. Profiles, Game Filter, IPSet modes, UDP fake selection, all Zapret list editors and the Windows Hosts editor are native as well. Native tools cover diagnostics, TCP Timestamps, WinDivert conflict cleanup, Discord cache cleanup, folder access and the shared collapsible event log. Strategy testing is native too: it isolates checks from system proxy variables, supports cancellation and multiple selected strategies, writes the existing test-results format, enforces history retention and restores the strategy that was active before a test. The About page checks application and Flowseal releases through GitHub, scans installation integrity and restores only explicitly selected missing files. Writes are atomic, active profiles stay synchronized with filter changes, Hosts changes are backed up and the DNS cache is refreshed. Dark, light and system themes, six accent colors, three full-interface density levels and elevated Windows startup are handled natively and remain compatible with existing settings. Native configuration export/import uses the same `zapret-control-config` JSON format as the legacy client and transfers portable settings, profiles, filters, user lists, active fake binaries and safely named `custom - *.bat` strategies without replacing the local `zapretDir`. The native strategy editor can clone a compatible strategy, edit only its winws arguments, save it atomically for the selected engine, reject shell operators outside quoted values, and delete only `custom - *.bat` files; strategies are always launched directly rather than through `service_install`. Every successful Quality run now uploads a self-contained `ZapretControl-Native-Acceptance-win-x64` portable ZIP with no Node.js or WebView, its exact commit/run metadata, and `WINDOWS-ACCEPTANCE.md`; it remains separate from stable releases until that checklist passes on real Windows systems. A manual `Native preview` workflow provides the equivalent package after the workflow reaches the default branch.

The published installer must continue using the stable client until all disabled sections are implemented and migration validation succeeds on Windows.

## Build

```powershell
dotnet build native/ZapretControl.Native/ZapretControl.Native.csproj -c Release
```

For development from a nonstandard output directory, set `ZAPRET_CONTROL_ROOT` to the repository or installation root.

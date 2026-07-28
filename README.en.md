# WinUpdateGuard

[简体中文](README.md) | [English](README.en.md)

> Safe to pause. Easy to restore.

WinUpdateGuard is an open-source Windows 11 automatic update control tool. It provides two explicit operations: disable automatic updates, and re-enable automatic updates by restoring a saved recovery snapshot.

The project is built with C#, .NET 10, and WPF. It does not require an account, sign-in, paid module, or network service. The repository does not contain the original commercial EXE, Lenovo DLLs, payment integrations, or image assets from the original software.

> [!IMPORTANT]
> The current stable release is `1.0.0` and has been tested on a physical Windows 11 machine. The tool modifies Windows Update services, system directories, and file permissions. Read the operation and recovery instructions in full before using it.

## Documentation

- [Feature overview](#feature-overview)
- [Screenshots](#screenshots)
- [Quick start](#quick-start)
- [Disable Windows 11 automatic updates](#disable-windows-11-automatic-updates)
- [Enable Windows 11 automatic updates](#enable-windows-11-automatic-updates)
- [Troubleshooting](#troubleshooting)
- [Build and test](#build-and-test)
- [Pre-release checklist](#pre-release-checklist)

## Feature overview

- Performs a read-only check of Windows Update services, the download directory, recovery snapshots, and file permissions at startup;
- Saves service startup types, running states, directories, and complete security descriptors before disabling updates;
- Stops `wuauserv`, backs up `SoftwareDistribution\Download`, and blocks further use of the download directory;
- Only handles `MoUsoCoreWorker.exe` under trusted system paths;
- Attempts an automatic rollback from the recovery snapshot if an operation fails;
- Restores the original directory, owner, DACL, and service startup type when updates are enabled again;
- Detects and conservatively repairs `Downloadback` directories and Everyone deny rules left by older tools;
- Displays every execution step, warning, and error in the user interface.

## Screenshots

### Automatic updates disabled

![WinUpdateGuard with automatic updates disabled](docs/images/winupdateguard-disabled.png)

After the operation completes, the interface shows that automatic updates are disabled. The execution log lists the blocked state of the Download directory and MoUso file.

### Automatic updates enabled

![WinUpdateGuard with automatic updates enabled](docs/images/winupdateguard-enabled.png)

After recovery completes, the interface shows that automatic updates are enabled. The execution log lists service configuration restoration, recovery verification, and snapshot archival status.

### Windows Update blocked

![Windows Update page after automatic updates are disabled](docs/images/windows-update-blocked.png)

During physical-machine testing, the Windows Settings update page could no longer check for updates after automatic updates were disabled. Windows Update became available again after updates were re-enabled and recovery completed.

## Before you begin

1. This tool requires administrator privileges and displays a Windows UAC prompt at startup.
2. Disabling Windows Update can prevent the system from receiving security fixes promptly. Evaluate this risk before proceeding.
3. After updates have been disabled successfully, do not manually delete `%ProgramData%\WinUpdateGuard\state.json` or the backup directory next to the Windows Update download directory.
4. Deleting the WinUpdateGuard EXE does not restore Windows Update. Before removing the tool, use the interface to run "Enable Windows 11 automatic updates."
5. The current release is unsigned, so Windows SmartScreen may report an unknown publisher. Verify the SHA-256 first; do not disable system security features to bypass source verification.
6. Before first use, read the disable, enable, and troubleshooting procedures in full, and retain a valid recovery snapshot.

## Quick start

### 1. Download the release files

Download both files from the same version on the project's GitHub Releases page:

```text
WinUpdateGuard.exe
SHA256SUMS.txt
```

`WinUpdateGuard.exe` is a self-contained, single-file Windows x64 application. Normal use does not require a separate .NET Runtime installation.

### 2. Verify file integrity

Open PowerShell in the download directory and calculate the EXE SHA-256:

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\WinUpdateGuard.exe).Hash
```

Display the checksum provided by the publisher:

```powershell
Get-Content -LiteralPath .\SHA256SUMS.txt
```

The two SHA-256 values must match exactly. If they do not match, do not run the file. Download it again and verify that it came from the correct Release.

### 3. Start the application

Double-click `WinUpdateGuard.exe`, or run it from PowerShell:

```powershell
.\WinUpdateGuard.exe
```

After you approve the UAC prompt, the application performs a read-only check first. Starting the application alone does not automatically disable or enable updates.

### 4. Understand the status messages

| Interface status | Meaning | Recommended action |
| --- | --- | --- |
| Automatic updates enabled | No blocking rule managed by this tool was detected | You may run the disable operation |
| Automatic updates disabled | A valid snapshot and complete blocking state were found | Click enable when recovery is needed |
| Automatic updates disabled - legacy state | Legacy deny rules were detected without a reliable snapshot | Click enable to perform a conservative repair, then review all warnings |
| Update configuration incomplete | Only some service, directory, or ACL blocks were detected | Run enable first, then detect the state again |
| Update state unknown | Service or file permissions could not be read reliably | Do not repeat operations; review the execution log first |

"Automatic updates enabled" means that no blocking rules managed by WinUpdateGuard were detected. It does not guarantee that `wuauserv` is Running at the time of the check. Windows may stop or start that service on demand.

## Disable Windows 11 automatic updates

1. Start the application and wait for state detection to finish.
2. Confirm that the interface does not show "Update configuration incomplete" or "Update state unknown."
3. Click "Disable Windows 11 automatic updates."
4. Wait for the operation to finish. Do not force-close the application or restart the computer during the operation.
5. Review the execution log and confirm that the final result is "Operation completed."
6. Click "Detect again" and confirm that the status shows automatic updates are disabled.

During the disable operation, the application performs these steps:

1. Saves the startup type and running state of `wuauserv` and `TrustedInstaller`;
2. Saves the security descriptors of the Download directory and MoUso file;
3. Writes the recovery snapshot atomically;
4. Stops the Windows Update service;
5. Moves the original Download directory to a tool-specific backup directory;
6. Creates a controlled Download blocking directory;
7. Stops `MoUsoCoreWorker.exe` only after validating its path;
8. Adds explicit Everyone deny rules;
9. Verifies that service and file blocking actually took effect.

If an error occurs after step 3, the application attempts to roll the system back using the saved snapshot and retains the failed snapshot for troubleshooting.

## Enable Windows 11 automatic updates

1. Start the application and wait for state detection to finish.
2. Click "Enable Windows 11 automatic updates."
3. Wait for directory, permission, and service recovery to complete.
4. Review all warnings or failures in the execution log.
5. Click "Detect again" and confirm that no Download or MoUso deny rules remain.

During the enable operation, the application performs these steps:

1. Reads and marks the active recovery snapshot;
2. Temporarily stops `wuauserv` to prevent files from being used during recovery;
3. Removes deny rules added by this tool;
4. Restores the saved MoUso owner and complete SDDL;
5. Deletes the verified blocking directory and moves the backup Download directory back to its original location;
6. Restores the service startup type and starts Windows Update;
7. Verifies the recovery result;
8. Moves the completed snapshot to the `history` directory.

## Remove the application

WinUpdateGuard is a single-file application and does not require an installer. Complete these checks before deleting it:

1. Run "Enable Windows 11 automatic updates" in the interface;
2. Click "Detect again" and confirm that there is no active snapshot or controlled blocking state;
3. Confirm that the Windows Update download directory has been restored;
4. Delete `WinUpdateGuard.exe` only after the preceding checks pass.

If the enable operation fails, do not delete the EXE, state snapshot, or backup directory first. Preserve the state and follow the troubleshooting section.

## Recovery snapshots

The active snapshot is stored at:

```text
%ProgramData%\WinUpdateGuard\state.json
```

The "Open state directory" action in the interface opens this location. The snapshot contains the information required to restore service startup types, the Download directory, and file security descriptors.

The tool attempts to restrict the state directory ACL so that only `SYSTEM` and `Administrators` can modify it. If the ACL cannot be restricted, the execution log shows an explicit warning and the directory permissions should be verified before release. After a successful enable operation, the active snapshot is moved to:

```text
%ProgramData%\WinUpdateGuard\history\
```

If an early development snapshot exists at `%ProgramData%\Win11UpdateTool\state.json`, the application migrates and archives it when recovery is actually performed. `Download.win-update-tool.backup` continues to be recognized as a legacy backup name.

## Legacy tool state

If no WinUpdateGuard snapshot exists but any of the following states is detected, the application marks it as a legacy state:

- `SoftwareDistribution\Downloadback` exists;
- The Download directory contains an Everyone deny rule;
- `MoUsoCoreWorker.exe` contains an Everyone deny rule.

After you click enable, the application removes only deny rules that it can identify and restores `Downloadback` only when conditions are safe. Older tools did not save the original SDDL, so WinUpdateGuard cannot reconstruct an unknown historical owner or permission set. The final result displays an explicit warning when full restoration cannot be proven.

## Troubleshooting

### "An unfinished state snapshot exists"

Do not repeat the disable operation. Click "Enable Windows 11 automatic updates" first so that the application can restore the system from the existing snapshot.

### "Update configuration incomplete"

The service, Download directory, backup directory, or MoUso permissions were only partially restored. Run the enable operation first, then click "Detect again." If the problem remains, preserve the state snapshot and complete execution log.

### A backup directory already exists

The application stops to avoid overwriting existing data. Do not directly delete these directories; first determine which operation created them:

```text
Downloadback
Download.win-update-tool.backup
Download.win-update-guard.backup
```

If multiple backup directories exist, the application does not guess which one should be restored. Manual inspection is required.

### Service start or stop timeout

Windows Update may be performing work or another system component may be using it. Do not click the operation button repeatedly. Record the error, wait for the system task to finish, or restart the computer and run "Detect again" first.

### ACL, owner, or security descriptor operation failed

Confirm that the application is running with administrator privileges. Do not manually delete the state snapshot, Download directory, or backup directory. If enabling updates still fails, preserve the error code and follow [SECURITY.md](SECURITY.md) to remove personal information before reporting the problem.

### Windows SmartScreen reports an unknown publisher

The current stable release is unsigned. Download it from the project's Release page and verify its SHA-256. When code-signing capability becomes available, stable EXEs should be signed with the project's own certificate. Disabling SmartScreen is not a recommended solution.

## What the project does not do

- It does not connect to remote servers or upload telemetry, state snapshots, or device information;
- It does not contain accounts, sign-in, license keys, payments, invoices, or advertising modules;
- It does not accept commands, paths, or scripts from the network;
- It does not modify registry policies or scheduled tasks;
- It does not permanently grant Everyone or standard Users full control over the UUS directory;
- It does not guess original permissions when no snapshot or identifiable legacy state exists.

## Project structure

```text
src/
  WinUpdateGuard.App/       WPF interface and administrator manifest
  WinUpdateGuard.Core/      State models, operation interfaces, and state evaluation
  WinUpdateGuard.Windows/   Service, SDDL, directory, and update operations
tests/
  WinUpdateGuard.Tests/             Pure logic checks without a third-party test framework
  WinUpdateGuard.ReadOnlyChecks/    Read-only Windows integration checks
docs/
  architecture.md           Architecture, transaction, and recovery design
build.ps1                   Restore, build, test, and publish script
test-readonly.ps1           Local read-only check entry point
```

See the [architecture document](docs/architecture.md) for the detailed design.

## Development environment

- Windows 11 x64
- .NET 10 SDK
- PowerShell 5.1 or later

The repository uses `global.json` to pin the SDK feature band. If no system-wide SDK is installed, the SDK can be placed in `%USERPROFILE%\.dotnet`; the build script checks that location first.

## Build and test

Run this command from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

The script runs these steps in order:

1. `dotnet restore`;
2. Release build;
3. Pure logic checks in `WinUpdateGuard.Tests`.

Run the integration checks that only read local services, directories, and security descriptors:

```powershell
powershell -ExecutionPolicy Bypass -File .\test-readonly.ps1
```

The read-only checks do not disable or enable updates. Review their output before using the application.

## Create release files

Run a self-contained Windows x64 publish:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Publish
```

Output files:

```text
artifacts\win-x64\WinUpdateGuard.exe
artifacts\win-x64\SHA256SUMS.txt
```

`artifacts/`, `bin/`, and `obj/` are not included in the source repository. If `WinUpdateGuard.exe` exceeds GitHub's normal per-file repository limit, upload it together with `SHA256SUMS.txt` as GitHub Release assets.

## Pre-release checklist

- Verify the read-only checks on the target Windows 11 build;
- Fully test disable, repeated detection, enable, and failure rollback on a physical Windows 11 machine;
- Verify conservative recovery of legacy `Downloadback` and Everyone deny rules;
- Confirm that the repository does not contain `%ProgramData%\WinUpdateGuard` state files;
- Regenerate and verify `SHA256SUMS.txt`;
- Sign the stable EXE with the project's own code-signing certificate;
- Confirm that the version, Release tag, EXE file version, and documentation match.

## Contributing

Changes should keep system operations inspectable and recoverable, and should include automated tests that do not modify the system whenever possible. Changes involving new services, directories, ACLs, registry entries, or scheduled tasks must also provide a state snapshot design, a recovery path, and Windows 11 physical-machine validation records.

Follow [SECURITY.md](SECURITY.md) when reporting security issues. Do not paste exploit details, state snapshots, or unredacted local paths into public Issues.

## License

This project is licensed under the [MIT License](LICENSE). Before publishing, confirm that you have the right to distribute all source code and documentation in the repository under the MIT terms.

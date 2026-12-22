# DeskControl

A compact Windows 11 taskbar and tray utility for workstation audio, local video checks and peripherals. Runs as the current user. No account, server or administrator access is required.

## Run

Download the win-x64 ZIP from [Releases](https://github.com/dineshkorukonda/DeskControl/releases). Extract **all** files to a permanent folder and run **DeskControl.exe**. Windows 11 22H2 or newer on x64 is the target. The runtime is included. The executable is unsigned.

- Open DeskControl from Start. Click the taskbar button to restore the control panel after minimizing it. Closing the panel keeps the app running. For a permanent shortcut, right-click its taskbar button and choose **Pin to taskbar**. Right-click the tray icon for profiles, Settings, refresh or Exit.
- Running the executable again opens the existing panel. Use `DeskControl.exe --tray` for a quiet launch or `DeskControl.exe --exit` to stop it. Optional sign-in launch uses tray mode.
- Expand the current output or microphone and select an active device to change the Windows console, multimedia and communications defaults. Applications can keep their own routes. Use the speaker or mic button to mute and the slider to adjust level.
- For Echo Dot, open Bluetooth settings from the panel, connect the speaker in Windows, then choose its active endpoint or apply Work. If the device has a custom name, assign its endpoint in Settings once.
- **Test Mic** opens a temporary shared input stream and reads the peak meter. No audio is saved. Stop Test or dismiss the panel to release it.
- Expand Camera and explicitly start a preview. The larger window has its own stop control. Close the preview when finished. Grant desktop camera access in Windows if needed. No footage is saved or transmitted.
- Expand a peripheral for details. Settings manages device names, visibility, pins, themes, sign-in launch, shortcuts, profiles, battery thresholds and refresh intervals. A connected USB receiver only confirms receiver presence.

## Profiles

| Preset | Output | Input | Local camera |
| --- | --- | --- | --- |
| Work | Echo Dot | Logitech webcam | Logitech webcam |
| Meeting | EarPods | EarPods, then webcam | Logitech webcam |
| Laptop | Internal speakers | Microphone array | Built-in |

The presets use name and enclosure hints until you assign a specific ID. An unavailable assignment leaves that part unchanged and reports the problem. A volume preset runs only after a successful output selection. Custom profiles leave unassigned parts alone. Shortcuts are optional, for example Ctrl+Alt+W. Camera assignments affect the next local preview only.

Settings live in `%LOCALAPPDATA%\DeskControl\settings.json`. Invalid JSON is moved to `settings.json.invalid`. Fatal errors are logged to `last-error.log` in that directory. Diagnostics can include local device names. Review them before sharing. To uninstall, disable sign-in launch, choose Exit and remove the extracted directory. Remove the settings directory separately if desired.

## Build and test

Install the .NET 10 SDK on Windows 11 and run PowerShell from the repository root.

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
dotnet run --project DeskControl -- --open
.\package.ps1
```

Packaging creates a self-contained win-x64 directory, ZIP and SHA-256 checksum under `artifacts`. Use a fresh PowerShell session for the optional hardware checks below. The scan requires stable devices. The route test briefly changes live defaults and attempts to restore each role. Run it outside calls with two or more active outputs and microphones.

```powershell
$env:DESKCONTROL_SCAN_TEST = "1"
dotnet test -c Release --filter FullyQualifiedName~ReadOnlyHardwareScan
$env:DESKCONTROL_SWITCH_TEST = "1"
dotnet test -c Release --filter FullyQualifiedName~EnumerateAndRoundTrip
```

See [limitations](LIMITATIONS.md), [architecture](ARCHITECTURE.md) and [verification](VERIFICATION.md) in the source repository. Distributed under the [MIT license](LICENSE).

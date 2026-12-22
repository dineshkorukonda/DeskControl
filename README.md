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

## Independent monitor workspaces

Open **Settings → Workspaces** and enable DeskSpaces. It starts off so installing the app leaves your windows in place. The primary display starts with Reference and Communication. The second gets Development, Testing and Utilities. These names follow monitor identity after setup.

Press **Ctrl+Alt+Space** or right-click the tray icon and choose **Workspace Overview**. Drag a window to another workspace or display. Pin it to keep it on that monitor across all its workspaces. Click a workspace to switch and dismiss the overview. Click a window card to restore that specific window and request focus. Escape dismisses the overview. Closing a workspace moves its windows into the remaining active workspace.

DeskSpaces works inside the current Windows desktop. If you have several desktops in Win+Tab, open the overview on the one containing your apps. The same workspace names are shared across native desktops. Empty spaces start blank. For example, drag a browser window from Development to Testing, then click Testing to bring it back. You can also switch to an empty space and open a new window there.

| Action | Default shortcut |
| --- | --- |
| Previous or next on the display under the pointer | Ctrl+Alt+Left or Right |
| Jump on that display | Ctrl+Alt+1 through 9 |
| Create or close | Ctrl+Alt+D or Ctrl+Alt+F4 |
| Move the focused window within its own display | Ctrl+Alt+Shift+Left or Right |
| Restore managed windows and disable DeskSpaces | Ctrl+Alt+Shift+R |

In X-Mouse Button Control, choose **Simulated Keys** for buttons 4 and 5. Enter `{CTRL}{ALT}{LEFT}` and `{CTRL}{ALT}{RIGHT}`, sent once on press. Keep native mouse handling off when using these mappings. For direct side buttons, enable native handling in shortcut settings and choose whether to retain Back and Forward. Resolve any reported key conflicts there. Windows desktop shortcuts remain available.

Rules apply to newly discovered windows. Use a title fragment to distinguish two windows of the same application, or drag individual windows manually. The first matching rule with an available destination wins. Matching ignores case and requires every populated field.

**Recovery** — DeskSpaces minimizes inactive windows. You can still select them on the Windows taskbar. Use **Restore All Windows** from the tray if needed. Normal exit restores managed windows. After a crash, reopen DeskControl to run recovery. Return to the relevant Windows desktop and retry Restore All for any unavailable windows.

## Taskbar appearance

Open **Settings → Taskbar Appearance**. Select **Transparent** for a clear background on every taskbar, **Translucent** for a tint with adjustable opacity, **Blur** for adjustable softness, or **Solid** for an opaque color. The change is saved immediately. **Default**, **Reset Stock**, switching off DeskStyle and exiting DeskControl restore the Windows appearance. Reset also clears the saved style.

The Windows x64 package includes the unmodified [TranslucentTB 2026.4 portable release](https://github.com/TranslucentTB/TranslucentTB/releases/tag/2026.4), its source and GPLv3 license. DeskControl starts one copy while styling is active. It has no separate startup entry or visible tray icon. Exit any independently running copy first. The helper uses Explorer extensions to change XAML backgrounds. Windows updates can affect compatibility. Acrylic is unavailable in this version.

## Profiles

| Preset | Output | Input | Local camera |
| --- | --- | --- | --- |
| Work | Wired EarPods when connected, otherwise Echo Dot | Unchanged | Unchanged |
| Meeting | Wired EarPods only | EarPods microphone | Logitech webcam when connected |
| Laptop | Internal speakers | Microphone array | Built-in |

Choose Work once to listen on the Echo Dot. Plugging in EarPods while automatic Work is active moves playback to them. Removing them does not force the speaker on. Click Work again to select the Echo Dot.

Meeting requires both EarPods audio endpoints before it changes anything. If unavailable, the current Windows output can still be a speaker. Check the warning before joining a call. You can connect the Logitech webcam before or after selecting Meeting. Only the local preview preference changes. Preview always requires an explicit start.

The active mode indicator is session-only. A change away from its audio routes clears it. Windows and calling apps can reroute playback on unplug before DeskControl receives an event. DeskControl warns if the Meeting route changes. It cannot guarantee silence on device loss.

Automatic matching uses product names and camera enclosure hints. Explicit assignments use Windows IDs. Meeting rejects assignments other than EarPods for audio. Leave Work output automatic for switching on plug-in. Shortcuts and volume presets are optional. Unassigned custom profile devices stay unchanged.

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

Packaging creates a self-contained win-x64 directory, ZIP and SHA-256 checksum under `artifacts`. Packaging fetches pinned TranslucentTB archives from GitHub on the first build and verifies their checksums. For a development build, run `.\tools\PrepareDeskStyle.ps1 -OutputFolder .\DeskControl\bin\Release\net10.0-windows10.0.22621.0` after building to enable custom effects. No downloads occur at runtime.

Use a fresh PowerShell session for the optional hardware checks below. The scan requires stable devices. The route test briefly changes live defaults and attempts to restore each role. Run it outside calls with two or more active outputs and microphones.

```powershell
$env:DESKCONTROL_SCAN_TEST = "1"
dotnet test -c Release --filter FullyQualifiedName~ReadOnlyHardwareScan
$env:DESKCONTROL_SWITCH_TEST = "1"
dotnet test -c Release --filter FullyQualifiedName~EnumerateAndRoundTrip
```

See [limitations](LIMITATIONS.md), [architecture](ARCHITECTURE.md) and [verification](VERIFICATION.md) in the source repository. Distributed under the [MIT license](LICENSE).

# DeskControl

Manage speakers, microphones, camera previews and connected devices from the Windows 11 notification area. DeskControl is a native C# and WPF app that runs as a standard user and keeps settings on your PC.

[Download for Windows x64](https://github.com/dineshkorukonda/DeskControl/releases/latest) · [Build from source](#build-from-source) · [Contribute](CONTRIBUTING.md) · [Report a bug](https://github.com/dineshkorukonda/DeskControl/issues/new/choose)

<img align="right" src="docs/panel.png" width="325" alt="DeskControl tray panel showing profiles, speaker and microphone levels, camera and connected peripherals with sample devices">

## What you can do

- **Audio** — Switch Windows playback and recording defaults, adjust volume or input gain, mute devices and check microphone levels.
- **Camera** — Check framing in a mirrored or larger local preview. The camera starts only when you request it.
- **Devices** — Inspect USB, Bluetooth, displays and Ethernet. Rename, hide or pin devices and get low-battery alerts when supported.
- **System** — Monitor CPU, memory, system drive space, network throughput, battery, uptime and top consuming apps while the panel is open.
- **Profiles** — Save device assignments, volume levels and optional keyboard shortcuts.
- **Taskbar** — Choose a transparent, tinted, blurred or solid native Windows taskbar on compatible builds.

<br clear="right">

## Install

Use Windows 11 22H2 or newer on x64. The portable ZIP includes the .NET runtime. The executable is unsigned.

1. Download the `win-x64.zip` asset from the [latest release](https://github.com/dineshkorukonda/DeskControl/releases/latest). GitHub's automatic source archives contain code only.
2. Extract **all files** to a permanent folder and run `DeskControl.exe`.
3. Click the tray icon to open the panel. Press Escape or click outside to dismiss it. Right-click the icon for profiles, Settings, refresh or Exit.

To start quietly at sign-in, enable **Settings → General → Launch DeskControl on Windows startup**. The app stays in the tray without a taskbar button.

<details>
<summary>Verify the download, upgrade or uninstall</summary>

Download the matching `.zip.sha256` file into the same folder as the ZIP. In PowerShell, replace the example version with the one you downloaded.

```powershell
$zip = 'DeskControl-0.6.1-win-x64.zip'
$expected = (Get-Content "$zip.sha256" -Raw).Split(' ')[0]
(Get-FileHash $zip -Algorithm SHA256).Hash -eq $expected
```

The result should be `True`. See [Security](SECURITY.md) for what the check covers.

**Upgrade** — Exit the running copy, extract the new version into a clean folder and launch it once to refresh the sign-in path. Your preferences live outside the installation folder.

**Uninstall** — Turn off sign-in launch, choose Exit and remove the extracted folder. To delete preferences and cached helper files too, remove `%LOCALAPPDATA%\DeskControl`.

</details>

## Configure your workstation

Choose an active speaker or microphone to update the Windows console, multimedia and communications defaults. Apps with their own routing may ignore those changes. For Bluetooth audio, connect the device in Windows first. DeskControl provides a shortcut to Bluetooth settings.

### Profiles

Create a custom profile in **Settings → Profiles** for your hardware. Explicit assignments use Windows endpoint and camera IDs. Unassigned devices in custom profiles stay unchanged.

The built-in presets use specific product names and English device hints.

| Preset | Output | Microphone | Local preview preference |
| --- | --- | --- | --- |
| Work | Wired EarPods when connected, otherwise Echo Dot | Unchanged | Unchanged |
| Meeting | Wired EarPods only | EarPods only | Logitech webcam when connected |
| Laptop | Internal speakers | Microphone array | Built-in camera |

With automatic Work active, plugging in EarPods moves playback to them. Removing them does not force the speaker on. Select Work again to choose the Echo Dot.

Meeting requires both EarPods audio endpoints. If they are missing, the current Windows output may still be a speaker. Check the route before joining a call and after unplugging a device. Camera preferences apply only to DeskControl previews.

### Taskbar appearance

Open **Settings → Taskbar Appearance**. Custom effects apply to all compatible Windows 11 XAML taskbars. **Reset Stock** restores the Windows appearance. Exiting DeskControl also restores it.

The portable release includes [TranslucentTB](https://github.com/TranslucentTB/TranslucentTB/releases/tag/2026.4) as a separate helper. It runs only while custom styling is active. Exit other copies first. Windows updates and missing runtime dependencies can affect compatibility. See [known limitations](LIMITATIONS.md) and [implementation notes](DeskControl/Style/README.md).

## Privacy and local data

**Test Mic** opens a temporary input stream for the level meter. The camera preview is off by default. Closing the relevant window stops its media session. DeskControl does not record, save or transmit microphone audio or camera footage.

Device preferences and module settings live in `%LOCALAPPDATA%\DeskControl\settings.json` and `modules.json`. Diagnostics and `last-error.log` can include local device names or paths. Redact them before sharing.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows 11. Exit any installed copy before running a development build. Both use the same local preferences and sign-in entry.

```powershell
git clone https://github.com/dineshkorukonda/DeskControl.git
cd DeskControl
dotnet restore DeskControl.slnx
dotnet build DeskControl.slnx -c Release --no-restore
dotnet test DeskControl.slnx -c Release --no-build --filter "Category!=Hardware"
dotnet run --project DeskControl -c Release --no-build -- --open
```

Use `--tray` for a quiet launch or `--exit` to stop the running instance. Run `.\package.ps1` to build the complete portable ZIP and checksum under `artifacts`. A regular development build omits the optional styling helper. See [Contributing](CONTRIBUTING.md) for setup and hardware test instructions.

[Architecture](ARCHITECTURE.md) · [Hardware verification](VERIFICATION.md) · [Limitations](LIMITATIONS.md) · [Security](SECURITY.md)

## License

DeskControl is distributed under the [MIT license](LICENSE). Third-party software retains its own licenses. The portable package includes the unmodified TranslucentTB 2026.4 helper, its GPLv3 license and matching source archive. See [third-party notices](THIRD-PARTY-NOTICES.txt).

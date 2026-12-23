# Known limitations

## Taskbar appearance

- DeskStyle applies one appearance to all Windows 11 XAML taskbars. Acrylic rendered like clear on build 26300.10253 and is disabled. Per-monitor effects and independent taskbar themes are unavailable. The Windows transparency preference remains system-wide.
- Custom styling requires the bundled TranslucentTB x64 archive, Microsoft.UI.Xaml.2.8 (8.2501.31001.0 or newer) and Microsoft.VCLibs.140.00 (14.0.33519.0 or newer). Its Explorer integration can be affected by Windows updates or other shell customization tools. While running it registers Ctrl+Alt+Shift+F1 for its internal refresh. If another copy is running, exit it and toggle DeskStyle off and on.

## Core

- Windows does not publish a general desktop API for changing default audio endpoints. The isolated policy COM setter may change in a future Windows build. Use Windows Sound settings on failure. Rollback is best effort. A program with a fixed device choice can ignore Windows defaults.
- Endpoint availability comes from Core Audio. Volume, gain and peak metering depend on the driver. Bluetooth audio may appear several seconds after pairing or connecting.
- Connect / Echo opens Windows Bluetooth settings. DeskControl does not force A2DP or arbitrary Bluetooth profiles to connect or disconnect. A paired device is not necessarily connected. There is no direct connection progress or timeout indicator for operations performed in Settings.
- The USB receiver tested as 2.4G Mouse supplied no Windows battery property, standard HID battery usage or feature report. Battery unavailable is intentional. Cached charge from a disconnected Bluetooth mouse is not used. Proprietary receiver protocols are unsupported. A battery percentage represents charge, not health.
- USB peripherals are grouped by physical container where Windows supplies one. A move between ports, driver change or re-pair can change IDs. Disconnected USB devices generally disappear from live inventory. Some internal devices can appear as USB. Generic USB interfaces without a recognized device role may be omitted.
- Automatic presets use English product hints. Use explicit device assignments for localized, renamed or ambiguous endpoints. The camera preference is local and does not change Teams, Zoom, Meet or Windows defaults.
- Camera enumeration cannot guarantee that privacy policy or another application will permit access. Preview requires a compatible color stream. Shared read-only mode can fail on exclusive drivers. The panel and larger window share one preview session.
- The portable archive is unsigned and includes the desktop runtime. Keep its files together. When upgrading from 0.1.0 with sign-in launch enabled, run the new executable once to update the startup command before the next sign-in. Re-enable sign-in launch if the executable is moved. Settings are per Windows user.

## System card

- CPU load counts processor time, so it can read lower than Task Manager, which adjusts for clock speed. PCs with more than 64 logical processors may report only part of the load.
- Network speed covers adapters with a default gateway. A direct cable link between two PCs is not counted. CPU temperature and fan speed are not shown because they usually need a driver or administrator rights.

# Verification for 0.7.0

- One live reading of the System sampler on Windows 11 closely matched Windows' own values for memory used, system disk free space and battery, and listed the same top three processes by memory. The final build then hid Memory Compression from the app lists. CPU and network values were not compared with another tool.
- In the installed app, Windows UI Automation read the collapsed System header twice, two seconds apart, and saw the CPU value change. The expanded card was inspected only in dark and light renders with sample data.
- Panel tests use a fake monitor to check that sampling starts only when the panel is shown and stops on dismissal, minimize and when Core is disabled. The opt-in hardware tests were not run.

# Verification for 0.6.1

- Windows UI Automation invoked the visible notification icon to open and dismiss the panel. The panel and Settings had an owner and no WS_EX_APPWINDOW flag. Repeated tray toggles, minimize and close left no visible DeskControl windows. Settings and module preference file hashes were unchanged.
- The panel test uses mock media, verifies all three windows opt out of taskbar buttons and checks that closing releases the panel, preserves expanded sections and does not resume a camera session. The preview minimize test waits for queued teardown.
- For a reproducible comparison, start with --tray, measure Windows Process Working Set - Private after nine seconds, open the panel once, close it and measure again after ten seconds. Measure the transparency helper separately. WPF and UI Automation can retain shared runtime pages after first use.

# Verification for 0.6.0

- Simulated side buttons 5 and 4 through the restored mouse profile. Windows switched the two displays together to Desktop 2 and back to Desktop 1. No physical button press was tested.
- Automated tests exercise settings migration, delayed Explorer availability, taskbar reset and the remaining settings controls. No Windows reboot or sign-out was performed.

# Verification for 0.5.0

- Windows 11 build 26300.10253, 1920×1080 landscape and 1080×1920 portrait. Sampled five background pixels per taskbar through Windows screen capture. Both stock samples were uniformly #1C1C1C. Clear showed distinct wallpaper pixels on each monitor. Solid matched #2D4D82 on both. Tint and blur produced distinct samples. Acrylic matched clear even with two different high-opacity tints, so it remains disabled.
- Used Windows UI Automation to select effects in DeskControl settings. The opacity slider changed the measured color on both monitors and persisted 30 percent. Reset stopped the helper and restored the stock samples.
- A separate test host exercised the production adapter, including abnormal host termination without disposal. Windows terminated the child and both taskbars returned to their original samples. Explorer stayed responsive with the same process ID. No live Explorer restart, Windows upgrade or dock removal was performed.

# Verification for 0.3.0

- Release tests with DESKCONTROL_SCAN_TEST enabled passed 21 tests. The live audio switching test was excluded to preserve current Windows routes.
- Read-only resolution on the connected workstation selected Echo Dot for Work and the Realtek speakers, Intel microphone array and built-in webcam for Laptop. Meeting declined activation with the EarPods unplugged.
- Simulated tests covered a wired focus session, microphone and output validation, optional camera availability, communication-role changes and rollback across Windows playback and recording roles. Actual EarPods insertion and live webcam preview were not tested in this release.

# Verification for 0.2.0

- Release build and analyzer checks completed with zero warnings and errors. The packaging run with live scan enabled passed 13 tests and skipped the opt-in audio switching test.
- The WPF test checks opaque black resources in all three windows, expandable audio and peripheral lists, the volume target when the default is hidden, taskbar visibility, close and restore behavior, and mock media cleanup when minimizing either preview window.
- Verified the archive checksum before installation. After startup, the installed window had the Windows APPWINDOW extended style, no owner, and a 416 by 504 pixel frame on the laptop display. Native WM_CLOSE minimized it. SC_RESTORE returned the same window to its previous dimensions. A repeat launch kept the same process. These checks simulated Windows messages. They did not click a physical taskbar button or activate the webcam.
- Memory and CPU figures below apply to 0.1.0 only.

# Verification for 0.1.0

Test machine running Windows 11 build 26300, x64, SDK 10.0.405, .NET desktop runtime 10.0.16. Results are observations on this workstation.

## Completed

- `dotnet build -c Release` succeeded without warnings or errors. `dotnet format analyzers DeskControl.slnx --verify-no-changes --no-restore --severity warn` exited 0.
- `$env:DESKCONTROL_SCAN_TEST=1; .\package.ps1` passed 13 tests, failed zero and skipped the opt-in live route change. Tests cover partial role rollback, missing hardware, ID selection, profile persistence, damaged JSON, alert suppression, invalid camera ID, WPF construction and mock media release.
- An earlier live route round trip with the dock attached saw four render and three capture endpoints. It changed EarPods playback to the Acer EK220Q E3 and EarPods recording to the laptop microphone array. It verified all three roles in both directions and restored the original defaults. This test checks system routing, not audible playback or recorded sound.
- Earlier enumeration found both webcams and 15 grouped peripherals with the dock attached. The later Release scan found one built-in camera and eight groups after the external devices disappeared. Two consecutive scans returned stable, unique IDs. Windows PnP independently confirmed the external devices were absent. This does not establish hotplug latency.
- The receiver investigation found no standard battery data. See [details](DeskControl/Discovery/README.md).
- Verified the ZIP SHA-256, extracted to a separate directory and started its executable. A second launch opened the original instance. Window enumeration found one 420 by 936 pixel flyout on the laptop display. Sending WM_CLOSE hid the panel and left the process alive. Another launch reopened it. The exit command terminated the original process with exit code 0.
- Inspected a rendered dark WPF panel using mock devices and verified the corrected label contrast.

## Idle sample

Measured process working set six times, five seconds apart. CPU is the change in Windows process CPU time across the sample. Private memory is the final private byte count. Both samples used a self-contained Release build with no preview or microphone test.

| State | Mean working set | Private memory | CPU time |
| --- | ---: | ---: | ---: |
| Before first opening, earlier release candidate | 144.9 MiB | 85.8 MiB | 0 s in 30.16 s |
| After dismissal, final extracted archive | 216.7 MiB | 133.5 MiB | 0 s in 30.17 s |

Working set includes shared runtime pages. These are brief samples below the configured refresh interval. Zero measured CPU time is subject to counter resolution. Opening the panel loads WPF resources that remain resident after dismissal.

## Remaining hardware checks

Camera and microphone were not activated for these tests. Verify first frame, actual image quality, mirror, device-busy and privacy-denied paths, camera LED shutdown and microphone peak response manually. Also pending are a live Echo connection, supported BLE and HID battery readings, physical tray clicks, outside-click dismissal, sign-in launch, real global shortcuts, mixed-DPI placement, timed hotplug and sleep/resume.

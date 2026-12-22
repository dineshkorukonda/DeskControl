# Verification for 0.5.0

- Windows 11 build 26300.10253, 1920×1080 landscape and 1080×1920 portrait. Sampled five background pixels per taskbar through Windows screen capture. Both stock samples were uniformly #1C1C1C. Clear showed distinct wallpaper pixels on each monitor. Solid matched #2D4D82 on both. Tint and blur produced distinct samples. Acrylic matched clear even with two different high-opacity tints, so it remains disabled.
- Used Windows UI Automation to select effects in DeskControl settings. The opacity slider changed the measured color on both monitors and persisted 30 percent. Reset stopped the helper and restored the stock samples.
- A separate test host exercised the production adapter, including abnormal host termination without disposal. Windows terminated the child and both taskbars returned to their original samples. Explorer stayed responsive with the same process ID. No live Explorer restart, Windows upgrade or dock removal was performed.

# Verification for 0.4.1

- On the two-display Windows 11 workstation, the previous release could bring back an overview on another native desktop. Clicking a card selected the workspace without requesting focus for that card. The updated overview closes on selection and checks the chosen window's identity before restoring it.
- Windows input and UI Automation checks exercised opening the overview, clicking Testing, restoring a named test window and verifying its foreground handle, and dragging it between workspaces and physical monitors. The maximized Edge window returned to its original state. A shortcut test with the overview open also passed. A repeat was interrupted by a native desktop change. Recovery was checked afterward.
- All nine settings sections were selected through Windows UI Automation. Read-only hardware scans detected the Echo Dot, laptop audio, one camera, the receiver and both external displays. The disconnected EarPods prevented Meeting activation. The receiver supplied no battery percentage. Both taskbars reported XAML with Windows transparency on. Custom effects remain unavailable.
- Automated coverage includes a WPF card click with an intervening refresh, denied focus, user-minimized windows, fallback focus, crash recovery and display changes. Live audio rerouting, camera and microphone capture, physical mouse buttons, dock removal, suspend and Explorer restart were excluded.

# Verification for 0.4.0

- Windows 11 build 26300.10253. The Release suite with DESKCONTROL_SCAN_TEST enabled passed 40 tests. Live audio route switching was skipped to preserve the current defaults.
- `dotnet run --project tools/SpacesHarness -c Release` exercised disposable windows on two physical displays, including 12 rapid switches, a cross-display move, maximized and user-minimized states, forced controller termination and restart recovery. Access was restricted to the test windows.
- Simulated tests cover dock changes, unavailable windows, assignment and pin behavior, rule matching, shortcut conflicts, settings initialization and recovery retry. Both actual taskbars exposed XAML content bridges. The compatibility check was read-only.
- Physical side buttons, real dock removal, sleep and resume, mixed scaling, Explorer restart, live notification behavior, physical camera preview, real application taskbar and Alt+Tab interactions and native snap groups were not verified in this release.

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

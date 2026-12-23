# Architecture

## Core and taskbar appearance

The WPF host coordinates Core and DeskStyle. The core switch and taskbar preferences are saved atomically in `%LOCALAPPDATA%\DeskControl\modules.json`. On upgrade, the app imports just these options once. Device preferences and sign-in launch are stored in `settings.json`.

A per-user Run entry starts DeskControl with `--tray` when sign-in launch is enabled. A bounded startup timer retries taskbar detection for up to 45 seconds if Explorer starts late. Device initialization proceeds independently.

IBarService isolates the Explorer probe and optional PortableStyle adapter. The app verifies the packaged archive before extracting the official TranslucentTB program to its own local data folder. The adapter writes the helper's portable JSON settings and manages only its own child process. The helper implements Explorer integration, taskbar discovery, event handling and restoration. Normal shutdown sends a close request to the verified child window. A Windows job object ties the helper lifetime to DeskControl. No second startup entry is created.

The executable runs one STA dispatcher per Windows session. A named mutex prevents duplicate instances. Two named event handles let a second invocation request Open or Exit. The per-monitor-v2 manifest requests ordinary user privileges.

## Ownership

- Program creates the dispatcher, Desk, Shell and shortcut registration. Exit disposes the tray before shutting down the dispatcher. Shortcuts owns a message-only HWND, uses RegisterHotKey with no repeat, and updates the current user Run entry.
- Shell owns the native notification icon, right-click menu and WPF windows. A normal launch opens the tray panel. The optional sign-in launch defers window creation until first use. Windows bind to the IDesk state and actions. Dismissal stops media and releases the panel. The shortcut message window exists only when profile shortcuts are configured.
- Desk is the presentation model. Audio notifications are coalesced on the UI dispatcher. Device watchers, network changes, resume and periodic fallback schedule a serialized scan. One pending refresh is retained if a scan is already running. Battery warnings are suppressed until charge recovers or charging starts.
- Store writes JSON to a sibling temporary file and moves it over the previous settings. Explicit profile selections use Windows IDs. Preset numbers keep auto-selection independent of profile name and order. The profile runner validates the required devices first. Paired playback and microphone changes share one rollback stack. Meeting monitors both multimedia and communications defaults.

## Native boundaries

AudioService uses NAudio.Wasapi for Core Audio endpoint enumeration, notifications, volume and meter access. WindowsPolicy isolates the compatibility-sensitive IPolicyConfig vtable. Switching snapshots console, multimedia and communications roles, updates changed roles and reads back the result. It tries to reverse changes on error. Tests inject a fake policy for partial failure.

Preview enumerates video interfaces using WinRT. Starting validates the selected ID before opening video-only MediaCapture in shared read-only mode. A real-time MediaFrameReader produces frozen WPF bitmaps at up to about 15 frames per second. The first frame confirms startup. Cancellation, stale-session checks and explicit disposal control resource lifetime. The microphone meter uses a separate shared WASAPI stream only during a test. No sample handler, recorder, file encoder or transport is attached.

Discovery groups PnP nodes by container ID and combines paired Bluetooth endpoints with connected status, Ethernet adapters and active Core Audio render IDs. BatteryReader first tries Windows properties, then a connected BLE Battery Service or standard HID report. New vendor readers can be inserted after the standard sources in BatteryReader.EnrichAsync. Preserve null for an unknown reading and never associate a disconnected Bluetooth charge with a USB receiver. See [receiver investigation](DeskControl/Discovery/README.md).

SystemMonitor samples CPU, memory, disk, network, battery, uptime and top processes only while the tray panel is open and visible. Process readings use a single NtQuerySystemInformation call without opening process handles, so a standard user sees all processes and private working sets.

## Maintenance

Keep native identifiers and crash logs out of commits. Hotplug and permission behavior vary by driver. Run hardware checks on a real Windows desktop before releasing. See the [build instructions](README.md#build-from-source) and [opt-in hardware tests](CONTRIBUTING.md#verification).

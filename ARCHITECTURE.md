# Architecture

## Desktop modules

The WPF host owns Core, DeskSpaces and DeskStyle. Module options, workspace collections, focus history, rules and the recovery journal live in `%LOCALAPPDATA%\DeskControl\workspaces.json`. Core keeps its existing settings file. Workspace state is replaced atomically. Titles are used in memory for matching and display. Only explicit rule filters are persisted as matching text.

Windows virtual desktops span monitors. DeskSpaces groups ordinary windows by monitor and workspace ID instead. SpaceEngine journals each pending minimization before calling IWindowPlatform. Only journaled windows qualify for restoration. An assignment uses the process ID, start time and window handle. WindowPlatform checks identity and access before operations, and uses asynchronous Win32 calls with bounded confirmation. Windows remain accessible through Explorer.

SpaceInputs registers hotkeys and optionally listens for side buttons. It queues the original pointer coordinates for dispatch. The dispatcher serializes switches and coalesces WinEvent, display and power notifications. Monitor identity uses EDID where available. On disconnect Windows handles relocation while the engine retains assignments and releases minimized windows. On reconnect the engine scales saved bounds to the new working area.

IBarService isolates the Explorer probe and optional PortableStyle adapter. The app verifies the packaged archive before extracting the official TranslucentTB program to its own local data folder. The adapter writes the helper's portable JSON settings and manages only its own child process. The helper implements Explorer integration, taskbar discovery, event handling and restoration. Normal shutdown sends a close request to the verified child window. A Windows job object ties the helper lifetime to DeskControl. No second startup entry is created.

The executable runs one STA dispatcher per Windows session. A named mutex prevents duplicate instances. Two named event handles let a second invocation request Open or Exit. The per-monitor-v2 manifest requests ordinary user privileges.

## Ownership

- Program creates the dispatcher, Desk, Shell and shortcut registration. Exit disposes the tray before shutting down the dispatcher. Shortcuts owns a message-only HWND, uses RegisterHotKey with no repeat, and updates the current user Run entry.
- Shell owns the native notification icon, right-click menu and WPF windows. A normal launch opens the taskbar window. The optional sign-in launch defers window creation until first use. Windows bind to the IDesk state and actions. Minimized or closed panels stop media and avoid hidden UI rebuilds.
- Desk is the presentation model. Audio notifications are coalesced on the UI dispatcher. Device watchers, network changes, resume and periodic fallback schedule a serialized scan. One pending refresh is retained if a scan is already running. Battery warnings are suppressed until charge recovers or charging starts.
- Store writes JSON to a sibling temporary file and moves it over the previous settings. Explicit profile selections use Windows IDs. Preset numbers keep auto-selection independent of profile name and order. The profile runner validates the required devices first. Paired playback and microphone changes share one rollback stack. Meeting monitors both multimedia and communications defaults.

## Native boundaries

AudioService uses NAudio.Wasapi for Core Audio endpoint enumeration, notifications, volume and meter access. WindowsPolicy isolates the compatibility-sensitive IPolicyConfig vtable. Switching snapshots console, multimedia and communications roles, updates changed roles and reads back the result. It tries to reverse changes on error. Tests inject a fake policy for partial failure.

Preview enumerates video interfaces using WinRT. Starting validates the selected ID before opening video-only MediaCapture in shared read-only mode. A real-time MediaFrameReader produces frozen WPF bitmaps at up to about 15 frames per second. The first frame confirms startup. Cancellation, stale-session checks and explicit disposal control resource lifetime. The microphone meter uses a separate shared WASAPI stream only during a test. No sample handler, recorder, file encoder or transport is attached.

Discovery groups PnP nodes by container ID and combines paired Bluetooth endpoints with connected status, Ethernet adapters and active Core Audio render IDs. BatteryReader first tries Windows properties, then a connected BLE Battery Service or standard HID report. New vendor readers can be inserted after the standard sources in BatteryReader.EnrichAsync. Preserve null for an unknown reading and never associate a disconnected Bluetooth charge with a USB receiver. See [receiver investigation](DeskControl/Discovery/README.md).

## Maintenance

Keep native identifiers and crash logs out of commits. Hotplug and permission behavior vary by driver. Run hardware checks on a real Windows desktop before releasing. Build instructions and opt-in test commands are in [README](README.md).

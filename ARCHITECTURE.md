# Architecture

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

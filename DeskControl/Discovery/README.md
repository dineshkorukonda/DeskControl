# Peripheral discovery

Discovery reads Windows Plug and Play metadata, active audio render interfaces and paired or connected Bluetooth endpoints. It never opens a camera, microphone or audio stream. It does not pair devices or start a nearby-device inquiry.

Windows container IDs group the interfaces of a physical device. Devices sharing the computer's container use their own instance IDs instead. A hash of the grouping key gives preferences a stable ID without storing raw instance paths. Windows can assign a new identity after re-pairing or moving a serial-less USB device to another port. Display audio with a separate container is matched by monitor model. Ethernet link state comes from the matching network adapter when available.

The host schedules scans. Device watchers and network address notifications coalesce bursts of changes. No background loop reads battery reports.

## Battery sources

1. Use Windows battery and charging properties on the endpoint and its PnP nodes. Ignore cached values on disconnected devices. The timestamp records when the app observed the device or reading. Windows does not supply the age of every reading.
2. For a connected Bluetooth LE endpoint with no reported level, check the standard Battery Service and read the Battery Level characteristic if permitted. Check the connection again before the read. No pairing, writes or sustained connection are requested.
3. For eligible USB peripherals, inspect HID descriptors in that device's container. Read only a report advertising standard Battery Strength or Relative State of Charge. No continuous input capture, output reports or vendor commands are used.

Fallback attempts have a three-second wait budget and a one-minute cooldown, including unsuccessful attempts. A blocked HID driver can finish later on its worker thread. Only one such operation can run at a time. Unknown values stay empty.

## Toad One Plus in 2.4 GHz mode

The attached receiver identified itself generically as **2.4G Mouse**. Its two USB input interfaces exposed six active HID collections covering mouse, keyboard, consumer controls, system controls and two vendor-defined collections. Read-only inspection found no Windows battery property on the receiver, no standard battery usage in the input descriptors and no feature reports. The vendor-defined data format is unknown. No vendor command was sent.

The separate paired Bluetooth LE mouse was disconnected. Windows retained a battery property on that Bluetooth device and listed its Battery Service. Neither establishes the current charge over the receiver or proves a link between the two Windows identities. The receiver therefore appears once as a USB mouse with battery unavailable. Its connected state means that the receiver is plugged in. The mouse's radio link cannot be inferred. A current reading over the receiver would require a documented compatible protocol or a driver that exposes a standard battery property.

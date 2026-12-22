# DeskControl Implementation Plan

**Goal** — Ship a portable Windows 11 tray utility with real endpoint switching, explicit local preview and trustworthy hardware status.

**Architecture** — WPF shell over IDesk with independent Core Audio, discovery and video providers. Keep Windows policy and registration code isolated.

1. Bootstrap the solution and contracts. Verify restore and enumerate the workstation. Build tray and audio providers against the contracts.
2. Test profile resolution with missing devices, implement JSON persistence and integrate discovery, settings, hotkeys and startup.
3. Integrate video preview, metering and battery notifications. Verify privacy and unplug paths with mock providers and read-only hardware checks.
4. Build Release, run tests, review, smoke-test the portable executable, measure idle resources, document gaps and publish the archive.

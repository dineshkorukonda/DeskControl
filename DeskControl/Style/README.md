# DeskStyle on Windows 11

Only `BarEffect.Default` is available. Windows controls the taskbar background and follows theme changes. Transparent, translucent, blur, acrylic, solid, tint, opacity and theme overrides are unavailable. A saved custom request appears as unavailable in the status. Disabling DeskStyle, selecting Default, resetting or exiting clears the request. There are no system changes to undo.

For system-wide transparency, open **Settings → Personalization → Colors → Transparency effects**. The host can open [Windows color settings](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings) with `ms-settings:colors` on a user click. Windows owns that preference. Resetting DeskStyle leaves the user's choice intact.

## What the probe measures

Each status read counts the shell process's primary and secondary taskbar windows and checks for a XAML content bridge. The count describes taskbars, which can differ from the display count. A missing shell yields zero detected taskbars. An interrupted enumeration yields an unknown count. The next read probes again, including after display changes or Explorer restarts. No window handles survive a read. The host should refresh the status when the panel opens or regains focus.

[UISettings.AdvancedEffectsEnabled](https://learn.microsoft.com/uwp/api/windows.ui.viewmanagement.uisettings.advancedeffectsenabled) reports the Windows Transparency effects setting. A failed read yields “unknown”. The setting alone cannot confirm which material is visible on a specific taskbar.

## Compatibility evidence

On Windows 11 build 26300.10253, a read-only check found one `Shell_TrayWnd` and one `Shell_SecondaryTrayWnd` on different monitors. Each had one `Windows.UI.Composition.DesktopWindowContentBridge` named `DesktopWindowXamlSource`. Explorer loaded `Taskbar.View.dll` and XAML. Both taskbar windows reported `DWMSBT_AUTO` for `DWMWA_SYSTEMBACKDROP_TYPE`.

The [DWM backdrop attribute](https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type) describes the window backdrop. Explorer paints its XAML background above it. A successful DWM or legacy composition call cannot establish that the visible brush changed or that its original appearance can be restored. DeskStyle does not attempt these writes, inject into Explorer, restart it or modify the registry. Class names are undocumented diagnostics isolated in `TaskbarProbe.cs`. An unfamiliar hierarchy provides no evidence that a legacy effect works, so it also exposes only Default.

## Verification

Run `dotnet test Tests/Tests.csproj --filter FullyQualifiedName~StyleTests --logger "console;verbosity=detailed"` from the repository root. The live test prints a read-only snapshot. Simulated snapshots cover Explorer loss and recovery, display and preference changes, and unknown states without disrupting the desktop.

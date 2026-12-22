# DeskStyle on Windows 11

The portable x64 release includes TranslucentTB 2026.4 as an independent program. The Default setting uses Windows alone. Custom modes apply to all connected XAML taskbars. Transparent sends clear with zero alpha, Translucent sends clear with a tint and alpha, Blur adds a configurable radius and Solid uses an opaque tint. Acrylic did not produce a distinct effect during testing and is disabled.

The packaging script verifies the release and corresponding source archives. DeskControl verifies the binary archive again before launch. The helper runs from `%LOCALAPPDATA%\DeskControl\DeskStyle\2026.4` and watches its own settings file. A conflicting instance is left untouched. Reset or exit requests normal shutdown. If the host dies, Windows closes the helper's job and the helper's Explorer component handles process loss.

For system-wide transparency, open **Settings → Personalization → Colors → Transparency effects**. The host can open [Windows color settings](https://learn.microsoft.com/windows/apps/develop/launch/launch-settings) with `ms-settings:colors` on a user click. Windows owns that preference. Resetting DeskStyle leaves the user's choice intact.

## What the probe measures

Each status read counts the shell process's primary and secondary taskbar windows and checks for a XAML content bridge. The count describes taskbars, which can differ from the display count. A missing shell yields zero detected taskbars. An interrupted enumeration yields an unknown count. The next read probes again, including after display changes or Explorer restarts. No window handles survive a read. The host should refresh the status when the panel opens or regains focus.

[UISettings.AdvancedEffectsEnabled](https://learn.microsoft.com/uwp/api/windows.ui.viewmanagement.uisettings.advancedeffectsenabled) reports the Windows Transparency effects setting. A failed read yields “unknown”. The setting alone cannot confirm which material is visible on a specific taskbar.

## Compatibility evidence

On Windows 11 build 26300.10253, a read-only check found one `Shell_TrayWnd` and one `Shell_SecondaryTrayWnd` on different monitors. Each had one `Windows.UI.Composition.DesktopWindowContentBridge` named `DesktopWindowXamlSource`. Explorer loaded `Taskbar.View.dll` and XAML. Both taskbar windows reported `DWMSBT_AUTO` for `DWMWA_SYSTEMBACKDROP_TYPE`.

The [DWM backdrop attribute](https://learn.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type) describes the window backdrop. Explorer paints its XAML background above it. The separate helper uses ExplorerHooks and ExplorerTAP to change the visible XAML surface. This relies on version-sensitive Windows internals. DeskControl does not restart Explorer or change Windows personalization preferences. A running helper indicates process readiness. Visual confirmation still requires a display check.

## Verification

Run `dotnet test Tests/Tests.csproj --filter FullyQualifiedName~StyleTests --logger "console;verbosity=detailed"` from the repository root. The live test prints a read-only snapshot. Simulated snapshots cover Explorer loss and recovery, display and preference changes, and unknown states without disrupting the desktop.

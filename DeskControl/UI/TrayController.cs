using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using DeskControl.UI;
using WinForms = System.Windows.Forms;

namespace DeskControl.UI;

internal sealed class TrayController : IDisposable
{
    private readonly IDesk _desk;
    private readonly Func<FlyoutWindow?> _getFlyout;
    private readonly Action _openFlyout;
    private readonly Action _openSettings;
    private readonly Action _exit;

    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly ResourceDictionary _menuResources = new();
    private Icon? _currentIcon;
    private ContextMenu? _activeMenu;
    private bool _disposed;

    public TrayController(
        IDesk desk,
        Func<FlyoutWindow?> getFlyout,
        Action openFlyout,
        Action openSettings,
        Action exit)
    {
        _desk = desk;
        _getFlyout = getFlyout;
        _openFlyout = openFlyout;
        _openSettings = openSettings;
        _exit = exit;

        _currentIcon = IconFactory.CreateTrayIcon(ThemeManager.IsSystemTaskbarLightTheme());
        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "DeskControl",
            Visible = true
        };
        _notifyIcon.MouseClick += OnTrayMouseClick;

        ThemeManager.EnsureStylesLoaded(_menuResources);
        ThemeManager.ApplyPalette(_menuResources, ThemeManager.ResolveIsDark(_desk.Config.Theme));
    }

    public void ApplyTheme(bool isDark)
    {
        ThemeManager.ApplyPalette(_menuResources, isDark);
        RefreshTrayIcon();
    }

    public void RefreshTrayIcon()
    {
        if (_disposed) return;
        var next = IconFactory.CreateTrayIcon(ThemeManager.IsSystemTaskbarLightTheme());
        var prev = _currentIcon;
        _currentIcon = next;
        _notifyIcon.Icon = next;
        prev?.Dispose();
    }

    public void ShowNotification(string message)
    {
        if (_disposed || string.IsNullOrWhiteSpace(message)) return;
        string trimmed = message.Length > 240 ? message[..240] : message;
        _notifyIcon.ShowBalloonTip(3000, "DeskControl", trimmed, WinForms.ToolTipIcon.Info);
    }

    private void OnTrayMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (_disposed) return;

        if (e.Button == WinForms.MouseButtons.Left)
        {
            var flyout = _getFlyout();
            bool isOpenOnScreen = flyout is { IsVisible: true, WindowState: not WindowState.Minimized };
            bool recentlyDeactivated = flyout is not null && (DateTime.UtcNow - flyout.LastDeactivatedUtc).TotalMilliseconds < 250;
            if (isOpenOnScreen || recentlyDeactivated)
            {
                flyout!.Dismiss();
            }
            else
            {
                _openFlyout();
            }
        }
        else if (e.Button == WinForms.MouseButtons.Right)
        {
            ShowContextMenu();
        }
    }

    private void ShowContextMenu()
    {
        if (_activeMenu is not null)
            _activeMenu.IsOpen = false;

        var menu = new ContextMenu
        {
            Resources = _menuResources,
            Style = (Style)_menuResources["FluentContextMenuStyle"],
            Placement = PlacementMode.MousePoint,
            StaysOpen = false
        };

        var itemStyle = (Style)_menuResources["FluentMenuItemStyle"];
        bool coreEnabled = _desk.Modules?.Options.CoreEnabled ?? true;

        // Profiles submenu (disabled when CoreEnabled is false)
        var profilesItem = new MenuItem
        {
            Header = "Profiles",
            Style = itemStyle,
            IsEnabled = coreEnabled
        };
        if (_desk.Config.Profiles.Count == 0)
        {
            profilesItem.Items.Add(new MenuItem
            {
                Header = "No profiles configured",
                Style = itemStyle,
                IsEnabled = false
            });
        }
        else
        {
            foreach (var profile in _desk.Config.Profiles)
            {
                var p = profile;
                var mi = new MenuItem
                {
                    Header = string.IsNullOrWhiteSpace(p.Name) ? "Unnamed" : p.Name,
                    InputGestureText = p.Shortcut ?? string.Empty,
                    IsChecked = UiHelpers.IsProfileActive(_desk, p),
                    Style = itemStyle
                };
                mi.Click += (_, _) => _desk.Apply(p);
                profilesItem.Items.Add(mi);
            }
        }
        menu.Items.Add(profilesItem);

        if (_desk.Modules is { } modules)
        {
            var overviewItem = new MenuItem { Header = "Workspace Overview", Style = itemStyle };
            overviewItem.Click += (_, _) =>
            {
                _getFlyout()?.Dismiss();
                modules.Overview();
            };
            menu.Items.Add(overviewItem);

            var restoreItem = new MenuItem { Header = "Restore All Windows", Style = itemStyle };
            restoreItem.Click += (_, _) => modules.RestoreAll();
            menu.Items.Add(restoreItem);

            menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });
        }

        var openItem = new MenuItem { Header = "Open DeskControl", Style = itemStyle };
        openItem.Click += (_, _) => _openFlyout();
        menu.Items.Add(openItem);

        var settingsItem = new MenuItem { Header = "Settings...", Style = itemStyle };
        settingsItem.Click += (_, _) =>
        {
            _getFlyout()?.Dismiss();
            _openSettings();
        };
        menu.Items.Add(settingsItem);

        var refreshItem = new MenuItem
        {
            Header = "Refresh Devices",
            Style = itemStyle,
            IsEnabled = coreEnabled
        };
        refreshItem.Click += (_, _) => _desk.Refresh();
        menu.Items.Add(refreshItem);

        menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });

        var exitItem = new MenuItem { Header = "Exit", Style = itemStyle };
        exitItem.Click += (_, _) =>
        {
            _getFlyout()?.Dismiss();
            _exit();
        };
        menu.Items.Add(exitItem);

        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is HwndSource src)
                NativeMethods.SetForegroundWindow(src.Handle);
        };
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeMenu, menu))
                _activeMenu = null;
        };

        _activeMenu = menu;
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.MouseClick -= OnTrayMouseClick;
        if (_activeMenu is not null)
        {
            _activeMenu.IsOpen = false;
            _activeMenu = null;
        }
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
    }
}

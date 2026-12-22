using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace DeskControl.UI;

internal sealed class TrayController : IDisposable
{
    private readonly IDesk _desk;
    private readonly Func<FlyoutWindow?> _getFlyout;
    private readonly Func<DateTime> _getLastFlyoutDeactivatedUtc;
    private readonly Action _openFlyout;
    private readonly Action _openSettings;
    private readonly Action _exit;

    private readonly WinForms.NotifyIcon _notifyIcon;
    private Icon? _currentIcon;
    private bool? _isLightTaskbarIcon;
    private ContextMenu? _activeMenu;
    private bool _disposed;

    public TrayController(
        IDesk desk,
        Func<FlyoutWindow?> getFlyout,
        Func<DateTime> getLastFlyoutDeactivatedUtc,
        Action openFlyout,
        Action openSettings,
        Action exit)
    {
        _desk = desk;
        _getFlyout = getFlyout;
        _getLastFlyoutDeactivatedUtc = getLastFlyoutDeactivatedUtc;
        _openFlyout = openFlyout;
        _openSettings = openSettings;
        _exit = exit;

        _isLightTaskbarIcon = ThemeManager.IsSystemTaskbarLightTheme();
        _currentIcon = IconFactory.CreateTrayIcon(_isLightTaskbarIcon.Value);
        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "DeskControl",
            Visible = true
        };
        _notifyIcon.MouseClick += OnTrayMouseClick;
    }

    public void ApplyTheme(bool isDark)
    {
        if (_disposed) return;
        if (_activeMenu is { IsOpen: true } menu)
            ThemeManager.ApplyPalette(menu.Resources, isDark);
        RefreshTrayIcon();
    }

    public void RefreshTrayIcon()
    {
        if (_disposed) return;
        bool lightTaskbar = ThemeManager.IsSystemTaskbarLightTheme();
        if (_isLightTaskbarIcon == lightTaskbar && _currentIcon is not null)
            return;

        _isLightTaskbarIcon = lightTaskbar;
        var next = IconFactory.CreateTrayIcon(lightTaskbar);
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
            bool recentlyDeactivated = (DateTime.UtcNow - _getLastFlyoutDeactivatedUtc()).TotalMilliseconds < 250;
            if (isOpenOnScreen)
            {
                flyout!.Dismiss();
            }
            else if (!recentlyDeactivated)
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
        if (_disposed) return;
        CloseActiveMenu();

        var menuResources = new ResourceDictionary();
        ThemeManager.EnsureStylesLoaded(menuResources);
        ThemeManager.ApplyPalette(menuResources, ThemeManager.ResolveIsDark(_desk.Config.Theme));

        var menu = new ContextMenu
        {
            Resources = menuResources,
            Style = (Style)menuResources["FluentContextMenuStyle"],
            Placement = PlacementMode.MousePoint,
            StaysOpen = false
        };

        var itemStyle = (Style)menuResources["FluentMenuItemStyle"];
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

        menu.Opened += OnMenuOpened;
        menu.Closed += OnMenuClosed;

        _activeMenu = menu;
        menu.IsOpen = true;
    }

    private static void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu && PresentationSource.FromVisual(menu) is HwndSource src)
            NativeMethods.SetForegroundWindow(src.Handle);
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        if (ReferenceEquals(_activeMenu, menu))
            _activeMenu = null;

        menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!menu.IsOpen)
                CleanupMenu(menu);
        });
    }

    private void CloseActiveMenu()
    {
        var menu = _activeMenu;
        if (menu is null) return;
        _activeMenu = null;
        if (menu.IsOpen)
            menu.IsOpen = false;
        CleanupMenu(menu);
    }

    private void CleanupMenu(ContextMenu menu)
    {
        menu.Opened -= OnMenuOpened;
        menu.Closed -= OnMenuClosed;
        foreach (var item in menu.Items.OfType<MenuItem>())
            item.Items.Clear();
        menu.Items.Clear();
        menu.Resources.MergedDictionaries.Clear();
        menu.Resources.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.MouseClick -= OnTrayMouseClick;
        CloseActiveMenu();
        _notifyIcon.Visible = false;
        _notifyIcon.Icon = null;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
    }
}

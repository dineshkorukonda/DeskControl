using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskControl.UI;

internal partial class WorkspaceOverviewWindow : Window
{
    private const int DwmwaCloaked = 14;
    private static readonly object WindowCardTag = new();

    private readonly IModules _modules;
    private readonly Action<string> _notify;
    private readonly Dictionary<string, string> _newSpaceDrafts = new(StringComparer.OrdinalIgnoreCase);

    private string? _focusedDisplayId;
    private string? _renamingDisplayId;
    private string? _renamingSpaceId;
    private string _renameDraft = "";
    private bool _isDraggingWindow;
    private bool _pendingRefresh;
    private bool _hasPositionedOnce;
    private bool _isClosed;
    private string _themeSetting;

    private WindowCard? _dragCandidate;
    private FrameworkElement? _dragSourceElement;
    private Point _dragStartPoint;
    private (string DisplayId, string SpaceId)? _pressedSpaceTile;
    private ContextMenu? _activeContextMenu;

    public string? FocusedDisplayId => _focusedDisplayId;
    public bool HasPendingEditOrDrag =>
        _isDraggingWindow ||
        _dragCandidate is not null ||
        _pressedSpaceTile is not null ||
        Mouse.LeftButton == MouseButtonState.Pressed ||
        Mouse.RightButton == MouseButtonState.Pressed ||
        _activeContextMenu is { IsOpen: true } ||
        _renamingSpaceId is not null ||
        IsNewSpaceInputFocused();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int attrValue, int attrSize);

    public WorkspaceOverviewWindow(
        IModules modules,
        string themeSetting,
        Action<string> notify,
        string? focusedDisplayId = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        _modules = modules;
        _themeSetting = themeSetting;
        _notify = notify;
        _focusedDisplayId = focusedDisplayId;

        ThemeManager.EnsureStylesLoaded(Resources);
        InitializeComponent();

        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewMouseMove += OnWindowPreviewMouseMove;
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnWindowMouseLeftButtonUp), handledEventsToo: true);
        AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OnWindowMouseRightButtonUp), handledEventsToo: true);
        Deactivated += (_, _) => ClearPointerStateAndFlush();
        Closed += (_, _) =>
        {
            _isClosed = true;
            _activeContextMenu = null;
            _dragCandidate = null;
            _dragSourceElement = null;
            _pressedSpaceTile = null;
        };
        SourceInitialized += (_, _) => ApplyChrome();

        ApplyTheme(ThemeManager.ResolveIsDark(_themeSetting));
        FocusDisplayAndRefresh(focusedDisplayId);
    }

    internal bool IsCloaked()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            return hwnd != IntPtr.Zero &&
                   DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 &&
                   cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    public void UpdateThemeSetting(string themeSetting)
    {
        _themeSetting = themeSetting;
        ApplyTheme(ThemeManager.ResolveIsDark(_themeSetting));
    }

    public void ApplyTheme(bool isDark)
    {
        ThemeManager.ApplyPalette(Resources, isDark);
        Icon = IconFactory.CreateWindowIcon(isDark);
        ApplyChrome();
    }

    private void ApplyChrome()
    {
        NativeMethods.ApplyWindowChromeAttributes(this, ThemeManager.ResolveIsDark(_themeSetting));
    }

    public void FocusDisplayAndRefresh(string? displayId)
    {
        _focusedDisplayId = ResolveFocusDisplayId(displayId);
        _pendingRefresh = false;
        RebuildMonitors();
        PositionOnFocusedMonitor();
    }

    public void NotifyModulesChanged()
    {
        if (_isClosed)
            return;
        if (HasPendingEditOrDrag)
        {
            _pendingRefresh = true;
            return;
        }
        _pendingRefresh = false;
        _focusedDisplayId = ResolveFocusDisplayId(_focusedDisplayId);
        RebuildMonitors();
    }

    private void FlushPendingRefreshIfIdle()
    {
        if (!_isClosed && _pendingRefresh && !HasPendingEditOrDrag)
        {
            _pendingRefresh = false;
            _focusedDisplayId = ResolveFocusDisplayId(_focusedDisplayId);
            RebuildMonitors();
        }
    }

    private string? ResolveFocusDisplayId(string? requested)
    {
        var monitors = _modules.Monitors;
        if (monitors.Count == 0)
            return requested;

        if (!string.IsNullOrWhiteSpace(requested) &&
            monitors.Any(m => string.Equals(m.Display.Id, requested, StringComparison.OrdinalIgnoreCase)))
        {
            return monitors.First(m => string.Equals(m.Display.Id, requested, StringComparison.OrdinalIgnoreCase)).Display.Id;
        }

        if (!string.IsNullOrWhiteSpace(_modules.CursorDisplay) &&
            monitors.Any(m => string.Equals(m.Display.Id, _modules.CursorDisplay, StringComparison.OrdinalIgnoreCase)))
        {
            return monitors.First(m => string.Equals(m.Display.Id, _modules.CursorDisplay, StringComparison.OrdinalIgnoreCase)).Display.Id;
        }

        return (monitors.FirstOrDefault(m => m.Display.Primary) ?? monitors[0]).Display.Id;
    }

    private void PositionOnFocusedMonitor()
    {
        var target = _modules.Monitors.FirstOrDefault(m =>
            string.Equals(m.Display.Id, _focusedDisplayId, StringComparison.OrdinalIgnoreCase))
            ?? _modules.Monitors.FirstOrDefault(m => m.Display.Primary)
            ?? _modules.Monitors.FirstOrDefault();

        if (target is null)
        {
            if (!_hasPositionedOnce)
            {
                var p = NativeMethods.GetMonitorAtCursor();
                MaxWidth = Math.Max(640, p.WorkAreaDip.Width * 0.92);
                MaxHeight = Math.Max(380, p.WorkAreaDip.Height * 0.88);
                Left = p.WorkAreaDip.Left + Math.Max(12, (p.WorkAreaDip.Width - Width) / 2.0);
                Top = p.WorkAreaDip.Top + Math.Max(12, (p.WorkAreaDip.Height - Height) / 2.0);
                _hasPositionedOnce = true;
            }
            return;
        }

        var workDip = NativeMethods.PhysicalRectToDip(target.Display.WorkArea);
        if (workDip.Width > 0 && workDip.Height > 0)
        {
            MaxWidth = Math.Max(580, workDip.Width * 0.92);
            MaxHeight = Math.Max(340, workDip.Height * 0.88);
            Width = Math.Min(Math.Max(MinWidth, 880), MaxWidth);
            Height = Math.Min(Math.Max(MinHeight, _modules.Monitors.Count > 1 ? 580 : 440), MaxHeight);
            NativeMethods.CenterWindowInWorkArea(this, target.Display.WorkArea);
            _hasPositionedOnce = true;
        }
    }

    private bool IsNewSpaceInputFocused()
    {
        if (Keyboard.FocusedElement is TextBox tb && tb.Tag is string tag && tag.StartsWith("NewSpace:", StringComparison.Ordinal))
            return !string.IsNullOrWhiteSpace(tb.Text);
        return false;
    }

    private void RebuildMonitors()
    {
        MonitorsStack.Children.Clear();
        var monitors = _modules.Monitors;
        int totalSpaces = monitors.Sum(m => m.Spaces.Count);
        int totalWindows = monitors.Sum(m => m.Windows.Count);

        SummaryText.Text = $"{monitors.Count} {(monitors.Count == 1 ? "monitor" : "monitors")} · {totalSpaces} {(totalSpaces == 1 ? "space" : "spaces")} · {totalWindows} {(totalWindows == 1 ? "window" : "windows")}";
        DisabledBanner.Visibility = _modules.Options.SpacesEnabled ? Visibility.Collapsed : Visibility.Visible;

        if (monitors.Count == 0)
        {
            var emptyCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(20)
            };
            emptyCard.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
            emptyCard.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");
            emptyCard.Child = new TextBlock
            {
                Text = "No monitors or workspaces reported.",
                Style = (Style)Resources["MutedTextStyle"],
                HorizontalAlignment = HorizontalAlignment.Center
            };
            MonitorsStack.Children.Add(emptyCard);
            return;
        }

        Border? focusedCard = null;
        foreach (var monitor in monitors)
        {
            bool isFocused = string.Equals(monitor.Display.Id, _focusedDisplayId, StringComparison.OrdinalIgnoreCase);
            var card = BuildMonitorBand(monitor, isFocused);
            MonitorsStack.Children.Add(card);
            if (isFocused)
                focusedCard = card;
        }

        if (focusedCard is not null)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                focusedCard.BringIntoView();
            });
        }
    }

    private Border BuildMonitorBand(MonitorView monitor, bool isFocused)
    {
        var band = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(isFocused ? 1.5 : 1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10)
        };
        band.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
        band.SetResourceReference(Border.BorderBrushProperty, isFocused ? "AccentBorderBrush" : "CardBorderBrush");

        var stack = new StackPanel();

        // Monitor Header
        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var monIcon = new System.Windows.Shapes.Path
        {
            Width = 15,
            Height = 15,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.7,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Data = UiHelpers.Icons.Monitor
        };
        monIcon.SetResourceReference(Shape.StrokeProperty, isFocused ? "AccentBrush" : "TextSecondaryBrush");
        leftInfo.Children.Add(monIcon);

        var monName = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(monitor.Display.Name) ? monitor.Display.Id : monitor.Display.Name,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        monName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        leftInfo.Children.Add(monName);

        if (monitor.Display.Primary)
            leftInfo.Children.Add(BuildPill("Primary", "ControlBackgroundBrush", "TextSecondaryBrush"));

        if (isFocused)
            leftInfo.Children.Add(BuildPill("Focused", "AccentSubtleBrush", "AccentBrush"));

        var resText = new TextBlock
        {
            Text = $"{monitor.Display.WorkArea.Width}×{monitor.Display.WorkArea.Height}",
            FontSize = 11,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        resText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        leftInfo.Children.Add(resText);

        header.Children.Add(leftInfo);

        // Create space inline controls
        var createPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var draftGrid = new Grid { Width = 136, Margin = new Thickness(0, 0, 6, 0) };
        var newNameBox = new TextBox
        {
            Style = (Style)Resources["FluentTextBoxStyle"],
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 11.5,
            Tag = $"NewSpace:{monitor.Display.Id}",
            Text = _newSpaceDrafts.TryGetValue(monitor.Display.Id, out var savedDraft) ? savedDraft : string.Empty,
            ToolTip = "Optional name for the new space"
        };
        var placeholder = new TextBlock
        {
            Text = $"Space {monitor.Spaces.Count + 1}",
            FontSize = 11.5,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            Visibility = string.IsNullOrEmpty(newNameBox.Text) ? Visibility.Visible : Visibility.Collapsed
        };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        newNameBox.TextChanged += (_, _) =>
        {
            _newSpaceDrafts[monitor.Display.Id] = newNameBox.Text;
            placeholder.Visibility = string.IsNullOrEmpty(newNameBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        };
        newNameBox.LostFocus += (_, _) => FlushPendingRefreshIfIdle();
        newNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CreateSpaceOnMonitor(monitor, newNameBox.Text);
            }
        };

        draftGrid.Children.Add(newNameBox);
        draftGrid.Children.Add(placeholder);
        createPanel.Children.Add(draftGrid);

        var addBtn = new Button
        {
            Style = (Style)Resources["FluentButtonStyle"],
            Padding = new Thickness(9, 4, 9, 4),
            FontSize = 11.5,
            ToolTip = "Create a new space on this monitor"
        };
        var addContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var plusIcon = new System.Windows.Shapes.Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            StrokeThickness = 2,
            Margin = new Thickness(0, 0, 5, 0),
            Data = UiHelpers.Icons.Plus
        };
        plusIcon.SetResourceReference(Shape.StrokeProperty, "TextPrimaryBrush");
        addContent.Children.Add(plusIcon);
        addContent.Children.Add(new TextBlock { Text = "New Space", FontSize = 11.5 });
        addBtn.Content = addContent;
        addBtn.Click += (_, _) => CreateSpaceOnMonitor(monitor, newNameBox.Text);
        createPanel.Children.Add(addBtn);

        Grid.SetColumn(createPanel, 1);
        header.Children.Add(createPanel);
        stack.Children.Add(header);

        // Horizontal ScrollViewer of Space Columns
        var spaceScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 0, 2)
        };

        var spacesRow = new StackPanel { Orientation = Orientation.Horizontal };
        var validSpaceIds = new HashSet<string>(monitor.Spaces.Select(s => s.Id), StringComparer.Ordinal);
        string fallbackSpaceId = validSpaceIds.Contains(monitor.ActiveId)
            ? monitor.ActiveId
            : (monitor.Spaces.Count > 0 ? monitor.Spaces[0].Id : string.Empty);

        for (int i = 0; i < monitor.Spaces.Count; i++)
        {
            var space = monitor.Spaces[i];
            var windows = monitor.Windows
                .Where(w => string.Equals(w.SpaceId, space.Id, StringComparison.Ordinal) ||
                            (!validSpaceIds.Contains(w.SpaceId) && string.Equals(space.Id, fallbackSpaceId, StringComparison.Ordinal)))
                .ToList();

            spacesRow.Children.Add(BuildSpaceColumn(monitor, space, i, monitor.Spaces.Count, windows));
        }

        spaceScroll.Content = spacesRow;
        stack.Children.Add(spaceScroll);

        band.Child = stack;
        return band;
    }

    private void CreateSpaceOnMonitor(MonitorView monitor, string rawName)
    {
        string name = string.IsNullOrWhiteSpace(rawName) ? $"Space {monitor.Spaces.Count + 1}" : rawName.Trim();
        _newSpaceDrafts.Remove(monitor.Display.Id);
        try
        {
            _modules.Create(monitor.Display.Id, name);
        }
        catch (Exception ex)
        {
            _notify($"Unable to create space: {ex.Message}");
        }
    }

    private Border BuildSpaceColumn(
        MonitorView monitor,
        SpaceInfo space,
        int index,
        int totalSpaces,
        IReadOnlyList<WindowCard> windows)
    {
        bool isActive = string.Equals(monitor.ActiveId, space.Id, StringComparison.Ordinal);
        bool isRenaming = string.Equals(_renamingDisplayId, monitor.Display.Id, StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(_renamingSpaceId, space.Id, StringComparison.Ordinal);

        var col = new Border
        {
            Width = 228,
            MinHeight = 138,
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(isActive ? 1.5 : 1),
            Margin = new Thickness(0, 0, index < totalSpaces - 1 ? 8 : 0, 0),
            AllowDrop = true,
            SnapsToDevicePixels = true,
            Cursor = isRenaming ? Cursors.Arrow : Cursors.Hand
        };
        col.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
        col.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBrush" : "CardBorderBrush");

        var spaceTileKey = (monitor.Display.Id, space.Id);
        col.MouseLeftButtonDown += (_, e) =>
        {
            if (isRenaming || e.ClickCount > 1 || _isDraggingWindow)
                return;
            if (IsExcludedFromSpaceClick(e.OriginalSource as DependencyObject))
                return;
            _pressedSpaceTile = spaceTileKey;
        };
        col.MouseLeftButtonUp += (_, e) =>
        {
            if (!Equals(_pressedSpaceTile, spaceTileKey))
                return;
            _pressedSpaceTile = null;
            if (isRenaming || _isDraggingWindow)
                return;
            if (IsExcludedFromSpaceClick(e.OriginalSource as DependencyObject))
                return;
            e.Handled = true;
            SwitchToSpace(monitor.Display.Id, space.Id);
        };

        // Drag & Drop handlers on the space column
        col.DragEnter += (_, e) =>
        {
            if (e.Data.GetDataPresent(typeof(WindowCard)))
            {
                e.Effects = DragDropEffects.Move;
                col.SetResourceReference(Border.BorderBrushProperty, "AccentHoverBrush");
                col.SetResourceReference(Border.BackgroundProperty, "AccentSubtleBrush");
                e.Handled = true;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        };
        col.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(WindowCard)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        col.DragLeave += (_, _) =>
        {
            col.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
            col.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBrush" : "CardBorderBrush");
        };
        col.Drop += (_, e) =>
        {
            col.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
            col.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBrush" : "CardBorderBrush");

            if (e.Data.GetData(typeof(WindowCard)) is WindowCard card)
            {
                e.Handled = true;
                try
                {
                    _modules.Move(card.Window, monitor.Display.Id, space.Id);
                }
                catch (Exception ex)
                {
                    _notify($"Unable to move window: {ex.Message}");
                }
            }
        };

        var root = new DockPanel();

        // Space Column Header
        var headerBorder = new Border
        {
            CornerRadius = new CornerRadius(8, 8, 0, 0),
            Padding = new Thickness(9, 7, 6, 7),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        headerBorder.SetResourceReference(Border.BackgroundProperty, isActive ? "AccentSubtleBrush" : "ControlBackgroundBrush");
        headerBorder.SetResourceReference(Border.BorderBrushProperty, isActive ? "AccentBorderBrush" : "DividerBrush");
        DockPanel.SetDock(headerBorder, Dock.Top);

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleArea = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (isActive)
        {
            var dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
            titleArea.Children.Add(dot);
        }

        if (isRenaming)
        {
            var renameBox = new TextBox
            {
                Style = (Style)Resources["FluentTextBoxStyle"],
                Text = _renameDraft,
                FontSize = 12,
                Padding = new Thickness(6, 2, 6, 2),
                MinWidth = 86,
                MaxWidth = 120
            };
            renameBox.Loaded += (_, _) =>
            {
                renameBox.Focus();
                renameBox.SelectAll();
            };
            renameBox.TextChanged += (_, _) => _renameDraft = renameBox.Text;
            renameBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    CommitRename(monitor.Display.Id, space.Id, renameBox.Text);
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CancelRename();
                }
            };
            renameBox.LostFocus += (_, _) =>
            {
                if (string.Equals(_renamingDisplayId, monitor.Display.Id, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_renamingSpaceId, space.Id, StringComparison.Ordinal))
                {
                    CommitRename(monitor.Display.Id, space.Id, renameBox.Text);
                }
            };
            titleArea.Children.Add(renameBox);
        }
        else
        {
            var nameLbl = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(space.Name) ? space.Id : space.Name,
                FontSize = 12,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Medium,
                MaxWidth = 104,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"{space.Name} (click to switch)"
            };
            nameLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            titleArea.Children.Add(nameLbl);
        }

        headerGrid.Children.Add(titleArea);

        // Space Toolbar: Move Left, Move Right, Rename, Close
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var leftBtn = CreateMiniIconButton(UiHelpers.Icons.ArrowLeft, "Move space left", index > 0);
        leftBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _modules.Reorder(monitor.Display.Id, space.Id, -1);
        };
        tools.Children.Add(leftBtn);

        var rightBtn = CreateMiniIconButton(UiHelpers.Icons.ArrowRight, "Move space right", index < totalSpaces - 1);
        rightBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _modules.Reorder(monitor.Display.Id, space.Id, 1);
        };
        tools.Children.Add(rightBtn);

        var renameBtn = CreateMiniIconButton(UiHelpers.Icons.Edit, "Rename space", true);
        renameBtn.Click += (_, e) =>
        {
            e.Handled = true;
            BeginRename(monitor.Display.Id, space.Id, space.Name);
        };
        tools.Children.Add(renameBtn);

        var closeBtn = CreateMiniIconButton(UiHelpers.Icons.Close, totalSpaces > 1 ? "Close space" : "Cannot close the last space", totalSpaces > 1);
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _modules.Close(monitor.Display.Id, space.Id);
        };
        tools.Children.Add(closeBtn);

        Grid.SetColumn(tools, 1);
        headerGrid.Children.Add(tools);
        headerBorder.Child = headerGrid;
        root.Children.Add(headerBorder);

        // Window Cards Body
        var bodyStack = new StackPanel { Margin = new Thickness(7, 7, 7, 7) };
        if (windows.Count == 0)
        {
            var emptyHint = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 18, 8, 18),
                Background = Brushes.Transparent
            };
            emptyHint.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            var emptyTxt = new TextBlock
            {
                Text = "Empty space · Click to switch\nor drop a window here",
                FontSize = 11,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            emptyTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            emptyHint.Child = emptyTxt;
            bodyStack.Children.Add(emptyHint);
        }
        else
        {
            foreach (var card in windows)
                bodyStack.Children.Add(BuildWindowCard(monitor, space, card));
        }

        root.Children.Add(bodyStack);
        col.Child = root;
        return col;
    }

    private Border BuildWindowCard(MonitorView monitor, SpaceInfo space, WindowCard card)
    {
        var w = card.Window;
        var cardBorder = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 6, 5, 6),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = Cursors.Hand,
            Tag = WindowCardTag
        };
        cardBorder.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
        cardBorder.SetResourceReference(Border.BorderBrushProperty, card.Pinned ? "AccentBorderBrush" : "CardBorderBrush");

        string appName = !string.IsNullOrWhiteSpace(w.Identity)
            ? w.Identity
            : (!string.IsNullOrWhiteSpace(w.Path) ? System.IO.Path.GetFileNameWithoutExtension(w.Path) : w.ClassName);
        cardBorder.ToolTip = $"{w.Title}\n{appName}{(card.Pinned ? " · Pinned" : "")}{(w.Minimized ? " · Minimized" : "")}\nClick to switch · Drag to move across spaces or monitors";

        cardBorder.MouseEnter += (_, _) => cardBorder.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
        cardBorder.MouseLeave += (_, _) => cardBorder.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");

        cardBorder.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindAncestor<Button>(d) is not null)
            {
                _dragCandidate = null;
                _dragSourceElement = null;
                return;
            }
            _pressedSpaceTile = null;
            _dragCandidate = card;
            _dragSourceElement = cardBorder;
            _dragStartPoint = e.GetPosition(this);
        };

        cardBorder.MouseLeftButtonUp += (_, e) =>
        {
            if (_dragCandidate is null || !ReferenceEquals(_dragSourceElement, cardBorder))
                return;
            _dragCandidate = null;
            _dragSourceElement = null;
            _pressedSpaceTile = null;
            if (e.OriginalSource is DependencyObject d && FindAncestor<Button>(d) is not null)
                return;
            e.Handled = true;
            ActivateWindowCard(card.Window);
        };

        // Accessible Move-To / Pin context menu
        cardBorder.ContextMenu = BuildWindowContextMenu(card);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var appIconSource = UiHelpers.GetAppIcon(w.Path);
        if (appIconSource is not null)
        {
            var img = new Image
            {
                Source = appIconSource,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            grid.Children.Add(img);
        }
        else
        {
            var fallback = new System.Windows.Shapes.Path
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.6,
                Margin = new Thickness(1, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Data = UiHelpers.Icons.AppWindow
            };
            fallback.SetResourceReference(Shape.StrokeProperty, "TextSecondaryBrush");
            grid.Children.Add(fallback);
        }

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleTxt = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(w.Title) ? (string.IsNullOrWhiteSpace(appName) ? "Untitled Window" : appName) : w.Title,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        textStack.Children.Add(titleTxt);

        var subParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(appName)) subParts.Add(appName);
        if (card.Pinned) subParts.Add("Pinned");
        else if (w.Minimized) subParts.Add("Minimized");

        if (subParts.Count > 0)
        {
            var subTxt = new TextBlock
            {
                Text = string.Join(" · ", subParts),
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subTxt.SetResourceReference(TextBlock.ForegroundProperty, card.Pinned ? "AccentBrush" : "TextMutedBrush");
            textStack.Children.Add(subTxt);
        }

        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        var pinBtn = new Button
        {
            Style = (Style)Resources["FluentGhostButtonStyle"],
            Width = 22,
            Height = 22,
            Padding = new Thickness(3),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = card.Pinned ? "Unpin from all spaces on monitor" : "Pin across all spaces on monitor"
        };
        if (card.Pinned)
            pinBtn.SetResourceReference(Button.BackgroundProperty, "AccentSubtleBrush");

        var pinIcon = new System.Windows.Shapes.Path
        {
            Width = 11,
            Height = 11,
            Stretch = Stretch.Uniform,
            Data = UiHelpers.Icons.Pin
        };
        pinIcon.SetResourceReference(Shape.FillProperty, card.Pinned ? "AccentBrush" : "TextMutedBrush");
        pinBtn.Content = pinIcon;
        pinBtn.Click += (_, e) =>
        {
            e.Handled = true;
            try
            {
                _modules.Pin(w, !card.Pinned);
            }
            catch (Exception ex)
            {
                _notify($"Unable to update pin state: {ex.Message}");
            }
        };

        Grid.SetColumn(pinBtn, 2);
        grid.Children.Add(pinBtn);

        cardBorder.Child = grid;
        return cardBorder;
    }

    private ContextMenu BuildWindowContextMenu(WindowCard card)
    {
        var menu = new ContextMenu
        {
            Resources = Resources,
            Style = (Style)Resources["FluentContextMenuStyle"]
        };
        menu.Opened += (_, _) => _activeContextMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeContextMenu, menu))
                _activeContextMenu = null;
            FlushPendingRefreshIfIdle();
        };
        var itemStyle = (Style)Resources["FluentMenuItemStyle"];

        var pinItem = new MenuItem
        {
            Header = card.Pinned ? "Unpin Window" : "Pin on All Spaces of Monitor",
            Style = itemStyle
        };
        pinItem.Click += (_, _) =>
        {
            try
            {
                _modules.Pin(card.Window, !card.Pinned);
            }
            catch (Exception ex)
            {
                _notify($"Unable to update pin state: {ex.Message}");
            }
        };
        menu.Items.Add(pinItem);

        var moveRoot = new MenuItem { Header = "Move to Space", Style = itemStyle };
        foreach (var mon in _modules.Monitors)
        {
            var m = mon;
            var monItem = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(m.Display.Name) ? m.Display.Id : m.Display.Name,
                Style = itemStyle
            };
            foreach (var sp in m.Spaces)
            {
                var s = sp;
                var spItem = new MenuItem
                {
                    Header = string.IsNullOrWhiteSpace(s.Name) ? s.Id : s.Name,
                    IsChecked = string.Equals(m.Display.Id, card.Window.DisplayId, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(s.Id, card.SpaceId, StringComparison.Ordinal),
                    Style = itemStyle
                };
                spItem.Click += (_, _) =>
                {
                    try
                    {
                        _modules.Move(card.Window, m.Display.Id, s.Id);
                    }
                    catch (Exception ex)
                    {
                        _notify($"Unable to move window: {ex.Message}");
                    }
                };
                monItem.Items.Add(spItem);
            }
            moveRoot.Items.Add(monItem);
        }
        menu.Items.Add(moveRoot);

        return menu;
    }

    private Button CreateMiniIconButton(Geometry iconData, string tooltip, bool enabled)
    {
        var btn = new Button
        {
            Style = (Style)Resources["FluentGhostButtonStyle"],
            Width = 20,
            Height = 20,
            Padding = new Thickness(3),
            Margin = new Thickness(1, 0, 0, 0),
            IsEnabled = enabled,
            ToolTip = tooltip
        };
        var path = new System.Windows.Shapes.Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = iconData
        };
        path.SetResourceReference(Shape.StrokeProperty, enabled ? "TextSecondaryBrush" : "TextMutedBrush");
        btn.Content = path;
        return btn;
    }

    private Border BuildPill(string text, string bgKey, string fgKey)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        pill.SetResourceReference(Border.BackgroundProperty, bgKey);
        var tb = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        pill.Child = tb;
        return pill;
    }

    private void BeginRename(string displayId, string spaceId, string currentName)
    {
        _renamingDisplayId = displayId;
        _renamingSpaceId = spaceId;
        _renameDraft = currentName ?? string.Empty;
        RebuildMonitors();
    }

    private void CommitRename(string displayId, string spaceId, string newName)
    {
        _renamingDisplayId = null;
        _renamingSpaceId = null;
        string trimmed = (newName ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            try
            {
                _modules.Rename(displayId, spaceId, trimmed);
            }
            catch (Exception ex)
            {
                _notify($"Unable to rename space: {ex.Message}");
            }
        }
        _pendingRefresh = false;
        RebuildMonitors();
    }

    private void CancelRename()
    {
        _renamingDisplayId = null;
        _renamingSpaceId = null;
        _renameDraft = string.Empty;
        _pendingRefresh = false;
        RebuildMonitors();
    }

    private void DismissOverview()
    {
        if (_isClosed)
            return;
        _isClosed = true;
        _activeContextMenu = null;
        _dragCandidate = null;
        _dragSourceElement = null;
        _pressedSpaceTile = null;
        _pendingRefresh = false;
        Close();
    }

    private void ActivateWindowCard(AppWindow window)
    {
        DismissOverview();
        try
        {
            _modules.Activate(window);
        }
        catch (Exception ex)
        {
            _notify($"Unable to switch to window: {ex.Message}");
        }
    }

    private void SwitchToSpace(string displayId, string spaceId)
    {
        DismissOverview();
        try
        {
            _modules.Switch(displayId, spaceId);
        }
        catch (Exception ex)
        {
            _notify($"Unable to switch space: {ex.Message}");
        }
    }

    private static bool IsExcludedFromSpaceClick(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is Button or TextBox)
                return true;
            if (current is Border border && ReferenceEquals(border.Tag, WindowCardTag))
                return true;
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private void EnableWorkspaces_Click(object sender, RoutedEventArgs e)
    {
        bool previous = _modules.Options.SpacesEnabled;
        _modules.Options.SpacesEnabled = true;
        try
        {
            _modules.Save();
            NotifyModulesChanged();
        }
        catch (Exception ex)
        {
            _modules.Options.SpacesEnabled = previous;
            _notify($"Unable to save workspace settings: {ex.Message}");
        }
    }

    private void RestoreAllButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _modules.RestoreAll();
        }
        catch (Exception ex)
        {
            _notify($"Unable to restore windows: {ex.Message}");
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _modules.Refresh();
        NotifyModulesChanged();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void OnWindowPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            if (!_isDraggingWindow && (_dragCandidate is not null || _pressedSpaceTile is not null || _pendingRefresh))
                ClearPointerStateAndFlush();
            return;
        }

        if (_dragCandidate is null || _dragSourceElement is null)
            return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var payload = _dragCandidate;
        var source = _dragSourceElement;
        _dragCandidate = null;
        _dragSourceElement = null;
        _pressedSpaceTile = null;
        _isDraggingWindow = true;
        try
        {
            DragDrop.DoDragDrop(source, new DataObject(typeof(WindowCard), payload), DragDropEffects.Move);
        }
        finally
        {
            _isDraggingWindow = false;
            FlushPendingRefreshIfIdle();
        }
    }

    private void OnWindowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingWindow)
            ClearPointerStateAndFlush();
    }

    private void OnWindowMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isClosed)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, FlushPendingRefreshIfIdle);
    }

    private void ClearPointerStateAndFlush()
    {
        _dragCandidate = null;
        _dragSourceElement = null;
        _pressedSpaceTile = null;
        FlushPendingRefreshIfIdle();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_renamingSpaceId is not null)
            {
                e.Handled = true;
                CancelRename();
                return;
            }
            e.Handled = true;
            Close();
        }
    }
}

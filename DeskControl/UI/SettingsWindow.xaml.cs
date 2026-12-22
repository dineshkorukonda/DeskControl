using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskControl.UI;

internal partial class SettingsWindow : Window
{
    private readonly IDesk _desk;
    private readonly Action _onConfigSaved;
    private readonly Action _onThemeChanged;
    private readonly Action<string> _notify;

    private int _uiUpdateDepth;
    private bool _isUpdatingUi => _uiUpdateDepth > 0;
    private bool _closedViaDone;

    private void RunUiUpdate(Action action)
    {
        _uiUpdateDepth++;
        try
        {
            action();
        }
        finally
        {
            _uiUpdateDepth--;
        }
    }
    private Profile? _selectedProfile;
    private string? _capturingActionKey;
    private bool _barSliderNeedsCommit;
    private BarEffect? _checkedEffectInProgress;
    private readonly Dictionary<string, TextBox> _keyTextBoxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _keyCaptureButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<BarEffect, BarEffectCard> _barEffectCards = new();

    private sealed record BarEffectCard(RadioButton Button, TextBlock Title, TextBlock Subtitle);

    private sealed record DeviceSelectItem(string? Id, string Label);
    private sealed record DeviceEntry(string Id, string OriginalName, string Kind);
    private sealed record DisplayChoice(string Id, string Label);
    private sealed record SpaceChoice(string Id, string Label);
    private sealed record WindowPickerChoice(AppWindow? Window, string Label);

    public SettingsWindow(IDesk desk, Action onConfigSaved, Action onThemeChanged, Action<string> notify)
    {
        _desk = desk;
        _onConfigSaved = onConfigSaved;
        _onThemeChanged = onThemeChanged;
        _notify = notify;

        RunUiUpdate(() =>
        {
            ThemeManager.EnsureStylesLoaded(Resources);
            InitializeComponent();
        });

        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closing += OnWindowClosing;
        SourceInitialized += (_, _) => ApplyChrome();

        ApplyTheme(ThemeManager.ResolveIsDark(_desk.Config.Theme));
        ReloadAll();
    }

    public void ApplyTheme(bool isDark)
    {
        ThemeManager.ApplyPalette(Resources, isDark);
        Icon = IconFactory.CreateWindowIcon(isDark);
        ApplyChrome();
    }

    private void ApplyChrome()
    {
        NativeMethods.ApplyWindowChromeAttributes(this, ThemeManager.ResolveIsDark(_desk.Config.Theme));
    }

    public void ReloadAll()
    {
        RunUiUpdate(() =>
        {
            LoadGeneralTab();
            LoadAudioTab();
            LoadCameraTab();
            LoadDevicesTab();
            LoadProfilesTab();
            LoadWorkspacesTab();
            LoadMouseKeysTab();
            LoadTaskbarTab();
            RefreshDiagnostics();
        });
    }

    public void RefreshLiveHardwareLists()
    {
        RunUiUpdate(() =>
        {
            LoadAudioTab();
            LoadDefaultCameraComboOnly();
            LoadProfileDeviceCombosOnly();
            if (NavDiagnostics.IsChecked == true)
                RefreshDiagnostics();
        });
    }

    public void RefreshLiveModuleStatus()
    {
        var modules = _desk.Modules;
        if (modules is null) return;

        RunUiUpdate(() =>
        {
            if (!CoreEnabledCheck.IsKeyboardFocusWithin)
            {
                CoreEnabledCheck.IsChecked = modules.Options.CoreEnabled;
                ApplyCoreEnabledState(modules.Options.CoreEnabled);
            }
            if (!SpacesEnabledCheck.IsKeyboardFocusWithin)
                SpacesEnabledCheck.IsChecked = modules.Options.SpacesEnabled;
            if (!SpacesCycleCheck.IsKeyboardFocusWithin)
                SpacesCycleCheck.IsChecked = modules.Options.Cycle;
            if (!SpacesFollowCheck.IsKeyboardFocusWithin)
                SpacesFollowCheck.IsChecked = modules.Options.FollowActivation;
            if (!SpacesOverlayCheck.IsKeyboardFocusWithin)
                SpacesOverlayCheck.IsChecked = modules.Options.Overlay;
            if (!NativeMouseCheck.IsKeyboardFocusWithin)
                NativeMouseCheck.IsChecked = modules.Options.NativeMouse;
            if (!KeepMouseNavCheck.IsKeyboardFocusWithin)
                KeepMouseNavCheck.IsChecked = modules.Options.KeepMouseNavigation;
            if (!BarEnabledCheck.IsKeyboardFocusWithin)
                BarEnabledCheck.IsChecked = modules.Options.Bar.Enabled;

            foreach (var kv in _keyTextBoxes)
            {
                if (!kv.Value.IsKeyboardFocusWithin && modules.Options.Keys.TryGetValue(kv.Key, out var val))
                {
                    string expected = val ?? string.Empty;
                    if (!string.Equals(kv.Value.Text, expected, StringComparison.Ordinal))
                        kv.Value.Text = expected;
                }
            }

            UpdateModulesStatusBanner(modules);
            BuildXMouseInstructions(modules);
            UpdateStyleStatusBanner(modules);
            UpdateBarEffectCards(modules);
            UpdateBarAppearanceAvailability(modules);

            if (!BarTintBox.IsKeyboardFocusWithin && TryNormalizeHexTint(modules.Options.Bar.Tint, out var validTint))
            {
                if (!string.Equals(BarTintBox.Text, validTint, StringComparison.Ordinal))
                    BarTintBox.Text = validTint;
                UpdateTintSwatch(validTint);
                SetTintValidationError(null);
            }
            if (!BarOpacitySlider.IsMouseCaptureWithin && !BarOpacityBox.IsKeyboardFocusWithin)
            {
                int opacity = Math.Clamp(modules.Options.Bar.Opacity, 0, 100);
                if ((int)Math.Round(BarOpacitySlider.Value) != opacity)
                    BarOpacitySlider.Value = opacity;
                string opText = opacity.ToString();
                if (!string.Equals(BarOpacityBox.Text, opText, StringComparison.Ordinal))
                    BarOpacityBox.Text = opText;
            }
            if (!BarBlurRadiusSlider.IsMouseCaptureWithin && !BarBlurRadiusBox.IsKeyboardFocusWithin)
            {
                int blurRadius = Math.Clamp(modules.Options.Bar.BlurRadius, 0, 90);
                if ((int)Math.Round(BarBlurRadiusSlider.Value) != blurRadius)
                    BarBlurRadiusSlider.Value = blurRadius;
                string blurText = blurRadius.ToString();
                if (!string.Equals(BarBlurRadiusBox.Text, blurText, StringComparison.Ordinal))
                    BarBlurRadiusBox.Text = blurText;
            }

            // Refresh open-window picker & display/space combos only when user is not actively typing/picking in Add Rule.
            if (!IsEditingRuleInputs() && !RuleWindowPickerCombo.IsDropDownOpen && !RuleDisplayCombo.IsDropDownOpen && !RuleSpaceCombo.IsDropDownOpen)
            {
                LoadRulePickers(modules);
            }

            if (NavDiagnostics.IsChecked == true)
                RefreshDiagnostics();
        });
    }

    private bool IsEditingRuleInputs()
    {
        return RulePathBox.IsKeyboardFocusWithin
            || RuleIdentityBox.IsKeyboardFocusWithin
            || RuleClassBox.IsKeyboardFocusWithin
            || RuleTitleBox.IsKeyboardFocusWithin
            || RuleCustomDisplayBox.IsKeyboardFocusWithin
            || RuleCustomSpaceBox.IsKeyboardFocusWithin;
    }

    private void LoadGeneralTab()
    {
        var cfg = _desk.Config;
        foreach (ComboBoxItem item in ThemeCombo.Items)
        {
            if (string.Equals(item.Tag as string, cfg.Theme, StringComparison.OrdinalIgnoreCase))
            {
                ThemeCombo.SelectedItem = item;
                break;
            }
        }
        if (ThemeCombo.SelectedItem is null && ThemeCombo.Items.Count > 0)
            ThemeCombo.SelectedIndex = 0;

        TopmostCheck.IsChecked = cfg.Topmost;
        StartupCheck.IsChecked = cfg.Startup;

        bool hasModules = _desk.Modules is not null;
        CoreFeatureCard.Visibility = hasModules ? Visibility.Visible : Visibility.Collapsed;
        bool coreEnabled = _desk.Modules?.Options.CoreEnabled ?? true;
        CoreEnabledCheck.IsChecked = coreEnabled;
        ApplyCoreEnabledState(coreEnabled);
    }

    private void ApplyCoreEnabledState(bool coreEnabled)
    {
        NavAudio.IsEnabled = coreEnabled;
        NavCamera.IsEnabled = coreEnabled;
        NavDevices.IsEnabled = coreEnabled;
        NavProfiles.IsEnabled = coreEnabled;
        SettingsBluetoothButton.IsEnabled = coreEnabled;
        SettingsRefreshDevicesButton.IsEnabled = coreEnabled;
        GeneralSoundShortcutBtn.IsEnabled = coreEnabled;
        GeneralCameraShortcutBtn.IsEnabled = coreEnabled;
        GeneralBluetoothShortcutBtn.IsEnabled = coreEnabled;

        if (!coreEnabled &&
            (NavAudio.IsChecked == true || NavCamera.IsChecked == true ||
             NavDevices.IsChecked == true || NavProfiles.IsChecked == true))
        {
            NavGeneral.IsChecked = true;
        }
    }

    private void LoadAudioTab()
    {
        BuildAudioSettingsList(AudioOutputsListStack, input: false, "No playback output devices detected.");
        BuildAudioSettingsList(AudioInputsListStack, input: true, "No microphone input devices detected.");
    }

    private void BuildAudioSettingsList(StackPanel host, bool input, string emptyText)
    {
        host.Children.Clear();
        var endpoints = _desk.Audio.Where(e => e.Input == input).OrderByDescending(e => e.Default).ThenByDescending(e => e.Available).ToList();
        if (endpoints.Count == 0)
        {
            host.Children.Add(new TextBlock { Text = emptyText, Style = (Style)Resources["MutedTextStyle"] });
            return;
        }

        foreach (var ep in endpoints)
        {
            var endpoint = ep;
            var row = new Border
            {
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Opacity = endpoint.Available ? 1.0 : 0.6
            };
            row.SetResourceReference(Border.BackgroundProperty, endpoint.Default ? "AccentSubtleBrush" : "CardBackgroundBrush");
            row.SetResourceReference(Border.BorderBrushProperty, endpoint.Default ? "AccentBorderBrush" : "CardBorderBrush");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameTxt = new TextBlock
            {
                Text = _desk.Name(endpoint.Id, endpoint.Name),
                FontSize = 12.5,
                FontWeight = endpoint.Default ? FontWeights.SemiBold : FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            info.Children.Add(nameTxt);
            var subTxt = new TextBlock
            {
                Text = $"{(endpoint.Default ? "Default · " : "")}{endpoint.State} · {(endpoint.Muted ? "Muted" : $"{endpoint.Volume}%")}",
                FontSize = 11
            };
            subTxt.SetResourceReference(TextBlock.ForegroundProperty, endpoint.Default ? "AccentBrush" : "TextMutedBrush");
            info.Children.Add(subTxt);
            grid.Children.Add(info);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (endpoint.Available && !endpoint.Default)
            {
                var setBtn = new Button
                {
                    Style = (Style)Resources["FluentButtonStyle"],
                    Content = "Set Default",
                    Padding = new Thickness(9, 4, 9, 4),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                setBtn.Click += (_, _) => _desk.Select(endpoint.Id);
                actions.Children.Add(setBtn);
            }
            if (endpoint.Available)
            {
                var muteBtn = new Button
                {
                    Style = (Style)Resources["FluentButtonStyle"],
                    Content = endpoint.Muted ? "Unmute" : "Mute",
                    Padding = new Thickness(9, 4, 9, 4),
                    FontSize = 11.5
                };
                muteBtn.Click += (_, _) => _desk.Mute(endpoint.Id, !endpoint.Muted);
                actions.Children.Add(muteBtn);
            }
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);

            row.Child = grid;
            host.Children.Add(row);
        }
    }

    private void LoadCameraTab()
    {
        var cfg = _desk.Config;
        MirrorCheck.IsChecked = cfg.Mirror;
        PreferExternalCheck.IsChecked = cfg.PreferExternal;
        LoadDefaultCameraComboOnly();
        DefaultCameraIdBox.Text = cfg.CameraId ?? string.Empty;
    }

    private void LoadDevicesTab()
    {
        var cfg = _desk.Config;
        int lowBattery = Math.Clamp(cfg.LowBattery, 5, 80);
        LowBatterySlider.Value = lowBattery;
        LowBatteryBox.Text = lowBattery.ToString();

        int refreshMinutes = Math.Clamp(cfg.RefreshMinutes, 1, 120);
        RefreshMinutesSlider.Value = refreshMinutes;
        RefreshMinutesBox.Text = refreshMinutes.ToString();

        RebuildDevicesList();
    }

    private void LoadDefaultCameraComboOnly()
    {
        var cfg = _desk.Config;
        var camItems = new List<DeviceSelectItem> { new(null, "(Automatic — use preference)") };
        foreach (var cam in _desk.Cameras)
        {
            string label = cam.External ? $"{_desk.Name(cam.Id, cam.Name)} (External)" : _desk.Name(cam.Id, cam.Name);
            camItems.Add(new DeviceSelectItem(cam.Id, label));
        }
        if (!string.IsNullOrWhiteSpace(cfg.CameraId) &&
            !camItems.Any(c => string.Equals(c.Id, cfg.CameraId, StringComparison.OrdinalIgnoreCase)))
        {
            camItems.Add(new DeviceSelectItem(cfg.CameraId, $"Offline / Custom ({cfg.CameraId})"));
        }

        DefaultCameraCombo.ItemsSource = camItems;
        DefaultCameraCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        DefaultCameraCombo.SelectedItem = camItems.FirstOrDefault(c => string.Equals(c.Id, cfg.CameraId, StringComparison.OrdinalIgnoreCase))
            ?? camItems[0];
    }

    private void LoadProfilesTab()
    {
        var profiles = _desk.Config.Profiles;
        int prevIndex = _selectedProfile is not null ? profiles.IndexOf(_selectedProfile) : 0;

        ProfileListBox.ItemsSource = null;
        ProfileListBox.ItemsSource = profiles;
        ProfileListBox.DisplayMemberPath = nameof(Profile.Name);

        if (profiles.Count > 0)
        {
            int idx = prevIndex >= 0 && prevIndex < profiles.Count ? prevIndex : 0;
            ProfileListBox.SelectedIndex = idx;
            _selectedProfile = profiles[idx];
            LoadSelectedProfileEditor();
            ProfileEditorCard.IsEnabled = true;
        }
        else
        {
            _selectedProfile = null;
            ProfileEditorCard.IsEnabled = false;
        }

        RemoveProfileButton.IsEnabled = profiles.Count > 1;
    }

    private static bool IsDefaultAutoProfile(Profile p) => p.Preset >= 0;

    private static string GetProfileMatchingHint(Profile p) => p.Preset switch
    {
        0 => "Automatic Work: chooses EarPods when connected, otherwise Echo Dot; leaves mic and camera unchanged.",
        1 => "Automatic Meeting: requires EarPods for output and mic, with optional Logitech camera preview.",
        2 => "Automatic Laptop: selects internal speakers, microphone, and built-in camera.",
        >= 0 => $"Default profile \"{p.Name.Trim()}\" automatically chooses matching devices when left on Automatic.",
        _ => "Custom profile: devices left as \"Leave unchanged\" stay on their current selection."
    };

    private void LoadSelectedProfileEditor()
    {
        RunUiUpdate(() =>
        {
            var p = _selectedProfile;
            if (p is null) return;

            ProfileNameBox.Text = p.Name;
            LoadProfileDeviceCombosOnly();
            ProfileOutputIdBox.Text = p.OutputId ?? string.Empty;
            ProfileInputIdBox.Text = p.InputId ?? string.Empty;
            ProfileCameraIdBox.Text = p.CameraId ?? string.Empty;

            bool hasVol = p.Volume.HasValue;
            ProfileVolumeEnableCheck.IsChecked = hasVol;
            ProfileVolumeControls.IsEnabled = hasVol;
            int vol = Math.Clamp(p.Volume ?? 50, 0, 100);
            ProfileVolumeSlider.Value = vol;
            ProfileVolumeBox.Text = vol.ToString();

            ProfileShortcutBox.Text = p.Shortcut ?? string.Empty;
        });
    }

    private void LoadProfileDeviceCombosOnly()
    {
        var p = _selectedProfile;
        if (p is null) return;

        bool isAutoProfile = IsDefaultAutoProfile(p);
        string nullLabel = isAutoProfile
            ? $"(Automatic — match {p.Name.Trim()})"
            : "(Leave unchanged)";

        ProfileMatchingHintText.Text = GetProfileMatchingHint(p);

        var outputs = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var ep in _desk.Audio.Where(a => !a.Input))
            outputs.Add(new DeviceSelectItem(ep.Id, $"{_desk.Name(ep.Id, ep.Name)}{(ep.Available ? "" : $" [{ep.State}]")}"));
        if (!string.IsNullOrWhiteSpace(p.OutputId) && !outputs.Any(o => string.Equals(o.Id, p.OutputId, StringComparison.OrdinalIgnoreCase)))
            outputs.Add(new DeviceSelectItem(p.OutputId, $"Offline / Custom ({p.OutputId})"));

        ProfileOutputCombo.ItemsSource = outputs;
        ProfileOutputCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileOutputCombo.SelectedItem = outputs.FirstOrDefault(o => string.Equals(o.Id, p.OutputId, StringComparison.OrdinalIgnoreCase)) ?? outputs[0];

        var inputs = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var ep in _desk.Audio.Where(a => a.Input))
            inputs.Add(new DeviceSelectItem(ep.Id, $"{_desk.Name(ep.Id, ep.Name)}{(ep.Available ? "" : $" [{ep.State}]")}"));
        if (!string.IsNullOrWhiteSpace(p.InputId) && !inputs.Any(i => string.Equals(i.Id, p.InputId, StringComparison.OrdinalIgnoreCase)))
            inputs.Add(new DeviceSelectItem(p.InputId, $"Offline / Custom ({p.InputId})"));

        ProfileInputCombo.ItemsSource = inputs;
        ProfileInputCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileInputCombo.SelectedItem = inputs.FirstOrDefault(i => string.Equals(i.Id, p.InputId, StringComparison.OrdinalIgnoreCase)) ?? inputs[0];

        var cams = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var c in _desk.Cameras)
            cams.Add(new DeviceSelectItem(c.Id, c.External ? $"{_desk.Name(c.Id, c.Name)} (External)" : _desk.Name(c.Id, c.Name)));
        if (!string.IsNullOrWhiteSpace(p.CameraId) && !cams.Any(c => string.Equals(c.Id, p.CameraId, StringComparison.OrdinalIgnoreCase)))
            cams.Add(new DeviceSelectItem(p.CameraId, $"Offline / Custom ({p.CameraId})"));

        ProfileCameraCombo.ItemsSource = cams;
        ProfileCameraCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileCameraCombo.SelectedItem = cams.FirstOrDefault(c => string.Equals(c.Id, p.CameraId, StringComparison.OrdinalIgnoreCase)) ?? cams[0];
    }

    #region Workspaces Tab

    private void LoadWorkspacesTab()
    {
        var modules = _desk.Modules;
        bool hasModules = modules is not null;
        WorkspacesHeaderActions.Visibility = hasModules ? Visibility.Visible : Visibility.Collapsed;
        WorkspacesUnavailableCard.Visibility = hasModules ? Visibility.Collapsed : Visibility.Visible;
        WorkspacesContentStack.Visibility = hasModules ? Visibility.Visible : Visibility.Collapsed;
        if (modules is null) return;

        var opts = modules.Options;
        SpacesEnabledCheck.IsChecked = opts.SpacesEnabled;
        SpacesCycleCheck.IsChecked = opts.Cycle;
        SpacesFollowCheck.IsChecked = opts.FollowActivation;
        SpacesOverlayCheck.IsChecked = opts.Overlay;

        int overlayMs = Math.Clamp(opts.OverlayMs, 250, 4000);
        OverlayMsSlider.Value = overlayMs;
        OverlayMsBox.Text = opts.OverlayMs.ToString();

        RebuildRulesList(modules);
        LoadRulePickers(modules);
    }

    private void LoadRulePickers(IModules modules)
    {
        var windowChoices = new List<WindowPickerChoice> { new(null, "Fill from open window...") };
        foreach (var mon in modules.Monitors)
        {
            foreach (var wc in mon.Windows)
            {
                string title = string.IsNullOrWhiteSpace(wc.Window.Title) ? wc.Window.Identity : wc.Window.Title;
                string label = $"{title} ({mon.Display.Name})";
                windowChoices.Add(new WindowPickerChoice(wc.Window, label));
            }
        }
        RuleWindowPickerCombo.ItemsSource = windowChoices;
        RuleWindowPickerCombo.DisplayMemberPath = nameof(WindowPickerChoice.Label);
        RuleWindowPickerCombo.SelectedIndex = 0;

        string? prevDisplay = (RuleDisplayCombo.SelectedItem as DisplayChoice)?.Id;
        var displays = modules.Monitors
            .Select(m => new DisplayChoice(m.Display.Id, string.IsNullOrWhiteSpace(m.Display.Name) ? m.Display.Id : m.Display.Name))
            .ToList();
        RuleDisplayCombo.ItemsSource = displays;
        RuleDisplayCombo.DisplayMemberPath = nameof(DisplayChoice.Label);
        if (displays.Count > 0)
        {
            var match = displays.FirstOrDefault(d => string.Equals(d.Id, prevDisplay, StringComparison.OrdinalIgnoreCase)) ?? displays[0];
            RuleDisplayCombo.SelectedItem = match;
            LoadRuleSpacesForDisplay(modules, match.Id);
        }
        else
        {
            RuleSpaceCombo.ItemsSource = Array.Empty<SpaceChoice>();
        }
    }

    private void LoadRuleSpacesForDisplay(IModules modules, string? displayId)
    {
        string? prevSpace = (RuleSpaceCombo.SelectedItem as SpaceChoice)?.Id;
        var mon = modules.Monitors.FirstOrDefault(m => string.Equals(m.Display.Id, displayId, StringComparison.OrdinalIgnoreCase));
        var spaces = mon?.Spaces
            .Select(s => new SpaceChoice(s.Id, string.IsNullOrWhiteSpace(s.Name) ? s.Id : s.Name))
            .ToList() ?? [];

        RuleSpaceCombo.ItemsSource = spaces;
        RuleSpaceCombo.DisplayMemberPath = nameof(SpaceChoice.Label);
        if (spaces.Count > 0)
        {
            RuleSpaceCombo.SelectedItem = spaces.FirstOrDefault(s => string.Equals(s.Id, prevSpace, StringComparison.Ordinal)) ?? spaces[0];
        }
    }

    private void RebuildRulesList(IModules modules)
    {
        RulesListStack.Children.Clear();
        var rules = modules.Options.Rules;
        if (rules.Count == 0)
        {
            RulesListStack.Children.Add(new TextBlock
            {
                Text = "No placement rules configured yet.",
                Style = (Style)Resources["MutedTextStyle"],
                Margin = new Thickness(2, 2, 2, 4)
            });
            return;
        }

        foreach (var rule in rules.ToList())
        {
            var r = rule;
            var row = new Border
            {
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1)
            };
            row.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var matchers = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.Path)) matchers.Add($"Path: {r.Path}");
            if (!string.IsNullOrWhiteSpace(r.Identity)) matchers.Add($"Identity: {r.Identity}");
            if (!string.IsNullOrWhiteSpace(r.ClassName)) matchers.Add($"Class: {r.ClassName}");
            if (!string.IsNullOrWhiteSpace(r.TitleContains)) matchers.Add($"Title: \"{r.TitleContains}\"");
            if (matchers.Count == 0) matchers.Add("(Any window)");

            string targetLabel = FormatRuleTarget(modules, r.DisplayId, r.SpaceId);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var mainTxt = new TextBlock
            {
                Text = string.Join("  ·  ", matchers),
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                TextWrapping = TextWrapping.Wrap
            };
            textStack.Children.Add(mainTxt);

            var targetTxt = new TextBlock
            {
                Text = $"Assign to {targetLabel}",
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 0)
            };
            targetTxt.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            textStack.Children.Add(targetTxt);
            grid.Children.Add(textStack);

            var delBtn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = "Delete",
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            delBtn.Click += (_, _) =>
            {
                int idx = modules.Options.Rules.IndexOf(r);
                modules.Options.Rules.Remove(r);
                if (!SaveModulesChanges())
                {
                    if (idx >= 0 && idx <= modules.Options.Rules.Count)
                        modules.Options.Rules.Insert(idx, r);
                    else
                        modules.Options.Rules.Add(r);
                    return;
                }
                RebuildRulesList(modules);
            };
            Grid.SetColumn(delBtn, 1);
            grid.Children.Add(delBtn);

            row.Child = grid;
            RulesListStack.Children.Add(row);
        }
    }

    private static string FormatRuleTarget(IModules modules, string displayId, string spaceId)
    {
        var mon = modules.Monitors.FirstOrDefault(m => string.Equals(m.Display.Id, displayId, StringComparison.OrdinalIgnoreCase));
        string dispName = mon is not null && !string.IsNullOrWhiteSpace(mon.Display.Name) ? mon.Display.Name : displayId;
        var sp = mon?.Spaces.FirstOrDefault(s => string.Equals(s.Id, spaceId, StringComparison.Ordinal));
        string spName = sp is not null && !string.IsNullOrWhiteSpace(sp.Name) ? sp.Name : spaceId;
        return $"{dispName} → {spName}";
    }

    #endregion

    #region Mouse & Keyboard Tab

    private void LoadMouseKeysTab()
    {
        var modules = _desk.Modules;
        bool hasModules = modules is not null;
        MouseKeysUnavailableCard.Visibility = hasModules ? Visibility.Collapsed : Visibility.Visible;
        MouseKeysContentStack.Visibility = hasModules ? Visibility.Visible : Visibility.Collapsed;
        if (modules is null) return;

        NativeMouseCheck.IsChecked = modules.Options.NativeMouse;
        KeepMouseNavCheck.IsChecked = modules.Options.KeepMouseNavigation;

        UpdateModulesStatusBanner(modules);
        RebuildKeysList(modules);
        BuildXMouseInstructions(modules);
    }

    private void UpdateModulesStatusBanner(IModules modules)
    {
        string status = string.IsNullOrWhiteSpace(modules.Status) ? "Ready" : modules.Status;
        ModulesStatusText.Text = status;

        bool hasConflict = status.Contains("conflict", StringComparison.OrdinalIgnoreCase)
            || status.Contains("error", StringComparison.OrdinalIgnoreCase)
            || status.Contains("fail", StringComparison.OrdinalIgnoreCase)
            || status.Contains("unavailable", StringComparison.OrdinalIgnoreCase);

        if (hasConflict)
        {
            ModulesStatusBanner.SetResourceReference(Border.BackgroundProperty, "WarningSubtleBrush");
            ModulesStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
        }
        else
        {
            ModulesStatusBanner.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
            ModulesStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }
    }

    private void RebuildKeysList(IModules modules)
    {
        KeysListStack.Children.Clear();
        _keyTextBoxes.Clear();
        _keyCaptureButtons.Clear();
        _capturingActionKey = null;

        var keys = modules.Options.Keys;
        if (keys.Count == 0)
        {
            KeysListStack.Children.Add(new TextBlock
            {
                Text = "No configurable workspace actions reported.",
                Style = (Style)Resources["MutedTextStyle"]
            });
            return;
        }

        foreach (var kv in keys)
        {
            string actionKey = kv.Key;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            labelStack.Children.Add(new TextBlock
            {
                Text = actionKey,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            row.Children.Add(labelStack);

            var box = new TextBox
            {
                Style = (Style)Resources["FluentTextBoxStyle"],
                Text = kv.Value ?? string.Empty,
                ToolTip = "Type a shortcut (e.g. Ctrl+Alt+Left) or click Capture"
            };
            box.LostFocus += (_, _) => CommitKeyBinding(actionKey, box.Text);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitKeyBinding(actionKey, box.Text);
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
            };
            box.PreviewKeyDown += (_, e) =>
            {
                if (string.Equals(_capturingActionKey, actionKey, StringComparison.Ordinal))
                    HandleShortcutCaptureKeyDown(actionKey, box, e);
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            _keyTextBoxes[actionKey] = box;

            var captureBtn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = "Capture",
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 11.5
            };
            captureBtn.Click += (_, _) => ToggleShortcutCapture(actionKey);
            Grid.SetColumn(captureBtn, 2);
            row.Children.Add(captureBtn);
            _keyCaptureButtons[actionKey] = captureBtn;

            var clearBtn = new Button
            {
                Style = (Style)Resources["FluentButtonStyle"],
                Content = "Clear",
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 11.5
            };
            clearBtn.Click += (_, _) =>
            {
                _capturingActionKey = null;
                UpdateCaptureButtonVisuals();
                box.Text = string.Empty;
                CommitKeyBinding(actionKey, string.Empty);
            };
            Grid.SetColumn(clearBtn, 3);
            row.Children.Add(clearBtn);

            KeysListStack.Children.Add(row);
        }
    }

    private void ToggleShortcutCapture(string actionKey)
    {
        if (string.Equals(_capturingActionKey, actionKey, StringComparison.Ordinal))
        {
            _capturingActionKey = null;
            UpdateCaptureButtonVisuals();
            return;
        }

        _capturingActionKey = actionKey;
        UpdateCaptureButtonVisuals();
        if (_keyTextBoxes.TryGetValue(actionKey, out var box))
            box.Focus();
    }

    private void UpdateCaptureButtonVisuals()
    {
        foreach (var kv in _keyCaptureButtons)
        {
            bool active = string.Equals(kv.Key, _capturingActionKey, StringComparison.Ordinal);
            kv.Value.Content = active ? "Press keys..." : "Capture";
            if (active)
                kv.Value.SetResourceReference(Button.BorderBrushProperty, "AccentBrush");
            else
                kv.Value.SetResourceReference(Button.BorderBrushProperty, "ControlBorderBrush");
        }
    }

    private void HandleShortcutCaptureKeyDown(string actionKey, TextBox box, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            _capturingActionKey = null;
            UpdateCaptureButtonVisuals();
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None)
            return;

        string shortcut = FormatCapturedShortcut(mods, key);
        _capturingActionKey = null;
        UpdateCaptureButtonVisuals();
        box.Text = shortcut;
        CommitKeyBinding(actionKey, shortcut);
        e.Handled = true;
    }

    private void CommitKeyBinding(string actionKey, string? rawText)
    {
        if (_isUpdatingUi) return;
        var modules = _desk.Modules;
        if (modules is null) return;

        string next = (rawText ?? string.Empty).Trim();
        modules.Options.Keys.TryGetValue(actionKey, out var prev);
        if (string.Equals(prev ?? string.Empty, next, StringComparison.Ordinal))
            return;

        modules.Options.Keys[actionKey] = next;
        SaveModulesChanges();
        UpdateModulesStatusBanner(modules);
        BuildXMouseInstructions(modules);
    }

    private void BuildXMouseInstructions(IModules modules)
    {
        var sb = new StringBuilder();
        sb.AppendLine("1. Open X-Mouse Button Control and select the target mouse button (e.g., Mouse Button 4, Mouse Button 5, or Wheel Tilt).");
        sb.AppendLine("2. Set the action dropdown to \"Simulated Keys (undefined)\" and choose \"1 As mouse button is pressed\".");
        sb.AppendLine("3. Enter the X-Mouse simulated key sequence matching your current Workspace Shortcuts:");

        var activeBindings = modules.Options.Keys
            .Where(k => !string.IsNullOrWhiteSpace(k.Value))
            .ToList();

        if (activeBindings.Count == 0)
        {
            sb.AppendLine("   • No workspace shortcuts are currently assigned above.");
        }
        else
        {
            foreach (var kv in activeBindings)
                sb.AppendLine($"   • {kv.Key}: {kv.Value}  →  {ToXMouseSimulatedKeys(kv.Value)}");
        }

        sb.Append($"4. NativeMouse is {(modules.Options.NativeMouse ? "On" : "Off")} and KeepMouseNavigation is {(modules.Options.KeepMouseNavigation ? "On" : "Off")}. If using X-Mouse simulated keys instead of DeskControl's mouse hook, keep \"Enable native mouse button workspace switching\" off.");
        XMouseGuideText.Text = sb.ToString();
    }

    private static string ToXMouseSimulatedKeys(string chord)
    {
        if (string.IsNullOrWhiteSpace(chord)) return "";
        var parts = chord.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return chord;

        var sb = new StringBuilder();
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i];
            string lower = token.ToLowerInvariant();
            if (i < parts.Length - 1)
            {
                sb.Append(lower switch
                {
                    "ctrl" or "control" => "{CTRL}",
                    "alt" => "{ALT}",
                    "shift" => "{SHIFT}",
                    "win" or "windows" => "{LWIN}",
                    _ => $"{{{token.ToUpperInvariant()}}}"
                });
            }
            else
            {
                sb.Append(lower switch
                {
                    "left" => "{LEFT}",
                    "right" => "{RIGHT}",
                    "up" => "{UP}",
                    "down" => "{DOWN}",
                    "space" => "{SPACE}",
                    "enter" or "return" => "{RETURN}",
                    "tab" => "{TAB}",
                    "escape" or "esc" => "{ESCAPE}",
                    _ when token.Length == 1 => token.ToLowerInvariant(),
                    _ => $"{{{token.ToUpperInvariant()}}}"
                });
            }
        }
        return sb.ToString();
    }

    #endregion

    #region Taskbar Appearance Tab

    private void LoadTaskbarTab()
    {
        var modules = _desk.Modules;
        bool hasModules = modules is not null;
        TaskbarUnavailableCard.Visibility = hasModules ? Visibility.Collapsed : Visibility.Visible;
        TaskbarContentStack.Visibility = hasModules ? Visibility.Visible : Visibility.Collapsed;
        if (modules is null) return;

        var bar = modules.Options.Bar;
        BarEnabledCheck.IsChecked = bar.Enabled;
        UpdateStyleStatusBanner(modules);
        BuildBarEffectButtons(modules);
        UpdateBarAppearanceAvailability(modules);

        string tint = TryNormalizeHexTint(bar.Tint, out var validTint) ? validTint : "#101010";
        BarTintBox.Text = tint;
        UpdateTintSwatch(tint);
        SetTintValidationError(null);

        int opacity = Math.Clamp(bar.Opacity, 0, 100);
        BarOpacitySlider.Value = opacity;
        BarOpacityBox.Text = opacity.ToString();

        int blurRadius = Math.Clamp(bar.BlurRadius, 0, 90);
        BarBlurRadiusSlider.Value = blurRadius;
        BarBlurRadiusBox.Text = blurRadius.ToString();

        foreach (ComboBoxItem item in BarThemeCombo.Items)
        {
            if (string.Equals(item.Tag as string, bar.Theme, StringComparison.OrdinalIgnoreCase))
            {
                BarThemeCombo.SelectedItem = item;
                break;
            }
        }
        if (BarThemeCombo.SelectedItem is null && BarThemeCombo.Items.Count > 0)
            BarThemeCombo.SelectedIndex = 0;
    }

    private void UpdateBarAppearanceAvailability(IModules modules)
    {
        bool supportsCustomBar = modules.SupportedEffects.Any(e => e != BarEffect.Default);
        BarEffect activeEffect = supportsCustomBar && modules.SupportedEffects.Contains(modules.Options.Bar.Effect)
            ? modules.Options.Bar.Effect
            : BarEffect.Default;

        if (!supportsCustomBar)
        {
            string reason = string.IsNullOrWhiteSpace(modules.StyleStatus)
                ? "Only the stock Default effect is available."
                : modules.StyleStatus;
            BarEffectsCompatibilityNote.Text = reason;
            BarAppearanceUnsupportedNote.Text = reason;
            BarAppearanceUnsupportedNote.Visibility = Visibility.Visible;
            BarAppearanceControlsPanel.IsEnabled = false;
            BarAppearanceControlsPanel.Opacity = 0.48;
            BarBlurRadiusRow.Visibility = Visibility.Collapsed;
            return;
        }

        bool allSupported = Enum.GetValues<BarEffect>().All(e => modules.SupportedEffects.Contains(e));
        bool acrylicUnsupported = !modules.SupportedEffects.Contains(BarEffect.Acrylic);
        BarEffectsCompatibilityNote.Text = allSupported
            ? "Select an effect to enable customization, or Default for stock taskbar."
            : acrylicUnsupported
                ? "Select an effect to enable customization. Acrylic is unavailable because it appeared fully clear in Windows testing."
                : "Unavailable effects are disabled. Select an effect to enable customization.";

        bool supportsTint = activeEffect is BarEffect.Solid or BarEffect.Translucent or BarEffect.Blur or BarEffect.Acrylic;
        bool supportsOpacity = activeEffect is BarEffect.Translucent or BarEffect.Blur or BarEffect.Acrylic;
        bool supportsBlur = activeEffect == BarEffect.Blur;
        bool panelEnabled = supportsTint || supportsOpacity || supportsBlur;

        BarAppearanceControlsPanel.IsEnabled = panelEnabled;
        BarAppearanceControlsPanel.Opacity = panelEnabled ? 1.0 : 0.48;

        BarTintRow.IsEnabled = supportsTint;
        BarTintRow.Opacity = supportsTint ? 1.0 : 0.45;

        BarOpacityRow.IsEnabled = supportsOpacity;
        BarOpacityRow.Opacity = supportsOpacity ? 1.0 : 0.45;

        BarBlurRadiusRow.Visibility = supportsBlur ? Visibility.Visible : Visibility.Collapsed;
        BarBlurRadiusRow.IsEnabled = supportsBlur;
        BarBlurRadiusRow.Opacity = supportsBlur ? 1.0 : 0.45;

        if (!panelEnabled)
        {
            BarAppearanceUnsupportedNote.Text = activeEffect == BarEffect.Transparent
                ? "Transparent uses full transparency; tint, opacity, and blur radius do not apply."
                : "Default uses the stock Windows taskbar appearance; tint, opacity, and blur radius do not apply.";
            BarAppearanceUnsupportedNote.Visibility = Visibility.Visible;
        }
        else if (activeEffect == BarEffect.Solid)
        {
            BarAppearanceUnsupportedNote.Text = "Solid uses tint color only; opacity and blur radius do not apply.";
            BarAppearanceUnsupportedNote.Visibility = Visibility.Visible;
        }
        else
        {
            BarAppearanceUnsupportedNote.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateStyleStatusBanner(IModules modules)
    {
        StyleStatusText.Text = string.IsNullOrWhiteSpace(modules.StyleStatus)
            ? "Ready"
            : modules.StyleStatus;
    }

    private void BuildBarEffectButtons(IModules modules)
    {
        if (_barEffectCards.Count == Enum.GetValues<BarEffect>().Length && BarEffectsPanel.Children.Count == _barEffectCards.Count)
        {
            UpdateBarEffectCards(modules);
            return;
        }

        BarEffectsPanel.Children.Clear();
        _barEffectCards.Clear();

        var cardStyle = (Style)Resources["BarEffectRadioButtonStyle"];
        foreach (var effect in Enum.GetValues<BarEffect>())
        {
            var rb = new RadioButton
            {
                Style = cardStyle,
                GroupName = "BarEffectsGroup"
            };
            AutomationProperties.SetName(rb, effect.ToString());
            AutomationProperties.SetAutomationId(rb, $"BarEffect_{effect}");

            var inner = new StackPanel();
            var title = new TextBlock
            {
                Text = effect.ToString(),
                FontSize = 12.5
            };
            var sub = new TextBlock
            {
                FontSize = 10.5,
                Margin = new Thickness(0, 1, 0, 0)
            };
            inner.Children.Add(title);
            inner.Children.Add(sub);
            rb.Content = inner;

            var fx = effect;
            rb.PreviewMouseLeftButtonDown += (_, _) => _checkedEffectInProgress = null;
            rb.PreviewKeyDown += (_, _) => _checkedEffectInProgress = null;
            rb.Checked += (_, _) =>
            {
                if (_isUpdatingUi) return;
                _checkedEffectInProgress = fx;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_checkedEffectInProgress == fx)
                        _checkedEffectInProgress = null;
                }, System.Windows.Threading.DispatcherPriority.Input);
                SelectBarEffect(fx);
            };
            rb.Click += (_, _) =>
            {
                if (_isUpdatingUi) return;
                if (_checkedEffectInProgress == fx)
                {
                    _checkedEffectInProgress = null;
                    return;
                }
                SelectBarEffect(fx);
            };

            _barEffectCards[effect] = new BarEffectCard(rb, title, sub);
            BarEffectsPanel.Children.Add(rb);
        }

        UpdateBarEffectCards(modules);
    }

    private void UpdateBarEffectCards(IModules modules)
    {
        var supported = new HashSet<BarEffect>(modules.SupportedEffects);
        bool supportsCustomBar = supported.Any(e => e != BarEffect.Default);
        bool barEnabled = modules.Options.Bar.Enabled;
        bool styleReady = modules.StyleReady;

        foreach (var (effect, card) in _barEffectCards)
        {
            bool isSupported = supported.Contains(effect);
            bool isSelected = modules.Options.Bar.Effect == effect;

            card.Button.IsEnabled = isSupported;
            card.Button.IsChecked = isSelected;
            string tip = isSupported
                ? $"Apply {effect} taskbar effect"
                : effect == BarEffect.Acrylic && supportsCustomBar
                    ? "Acrylic is unavailable because it appeared fully clear in Windows testing."
                    : $"{effect} is unavailable";
            card.Button.ToolTip = tip;
            AutomationProperties.SetHelpText(card.Button, tip);

            card.Title.FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium;
            card.Subtitle.Text = !isSupported
                ? "Unavailable"
                : isSelected
                    ? (effect == BarEffect.Default
                        ? "Selected"
                        : (!barEnabled ? "Selected (off)" : (styleReady ? "Active" : "Selected")))
                    : "Supported";
            card.Subtitle.SetResourceReference(TextBlock.ForegroundProperty, isSelected ? "AccentBrush" : "TextMutedBrush");
        }
    }

    private void SelectBarEffect(BarEffect fx)
    {
        if (_desk.Modules is not { } modules) return;
        if (!modules.SupportedEffects.Contains(fx)) return;

        bool needsEnableOrRetry = fx != BarEffect.Default && (!modules.Options.Bar.Enabled || !modules.StyleReady);
        if (modules.Options.Bar.Effect == fx && !needsEnableOrRetry)
            return;

        modules.Options.Bar.Effect = fx;
        if (fx != BarEffect.Default)
        {
            modules.Options.Bar.Enabled = true;
            RunUiUpdate(() => BarEnabledCheck.IsChecked = true);
        }

        SaveModulesChanges();
        RunUiUpdate(() =>
        {
            UpdateBarEffectCards(modules);
            UpdateBarAppearanceAvailability(modules);
        });
        UpdateStyleStatusBanner(modules);
    }

    private static bool TryNormalizeHexTint(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string trimmed = raw.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
            return false;

        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
                return false;
        }

        normalized = trimmed.ToUpperInvariant();
        return true;
    }

    private void SetTintValidationError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            BarTintValidationText.Visibility = Visibility.Collapsed;
            BarTintValidationText.Text = string.Empty;
            BarTintBox.ClearValue(BorderBrushProperty);
        }
        else
        {
            BarTintValidationText.Text = message;
            BarTintValidationText.Visibility = Visibility.Visible;
            BarTintBox.SetResourceReference(BorderBrushProperty, "DangerBrush");
        }
    }

    private void UpdateTintSwatch(string? hex)
    {
        try
        {
            if (TryNormalizeHexTint(hex, out var normalized) && ColorConverter.ConvertFromString(normalized) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                BarTintSwatch.Background = brush;
                return;
            }
        }
        catch
        {
            // Ignore invalid hex during typing.
        }
        BarTintSwatch.SetResourceReference(Border.BackgroundProperty, "ControlBackgroundBrush");
    }

    #endregion

    private void RebuildDevicesList()
    {
        DevicesListStack.Children.Clear();

        var entries = new Dictionary<string, DeviceEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var ep in _desk.Audio)
            entries[ep.Id] = new DeviceEntry(ep.Id, ep.Name, ep.Input ? "Audio Input" : "Audio Output");
        foreach (var cam in _desk.Cameras)
            entries[cam.Id] = new DeviceEntry(cam.Id, cam.Name, cam.External ? "External Camera" : "Camera");
        foreach (var dev in _desk.Devices)
        {
            if (!entries.ContainsKey(dev.Id))
                entries[dev.Id] = new DeviceEntry(dev.Id, dev.Name, $"{dev.Connection} · {dev.Category}");
        }
        foreach (var kv in _desk.Config.Devices)
        {
            if (!entries.ContainsKey(kv.Key))
                entries[kv.Key] = new DeviceEntry(kv.Key, string.IsNullOrWhiteSpace(kv.Value.Alias) ? kv.Key : kv.Value.Alias, "Offline / Saved");
        }

        string query = DeviceSearchBox.Text.Trim();
        string filter = (DeviceFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "All";

        var filtered = entries.Values.Where(entry =>
        {
            var pref = UiHelpers.GetPreference(_desk.Config, entry.Id);
            if (!string.IsNullOrEmpty(query))
            {
                bool match = entry.OriginalName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || pref.Alias.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || entry.Kind.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!match) return false;
            }

            return filter switch
            {
                "Audio" => entry.Kind.StartsWith("Audio", StringComparison.Ordinal),
                "Camera" => entry.Kind.Contains("Camera", StringComparison.Ordinal),
                "Peripheral" => !entry.Kind.StartsWith("Audio", StringComparison.Ordinal) && !entry.Kind.Contains("Camera", StringComparison.Ordinal),
                "Pinned" => pref.Pinned,
                "Hidden" => pref.Hidden,
                _ => true
            };
        })
        .OrderByDescending(e => UiHelpers.IsPinned(_desk.Config, e.Id))
        .ThenBy(e => e.Kind, StringComparer.Ordinal)
        .ThenBy(e => e.OriginalName, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

        if (filtered.Count == 0)
        {
            DevicesListStack.Children.Add(new TextBlock
            {
                Text = "No matching devices found.",
                Style = (Style)Resources["MutedTextStyle"],
                Margin = new Thickness(4, 12, 4, 12)
            });
            return;
        }

        foreach (var item in filtered)
            DevicesListStack.Children.Add(BuildDevicePreferenceCard(item));
    }

    private Border BuildDevicePreferenceCard(DeviceEntry entry)
    {
        var pref = UiHelpers.GetPreference(_desk.Config, entry.Id);

        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardElevatedBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorderBrush");

        var root = new StackPanel();

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel();
        var titleText = new TextBlock
        {
            Text = entry.OriginalName,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        titleStack.Children.Add(titleText);
        var meta = new TextBlock
        {
            Text = $"{entry.Kind}  •  {entry.Id}",
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        titleStack.Children.Add(meta);
        header.Children.Add(titleStack);

        var resetBtn = new Button
        {
            Style = (Style)Resources["FluentButtonStyle"],
            Content = "Reset",
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Top
        };
        resetBtn.Click += (_, _) =>
        {
            _desk.Config.Devices.Remove(entry.Id);
            SaveChanges();
            RebuildDevicesList();
        };
        Grid.SetColumn(resetBtn, 1);
        header.Children.Add(resetBtn);
        root.Children.Add(header);

        var controls = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var aliasBox = new TextBox
        {
            Style = (Style)Resources["FluentTextBoxStyle"],
            Text = pref.Alias,
            ToolTip = "Custom alias (leave blank to use hardware name)"
        };
        aliasBox.LostFocus += (_, _) =>
        {
            if (_isUpdatingUi) return;
            var p = UiHelpers.GetOrCreatePreference(_desk.Config, entry.Id);
            string next = aliasBox.Text.Trim();
            if (p.Alias != next)
            {
                p.Alias = next;
                PruneIfEmpty(entry.Id, p);
                SaveChanges();
            }
        };
        aliasBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        };
        controls.Children.Add(aliasBox);

        var pinCheck = new CheckBox
        {
            Style = (Style)Resources["FluentToggleSwitchStyle"],
            Content = "Pin",
            IsChecked = pref.Pinned,
            Margin = new Thickness(12, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        pinCheck.Checked += (_, _) => UpdateDeviceFlag(entry.Id, p => p.Pinned = true);
        pinCheck.Unchecked += (_, _) => UpdateDeviceFlag(entry.Id, p => p.Pinned = false);
        Grid.SetColumn(pinCheck, 1);
        controls.Children.Add(pinCheck);

        var hideCheck = new CheckBox
        {
            Style = (Style)Resources["FluentToggleSwitchStyle"],
            Content = "Hide",
            IsChecked = pref.Hidden,
            VerticalAlignment = VerticalAlignment.Center
        };
        hideCheck.Checked += (_, _) => UpdateDeviceFlag(entry.Id, p => p.Hidden = true);
        hideCheck.Unchecked += (_, _) => UpdateDeviceFlag(entry.Id, p => p.Hidden = false);
        Grid.SetColumn(hideCheck, 2);
        controls.Children.Add(hideCheck);

        root.Children.Add(controls);
        card.Child = root;
        return card;
    }

    private void UpdateDeviceFlag(string id, Action<Preference> update)
    {
        if (_isUpdatingUi) return;
        var p = UiHelpers.GetOrCreatePreference(_desk.Config, id);
        update(p);
        PruneIfEmpty(id, p);
        SaveChanges();
    }

    private void PruneIfEmpty(string id, Preference p)
    {
        if (string.IsNullOrWhiteSpace(p.Alias) && !p.Hidden && !p.Pinned)
            _desk.Config.Devices.Remove(id);
    }

    private void RefreshDiagnostics()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
        bool resolvedDark = ThemeManager.ResolveIsDark(_desk.Config.Theme);
        AboutText.Text =
            $"DeskControl v{ver}\n" +
            $".NET Runtime: {RuntimeInformation.FrameworkDescription}\n" +
            $"OS: {RuntimeInformation.OSDescription}\n" +
            $"Theme: {_desk.Config.Theme} (Resolved: {(resolvedDark ? "Dark" : "Light")})";

        var sb = new StringBuilder();
        var outputs = _desk.Audio.Where(a => !a.Input).ToList();
        var inputs = _desk.Audio.Where(a => a.Input).ToList();
        sb.AppendLine($"Audio Outputs: {outputs.Count(o => o.Available)} active / {outputs.Count} total");
        sb.AppendLine($"Audio Inputs:  {inputs.Count(i => i.Available)} active / {inputs.Count} total");
        sb.AppendLine($"Cameras:       {_desk.Cameras.Count} detected ({_desk.Cameras.Count(c => c.External)} external)");
        sb.AppendLine($"Peripherals:   {_desk.Devices.Count(d => d.Connected)} connected / {_desk.Devices.Count} total");
        sb.AppendLine($"Bluetooth:     {_desk.Devices.Count(UiHelpers.IsBluetoothDevice)} paired/known");
        sb.AppendLine($"Profiles:      {_desk.Config.Profiles.Count} configured");
        sb.AppendLine($"Device Prefs:  {_desk.Config.Devices.Count} customized");

        if (_desk.Modules is { } modules)
        {
            sb.AppendLine();
            sb.AppendLine($"Core Controls: {(modules.Options.CoreEnabled ? "Enabled" : "Disabled")}");
            sb.AppendLine($"Workspaces:    {(modules.Options.SpacesEnabled ? "Enabled" : "Disabled")} ({modules.Monitors.Count} monitors, {modules.Monitors.Sum(m => m.Spaces.Count)} spaces, {modules.Options.Rules.Count} rules)");
            sb.AppendLine($"Keys Status:   {(string.IsNullOrWhiteSpace(modules.Status) ? "OK" : modules.Status)}");
            sb.AppendLine($"Taskbar Bar:   {(modules.Options.Bar.Enabled ? modules.Options.Bar.Effect.ToString() : "Disabled")} ({modules.StyleStatus})");
            sb.AppendLine($"Bar Effects:   {string.Join(", ", modules.SupportedEffects)}");
        }

        sb.AppendLine();
        sb.AppendLine("Displays & DPI:");
        sb.Append(NativeMethods.DescribeMonitors());
        DiagnosticsText.Text = sb.ToString();
    }

    private bool SaveChanges()
    {
        bool saved = _desk.Save();
        _onConfigSaved();
        UpdateSaveStatus(saved);
        return saved;
    }

    private bool SaveModulesChanges() => SaveModulesChanges(out _);

    private bool SaveModulesChanges(out string? error)
    {
        var modules = _desk.Modules;
        if (modules is null)
        {
            error = null;
            return true;
        }
        try
        {
            modules.Save();
            error = null;
            UpdateSaveStatus(true);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            SetSaveError($"Failed to save module options: {ex.Message}");
            return false;
        }
    }

    private void UpdateSaveStatus(bool saved)
    {
        if (saved)
            SetSaveStatusInfo($"Saved at {DateTime.Now:HH:mm:ss}");
        else
            SetSaveError("Failed to save settings");
    }

    private void SetSaveStatusInfo(string message)
    {
        SaveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        SaveStatusText.Text = message;
    }

    private void SetSaveError(string message)
    {
        SaveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        SaveStatusText.Text = message;
    }

    private void CommitPendingTextFields()
    {
        if (int.TryParse(LowBatteryBox.Text, out int lowBatt))
        {
            lowBatt = Math.Clamp(lowBatt, 5, 80);
            _desk.Config.LowBattery = lowBatt;
        }
        if (int.TryParse(RefreshMinutesBox.Text, out int refreshMin))
        {
            refreshMin = Math.Clamp(refreshMin, 1, 240);
            _desk.Config.RefreshMinutes = refreshMin;
        }
        _desk.Config.CameraId = string.IsNullOrWhiteSpace(DefaultCameraIdBox.Text) ? null : DefaultCameraIdBox.Text.Trim();

        if (_selectedProfile is not null)
        {
            _selectedProfile.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? "Profile" : ProfileNameBox.Text.Trim();
            _selectedProfile.OutputId = string.IsNullOrWhiteSpace(ProfileOutputIdBox.Text) ? null : ProfileOutputIdBox.Text.Trim();
            _selectedProfile.InputId = string.IsNullOrWhiteSpace(ProfileInputIdBox.Text) ? null : ProfileInputIdBox.Text.Trim();
            _selectedProfile.CameraId = string.IsNullOrWhiteSpace(ProfileCameraIdBox.Text) ? null : ProfileCameraIdBox.Text.Trim();
            _selectedProfile.Shortcut = ProfileShortcutBox.Text.Trim();
            if (ProfileVolumeEnableCheck.IsChecked == true && int.TryParse(ProfileVolumeBox.Text, out int vol))
                _selectedProfile.Volume = Math.Clamp(vol, 0, 100);
        }

        if (_desk.Modules is { } modules)
        {
            if (int.TryParse(OverlayMsBox.Text, out int overlayMs))
                modules.Options.OverlayMs = Math.Clamp(overlayMs, 200, 10000);

            if (TryNormalizeHexTint(BarTintBox.Text, out var validTint))
                modules.Options.Bar.Tint = validTint;

            if (int.TryParse(BarOpacityBox.Text, out int barOpacity))
                modules.Options.Bar.Opacity = Math.Clamp(barOpacity, 0, 100);

            if (int.TryParse(BarBlurRadiusBox.Text, out int barBlurRadius))
                modules.Options.Bar.BlurRadius = Math.Clamp(barBlurRadius, 0, 90);

            foreach (var kv in _keyTextBoxes)
                modules.Options.Keys[kv.Key] = kv.Value.Text.Trim();
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (GeneralPanel is null) return;
        GeneralPanel.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AudioPanel.Visibility = NavAudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CameraPanel.Visibility = NavCamera.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DevicesPanel.Visibility = NavDevices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPanel.Visibility = NavProfiles.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        WorkspacesPanel.Visibility = NavWorkspaces.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        MouseKeysPanel.Visibility = NavMouseKeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TaskbarPanel.Visibility = NavTaskbar.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = NavDiagnostics.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavTaskbar.IsChecked == true && _desk.Modules is { } taskbarModules)
        {
            RunUiUpdate(() =>
            {
                UpdateStyleStatusBanner(taskbarModules);
                UpdateBarEffectCards(taskbarModules);
                UpdateBarAppearanceAvailability(taskbarModules);
            });
        }

        if (NavDiagnostics.IsChecked == true)
            RefreshDiagnostics();
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem item && item.Tag is string theme)
        {
            _desk.Config.Theme = theme;
            SaveChanges();
            _onThemeChanged();
            RefreshDiagnostics();
        }
    }

    private void GeneralToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        _desk.Config.Topmost = TopmostCheck.IsChecked == true;
        _desk.Config.Startup = StartupCheck.IsChecked == true;
        _desk.Config.Mirror = MirrorCheck.IsChecked == true;
        _desk.Config.PreferExternal = PreferExternalCheck.IsChecked == true;
        SaveChanges();
    }

    private void CoreEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        bool coreEnabled = CoreEnabledCheck.IsChecked == true;
        modules.Options.CoreEnabled = coreEnabled;
        ApplyCoreEnabledState(coreEnabled);
        if (coreEnabled)
        {
            RunUiUpdate(() =>
            {
                LoadAudioTab();
                LoadCameraTab();
                LoadDevicesTab();
                LoadProfilesTab();
            });
        }
        SaveModulesChanges();
        _onConfigSaved();
    }

    private void DefaultCameraCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (DefaultCameraCombo.SelectedItem is DeviceSelectItem item)
        {
            _desk.Config.CameraId = item.Id;
            RunUiUpdate(() => DefaultCameraIdBox.Text = item.Id ?? string.Empty);
            SaveChanges();
        }
    }

    private void DefaultCameraIdBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        _desk.Config.CameraId = string.IsNullOrWhiteSpace(DefaultCameraIdBox.Text) ? null : DefaultCameraIdBox.Text.Trim();
        SaveChanges();
        RunUiUpdate(LoadCameraTab);
    }

    private void LowBatterySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || LowBatteryBox is null) return;
        int val = (int)Math.Round(e.NewValue);
        _desk.Config.LowBattery = val;
        RunUiUpdate(() => LowBatteryBox.Text = val.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveChanges();
    }

    private void LowBatteryBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (int.TryParse(LowBatteryBox.Text, out int val))
        {
            val = Math.Clamp(val, 5, 80);
            _desk.Config.LowBattery = val;
            RunUiUpdate(() =>
            {
                LowBatterySlider.Value = val;
                LowBatteryBox.Text = val.ToString();
            });
            SaveChanges();
        }
    }

    private void RefreshMinutesSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || RefreshMinutesBox is null) return;
        int val = (int)Math.Round(e.NewValue);
        _desk.Config.RefreshMinutes = val;
        RunUiUpdate(() => RefreshMinutesBox.Text = val.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveChanges();
    }

    private void SliderDrag_Commit(object sender, MouseEventArgs e)
    {
        if (!_isUpdatingUi)
            SaveChanges();
    }

    private void ModuleSliderDrag_Commit(object sender, MouseEventArgs e)
    {
        if (!_isUpdatingUi)
            SaveModulesChanges();
    }

    private void RefreshMinutesBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (int.TryParse(RefreshMinutesBox.Text, out int val))
        {
            val = Math.Clamp(val, 1, 240);
            _desk.Config.RefreshMinutes = val;
            RunUiUpdate(() =>
            {
                RefreshMinutesSlider.Value = Math.Min(val, 120);
                RefreshMinutesBox.Text = val.ToString();
            });
            SaveChanges();
        }
    }

    #region Workspaces Event Handlers

    private void SpacesToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        modules.Options.SpacesEnabled = SpacesEnabledCheck.IsChecked == true;
        modules.Options.Cycle = SpacesCycleCheck.IsChecked == true;
        modules.Options.FollowActivation = SpacesFollowCheck.IsChecked == true;
        modules.Options.Overlay = SpacesOverlayCheck.IsChecked == true;
        SaveModulesChanges();
    }

    private void OverlayMsSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || OverlayMsBox is null || _desk.Modules is not { } modules) return;
        int val = (int)Math.Round(e.NewValue);
        modules.Options.OverlayMs = val;
        RunUiUpdate(() => OverlayMsBox.Text = val.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveModulesChanges();
    }

    private void OverlayMsBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (int.TryParse(OverlayMsBox.Text, out int val))
        {
            val = Math.Clamp(val, 200, 10000);
            modules.Options.OverlayMs = val;
            RunUiUpdate(() =>
            {
                OverlayMsSlider.Value = Math.Clamp(val, 250, 4000);
                OverlayMsBox.Text = val.ToString();
            });
            SaveModulesChanges();
        }
    }

    private void OpenOverview_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _desk.Modules?.Overview();
        }
        catch (Exception ex)
        {
            _notify($"Unable to open workspace overview: {ex.Message}");
        }
    }

    private void RestoreAllWindows_Click(object sender, RoutedEventArgs e)
    {
        if (_desk.Modules is not { } modules) return;
        try
        {
            modules.RestoreAll();
            UpdateModulesStatusBanner(modules);
        }
        catch (Exception ex)
        {
            _notify($"Unable to restore windows: {ex.Message}");
        }
    }

    private void RuleWindowPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (RuleWindowPickerCombo.SelectedItem is WindowPickerChoice { Window: { } w })
        {
            RulePathBox.Text = w.Path;
            RuleIdentityBox.Text = w.Identity;
            RuleClassBox.Text = w.ClassName;
            RuleTitleBox.Text = w.Title;
            RuleValidationText.Visibility = Visibility.Collapsed;
        }
    }

    private void RuleDisplayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (RuleDisplayCombo.SelectedItem is DisplayChoice dc)
            LoadRuleSpacesForDisplay(modules, dc.Id);
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        if (_desk.Modules is not { } modules) return;

        string path = RulePathBox.Text.Trim();
        string identity = RuleIdentityBox.Text.Trim();
        string className = RuleClassBox.Text.Trim();
        string title = RuleTitleBox.Text.Trim();

        string displayId = !string.IsNullOrWhiteSpace(RuleCustomDisplayBox.Text)
            ? RuleCustomDisplayBox.Text.Trim()
            : ((RuleDisplayCombo.SelectedItem as DisplayChoice)?.Id ?? string.Empty);

        string spaceId = !string.IsNullOrWhiteSpace(RuleCustomSpaceBox.Text)
            ? RuleCustomSpaceBox.Text.Trim()
            : ((RuleSpaceCombo.SelectedItem as SpaceChoice)?.Id ?? string.Empty);

        bool hasMatcher = !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(identity) || !string.IsNullOrEmpty(className);
        if (!hasMatcher || string.IsNullOrEmpty(displayId) || string.IsNullOrEmpty(spaceId))
        {
            RuleValidationText.Text = "Specify at least one matcher (Path, Identity, or Class Name) and a target Display + Space.";
            RuleValidationText.Visibility = Visibility.Visible;
            return;
        }

        RuleValidationText.Visibility = Visibility.Collapsed;
        var newRule = new AppRule
        {
            Path = path,
            Identity = identity,
            ClassName = className,
            TitleContains = title,
            DisplayId = displayId,
            SpaceId = spaceId
        };
        modules.Options.Rules.Add(newRule);
        if (!SaveModulesChanges())
        {
            modules.Options.Rules.Remove(newRule);
            return;
        }

        RulePathBox.Text = string.Empty;
        RuleIdentityBox.Text = string.Empty;
        RuleClassBox.Text = string.Empty;
        RuleTitleBox.Text = string.Empty;
        RuleCustomDisplayBox.Text = string.Empty;
        RuleCustomSpaceBox.Text = string.Empty;
        RunUiUpdate(() =>
        {
            if (RuleWindowPickerCombo.Items.Count > 0)
                RuleWindowPickerCombo.SelectedIndex = 0;
        });

        RebuildRulesList(modules);
    }

    #endregion

    #region Mouse & Taskbar Event Handlers

    private void MouseToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        modules.Options.NativeMouse = NativeMouseCheck.IsChecked == true;
        modules.Options.KeepMouseNavigation = KeepMouseNavCheck.IsChecked == true;
        SaveModulesChanges();
        UpdateModulesStatusBanner(modules);
        BuildXMouseInstructions(modules);
    }

    private void BarToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        modules.Options.Bar.Enabled = BarEnabledCheck.IsChecked == true;
        SaveModulesChanges();
        RunUiUpdate(() =>
        {
            UpdateBarEffectCards(modules);
            UpdateBarAppearanceAvailability(modules);
        });
        UpdateStyleStatusBanner(modules);
    }

    private void RefreshBarStyleStatus_Click(object sender, RoutedEventArgs e)
    {
        if (_desk.Modules is not { } modules) return;
        RunUiUpdate(() =>
        {
            UpdateStyleStatusBanner(modules);
            UpdateBarEffectCards(modules);
            UpdateBarAppearanceAvailability(modules);
        });
    }

    private void BarTintPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_desk.Modules is not { } modules || sender is not Button { Tag: string hex }) return;
        if (!TryNormalizeHexTint(hex, out var normalized)) return;
        RunUiUpdate(() => BarTintBox.Text = normalized);
        SetTintValidationError(null);
        modules.Options.Bar.Tint = normalized;
        UpdateTintSwatch(normalized);
        SaveModulesChanges();
        UpdateStyleStatusBanner(modules);
    }

    private void BarTintBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingUi || !IsInitialized) return;
        if (TryNormalizeHexTint(BarTintBox.Text, out var normalized))
        {
            SetTintValidationError(null);
            UpdateTintSwatch(normalized);
        }
    }

    private void BarTintBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (!TryNormalizeHexTint(BarTintBox.Text, out var normalized))
        {
            SetTintValidationError("Enter a 6-digit hex color in #RRGGBB format (e.g. #101010).");
            return;
        }

        SetTintValidationError(null);
        RunUiUpdate(() => BarTintBox.Text = normalized);
        modules.Options.Bar.Tint = normalized;
        UpdateTintSwatch(normalized);
        SaveModulesChanges();
        UpdateStyleStatusBanner(modules);
    }

    private void BarOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || BarOpacityBox is null || _desk.Modules is not { } modules) return;
        int val = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        modules.Options.Bar.Opacity = val;
        RunUiUpdate(() => BarOpacityBox.Text = val.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _barSliderNeedsCommit = false;
            SaveModulesChanges();
            UpdateStyleStatusBanner(modules);
        }
        else
        {
            _barSliderNeedsCommit = true;
        }
    }

    private void BarOpacityBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (int.TryParse(BarOpacityBox.Text, out int val))
        {
            val = Math.Clamp(val, 0, 100);
            modules.Options.Bar.Opacity = val;
            RunUiUpdate(() =>
            {
                BarOpacitySlider.Value = val;
                BarOpacityBox.Text = val.ToString();
            });
            _barSliderNeedsCommit = false;
            SaveModulesChanges();
            UpdateStyleStatusBanner(modules);
        }
        else
        {
            int current = Math.Clamp(modules.Options.Bar.Opacity, 0, 100);
            RunUiUpdate(() => BarOpacityBox.Text = current.ToString());
        }
    }

    private void BarBlurRadiusSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || BarBlurRadiusBox is null || _desk.Modules is not { } modules) return;
        int val = Math.Clamp((int)Math.Round(e.NewValue), 0, 90);
        modules.Options.Bar.BlurRadius = val;
        RunUiUpdate(() => BarBlurRadiusBox.Text = val.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _barSliderNeedsCommit = false;
            SaveModulesChanges();
            UpdateStyleStatusBanner(modules);
        }
        else
        {
            _barSliderNeedsCommit = true;
        }
    }

    private void BarBlurRadiusBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (int.TryParse(BarBlurRadiusBox.Text, out int val))
        {
            val = Math.Clamp(val, 0, 90);
            modules.Options.Bar.BlurRadius = val;
            RunUiUpdate(() =>
            {
                BarBlurRadiusSlider.Value = val;
                BarBlurRadiusBox.Text = val.ToString();
            });
            _barSliderNeedsCommit = false;
            SaveModulesChanges();
            UpdateStyleStatusBanner(modules);
        }
        else
        {
            int current = Math.Clamp(modules.Options.Bar.BlurRadius, 0, 90);
            RunUiUpdate(() => BarBlurRadiusBox.Text = current.ToString());
        }
    }

    private void BarSliderDrag_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;

        int opacity = Math.Clamp((int)Math.Round(BarOpacitySlider.Value), 0, 100);
        int blurRadius = Math.Clamp((int)Math.Round(BarBlurRadiusSlider.Value), 0, 90);
        bool changed = _barSliderNeedsCommit
            || modules.Options.Bar.Opacity != opacity
            || modules.Options.Bar.BlurRadius != blurRadius;

        modules.Options.Bar.Opacity = opacity;
        modules.Options.Bar.BlurRadius = blurRadius;
        RunUiUpdate(() =>
        {
            BarOpacityBox.Text = opacity.ToString();
            BarBlurRadiusBox.Text = blurRadius.ToString();
        });

        if (!changed) return;
        _barSliderNeedsCommit = false;
        SaveModulesChanges();
        UpdateStyleStatusBanner(modules);
    }

    private void BarThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _desk.Modules is not { } modules) return;
        if (BarThemeCombo.SelectedItem is ComboBoxItem { Tag: string theme })
        {
            modules.Options.Bar.Theme = theme;
            SaveModulesChanges();
            UpdateStyleStatusBanner(modules);
        }
    }

    private void ResetBarStyle_Click(object sender, RoutedEventArgs e)
    {
        if (_desk.Modules is not { } modules) return;
        try
        {
            modules.ResetStyle();
        }
        catch (Exception ex)
        {
            SetSaveError($"Failed to reset taskbar style: {ex.Message}");
            return;
        }
        _barSliderNeedsCommit = false;
        RunUiUpdate(LoadTaskbarTab);
        SetSaveStatusInfo("Taskbar style reset to stock");
    }

    #endregion

    private void ProfileListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        _selectedProfile = ProfileListBox.SelectedItem as Profile;
        ProfileEditorCard.IsEnabled = _selectedProfile is not null;
        if (_selectedProfile is not null)
            LoadSelectedProfileEditor();
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        int n = _desk.Config.Profiles.Count + 1;
        var profile = new Profile { Name = $"Profile {n}" };
        _desk.Config.Profiles.Add(profile);
        _selectedProfile = profile;
        SaveChanges();
        LoadProfilesTab();
    }

    private void RemoveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null || _desk.Config.Profiles.Count <= 1) return;
        _desk.Config.Profiles.Remove(_selectedProfile);
        _selectedProfile = _desk.Config.Profiles[0];
        SaveChanges();
        LoadProfilesTab();
    }

    private void ProfileOutputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        if (ProfileOutputCombo.SelectedItem is DeviceSelectItem item)
        {
            _selectedProfile.OutputId = item.Id;
            RunUiUpdate(() => ProfileOutputIdBox.Text = item.Id ?? string.Empty);
            SaveChanges();
        }
    }

    private void ProfileInputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        if (ProfileInputCombo.SelectedItem is DeviceSelectItem item)
        {
            _selectedProfile.InputId = item.Id;
            RunUiUpdate(() => ProfileInputIdBox.Text = item.Id ?? string.Empty);
            SaveChanges();
        }
    }

    private void ProfileCameraCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        if (ProfileCameraCombo.SelectedItem is DeviceSelectItem item)
        {
            _selectedProfile.CameraId = item.Id;
            RunUiUpdate(() => ProfileCameraIdBox.Text = item.Id ?? string.Empty);
            SaveChanges();
        }
    }

    private void ProfileVolumeEnable_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        bool enabled = ProfileVolumeEnableCheck.IsChecked == true;
        ProfileVolumeControls.IsEnabled = enabled;
        _selectedProfile.Volume = enabled ? (int)Math.Round(ProfileVolumeSlider.Value) : null;
        SaveChanges();
    }

    private void ProfileVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || _selectedProfile is null || ProfileVolumeBox is null) return;
        int vol = (int)Math.Round(e.NewValue);
        _selectedProfile.Volume = vol;
        RunUiUpdate(() => ProfileVolumeBox.Text = vol.ToString());
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveChanges();
    }

    private void ProfileVolumePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null || sender is not Button btn) return;
        if (!int.TryParse(btn.Tag as string, out int vol)) return;

        RunUiUpdate(() =>
        {
            ProfileVolumeEnableCheck.IsChecked = true;
            ProfileVolumeControls.IsEnabled = true;
            ProfileVolumeSlider.Value = vol;
            ProfileVolumeBox.Text = vol.ToString();
        });

        _selectedProfile.Volume = vol;
        SaveChanges();
    }

    private static string FormatCapturedShortcut(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        string keyName = key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => $"NumPad{key - Key.NumPad0}",
            _ => key.ToString()
        };
        parts.Add(keyName);
        return string.Join("+", parts);
    }

    private void ProfileShortcutBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_selectedProfile is null) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape) return;
        if (key is Key.Back or Key.Delete)
        {
            ProfileShortcutBox.Text = string.Empty;
            _selectedProfile.Shortcut = string.Empty;
            SaveChanges();
            e.Handled = true;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None) return;

        string shortcut = FormatCapturedShortcut(mods, key);
        ProfileShortcutBox.Text = shortcut;
        _selectedProfile.Shortcut = shortcut;
        SaveChanges();
        e.Handled = true;
    }

    private void ClearShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        ProfileShortcutBox.Text = string.Empty;
        _selectedProfile.Shortcut = string.Empty;
        SaveChanges();
    }

    private void ProfileField_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;

        string prevName = _selectedProfile.Name;
        CommitPendingTextFields();
        SaveChanges();

        if (prevName != _selectedProfile.Name)
            LoadProfilesTab();
        else
            LoadSelectedProfileEditor();
    }

    private void ApplySelectedProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        CommitPendingTextFields();
        SaveChanges();
        _desk.Apply(_selectedProfile);
    }

    private void DeviceFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (DeviceSearchPlaceholder is not null && DeviceSearchBox is not null)
            DeviceSearchPlaceholder.Visibility = string.IsNullOrEmpty(DeviceSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_isUpdatingUi || DevicesListStack is null) return;
        RebuildDevicesList();
    }

    private void CommitOnEnter_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        RefreshDiagnostics();
        try
        {
            Clipboard.SetText($"{AboutText.Text}\n\n{DiagnosticsText.Text}");
            SetSaveStatusInfo("Diagnostics copied to clipboard");
        }
        catch (Exception ex)
        {
            _notify($"Unable to copy diagnostics: {ex.Message}");
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        _desk.Refresh();
        _desk.Modules?.Refresh();
        ReloadAll();
        SetSaveStatusInfo("Devices refreshed");
    }

    private void OpenBluetoothSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:bluetooth", _notify);

    private void OpenSoundSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:sound", _notify);

    private void OpenCameraSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:camera", _notify);

    private void OpenColorsSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:colors", _notify);

    private bool SaveAllSettings()
    {
        CommitPendingTextFields();
        bool deskSaved = _desk.Save();
        _onConfigSaved();
        bool modulesSaved = SaveModulesChanges(out string? moduleError);

        if (!deskSaved && !modulesSaved)
            SetSaveError($"Failed to save settings and module options: {moduleError}");
        else if (!deskSaved)
            SetSaveError("Failed to save settings");
        else if (!modulesSaved)
            SetSaveError($"Failed to save module options: {moduleError}");
        else
            UpdateSaveStatus(true);

        return deskSaved && modulesSaved;
    }

    private void SaveNow_Click(object sender, RoutedEventArgs e) => SaveAllSettings();

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (SaveAllSettings())
        {
            _closedViaDone = true;
            Close();
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_capturingActionKey is not null)
            {
                _capturingActionKey = null;
                UpdateCaptureButtonVisuals();
                e.Handled = true;
                return;
            }
            e.Handled = true;
            Close();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_closedViaDone)
            return;

        CommitPendingTextFields();
        _desk.Save();
        try
        {
            _desk.Modules?.Save();
        }
        catch (Exception ex)
        {
            SetSaveError($"Failed to save module options: {ex.Message}");
            _notify($"Failed to save module options: {ex.Message}");
        }
        _onConfigSaved();
    }
}

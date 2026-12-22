using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskControl.UI;

internal partial class SettingsWindow : Window
{
    private readonly IDesk _desk;
    private readonly Action _onConfigSaved;
    private readonly Action _onThemeChanged;
    private readonly Action<string> _notify;

    private bool _isUpdatingUi;
    private Profile? _selectedProfile;

    private sealed record DeviceSelectItem(string? Id, string Label);

    private sealed record DeviceEntry(string Id, string OriginalName, string Kind);

    public SettingsWindow(IDesk desk, Action onConfigSaved, Action onThemeChanged, Action<string> notify)
    {
        _desk = desk;
        _onConfigSaved = onConfigSaved;
        _onThemeChanged = onThemeChanged;
        _notify = notify;

        _isUpdatingUi = true;
        ThemeManager.EnsureStylesLoaded(Resources);
        InitializeComponent();
        _isUpdatingUi = false;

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
        _isUpdatingUi = true;
        try
        {
            LoadGeneralTab();
            LoadProfilesTab();
            RebuildDevicesList();
            RefreshDiagnostics();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    public void RefreshLiveHardwareLists()
    {
        _isUpdatingUi = true;
        try
        {
            LoadDefaultCameraComboOnly();
            LoadProfileDeviceCombosOnly();
            if (NavDiagnostics.IsChecked == true)
                RefreshDiagnostics();
        }
        finally
        {
            _isUpdatingUi = false;
        }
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
        MirrorCheck.IsChecked = cfg.Mirror;
        PreferExternalCheck.IsChecked = cfg.PreferExternal;

        LoadDefaultCameraComboOnly();
        DefaultCameraIdBox.Text = cfg.CameraId ?? string.Empty;

        int lowBattery = Math.Clamp(cfg.LowBattery, 5, 80);
        LowBatterySlider.Value = lowBattery;
        LowBatteryBox.Text = lowBattery.ToString();

        int refreshMinutes = Math.Clamp(cfg.RefreshMinutes, 1, 120);
        RefreshMinutesSlider.Value = refreshMinutes;
        RefreshMinutesBox.Text = refreshMinutes.ToString();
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
        _isUpdatingUi = true;
        try
        {
            var p = _selectedProfile;
            if (p is null) return;

            ProfileNameBox.Text = p.Name;
            LoadProfileDeviceCombosOnly();
            ProfileOutputIdBox.Text = p.OutputId ?? string.Empty;
            ProfileInputIdBox.Text = p.InputId ?? string.Empty;
            ProfileCameraIdBox.Text = p.CameraId ?? string.Empty;

            // Volume
            bool hasVol = p.Volume.HasValue;
            ProfileVolumeEnableCheck.IsChecked = hasVol;
            ProfileVolumeControls.IsEnabled = hasVol;
            int vol = Math.Clamp(p.Volume ?? 50, 0, 100);
            ProfileVolumeSlider.Value = vol;
            ProfileVolumeBox.Text = vol.ToString();

            // Shortcut
            ProfileShortcutBox.Text = p.Shortcut ?? string.Empty;
        }
        finally
        {
            _isUpdatingUi = false;
        }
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

        // Outputs
        var outputs = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var ep in _desk.Audio.Where(a => !a.Input))
            outputs.Add(new DeviceSelectItem(ep.Id, $"{_desk.Name(ep.Id, ep.Name)}{(ep.Available ? "" : $" [{ep.State}]")}"));
        if (!string.IsNullOrWhiteSpace(p.OutputId) && !outputs.Any(o => string.Equals(o.Id, p.OutputId, StringComparison.OrdinalIgnoreCase)))
            outputs.Add(new DeviceSelectItem(p.OutputId, $"Offline / Custom ({p.OutputId})"));

        ProfileOutputCombo.ItemsSource = outputs;
        ProfileOutputCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileOutputCombo.SelectedItem = outputs.FirstOrDefault(o => string.Equals(o.Id, p.OutputId, StringComparison.OrdinalIgnoreCase)) ?? outputs[0];

        // Inputs
        var inputs = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var ep in _desk.Audio.Where(a => a.Input))
            inputs.Add(new DeviceSelectItem(ep.Id, $"{_desk.Name(ep.Id, ep.Name)}{(ep.Available ? "" : $" [{ep.State}]")}"));
        if (!string.IsNullOrWhiteSpace(p.InputId) && !inputs.Any(i => string.Equals(i.Id, p.InputId, StringComparison.OrdinalIgnoreCase)))
            inputs.Add(new DeviceSelectItem(p.InputId, $"Offline / Custom ({p.InputId})"));

        ProfileInputCombo.ItemsSource = inputs;
        ProfileInputCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileInputCombo.SelectedItem = inputs.FirstOrDefault(i => string.Equals(i.Id, p.InputId, StringComparison.OrdinalIgnoreCase)) ?? inputs[0];

        // Cameras
        var cams = new List<DeviceSelectItem> { new(null, nullLabel) };
        foreach (var c in _desk.Cameras)
            cams.Add(new DeviceSelectItem(c.Id, c.External ? $"{_desk.Name(c.Id, c.Name)} (External)" : _desk.Name(c.Id, c.Name)));
        if (!string.IsNullOrWhiteSpace(p.CameraId) && !cams.Any(c => string.Equals(c.Id, p.CameraId, StringComparison.OrdinalIgnoreCase)))
            cams.Add(new DeviceSelectItem(p.CameraId, $"Offline / Custom ({p.CameraId})"));

        ProfileCameraCombo.ItemsSource = cams;
        ProfileCameraCombo.DisplayMemberPath = nameof(DeviceSelectItem.Label);
        ProfileCameraCombo.SelectedItem = cams.FirstOrDefault(c => string.Equals(c.Id, p.CameraId, StringComparison.OrdinalIgnoreCase)) ?? cams[0];
    }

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

        // Header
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

        // Controls row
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
            var p = UiHelpers.GetOrCreatePreference(_desk.Config, entry.Id);
            string next = aliasBox.Text.Trim();
            if (p.Alias != next)
            {
                p.Alias = next;
                PruneIfEmpty(entry.Id, p);
                SaveChanges();
            }
        };
        aliasBox.KeyDown += (s, e) =>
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
        sb.AppendLine();
        sb.AppendLine("Displays & DPI:");
        sb.Append(NativeMethods.DescribeMonitors());
        DiagnosticsText.Text = sb.ToString();
    }

    private void SaveChanges()
    {
        bool saved = _desk.Save();
        _onConfigSaved();
        if (saved)
        {
            SaveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            SaveStatusText.Text = $"Saved at {DateTime.Now:HH:mm:ss}";
        }
        else
        {
            SaveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            SaveStatusText.Text = "Failed to save settings";
        }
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
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (GeneralPanel is null) return;
        GeneralPanel.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPanel.Visibility = NavProfiles.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DevicesPanel.Visibility = NavDevices.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = NavDiagnostics.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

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

    private void DefaultCameraCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (DefaultCameraCombo.SelectedItem is DeviceSelectItem item)
        {
            _desk.Config.CameraId = item.Id;
            _isUpdatingUi = true;
            DefaultCameraIdBox.Text = item.Id ?? string.Empty;
            _isUpdatingUi = false;
            SaveChanges();
        }
    }

    private void DefaultCameraIdBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        _desk.Config.CameraId = string.IsNullOrWhiteSpace(DefaultCameraIdBox.Text) ? null : DefaultCameraIdBox.Text.Trim();
        SaveChanges();
        LoadGeneralTab();
    }

    private void LowBatterySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || LowBatteryBox is null) return;
        int val = (int)Math.Round(e.NewValue);
        _desk.Config.LowBattery = val;
        _isUpdatingUi = true;
        LowBatteryBox.Text = val.ToString();
        _isUpdatingUi = false;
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
            _isUpdatingUi = true;
            LowBatterySlider.Value = val;
            LowBatteryBox.Text = val.ToString();
            _isUpdatingUi = false;
            SaveChanges();
        }
    }

    private void RefreshMinutesSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || !IsInitialized || RefreshMinutesBox is null) return;
        int val = (int)Math.Round(e.NewValue);
        _desk.Config.RefreshMinutes = val;
        _isUpdatingUi = true;
        RefreshMinutesBox.Text = val.ToString();
        _isUpdatingUi = false;
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveChanges();
    }

    private void SliderDrag_Commit(object sender, MouseEventArgs e)
    {
        if (!_isUpdatingUi)
            SaveChanges();
    }

    private void RefreshMinutesBox_Commit(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;
        if (int.TryParse(RefreshMinutesBox.Text, out int val))
        {
            val = Math.Clamp(val, 1, 240);
            _desk.Config.RefreshMinutes = val;
            _isUpdatingUi = true;
            RefreshMinutesSlider.Value = Math.Min(val, 120);
            RefreshMinutesBox.Text = val.ToString();
            _isUpdatingUi = false;
            SaveChanges();
        }
    }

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
            _isUpdatingUi = true;
            ProfileOutputIdBox.Text = item.Id ?? string.Empty;
            _isUpdatingUi = false;
            SaveChanges();
        }
    }

    private void ProfileInputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        if (ProfileInputCombo.SelectedItem is DeviceSelectItem item)
        {
            _selectedProfile.InputId = item.Id;
            _isUpdatingUi = true;
            ProfileInputIdBox.Text = item.Id ?? string.Empty;
            _isUpdatingUi = false;
            SaveChanges();
        }
    }

    private void ProfileCameraCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || _selectedProfile is null) return;
        if (ProfileCameraCombo.SelectedItem is DeviceSelectItem item)
        {
            _selectedProfile.CameraId = item.Id;
            _isUpdatingUi = true;
            ProfileCameraIdBox.Text = item.Id ?? string.Empty;
            _isUpdatingUi = false;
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
        _isUpdatingUi = true;
        ProfileVolumeBox.Text = vol.ToString();
        _isUpdatingUi = false;
        if (Mouse.LeftButton != MouseButtonState.Pressed)
            SaveChanges();
    }

    private void ProfileVolumePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null || sender is not Button btn) return;
        if (!int.TryParse(btn.Tag as string, out int vol)) return;

        _isUpdatingUi = true;
        ProfileVolumeEnableCheck.IsChecked = true;
        ProfileVolumeControls.IsEnabled = true;
        ProfileVolumeSlider.Value = vol;
        ProfileVolumeBox.Text = vol.ToString();
        _isUpdatingUi = false;

        _selectedProfile.Volume = vol;
        SaveChanges();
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

        string shortcut = string.Join("+", parts);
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

    private void DeviceFilter_Changed(object sender, EventArgs e)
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
            SaveStatusText.Text = "Diagnostics copied to clipboard";
        }
        catch (Exception ex)
        {
            _notify($"Unable to copy diagnostics: {ex.Message}");
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        _desk.Refresh();
        ReloadAll();
        SaveStatusText.Text = "Devices refreshed";
    }

    private void OpenBluetoothSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:bluetooth", _notify);

    private void OpenSoundSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:sound", _notify);

    private void OpenCameraSettings_Click(object sender, RoutedEventArgs e) =>
        UiHelpers.OpenWindowsSettings("ms-settings:camera", _notify);

    private void SaveNow_Click(object sender, RoutedEventArgs e)
    {
        CommitPendingTextFields();
        SaveChanges();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        CommitPendingTextFields();
        if (_desk.Save())
        {
            _onConfigSaved();
            Close();
        }
        else
        {
            SaveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            SaveStatusText.Text = "Failed to save settings";
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        CommitPendingTextFields();
        _desk.Save();
        _onConfigSaved();
    }
}

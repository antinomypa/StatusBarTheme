using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using StatusBarTheme.Models;
using StatusBarTheme.Services;
using Windows.Devices.Geolocation;

namespace StatusBarTheme;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Profile> _profiles = new();
    private readonly List<(CheckBox Box, string Key)> _modeChecks = new();
    private readonly AppSettings _settings;
    private readonly ProfileStore _store;
    private readonly TaskbarEngine _engine;
    private readonly TaskbarStateEvaluator _evaluator;
    private readonly SystemAppearanceService _systemAppearance = new();
    private readonly DispatcherTimer _engineWatchTimer;
    private readonly DispatcherTimer _scheduleTimer;
    private readonly DispatcherTimer _scheduleDebounce;
    private readonly bool _startMinimized;

    private bool _loadingSchedule;
    private ScheduleEvaluation? _scheduleEvaluation;
    private string? _lastScheduledProfileFile;
    private bool _scheduleManualOverride;

    private Profile? _selected;
    private JsonObject? _document;
    private TrayIconService? _tray;
    private HotkeyService? _hotkeys;
    private RuntimeProfile? _runtimeProfile;
    private IReadOnlyList<IntPtr> _knownTaskbars = Array.Empty<IntPtr>();

    private bool _loading;
    private bool _dirty;
    private bool _jsonDirty;
    private bool _exiting;
    private bool _firstHideHintShown;
    private bool _translucentWarningShown;
    private bool _initializingEngine;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();

        _startMinimized = startMinimized;

        AppPaths.EnsureCreated();
        _systemAppearance.CaptureOriginalOnce();

        _settings = AppSettings.Load(AppPaths.SettingsFile);
        AutostartService.EnsureRegistered(_settings.LaunchAtStartup);

        if (startMinimized)
        {
            WindowState = WindowState.Minimized;
            ShowInTaskbar = false;
        }
        _store = new ProfileStore(AppPaths.ProfilesDirectory);
        _engine = new TaskbarEngine();
        _engine.StatusChanged += OnEngineStatusChanged;
        _evaluator = new TaskbarStateEvaluator(_engine);

        _modeChecks.Add((VisibleModeCheck, "visible_window_appearance"));
        _modeChecks.Add((MaximizedModeCheck, "maximized_window_appearance"));
        _modeChecks.Add((StartModeCheck, "start_opened_appearance"));
        _modeChecks.Add((SearchModeCheck, "search_opened_appearance"));
        _modeChecks.Add((TaskViewModeCheck, "task_view_opened_appearance"));
        _modeChecks.Add((BatteryModeCheck, "battery_saver_appearance"));

        ProfileList.ItemsSource = _profiles;
        ApplyOnStartupCheck.IsChecked = _settings.ApplyActiveProfileOnStartup;
        HotkeysEnabledCheck.IsChecked = _settings.HotkeysEnabled;
        ShowSwitchNotificationCheck.IsChecked = _settings.ShowSwitchNotification;

        _store.SeedFromDirectory(AppPaths.SeedProfilesDirectory);
        EnsureInitialProfile();
        ReloadProfiles();
        LoadScheduleUi();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        _engineWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _engineWatchTimer.Tick += (_, _) => WatchTaskbars();
        _engineWatchTimer.Start();

        _scheduleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _scheduleTimer.Tick += (_, _) => CheckSchedule(force: false);
        _scheduleTimer.Start();

        _scheduleDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _scheduleDebounce.Tick += (_, _) =>
        {
            _scheduleDebounce.Stop();
            ApplyScheduleUiChanges();
        };
    }

    #region Startup and engine

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        TryEnableDarkTitleBar();
        TrySetWindowIcon();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeTray();
        InitializeHotkeys();
        WarnIfTranslucentTbRunning();

        if (_startMinimized)
        {
            ShowInTaskbar = false;
            Hide();
        }

        _ = InitializeEngineAsync();
    }

    private void WarnIfTranslucentTbRunning()
    {
        if (_translucentWarningShown || ! IsTranslucentTbRunning())
        {
            return;
        }

        _translucentWarningShown = true;
        SetStatus("提示：检测到 TranslucentTB 正在运行，建议退出它以避免两者同时修改任务栏。");
        _tray?.ShowBalloon(
            "检测到 TranslucentTB",
            "建议退出 TranslucentTB，避免两个程序争抢任务栏背景。");
    }

    private static bool IsTranslucentTbRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("TranslucentTB");
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            return false;
        }
    }

    private void EnsureInitialProfile()
    {
        var files = Directory.GetFiles(_store.DirectoryPath, "*.json");
        if (files.Length == 0)
        {
            _store.Create("清透玻璃", ProfileDocument.CreateTemplateJson("clear", "#12141ACC"));
            files = Directory.GetFiles(_store.DirectoryPath, "*.json");
        }

        var activeExists = ! string.IsNullOrWhiteSpace(_settings.ActiveProfileFile)
            && File.Exists(Path.Combine(_store.DirectoryPath, _settings.ActiveProfileFile!));

        if (! activeExists && files.Length > 0)
        {
            _settings.ActiveProfileFile = Path.GetFileName(files[0]);
            _settings.Save(AppPaths.SettingsFile);
        }
    }

    private async Task InitializeEngineAsync()
    {
        if (_initializingEngine)
        {
            return;
        }

        Log.Write("InitializeEngineAsync requested");
        _initializingEngine = true;
        SetEngineConnecting();
        UpdateEngineUi();

        try
        {
            var status = await _engine.InitializeAsync();
            _knownTaskbars = _engine.Taskbars.ToArray();
            _evaluator.Start();

            if (status.Connected)
            {
                if (_settings.Schedule.Enabled)
                {
                    CheckSchedule(force: true);
                }
                else if (_settings.ApplyActiveProfileOnStartup)
                {
                    ApplyActiveProfile(silent: true);
                }
                else if (_runtimeProfile is not null)
                {
                    _evaluator.SetProfile(_runtimeProfile, force: true);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to initialize taskbar engine", ex);
            SetStatus($"任务栏引擎初始化失败：{ex.Message}");
        }
        finally
        {
            _initializingEngine = false;
            UpdateEngineUi();
        }
    }

    private async Task ReconnectEngineAsync()
    {
        if (_initializingEngine)
        {
            return;
        }

        Log.Write("ReconnectEngineAsync requested");
        _initializingEngine = true;
        SetEngineConnecting();
        UpdateEngineUi();

        try
        {
            var status = await _engine.ReconnectAsync();
            _knownTaskbars = _engine.Taskbars.ToArray();

            if (status.Connected)
            {
                _evaluator.Start();
                if (_settings.Schedule.Enabled)
                {
                    CheckSchedule(force: true);
                }
                else if (_runtimeProfile is not null)
                {
                    _evaluator.SetProfile(_runtimeProfile, force: true);
                }
                else if (_settings.ApplyActiveProfileOnStartup)
                {
                    ApplyActiveProfile(silent: true);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to reconnect taskbar engine", ex);
            SetStatus($"重新连接失败：{ex.Message}");
        }
        finally
        {
            _initializingEngine = false;
            UpdateEngineUi();
        }
    }

    private void OnEngineStatusChanged()
    {
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(UpdateEngineUi));
    }

    private void SetEngineConnecting()
    {
        EngineStateText.Text = "正在连接任务栏引擎";
        EngineStateText.Foreground = (Brush)FindResource("WarningBrush");
        EngineStateDot.Fill = (Brush)FindResource("WarningBrush");
        EngineStateBadge.Background = (Brush)FindResource("WarningSoftBrush");
        EngineInfoText.Text = "正在注入 XAML/TAP 或经典任务栏引擎…";
        ReconnectButton.IsEnabled = false;
        RestoreDefaultButton.IsEnabled = false;
    }

    private void UpdateEngineUi()
    {
        var status = _engine.Status;

        if (_initializingEngine)
        {
            SetEngineConnecting();
            RefreshTray();
            return;
        }

        EngineInfoText.Text = status.Connected
            ? $"{status.TypeLabel} · {status.TaskbarCount} 个任务栏"
            : status.Message;
        EngineInfoText.ToolTip = status.Display;

        ReconnectButton.IsEnabled = true;
        RestoreDefaultButton.IsEnabled = status.Connected;

        if (status.Connected)
        {
            EngineStateText.Text = $"任务栏引擎已连接 · {status.TypeLabel}";
            EngineStateText.Foreground = (Brush)FindResource("SuccessBrush");
            EngineStateDot.Fill = (Brush)FindResource("SuccessBrush");
            EngineStateBadge.Background = (Brush)FindResource("SuccessSoftBrush");
        }
        else
        {
            EngineStateText.Text = "任务栏引擎未连接";
            EngineStateText.Foreground = (Brush)FindResource("DangerBrush");
            EngineStateDot.Fill = (Brush)FindResource("DangerBrush");
            EngineStateBadge.Background = (Brush)FindResource("DangerSoftBrush");
        }

        RefreshTray();
    }

    private void WatchTaskbars()
    {
        if (_initializingEngine || ! _engine.Status.Connected)
        {
            return;
        }

        var current = TaskbarNative.FindTaskbars();
        if (current.Count == _knownTaskbars.Count
            && current.Zip(_knownTaskbars).All(pair => pair.First == pair.Second))
        {
            return;
        }

        Log.Write(
            $"Taskbar list changed ({_knownTaskbars.Count} -> {current.Count}); reconnecting");
        _knownTaskbars = current.ToArray();
        _ = ReconnectEngineAsync();
    }

    #endregion

    #region Profile list

    private void ReloadProfiles(string? selectFile = null)
    {
        var targetFile = selectFile ?? _selected?.FileName ?? _settings.ActiveProfileFile;
        Profile? target = null;

        _loading = true;
        try
        {
            _profiles.Clear();
            foreach (var profile in _store.LoadAll())
            {
                _profiles.Add(profile);
            }

            if (_profiles.Count == 0)
            {
                var created = _store.Create("清透玻璃", ProfileDocument.CreateTemplateJson());
                _profiles.Add(created);
            }

            target = _profiles.FirstOrDefault(
                         p => string.Equals(p.FileName, targetFile, StringComparison.OrdinalIgnoreCase))
                     ?? _profiles.FirstOrDefault(
                         p => string.Equals(p.FileName, _settings.ActiveProfileFile, StringComparison.OrdinalIgnoreCase))
                     ?? _profiles[0];

            var active = _profiles.FirstOrDefault(
                p => string.Equals(p.FileName, _settings.ActiveProfileFile, StringComparison.OrdinalIgnoreCase));

            if (active is null)
            {
                active = target;
                _settings.ActiveProfileFile = active.FileName;
                _settings.Save(AppPaths.SettingsFile);
            }

            foreach (var profile in _profiles)
            {
                profile.IsActive = ReferenceEquals(profile, active);
            }

            ProfileCountText.Text = $"{_profiles.Count} 个";
            ProfileList.SelectedItem = target;
        }
        finally
        {
            _loading = false;
        }

        if (target is not null)
        {
            LoadProfile(target);
        }

        RefreshScheduleProfileCombos();
        RefreshTray();
    }

    private void ProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileList.SelectedItem is not Profile profile)
        {
            return;
        }

        if (ReferenceEquals(profile, _selected))
        {
            return;
        }

        if (! TryCommitCurrent())
        {
            _loading = true;
            ProfileList.SelectedItem = _selected;
            _loading = false;
            return;
        }

        LoadProfile(profile);
    }

    private void ProfileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_selected is null || ! TryCommitCurrent())
        {
            return;
        }

        ApplyProfile(_selected, showWindowOnError: true);
    }

    private void LoadProfile(Profile profile)
    {
        _selected = profile;
        _loading = true;

        try
        {
            try
            {
                _document = ProfileDocument.Parse(profile.RawJson);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to parse profile '{profile.FileName}'", ex);
                _document = ProfileDocument.CreateTemplate();
            }

            ProfileNameBox.Text = profile.Name;
            UpdateVisualFromDocument();
            JsonEditor.Text = ProfileDocument.Serialize(_document);
            _jsonDirty = false;
            _dirty = false;
        }
        finally
        {
            _loading = false;
        }

        UpdateControlStates();
        SetStatus($"已载入「{profile.Name}」");
    }

    #endregion

    #region Save / apply

    private bool TryCommitCurrent()
    {
        if (_selected is null || (! _dirty && ! _jsonDirty))
        {
            return true;
        }

        try
        {
            if (_jsonDirty)
            {
                _document = ProfileDocument.Parse(JsonEditor.Text);
                _jsonDirty = false;
            }

            if (_document is null)
            {
                return true;
            }

            var desiredName = ProfileNameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(desiredName))
            {
                throw new InvalidOperationException("配置档名称不能为空。");
            }

            var wasActive = _selected.IsActive;
            var oldFileName = _selected.FileName;

            _store.Rename(_selected, desiredName);
            ProfileNameBox.Text = _selected.Name;

            _selected.RawJson = ProfileDocument.Serialize(_document);
            _store.Save(_selected);
            _selected.RefreshFromJson();
            _selected.IsActive = wasActive;

            if (wasActive
                || string.Equals(
                    _settings.ActiveProfileFile,
                    oldFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                _settings.ActiveProfileFile = _selected.FileName;
                _settings.Save(AppPaths.SettingsFile);
            }

            _dirty = false;
            _jsonDirty = false;

            if (wasActive)
            {
                _runtimeProfile = RuntimeProfile.Parse(_document);
                var systemChanged = _systemAppearance.Apply(
                    _runtimeProfile.SystemAppearance,
                    _runtimeProfile.Desktop.Color);
                _evaluator.Start();
                _evaluator.SetProfile(_runtimeProfile, force: true);

                if (systemChanged)
                {
                    ScheduleTaskbarReapply();
                }
            }

            ProfileList.Items.Refresh();
            RefreshTray();
            SetStatus($"已保存「{_selected.Name}」");
            return true;
        }
        catch (Exception ex)
        {
            ShowError("保存配置档失败", ex);
            return false;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        TryCommitCurrent();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || ! TryCommitCurrent())
        {
            return;
        }

        ApplyProfile(_selected, showWindowOnError: true);
    }

    private void SaveApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || ! TryCommitCurrent())
        {
            return;
        }

        ApplyProfile(_selected, showWindowOnError: true);
    }

    private void ApplyProfileByFileName(string file, bool showWindowOnError, bool scheduled = false)
    {
        var profile = _profiles.FirstOrDefault(
            p => string.Equals(p.FileName, file, StringComparison.OrdinalIgnoreCase));

        if (profile is null)
        {
            return;
        }

        if (! TryCommitCurrent())
        {
            if (showWindowOnError)
            {
                ShowMainWindow();
            }

            return;
        }

        ApplyProfile(profile, showWindowOnError, scheduled);
    }

    private void ApplyProfile(Profile profile, bool showWindowOnError, bool scheduled = false)
    {
        try
        {
            var root = ProfileDocument.Parse(profile.RawJson);
            _runtimeProfile = RuntimeProfile.Parse(root);

            var systemChanged = _systemAppearance.Apply(
                _runtimeProfile.SystemAppearance,
                _runtimeProfile.Desktop.Color);

            _settings.ActiveProfileFile = profile.FileName;
            _settings.Save(AppPaths.SettingsFile);

            foreach (var item in _profiles)
            {
                item.IsActive = ReferenceEquals(item, profile);
            }

            if (! ReferenceEquals(_selected, profile))
            {
                _loading = true;
                ProfileList.SelectedItem = profile;
                _loading = false;
                LoadProfile(profile);
            }

            _evaluator.Start();
            _evaluator.SetProfile(_runtimeProfile, force: true);

            if (systemChanged)
            {
                ScheduleTaskbarReapply();
            }

            ProfileList.Items.Refresh();
            UpdateEngineUi();

            if (_engine.Status.Connected)
            {
                SetStatus(systemChanged
                    ? $"已应用「{profile.Name}」到任务栏和 Windows 外观"
                    : $"已应用「{profile.Name}」到任务栏");
            }
            else
            {
                SetStatus(systemChanged
                    ? $"已应用「{profile.Name}」的 Windows 外观，任务栏引擎尚未连接"
                    : $"已选择「{profile.Name}」，等待任务栏引擎连接");
            }

            if (_settings.Schedule.Enabled)
            {
                if (scheduled)
                {
                    _lastScheduledProfileFile =
                        _scheduleEvaluation?.CurrentProfileFile ?? profile.FileName;
                    _scheduleManualOverride = false;
                }
                else
                {
                    _lastScheduledProfileFile = _scheduleEvaluation?.CurrentProfileFile;
                    _scheduleManualOverride = true;
                }

                UpdateScheduleStatusText();
            }

            if (! scheduled && _settings.ShowSwitchNotification)
            {
                _tray?.ShowBalloon("已切换配置档", profile.Name);
            }
        }
        catch (Exception ex)
        {
            ShowError("应用配置档失败", ex);

            if (showWindowOnError)
            {
                ShowMainWindow();
            }
        }
    }

    private void ApplyActiveProfile(bool silent)
    {
        var profile = _profiles.FirstOrDefault(p => p.IsActive) ?? _selected;
        if (profile is not null)
        {
            ApplyProfile(profile, showWindowOnError: ! silent);
        }
    }

    private void SyncModes_Click(object sender, RoutedEventArgs e)
    {
        if (_document is null)
        {
            return;
        }

        ProfileDocument.CopyDesktopToModes(_document, createMissing: true);
        _dirty = true;
        UpdateVisualFromDocument();
        SetStatus("已把当前桌面外观同步到所有动态模式");
    }

    #endregion

    #region Visual editor

    private void AccentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (! ColorUtil.TryParse(ColorBox.Text, out var color))
        {
            SetStatus("颜色格式无效，请使用 #RRGGBBAA（例如 #24273AFF）");
            return;
        }

        _loading = true;
        try
        {
            AlphaSlider.Value = color.A;
            AlphaValueText.Text = $"{color.A} / 255 ({color.A * 100 / 255}%)";
            ColorSwatch.Background = ColorUtil.ToBrush(color);
        }
        finally
        {
            _loading = false;
        }

        OnVisualChanged();
    }

    private void AlphaSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        var baseColor = ColorUtil.TryParse(ColorBox.Text, out var parsed)
            ? parsed
            : Colors.Transparent;

        var alpha = (byte)Math.Round(AlphaSlider.Value);
        var color = Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B);

        _loading = true;
        try
        {
            ColorBox.Text = ColorUtil.ToHex(color);
            ColorSwatch.Background = ColorUtil.ToBrush(color);
            AlphaValueText.Text = $"{color.A} / 255 ({color.A * 100 / 255}%)";
        }
        finally
        {
            _loading = false;
        }

        OnVisualChanged();
    }

    private void BlurSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        BlurValueText.Text = $"{BlurRadiusSlider.Value:0.#}";
        OnVisualChanged();
    }

    private void VisualOption_Changed(object sender, RoutedEventArgs e)
    {
        OnVisualChanged();
    }

    private void ModeCheck_Click(object sender, RoutedEventArgs e)
    {
        OnVisualChanged();
    }

    private void PickColor_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
        };

        if (ColorUtil.TryParse(ColorBox.Text, out var current))
        {
            dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
        }

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var picked = dialog.Color;
        var alpha = (byte)Math.Round(AlphaSlider.Value);
        var color = Color.FromArgb(alpha, picked.R, picked.G, picked.B);

        _loading = true;
        try
        {
            ColorBox.Text = ColorUtil.ToHex(color);
            ColorSwatch.Background = ColorUtil.ToBrush(color);
            AlphaValueText.Text = $"{color.A} / 255 ({color.A * 100 / 255}%)";
        }
        finally
        {
            _loading = false;
        }

        OnVisualChanged();
    }

    private void SystemAppearanceOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void SystemAccentMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void SystemAccentColor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (! ColorUtil.TryParse(SystemAccentColorBox.Text, out var color))
        {
            SetStatus("系统主题色格式无效，请使用 #RRGGBB");
            return;
        }

        SystemAccentSwatch.Background = ColorUtil.ToBrush(color);
        OnVisualChanged();
    }

    private void PickSystemAccent_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
        };

        if (ColorUtil.TryParse(SystemAccentColorBox.Text, out var current))
        {
            dialog.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
        }

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var picked = dialog.Color;
        var color = Color.FromArgb(255, picked.R, picked.G, picked.B);

        _loading = true;
        try
        {
            SystemAccentColorBox.Text = new RgbaColor(
                color.R,
                color.G,
                color.B,
                255).ToRgbHex();
            SystemAccentSwatch.Background = ColorUtil.ToBrush(color);
        }
        finally
        {
            _loading = false;
        }

        OnVisualChanged();
    }

    private void OnVisualChanged()
    {
        if (_loading || _selected is null || _document is null)
        {
            return;
        }

        ApplyVisualToDocument();
        _dirty = true;
        UpdateJsonText();
        UpdateControlStates();
        SetStatus("有未保存的更改");
    }

    private void ApplyVisualToDocument()
    {
        if (_document is null)
        {
            return;
        }

        var desktop = ProfileDocument.EnsureAppearance(_document, "desktop_appearance", null);

        desktop["accent"] = GetSelectedAccent();

        if (ColorUtil.TryParse(ColorBox.Text, out var parsed))
        {
            var alpha = (byte)Math.Round(AlphaSlider.Value);
            var color = Color.FromArgb(alpha, parsed.R, parsed.G, parsed.B);
            desktop["color"] = ColorUtil.ToHex(color);
        }

        desktop["show_line"] = ShowLineCheck.IsChecked == true;
        desktop["show_peek"] = ShowPeekCheck.IsChecked == true;
        desktop["blur_radius"] = Math.Round(BlurRadiusSlider.Value, 1);

        foreach (var (box, key) in _modeChecks)
        {
            ProfileDocument.SetModeEnabled(_document, key, box.IsChecked == true, desktop);
        }

        var system = ProfileDocument.EnsureObject(_document, "system_appearance");
        system["enabled"] = SystemAppearanceCheck.IsChecked == true;
        system["apps_theme"] = GetComboTag(AppsThemeCombo, "unchanged");
        system["system_theme"] = GetComboTag(SystemThemeCombo, "unchanged");

        var accentMode = GetComboTag(SystemAccentModeCombo, "unchanged");
        if (accentMode == "custom")
        {
            if (ColorUtil.TryParse(SystemAccentColorBox.Text, out var systemAccent))
            {
                system["accent_color"] = new RgbaColor(
                    systemAccent.R,
                    systemAccent.G,
                    systemAccent.B,
                    255).ToRgbHex();
            }
        }
        else
        {
            system["accent_color"] = accentMode;
        }

        var prevalence = GetComboTag(ColorPrevalenceCombo, "unchanged");
        system["color_prevalence"] = prevalence switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };
    }

    private void UpdateVisualFromDocument()
    {
        if (_document is null)
        {
            return;
        }

        var desktop = ProfileDocument.GetAppearance(_document, "desktop_appearance");
        _loading = true;

        try
        {
            SetSelectedAccent(ProfileDocument.GetString(desktop, "accent", "normal"));

            var colorText = ProfileDocument.GetString(desktop, "color", "#00000000");
            if (! ColorUtil.TryParse(colorText, out var color))
            {
                color = Colors.Transparent;
            }

            ColorBox.Text = ColorUtil.ToHex(color);
            AlphaSlider.Value = color.A;
            AlphaValueText.Text = $"{color.A} / 255 ({color.A * 100 / 255}%)";
            ColorSwatch.Background = ColorUtil.ToBrush(color);

            ShowLineCheck.IsChecked = ProfileDocument.GetBool(desktop, "show_line", true);
            ShowPeekCheck.IsChecked = ProfileDocument.GetBool(desktop, "show_peek", false);

            var blur = Math.Clamp(ProfileDocument.GetDouble(desktop, "blur_radius", 9.0), 0.0, 750.0);
            BlurRadiusSlider.Value = blur;
            BlurValueText.Text = $"{blur:0.#}";

            foreach (var (box, key) in _modeChecks)
            {
                var appearance = ProfileDocument.GetAppearance(_document, key);
                box.IsChecked = ProfileDocument.GetBool(appearance, "enabled", false);
            }

            var system = _document["system_appearance"] as JsonObject;
            SystemAppearanceCheck.IsChecked = ProfileDocument.GetBool(system, "enabled", false);
            SetComboTag(AppsThemeCombo, ProfileDocument.GetString(system, "apps_theme", "unchanged"));
            SetComboTag(SystemThemeCombo, ProfileDocument.GetString(system, "system_theme", "unchanged"));
            SetComboTag(ColorPrevalenceCombo, ReadPrevalence(system));

            var accent = ProfileDocument.GetString(system, "accent_color", "unchanged");
            if (string.Equals(accent, "taskbar", StringComparison.OrdinalIgnoreCase))
            {
                SetComboTag(SystemAccentModeCombo, "taskbar");
                SystemAccentColorBox.Text = "#5B8CFF";
                SystemAccentSwatch.Background = ColorUtil.ToBrush(Colors.DodgerBlue);
            }
            else if (ColorUtil.TryParse(accent, out var systemColor))
            {
                SetComboTag(SystemAccentModeCombo, "custom");
                SystemAccentColorBox.Text = new RgbaColor(
                    systemColor.R,
                    systemColor.G,
                    systemColor.B,
                    255).ToRgbHex();
                SystemAccentSwatch.Background = ColorUtil.ToBrush(systemColor);
            }
            else
            {
                SetComboTag(SystemAccentModeCombo, "unchanged");
                SystemAccentColorBox.Text = "#5B8CFF";
                SystemAccentSwatch.Background = ColorUtil.ToBrush(Colors.DodgerBlue);
            }
        }
        finally
        {
            _loading = false;
        }

        UpdateJsonText();
        UpdateControlStates();
    }

    private static string ReadPrevalence(JsonObject? system)
    {
        if (system?["color_prevalence"] is not JsonValue value)
        {
            return "unchanged";
        }

        try
        {
            return value.GetValue<bool>() ? "true" : "false";
        }
        catch
        {
            return "unchanged";
        }
    }

    private void UpdateJsonText()
    {
        if (_document is null)
        {
            return;
        }

        var wasLoading = _loading;
        _loading = true;

        try
        {
            JsonEditor.Text = ProfileDocument.Serialize(_document);
            _jsonDirty = false;
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private void UpdateControlStates()
    {
        var accent = GetSelectedAccent();
        var usesColor = accent is not "normal";
        var usesBlur = accent is "blur";

        ColorBox.IsEnabled = usesColor;
        PickColorButton.IsEnabled = usesColor;
        AlphaSlider.IsEnabled = usesColor;
        BlurPanel.Visibility = usesBlur ? Visibility.Visible : Visibility.Collapsed;

        var systemEnabled = SystemAppearanceCheck.IsChecked == true;
        SystemAppearancePanel.IsEnabled = systemEnabled;
        var accentMode = GetComboTag(SystemAccentModeCombo, "unchanged");
        var customAccent = systemEnabled && accentMode == "custom";
        SystemAccentColorBox.IsEnabled = customAccent;
        PickSystemAccentButton.IsEnabled = customAccent;
    }

    private static string GetComboTag(ComboBox combo, string fallback)
    {
        if (combo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            return tag;
        }

        return fallback;
    }

    private static void SetComboTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem comboItem
                && string.Equals(comboItem.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = comboItem;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private string GetSelectedAccent()
    {
        if (AccentCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            return tag;
        }

        return "normal";
    }

    private void SetSelectedAccent(string accent)
    {
        foreach (var item in AccentCombo.Items)
        {
            if (item is ComboBoxItem comboItem
                && string.Equals(comboItem.Tag as string, accent, StringComparison.OrdinalIgnoreCase))
            {
                AccentCombo.SelectedItem = comboItem;
                return;
            }
        }

        AccentCombo.SelectedIndex = 0;
    }

    #endregion

    #region JSON editor

    private void JsonEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _jsonDirty = true;
        _dirty = true;
        SetStatus("JSON 已修改，保存或应用后生效");
    }

    private void EditorTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected is null || _document is null)
        {
            return;
        }

        if (EditorTabs.SelectedItem == AppearanceTab)
        {
            if (! _jsonDirty)
            {
                UpdateVisualFromDocument();
                return;
            }

            try
            {
                _document = ProfileDocument.Parse(JsonEditor.Text);
                _jsonDirty = false;
                UpdateVisualFromDocument();
            }
            catch (Exception ex)
            {
                ShowError("JSON 格式错误，无法切换到外观编辑", ex);
                _loading = true;
                EditorTabs.SelectedItem = JsonTab;
                _loading = false;
            }
        }
        else if (EditorTabs.SelectedItem == JsonTab && ! _jsonDirty)
        {
            UpdateJsonText();
        }
    }

    private void ReloadJson_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        try
        {
            var raw = File.ReadAllText(_selected.FilePath);
            _document = ProfileDocument.Parse(raw);
            _selected.RawJson = raw;
            _dirty = false;
            _jsonDirty = false;

            _loading = true;
            try
            {
                ProfileNameBox.Text = _selected.Name;
                UpdateVisualFromDocument();
                JsonEditor.Text = ProfileDocument.Serialize(_document);
            }
            finally
            {
                _loading = false;
            }

            SetStatus("已从文件重新载入");
        }
        catch (Exception ex)
        {
            ShowError("重新载入配置档失败", ex);
        }
    }

    #endregion

    #region Profile actions

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        if (! TryCommitCurrent())
        {
            return;
        }

        try
        {
            var created = _store.Create("新建配置档");
            ReloadProfiles(created.FileName);
            SetStatus("已创建新的配置档");
        }
        catch (Exception ex)
        {
            ShowError("创建配置档失败", ex);
        }
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || ! TryCommitCurrent())
        {
            return;
        }

        try
        {
            var sourceName = _selected.Name;
            var created = _store.Duplicate(_selected, sourceName + " 副本");
            ReloadProfiles(created.FileName);
            SetStatus($"已复制「{sourceName}」");
        }
        catch (Exception ex)
        {
            ShowError("复制配置档失败", ex);
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入配置档",
            Filter = "JSON 配置 (*.json)|*.json|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            InitialDirectory = AppPaths.ProfilesDirectory,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var imported = _store.Import(
                dialog.FileName,
                Path.GetFileNameWithoutExtension(dialog.FileName));
            ReloadProfiles(imported.FileName);
            SetStatus($"已导入「{imported.Name}」");
        }
        catch (Exception ex)
        {
            ShowError("导入配置档失败", ex);
        }
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        if (_profiles.Count <= 1)
        {
            MessageBox.Show(
                "至少需要保留一个配置档。",
                "Status Bar Theme",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            $"确定要删除「{_selected.Name}」吗？\n\n文件会从配置档目录中移除，此操作不可撤销。",
            "删除配置档",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _store.Delete(_selected);
            _selected = null;
            _dirty = false;
            _jsonDirty = false;
            ReloadProfiles();
            SetStatus("配置档已删除");
        }
        catch (Exception ex)
        {
            ShowError("删除配置档失败", ex);
        }
    }

    #endregion

    #region Engine actions

    private async void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        await ReconnectEngineAsync();
    }

    private void RestoreDefault_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "确定要恢复 Windows 默认任务栏外观吗？\n\n当前配置档会保留，之后仍可再次应用。",
            "恢复系统默认任务栏",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _runtimeProfile = null;
        _evaluator.Stop();
        _evaluator.SetProfile(null);
        _systemAppearance.RestoreOriginal();
        _engine.RestoreSystemDefault();
        SetStatus("已恢复系统默认任务栏和 Windows 外观");
        _tray?.ShowBalloon("已恢复系统默认", "任务栏和 Windows 外观已恢复。");
    }

    private void RestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "重启 Explorer 会关闭所有文件资源管理器窗口，任务栏会短暂消失后恢复。\n\n" +
            "重启后 Status Bar Theme 会自动重新连接任务栏引擎。继续吗？",
            "重启 Explorer",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _evaluator.Stop();
        SetStatus("正在重启 Explorer…");
        SystemAppearanceService.RestartExplorer();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _ = ReconnectEngineAsync();
        };
        timer.Start();
    }

    private void ScheduleTaskbarReapply()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_runtimeProfile is not null)
            {
                _evaluator.SetProfile(_runtimeProfile, force: true);
            }
        };
        timer.Start();
    }

    #endregion

    #region Schedule and autostart

    private void LoadScheduleUi()
    {
        _loadingSchedule = true;
        try
        {
            ScheduleEnabledCheck.IsChecked = _settings.Schedule.Enabled;
            LaunchAtStartupCheck.IsChecked = _settings.LaunchAtStartup;
            SetComboTag(ScheduleModeCombo, _settings.Schedule.Mode);
            RefreshScheduleProfileCombos();

            DayTimeBox.Text = _settings.Schedule.DayTime;
            NightTimeBox.Text = _settings.Schedule.NightTime;
            LatitudeBox.Text = _settings.Schedule.Latitude.ToString("0.######", CultureInfo.InvariantCulture);
            LongitudeBox.Text = _settings.Schedule.Longitude.ToString("0.######", CultureInfo.InvariantCulture);
            SunriseOffsetBox.Text = _settings.Schedule.SunriseOffsetMinutes.ToString(CultureInfo.InvariantCulture);
            SunsetOffsetBox.Text = _settings.Schedule.SunsetOffsetMinutes.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _loadingSchedule = false;
        }

        UpdateSchedulePanels();
        _scheduleEvaluation = ScheduleEvaluator.Evaluate(
            _settings.Schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        UpdateScheduleStatusText();
    }

    private void RefreshScheduleProfileCombos()
    {
        var wasLoading = _loadingSchedule;
        _loadingSchedule = true;
        try
        {
            DayProfileCombo.ItemsSource = _profiles;
            NightProfileCombo.ItemsSource = _profiles;

            var fallback = _settings.ActiveProfileFile;
            if (string.IsNullOrWhiteSpace(fallback)
                || ! _profiles.Any(profile => string.Equals(
                    profile.FileName,
                    fallback,
                    StringComparison.OrdinalIgnoreCase)))
            {
                fallback = _profiles.FirstOrDefault()?.FileName;
            }

            var day = _settings.Schedule.DayProfileFile;
            if (string.IsNullOrWhiteSpace(day)
                || ! _profiles.Any(profile => string.Equals(
                    profile.FileName,
                    day,
                    StringComparison.OrdinalIgnoreCase)))
            {
                day = fallback;
            }

            var night = _settings.Schedule.NightProfileFile;
            if (string.IsNullOrWhiteSpace(night)
                || ! _profiles.Any(profile => string.Equals(
                    profile.FileName,
                    night,
                    StringComparison.OrdinalIgnoreCase)))
            {
                night = fallback;
            }

            DayProfileCombo.SelectedValue = day;
            NightProfileCombo.SelectedValue = night;

            var changed =
                ! string.Equals(day, _settings.Schedule.DayProfileFile, StringComparison.OrdinalIgnoreCase)
                || ! string.Equals(night, _settings.Schedule.NightProfileFile, StringComparison.OrdinalIgnoreCase);

            _settings.Schedule.DayProfileFile = day;
            _settings.Schedule.NightProfileFile = night;

            if (changed)
            {
                _settings.Save(AppPaths.SettingsFile);
            }
        }
        finally
        {
            _loadingSchedule = wasLoading;
        }
    }

    private void ScheduleMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSchedule)
        {
            return;
        }

        UpdateSchedulePanels();
        ScheduleOption_Changed(sender, e);
    }

    private void ScheduleOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSchedule)
        {
            return;
        }

        UpdateSchedulePanels();

        if (! TryReadScheduleFromUi(out var schedule, out var error))
        {
            ScheduleStatusText.Text = error;
            return;
        }

        _settings.Schedule = schedule;
        _settings.Save(AppPaths.SettingsFile);

        _scheduleEvaluation = ScheduleEvaluator.Evaluate(
            schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        UpdateScheduleStatusText();

        _scheduleDebounce.Stop();
        _scheduleDebounce.Start();
        RefreshTray();
    }

    private void ApplyScheduleUiChanges()
    {
        if (! _settings.Schedule.Enabled)
        {
            _lastScheduledProfileFile = null;
            _scheduleManualOverride = false;
            _scheduleEvaluation = null;
            UpdateScheduleStatusText();
            RefreshTray();
            return;
        }

        _lastScheduledProfileFile = null;
        _scheduleManualOverride = false;
        CheckSchedule(force: true);
        RefreshTray();
    }

    private void CheckSchedule(bool force)
    {
        if (! _settings.Schedule.Enabled)
        {
            _scheduleEvaluation = null;
            UpdateScheduleStatusText();
            return;
        }

        var evaluation = ScheduleEvaluator.Evaluate(
            _settings.Schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        _scheduleEvaluation = evaluation;
        UpdateScheduleStatusText();

        if (string.IsNullOrWhiteSpace(evaluation.CurrentProfileFile))
        {
            SetStatus("计划未选择当前时段的配置档。");
            return;
        }

        var profile = _profiles.FirstOrDefault(
            candidate => string.Equals(
                candidate.FileName,
                evaluation.CurrentProfileFile,
                StringComparison.OrdinalIgnoreCase));

        if (profile is null)
        {
            SetStatus($"计划引用的配置档不存在：{evaluation.CurrentProfileFile}");
            return;
        }

        if (! force
            && string.Equals(
                evaluation.CurrentProfileFile,
                _lastScheduledProfileFile,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (! TryCommitCurrent())
        {
            return;
        }

        ApplyProfile(profile, showWindowOnError: false, scheduled: true);
        _lastScheduledProfileFile = evaluation.CurrentProfileFile;
        _scheduleManualOverride = false;
        UpdateScheduleStatusText();

        if (_settings.ShowSwitchNotification)
        {
            _tray?.ShowBalloon(
                "自动切换",
                $"已切换到{(evaluation.IsDay ? "白天" : "夜间")}配置「{profile.Name}」");
        }
    }

    private bool TryReadScheduleFromUi(out ScheduleSettings schedule, out string error)
    {
        schedule = new ScheduleSettings();
        error = string.Empty;

        var mode = GetComboTag(ScheduleModeCombo, "sun");
        var dayFile = DayProfileCombo.SelectedValue as string
            ?? (DayProfileCombo.SelectedItem as Profile)?.FileName
            ?? _settings.Schedule.DayProfileFile;
        var nightFile = NightProfileCombo.SelectedValue as string
            ?? (NightProfileCombo.SelectedItem as Profile)?.FileName
            ?? _settings.Schedule.NightProfileFile;

        if (! TryParseTime(DayTimeBox.Text, out var dayTime))
        {
            error = "白天开始时间格式错误，应为 HH:mm。";
            return false;
        }

        if (! TryParseTime(NightTimeBox.Text, out var nightTime))
        {
            error = "夜间开始时间格式错误，应为 HH:mm。";
            return false;
        }

        if (! double.TryParse(
                LatitudeBox.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var latitude)
            || latitude is < -90 or > 90)
        {
            error = "纬度无效，应为 -90 到 90 之间的数字。";
            return false;
        }

        if (! double.TryParse(
                LongitudeBox.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var longitude)
            || longitude is < -180 or > 180)
        {
            error = "经度无效，应为 -180 到 180 之间的数字。";
            return false;
        }

        if (! int.TryParse(
                SunriseOffsetBox.Text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var sunriseOffset))
        {
            error = "日出偏移必须是整数分钟。";
            return false;
        }

        if (! int.TryParse(
                SunsetOffsetBox.Text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var sunsetOffset))
        {
            error = "日落偏移必须是整数分钟。";
            return false;
        }

        schedule = new ScheduleSettings
        {
            Enabled = ScheduleEnabledCheck.IsChecked == true,
            Mode = mode,
            DayProfileFile = dayFile,
            NightProfileFile = nightFile,
            DayTime = $"{dayTime.Hours:00}:{dayTime.Minutes:00}",
            NightTime = $"{nightTime.Hours:00}:{nightTime.Minutes:00}",
            Latitude = latitude,
            Longitude = longitude,
            SunriseOffsetMinutes = sunriseOffset,
            SunsetOffsetMinutes = sunsetOffset,
        };

        return true;
    }

    private static bool TryParseTime(string? text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (TimeSpan.TryParseExact(
                trimmed,
                new[] { @"h\:mm", @"hh\:mm" },
                CultureInfo.InvariantCulture,
                out value)
            && value >= TimeSpan.Zero
            && value < TimeSpan.FromDays(1))
        {
            return true;
        }

        return TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out value)
            && value >= TimeSpan.Zero
            && value < TimeSpan.FromDays(1);
    }

    private void UpdateSchedulePanels()
    {
        var isSun = string.Equals(
            GetComboTag(ScheduleModeCombo, "sun"),
            "sun",
            StringComparison.OrdinalIgnoreCase);

        SunPanel.Visibility = isSun ? Visibility.Visible : Visibility.Collapsed;
        FixedTimePanel.Visibility = isSun ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateScheduleStatusText()
    {
        if (! _settings.Schedule.Enabled)
        {
            ScheduleStatusText.Text = "自动切换已关闭。";
            return;
        }

        var evaluation = _scheduleEvaluation ?? ScheduleEvaluator.Evaluate(
            _settings.Schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        _scheduleEvaluation = evaluation;

        var builder = new StringBuilder();
        builder.Append($"当前：{(evaluation.IsDay ? "白天" : "夜间")} · ");
        builder.Append(GetProfileDisplayName(
            evaluation.IsDay
                ? _settings.Schedule.DayProfileFile
                : _settings.Schedule.NightProfileFile));

        if (evaluation.Sunrise.HasValue && evaluation.Sunset.HasValue)
        {
            builder.Append($"\n日出 {evaluation.Sunrise.Value:HH:mm} / 日落 {evaluation.Sunset.Value:HH:mm}");
        }

        if (evaluation.NextTransition.HasValue)
        {
            builder.Append(
                $"\n下次：{FormatScheduleWhen(evaluation.NextTransition.Value)} → " +
                $"{(evaluation.NextIsDay ? "白天" : "夜间")} · " +
                GetProfileDisplayName(
                    evaluation.NextIsDay
                        ? _settings.Schedule.DayProfileFile
                        : _settings.Schedule.NightProfileFile));
        }

        if (evaluation.UsedFixedFallback)
        {
            builder.Append("\n当前为极昼/极夜或定位无效，已回退到固定时间。");
        }

        if (_scheduleManualOverride)
        {
            builder.Append("\n当前是手动选择的配置档，计划将在下一个切换点接管。");
        }

        ScheduleStatusText.Text = builder.ToString();
    }

    private string GetProfileDisplayName(string? file)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            return "（未选择配置档）";
        }

        return _profiles.FirstOrDefault(
                   profile => string.Equals(
                       profile.FileName,
                       file,
                       StringComparison.OrdinalIgnoreCase))?.Name
               ?? file;
    }

    private static string FormatScheduleWhen(DateTime time)
    {
        var today = DateTime.Today;
        if (time.Date == today)
        {
            return $"今天 {time:HH:mm}";
        }

        if (time.Date == today.AddDays(1))
        {
            return $"明天 {time:HH:mm}";
        }

        if (time.Date == today.AddDays(-1))
        {
            return $"昨天 {time:HH:mm}";
        }

        return time.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private async void AutoLocate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AutoLocateButton.IsEnabled = false;
            SetStatus("正在获取系统定位…");
            Log.Write("AutoLocate requested");

            var access = await Geolocator.RequestAccessAsync();
            Log.Write($"AutoLocate access: {access}");
            if (access != GeolocationAccessStatus.Allowed)
            {
                SetStatus("系统定位权限不可用，请手动输入经纬度。");
                return;
            }

            var locator = new Geolocator
            {
                DesiredAccuracyInMeters = 1000,
            };

            var position = await locator.GetGeopositionAsync(
                maximumAge: TimeSpan.FromMinutes(5),
                timeout: TimeSpan.FromSeconds(10));
            var coordinate = position.Coordinate.Point.Position;
            Log.Write($"AutoLocate result: {coordinate.Latitude}, {coordinate.Longitude}");

            _loadingSchedule = true;
            try
            {
                LatitudeBox.Text = coordinate.Latitude.ToString("0.######", CultureInfo.InvariantCulture);
                LongitudeBox.Text = coordinate.Longitude.ToString("0.######", CultureInfo.InvariantCulture);
            }
            finally
            {
                _loadingSchedule = false;
            }

            ScheduleOption_Changed(sender, e);
            SetStatus("已使用系统定位更新经纬度。");
        }
        catch (Exception ex)
        {
            Log.Error("Failed to obtain system location", ex);
            SetStatus("定位失败，请手动输入经纬度。");
        }
        finally
        {
            AutoLocateButton.IsEnabled = true;
        }
    }

    private void RefreshSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (! TryReadScheduleFromUi(out var schedule, out var error))
        {
            ScheduleStatusText.Text = error;
            return;
        }

        _scheduleEvaluation = ScheduleEvaluator.Evaluate(
            schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        UpdateScheduleStatusText();
    }

    private void ApplyDayNow_Click(object sender, RoutedEventArgs e) => ApplyScheduleProfileByDay(true);

    private void ApplyNightNow_Click(object sender, RoutedEventArgs e) => ApplyScheduleProfileByDay(false);

    private void ApplyScheduleProfileByDay(bool day)
    {
        var file = day
            ? _settings.Schedule.DayProfileFile
            : _settings.Schedule.NightProfileFile;

        if (string.IsNullOrWhiteSpace(file))
        {
            SetStatus(day ? "尚未选择白天配置档。" : "尚未选择夜间配置档。");
            return;
        }

        ApplyProfileByFileName(file, showWindowOnError: true);
    }

    private void LaunchAtStartup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSchedule)
        {
            return;
        }

        var enabled = LaunchAtStartupCheck.IsChecked == true;

        try
        {
            AutostartService.SetEnabled(enabled);
        }
        catch (Exception ex)
        {
            ShowError("设置开机自启动失败", ex);
            _loadingSchedule = true;
            LaunchAtStartupCheck.IsChecked = ! enabled;
            _loadingSchedule = false;
            return;
        }

        _settings.LaunchAtStartup = enabled;
        _settings.Save(AppPaths.SettingsFile);
        RefreshTray();
        SetStatus(enabled ? "已开启开机自启动" : "已关闭开机自启动");
    }

    #endregion

    #region Tray and hotkeys

    private void InitializeTray()
    {
        if (_tray is not null)
        {
            return;
        }

        _tray = new TrayIconService();

        _tray.OpenRequested += () => Dispatcher.BeginInvoke(new Action(ShowMainWindow));
        _tray.ProfileSelected += file =>
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyProfileByFileName(file, showWindowOnError: true);
                RefreshTray();
            }));
        _tray.OpenProfilesFolderRequested += () =>
            Dispatcher.BeginInvoke(new Action(() => OpenDirectory(AppPaths.ProfilesDirectory)));
        _tray.ReconnectRequested += () =>
            Dispatcher.BeginInvoke(new Action(async () => await ReconnectEngineAsync()));
        _tray.RestoreDefaultRequested += () =>
            Dispatcher.BeginInvoke(new Action(() => RestoreDefault_Click(this, new RoutedEventArgs())));
        _tray.ToggleScheduleRequested += () =>
            Dispatcher.BeginInvoke(new Action(ToggleScheduleFromTray));
        _tray.ToggleAutostartRequested += () =>
            Dispatcher.BeginInvoke(new Action(ToggleAutostartFromTray));
        _tray.ExitRequested += () =>
            Dispatcher.BeginInvoke(new Action(ExitApplication));
    }

    private void InitializeHotkeys()
    {
        if (_hotkeys is not null || ! _settings.HotkeysEnabled)
        {
            return;
        }

        _hotkeys = new HotkeyService();
        _hotkeys.ProfileHotkeyPressed += index =>
            Dispatcher.BeginInvoke(new Action(() => SelectProfileByIndex(index)));
        _hotkeys.CycleHotkeyPressed += () =>
            Dispatcher.BeginInvoke(new Action(CycleProfile));
        _hotkeys.RegistrationFailed += count =>
            Dispatcher.BeginInvoke(new Action(() =>
                SetStatus($"有 {count} 个全局快捷键注册失败，可能已被其它程序占用")));
        _hotkeys.Attach(this);
    }

    private void SelectProfileByIndex(int index)
    {
        if (index < 0 || index >= _profiles.Count)
        {
            return;
        }

        ApplyProfileByFileName(_profiles[index].FileName, showWindowOnError: true);
        RefreshTray();
    }

    private void CycleProfile()
    {
        if (_profiles.Count == 0)
        {
            return;
        }

        var active = _profiles.FirstOrDefault(p => p.IsActive) ?? _selected;
        var index = active is null ? 0 : _profiles.IndexOf(active);
        var next = _profiles[(index + 1) % _profiles.Count];
        ApplyProfileByFileName(next.FileName, showWindowOnError: true);
        RefreshTray();
    }

    private void RefreshTray()
    {
        _tray?.Update(
            _profiles.ToList(),
            _settings.ActiveProfileFile,
            _engine.Status,
            _settings.Schedule.Enabled,
            _settings.LaunchAtStartup);
    }

    private void ToggleScheduleFromTray()
    {
        _settings.Schedule.Enabled = ! _settings.Schedule.Enabled;
        _settings.Save(AppPaths.SettingsFile);

        _loadingSchedule = true;
        ScheduleEnabledCheck.IsChecked = _settings.Schedule.Enabled;
        _loadingSchedule = false;

        _lastScheduledProfileFile = null;
        _scheduleManualOverride = false;
        CheckSchedule(force: true);
        RefreshTray();
        SetStatus(_settings.Schedule.Enabled ? "已启用按计划自动切换" : "已关闭按计划自动切换");
    }

    private void ToggleAutostartFromTray()
    {
        var enabled = ! _settings.LaunchAtStartup;

        try
        {
            AutostartService.SetEnabled(enabled);
        }
        catch (Exception ex)
        {
            ShowError("设置开机自启动失败", ex);
            return;
        }

        _settings.LaunchAtStartup = enabled;
        _settings.Save(AppPaths.SettingsFile);

        _loadingSchedule = true;
        LaunchAtStartupCheck.IsChecked = enabled;
        _loadingSchedule = false;

        RefreshTray();
        SetStatus(enabled ? "已开启开机自启动" : "已关闭开机自启动");
    }

    #endregion

    #region Window behaviour

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (! _exiting && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            WindowState = WindowState.Normal;

            if (! _firstHideHintShown)
            {
                _firstHideHintShown = true;
                _tray?.ShowBalloon(
                    "Status Bar Theme",
                    "已最小化到系统托盘。双击图标可重新打开，右键可切换配置档。");
            }

            return;
        }

        _engineWatchTimer.Stop();
        _scheduleTimer.Stop();
        _scheduleDebounce.Stop();
        _evaluator.Dispose();
        _engine.Dispose();

        _hotkeys?.Dispose();
        _hotkeys = null;
        _tray?.Dispose();
        _tray = null;

        if (! _exiting)
        {
            _exiting = true;
            Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (! _exiting && WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            Hide();
            WindowState = WindowState.Normal;
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void ExitApplication()
    {
        if (! TryCommitCurrent())
        {
            return;
        }

        _exiting = true;
        Close();
        Application.Current.Shutdown();
    }

    public void ShowMainWindow()
    {
        ShowInTaskbar = true;

        if (! IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            SetForegroundWindow(handle);
        }
    }

    private void OpenProfilesFolder_Click(object sender, RoutedEventArgs e) =>
        OpenDirectory(AppPaths.ProfilesDirectory);

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) =>
        OpenDirectory(AppPaths.DataDirectory);

    private void ApplyOnStartup_Click(object sender, RoutedEventArgs e)
    {
        _settings.ApplyActiveProfileOnStartup = ApplyOnStartupCheck.IsChecked == true;
        _settings.Save(AppPaths.SettingsFile);
        SetStatus(_settings.ApplyActiveProfileOnStartup ? "启动时将自动应用当前配置档" : "已关闭启动时自动应用");
    }

    private void ShowSwitchNotification_Changed(object sender, RoutedEventArgs e)
    {
        _settings.ShowSwitchNotification = ShowSwitchNotificationCheck.IsChecked == true;
        _settings.Save(AppPaths.SettingsFile);
        SetStatus(_settings.ShowSwitchNotification ? "已开启切换通知" : "已关闭切换通知");
    }

    private void HotkeysEnabled_Click(object sender, RoutedEventArgs e)
    {
        _settings.HotkeysEnabled = HotkeysEnabledCheck.IsChecked == true;
        _settings.Save(AppPaths.SettingsFile);

        if (_settings.HotkeysEnabled)
        {
            InitializeHotkeys();
            SetStatus("已启用全局快捷键");
        }
        else
        {
            _hotkeys?.Dispose();
            _hotkeys = null;
            SetStatus("已停用全局快捷键");
        }
    }

    private static void OpenDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to open '{path}'", ex);
        }
    }

    #endregion

    #region Helpers

    private void SetStatus(string text)
    {
        StatusText.Text = $"{DateTime.Now:HH:mm:ss}  {text}";
    }

    private void ShowError(string context, Exception ex)
    {
        Log.Error(context, ex);
        MessageBox.Show(
            $"{context}：\n\n{ex.Message}",
            "Status Bar Theme",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void TryEnableDarkTitleBar()
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var enabled = 1;
            _ = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
        }
        catch
        {
            // Older Windows versions simply keep the default title bar.
        }
    }

    private void TrySetWindowIcon()
    {
        try
        {
            using var icon = AppIcon.Create();
            var handle = icon.Handle;
            Icon = Imaging.CreateBitmapSourceFromHIcon(
                handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            AppIcon.DestroyHandle(handle);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to create window icon", ex);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    #endregion
}

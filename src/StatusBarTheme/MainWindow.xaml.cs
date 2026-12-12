using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using StatusBarTheme.Models;
using StatusBarTheme.Services;
using Windows.Devices.Geolocation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace StatusBarTheme;

public sealed partial class MainWindow : Window
{
    private const uint WmSize = 0x0005;
    private const uint WmQueryEndSession = 0x0011;
    private const int SizeMinimized = 1;
    private static readonly UIntPtr WindowSubclassId = new(0x53544257);
    private readonly ObservableCollection<Profile> _profiles = new();
    private readonly List<(CheckBox Box, string Key)> _modeChecks = new();
    private readonly AppSettings _settings;
    private readonly ProfileStore _store;
    private readonly TaskbarEngine _engine;
    private readonly TaskbarStateEvaluator _evaluator;
    private readonly SystemAppearanceService _systemAppearance = new();
    private readonly CursorAppearanceService _cursorAppearance = new();
    private readonly DispatcherTimer _engineWatchTimer;
    private readonly DispatcherTimer _scheduleTimer;
    private readonly DispatcherTimer _scheduleDebounce;
    private readonly bool _startMinimized;
    private readonly AppWindow _appWindow;
    private readonly DispatcherQueue _dispatcherQueue;

    private bool _loadingSchedule;
    private bool _loadingLanguage;
    private bool _localizationLayoutScheduled;
    private string _lastStatusText = "就绪";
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
    private bool _hidingToTray;
    private bool _showingWindow;
    private bool _uiReady;
    private bool _hasShown;
    private bool _cleanupDone;
    private SizeInt32 _windowSize;
    private PointInt32 _windowPosition;
    private double _lastScale = 1.0;
    private SUBCLASSPROC? _windowSubclassProc;
    private bool _firstHideHintShown;
    private bool _translucentWarningShown;
    private bool _initializingEngine;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();

        _startMinimized = startMinimized;
        _appWindow = AppWindow;
        _dispatcherQueue = DispatcherQueue;

        MainTabs.SelectedItem = ProfilesTab;
        EditorTabs.SelectedItem = AppearanceTab;

        ConfigureWindow();

        AppPaths.EnsureCreated();
        _systemAppearance.CaptureOriginalOnce();

        _settings = AppSettings.Load(AppPaths.SettingsFile);
        Loc.Initialize(_settings.Language);
        _cursorAppearance.CaptureOriginalOnce();
        PopulateCursorCombos();
        Loc.LanguageChanged += OnLanguageChanged;
        LoadLanguageUi();
        ApplyLocalizationToAllTabs();
        AutostartService.EnsureRegistered(_settings.LaunchAtStartup);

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

        _appWindow.Closing += OnAppWindowClosing;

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

    private void ConfigureWindow()
    {
        Title = "Status Bar Theme";
        _appWindow.Title = "Status Bar Theme";

        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "StatusBarTheme.ico");
            if (File.Exists(iconPath))
            {
                _appWindow.SetIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to set window icon", ex);
        }

        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop();
            }
            else if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to enable system backdrop", ex);
        }

        UpdateTitleBarTheme();
        ApplyWindowPlacement();
    }

    private void ApplyWindowPlacement()
    {
        var handle = WindowNative.GetWindowHandle(this);
        var scale = RootGrid.XamlRoot?.RasterizationScale ?? 0;
        if (scale <= 0)
        {
            scale = handle == IntPtr.Zero ? 1.0 : GetDpiForWindow(handle) / 96.0;
        }

        _lastScale = scale;
        var width = (int)Math.Round(1100 * scale);
        var height = (int)Math.Round(780 * scale);

        _windowSize = new SizeInt32(width, height);
        _appWindow.Resize(_windowSize);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(1000 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(640 * scale);
            presenter.IsResizable = true;
        }

        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        if (display is not null)
        {
            var work = display.WorkArea;
            _windowPosition = new PointInt32(
                work.X + Math.Max(0, (work.Width - width) / 2),
                work.Y + Math.Max(0, (work.Height - height) / 2));
            _appWindow.Move(_windowPosition);
        }
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizationToAllTabs();
        InitializeTray();
        InitializeHotkeys();
        WarnIfTranslucentTbRunning();

        RootGrid.ActualThemeChanged += (_, _) => UpdateTitleBarTheme();
        UpdateTitleBarTheme();

        if (RootGrid.XamlRoot is { } xamlRoot)
        {
            xamlRoot.Changed += OnXamlRootChanged;
        }

        var windowHandle = WindowNative.GetWindowHandle(this);
        if (windowHandle != IntPtr.Zero && _windowSubclassProc is null)
        {
            _windowSubclassProc = WindowSubclassProc;
            SetWindowSubclass(windowHandle, _windowSubclassProc, WindowSubclassId, IntPtr.Zero);
        }

        ApplyWindowPlacement();
        _hasShown = false;
        _uiReady = true;

        if (_startMinimized)
        {
            HideToTray();
        }
        else
        {
            ShowMainWindow();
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
            _store.Create(Loc.T("清透玻璃"), ProfileDocument.CreateTemplateJson("clear", "#12141ACC"));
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
        if (_exiting)
        {
            return;
        }

        _dispatcherQueue.TryEnqueue(UpdateEngineUi);
    }

    private void SetEngineConnecting()
    {
        EngineStateText.Text = Loc.T("正在连接…");
        EngineStateText.Foreground = GetBrush("WarningBrush");
        EngineStateDot.Fill = GetBrush("WarningBrush");
        EngineStateBadge.Background = GetBrush("WarningSoftBrush");
        EngineInfoText.Text = Loc.T("正在注入 XAML/TAP 或经典任务栏引擎…");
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
            ? Loc.Format("{0} · {1} 个任务栏", "{0} · {1} taskbar(s)", status.TypeLabel, status.TaskbarCount)
            : Loc.Translate(status.Message);
        ToolTipService.SetToolTip(EngineInfoText, status.Display);

        ReconnectButton.IsEnabled = true;
        RestoreDefaultButton.IsEnabled = status.Connected;

        if (status.Connected)
        {
            EngineStateText.Text = Loc.Format("已连接 · {0}", "Connected · {0}", status.TypeLabel);
            EngineStateText.Foreground = GetBrush("SuccessBrush");
            EngineStateDot.Fill = GetBrush("SuccessBrush");
            EngineStateBadge.Background = GetBrush("SuccessSoftBrush");
        }
        else
        {
            EngineStateText.Text = Loc.T("引擎未连接");
            EngineStateText.Foreground = GetBrush("DangerBrush");
            EngineStateDot.Fill = GetBrush("DangerBrush");
            EngineStateBadge.Background = GetBrush("DangerSoftBrush");
        }

        RefreshTray();
    }

    private static Brush GetBrush(string key) =>
        Application.Current.Resources[key] as Brush ?? new SolidColorBrush(Colors.Transparent);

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
                var created = _store.Create(Loc.T("清透玻璃"), ProfileDocument.CreateTemplateJson());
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

            ProfileCountText.Text = Loc.Format("{0} 个", "{0} profiles", _profiles.Count);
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

    private void ProfileList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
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
                _cursorAppearance.Apply(_runtimeProfile.CursorAppearance);
                _evaluator.Start();
                _evaluator.SetProfile(_runtimeProfile, force: true);

                if (systemChanged)
                {
                    ScheduleTaskbarReapply();
                }
            }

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
            _cursorAppearance.Apply(_runtimeProfile.CursorAppearance);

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

    private void AccentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Loc.IsApplying)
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

    private void AlphaSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var baseColor = ColorUtil.TryParse(ColorBox.Text, out var parsed)
            ? parsed
            : new RgbaColor(0, 0, 0, 0);

        var alpha = (byte)Math.Round(AlphaSlider.Value);
        var color = new RgbaColor(baseColor.R, baseColor.G, baseColor.B, alpha);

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

    private void BlurSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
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

    private async void PickColor_Click(object sender, RoutedEventArgs e)
    {
        var current = ColorUtil.TryParse(ColorBox.Text, out var parsed)
            ? parsed
            : new RgbaColor(0, 0, 0, 255);

        var picked = await PickColorAsync(current, includeAlpha: true);
        if (picked is null)
        {
            return;
        }

        var alpha = (byte)Math.Round(AlphaSlider.Value);
        var color = new RgbaColor(picked.Value.R, picked.Value.G, picked.Value.B, alpha);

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
        if (_loading || Loc.IsApplying)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void SystemAccentMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Loc.IsApplying)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void CursorAppearanceOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || Loc.IsApplying)
        {
            return;
        }

        UpdateControlStates();
        OnVisualChanged();
    }

    private void CursorOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Loc.IsApplying)
        {
            return;
        }

        OnVisualChanged();
    }

    private async void RestoreCursor_Click(object sender, RoutedEventArgs e)
    {
        var answer = await ConfirmAsync(
            Loc.T("恢复原始鼠标指针"),
            Loc.T("确定要恢复首次修改前保存的 Windows 鼠标指针设置吗？"));

        if (! answer)
        {
            return;
        }

        SetStatus(_cursorAppearance.RestoreOriginal()
            ? "鼠标指针设置已恢复"
            : "没有可恢复的原始鼠标指针设置");
    }

    private void PopulateCursorCombos()
    {
        var previousScheme = GetComboTag(CursorSchemeCombo, string.Empty);
        var previousSize = GetSelectedCursorSize();

        CursorSchemeCombo.Items.Clear();
        CursorSchemeCombo.Items.Add(new ComboBoxItem
        {
            Content = Loc.T("不修改方案"),
            Tag = string.Empty,
        });
        CursorSchemeCombo.Items.Add(new ComboBoxItem
        {
            Content = Loc.T("Windows 默认"),
            Tag = "system",
        });

        foreach (var scheme in _cursorAppearance.GetSchemeNames())
        {
            CursorSchemeCombo.Items.Add(new ComboBoxItem
            {
                Content = scheme,
                Tag = scheme,
            });
        }

        CursorSizeCombo.Items.Clear();
        CursorSizeCombo.Items.Add(new ComboBoxItem
        {
            Content = Loc.T("不修改大小"),
            Tag = "0",
        });

        for (var index = 1; index <= 15; index++)
        {
            CursorSizeCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{index} · {CursorAppearanceService.BaseSizeForSlider(index)} px",
                Tag = index.ToString(CultureInfo.InvariantCulture),
            });
        }

        SetComboTag(CursorSchemeCombo, previousScheme);
        SetComboTag(
            CursorSizeCombo,
            previousSize.ToString(CultureInfo.InvariantCulture));
    }

    private void SetCursorScheme(string scheme)
    {
        scheme = scheme?.Trim() ?? string.Empty;

        if (scheme.Length == 0
            || string.Equals(scheme, "system", StringComparison.OrdinalIgnoreCase))
        {
            SetComboTag(CursorSchemeCombo, scheme);
            return;
        }

        foreach (var item in CursorSchemeCombo.Items)
        {
            if (item is ComboBoxItem comboItem
                && string.Equals(comboItem.Tag as string, scheme, StringComparison.OrdinalIgnoreCase))
            {
                CursorSchemeCombo.SelectedItem = item;
                return;
            }
        }

        // Keep a scheme name that is not installed here, so editing other
        // values does not silently drop it from the profile.
        var missing = new ComboBoxItem
        {
            Content = $"{scheme} ({Loc.T("未安装")})",
            Tag = scheme,
        };

        CursorSchemeCombo.Items.Add(missing);
        CursorSchemeCombo.SelectedItem = missing;
    }

    private void SetCursorSize(int index)
    {
        SetComboTag(
            CursorSizeCombo,
            Math.Clamp(index, 0, 15).ToString(CultureInfo.InvariantCulture));
    }

    private int GetSelectedCursorSize() =>
        int.TryParse(
            GetComboTag(CursorSizeCombo, "0"),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var value)
            ? Math.Clamp(value, 0, 15)
            : 0;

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

    private async void PickSystemAccent_Click(object sender, RoutedEventArgs e)
    {
        var current = ColorUtil.TryParse(SystemAccentColorBox.Text, out var parsed)
            ? parsed
            : new RgbaColor(91, 140, 255, 255);

        var picked = await PickColorAsync(current, includeAlpha: false);
        if (picked is null)
        {
            return;
        }

        var color = new RgbaColor(picked.Value.R, picked.Value.G, picked.Value.B, 255);

        _loading = true;
        try
        {
            SystemAccentColorBox.Text = color.ToRgbHex();
            SystemAccentSwatch.Background = ColorUtil.ToBrush(color);
        }
        finally
        {
            _loading = false;
        }

        OnVisualChanged();
    }

    private async Task<RgbaColor?> PickColorAsync(RgbaColor current, bool includeAlpha)
    {
        var picker = new ColorPicker
        {
            IsAlphaEnabled = includeAlpha,
            IsAlphaSliderVisible = includeAlpha,
            IsAlphaTextInputVisible = includeAlpha,
            IsColorChannelTextInputVisible = true,
            IsColorSliderVisible = true,
            ColorSpectrumShape = ColorSpectrumShape.Box,
            Color = ColorUtil.ToColor(current),
        };

        var dialog = new ContentDialog
        {
            Title = includeAlpha ? Loc.T("选择任务栏颜色") : Loc.T("选择系统主题色"),
            Content = picker,
            PrimaryButtonText = Loc.T("确定"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        var color = picker.Color;
        return new RgbaColor(
            color.R,
            color.G,
            color.B,
            includeAlpha ? color.A : (byte)255);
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
            var color = new RgbaColor(parsed.R, parsed.G, parsed.B, alpha);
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

        var cursor = ProfileDocument.EnsureObject(_document, "cursor_appearance");
        cursor["enabled"] = CursorAppearanceCheck.IsChecked == true;
        cursor["scheme"] = GetComboTag(CursorSchemeCombo, string.Empty);
        cursor["size"] = GetSelectedCursorSize();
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
                color = new RgbaColor(0, 0, 0, 0);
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
                SystemAccentSwatch.Background = ColorUtil.ToBrush(new RgbaColor(30, 144, 255, 255));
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
                SystemAccentSwatch.Background = ColorUtil.ToBrush(new RgbaColor(30, 144, 255, 255));
            }

            var cursor = _document["cursor_appearance"] as JsonObject;
            CursorAppearanceCheck.IsChecked = ProfileDocument.GetBool(cursor, "enabled", false);
            SetCursorScheme(ProfileDocument.GetString(cursor, "scheme", string.Empty));
            SetCursorSize((int)Math.Clamp(
                Math.Round(ProfileDocument.GetDouble(cursor, "size", 0)),
                0,
                15));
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

        CursorAppearancePanel.IsEnabled = CursorAppearanceCheck.IsChecked == true;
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
        Loc.ApplyTo(EditorTabs);
        ScheduleLocalizationAfterLayout();

        if (_loading || _selected is null || _document is null)
        {
            return;
        }

        if (ReferenceEquals(EditorTabs.SelectedItem, AppearanceTab))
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
        else if (ReferenceEquals(EditorTabs.SelectedItem, JsonTab) && ! _jsonDirty)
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

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        if (! TryCommitCurrent())
        {
            return;
        }

        try
        {
            var created = _store.Create(Loc.T("新建配置档"));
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
            var created = _store.Duplicate(_selected, sourceName + Loc.T(" 副本"));
            ReloadProfiles(created.FileName);
            SetStatus($"已复制「{sourceName}」");
        }
        catch (Exception ex)
        {
            ShowError("复制配置档失败", ex);
        }
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var imported = _store.Import(
                file.Path,
                Path.GetFileNameWithoutExtension(file.Name));
            ReloadProfiles(imported.FileName);
            SetStatus($"已导入「{imported.Name}」");
        }
        catch (Exception ex)
        {
            ShowError("导入配置档失败", ex);
        }
    }

    private async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        if (_profiles.Count <= 1)
        {
            await ShowMessageAsync("Status Bar Theme", Loc.T("至少需要保留一个配置档。"));
            return;
        }

        var answer = await ConfirmAsync(
            Loc.T("删除配置档"),
            Loc.Format(
                "确定要删除「{0}」吗？\n\n文件会从配置档目录中移除，此操作不可撤销。",
                "Delete \"{0}\"?\n\nThe file will be removed from the profiles folder. This cannot be undone.",
                _selected.Name),
            Loc.T("删除"));

        if (! answer)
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

    private async void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        await ReconnectEngineAsync();
    }

    private async void RestoreDefault_Click(object sender, RoutedEventArgs e)
    {
        var answer = await ConfirmAsync(
            Loc.T("恢复系统默认任务栏"),
            Loc.T("确定要恢复 Windows 默认任务栏外观吗？\n\n当前配置档会保留，之后仍可再次应用。\n如果随配置档修改过鼠标指针，也会恢复首次修改前的设置。"));

        if (! answer)
        {
            return;
        }

        _runtimeProfile = null;
        _evaluator.Stop();
        _evaluator.SetProfile(null);
        _systemAppearance.RestoreOriginal();
        var cursorRestored = _cursorAppearance.RestoreOriginal();
        _engine.RestoreSystemDefault();

        SetStatus(cursorRestored
            ? "已恢复系统默认任务栏、Windows 外观和鼠标指针"
            : "已恢复系统默认任务栏和 Windows 外观");
        _tray?.ShowBalloon(
            "已恢复系统默认",
            cursorRestored ? "任务栏、Windows 外观和鼠标指针已恢复。" : "任务栏和 Windows 外观已恢复。");
    }

    private async void RestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        var answer = await ConfirmAsync(
            Loc.T("重启 Explorer"),
            Loc.T("重启 Explorer 会关闭所有文件资源管理器窗口，任务栏会短暂消失后恢复。\n\n") +
            Loc.T("重启后 Status Bar Theme 会自动重新连接任务栏引擎。继续吗？"),
            Loc.T("重启"));

        if (! answer)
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

    private void LoadLanguageUi()
    {
        _loadingLanguage = true;
        try
        {
            SetComboTag(LanguageCombo, Loc.ToTag(Loc.Mode));
        }
        finally
        {
            _loadingLanguage = false;
        }
    }

    private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLanguage || Loc.IsApplying)
        {
            return;
        }

        var tag = GetComboTag(LanguageCombo, "system");
        _settings.Language = tag;
        _settings.Save(AppPaths.SettingsFile);
        Loc.SetMode(Loc.Parse(tag));
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyLocalizationToAllTabs();
        ScheduleLocalizationAfterLayout();
    }

    private void TabContent_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizationToAllTabs();
        ScheduleLocalizationAfterLayout();
    }

    private void ScheduleLocalizationAfterLayout()
    {
        if (_localizationLayoutScheduled)
        {
            return;
        }

        _localizationLayoutScheduled = true;
        RootGrid.LayoutUpdated += OnRootGridLayoutUpdated;
    }

    private void OnRootGridLayoutUpdated(object? sender, object e)
    {
        RootGrid.LayoutUpdated -= OnRootGridLayoutUpdated;
        _localizationLayoutScheduled = false;
        ApplyLocalizationToAllTabs();
    }

    private void ApplyLocalizationToAllTabs()
    {
        Loc.ApplyTo(RootGrid);

        var tabs = new TabViewItem[]
        {
            ProfilesTab,
            ScheduleTab,
            SettingsTab,
            AppearanceTab,
            JsonTab,
        };

        foreach (var tab in tabs)
        {
            if (tab.Content is DependencyObject content)
            {
                Loc.ApplyTo(content);
            }
        }
    }

    private void OnLanguageChanged()
    {
        ApplyLocalizationToAllTabs();
        LoadLanguageUi();
        SetStatus(_lastStatusText);
        UpdateEngineUi();
        UpdateScheduleStatusText();
        ProfileCountText.Text = Loc.Format("{0} 个", "{0} profiles", _profiles.Count);
        foreach (var profile in _profiles)
        {
            profile.RefreshLocalization();
        }

        RefreshTray();
        UpdateControlStates();
    }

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
        if (_loadingSchedule || Loc.IsApplying)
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
                Loc.T("自动切换"),
                Loc.Format(
                    "已切换到{0}配置「{1}」",
                    "Switched to {0} profile \"{1}\"",
                    Loc.T(evaluation.IsDay ? "白天" : "夜间"),
                    profile.Name));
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
            error = Loc.T("白天开始时间格式错误，应为 HH:mm。");
            return false;
        }

        if (! TryParseTime(NightTimeBox.Text, out var nightTime))
        {
            error = Loc.T("夜间开始时间格式错误，应为 HH:mm。");
            return false;
        }

        if (! double.TryParse(
                LatitudeBox.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var latitude)
            || latitude is < -90 or > 90)
        {
            error = Loc.T("纬度无效，应为 -90 到 90 之间的数字。");
            return false;
        }

        if (! double.TryParse(
                LongitudeBox.Text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var longitude)
            || longitude is < -180 or > 180)
        {
            error = Loc.T("经度无效，应为 -180 到 180 之间的数字。");
            return false;
        }

        if (! int.TryParse(
                SunriseOffsetBox.Text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var sunriseOffset))
        {
            error = Loc.T("日出偏移必须是整数分钟。");
            return false;
        }

        if (! int.TryParse(
                SunsetOffsetBox.Text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var sunsetOffset))
        {
            error = Loc.T("日落偏移必须是整数分钟。");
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
            ScheduleStatusText.Text = Loc.T("自动切换已关闭。");
            return;
        }

        var evaluation = _scheduleEvaluation ?? ScheduleEvaluator.Evaluate(
            _settings.Schedule,
            DateTime.Now,
            TimeZoneInfo.Local);
        _scheduleEvaluation = evaluation;

        var builder = new StringBuilder();
        builder.Append(Loc.Format(
            "当前：{0} · ",
            "Current: {0} · ",
            Loc.T(evaluation.IsDay ? "白天" : "夜间")));
        builder.Append(GetProfileDisplayName(
            evaluation.IsDay
                ? _settings.Schedule.DayProfileFile
                : _settings.Schedule.NightProfileFile));

        if (evaluation.Sunrise.HasValue && evaluation.Sunset.HasValue)
        {
            builder.Append(Loc.Format(
                "\n日出 {0:HH:mm} / 日落 {1:HH:mm}",
                "\nSunrise {0:HH:mm} / Sunset {1:HH:mm}",
                evaluation.Sunrise.Value,
                evaluation.Sunset.Value));
        }

        if (evaluation.NextTransition.HasValue)
        {
            builder.Append(Loc.Format(
                "\n下次：{0} → {1} · ",
                "\nNext: {0} → {1} · ",
                FormatScheduleWhen(evaluation.NextTransition.Value),
                Loc.T(evaluation.NextIsDay ? "白天" : "夜间")));
            builder.Append(GetProfileDisplayName(
                evaluation.NextIsDay
                    ? _settings.Schedule.DayProfileFile
                    : _settings.Schedule.NightProfileFile));
        }

        if (evaluation.UsedFixedFallback)
        {
            builder.Append(Loc.T("\n当前为极昼/极夜或定位无效，已回退到固定时间。"));
        }

        if (_scheduleManualOverride)
        {
            builder.Append(Loc.T("\n当前是手动选择的配置档，计划将在下一个切换点接管。"));
        }

        ScheduleStatusText.Text = builder.ToString();
    }

    private string GetProfileDisplayName(string? file)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            return Loc.T("（未选择配置档）");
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
            return Loc.Format("今天 {0:HH:mm}", "Today {0:HH:mm}", time);
        }

        if (time.Date == today.AddDays(1))
        {
            return Loc.Format("明天 {0:HH:mm}", "Tomorrow {0:HH:mm}", time);
        }

        if (time.Date == today.AddDays(-1))
        {
            return Loc.Format("昨天 {0:HH:mm}", "Yesterday {0:HH:mm}", time);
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

    private void InitializeTray()
    {
        if (_tray is not null)
        {
            return;
        }

        _tray = new TrayIconService(RootGrid);

        _tray.OpenRequested += () => _dispatcherQueue.TryEnqueue(ShowMainWindow);
        _tray.ProfileSelected += file =>
            _dispatcherQueue.TryEnqueue(() =>
            {
                ApplyProfileByFileName(file, showWindowOnError: true);
                RefreshTray();
            });
        _tray.OpenProfilesFolderRequested += () =>
            _dispatcherQueue.TryEnqueue(() => OpenDirectory(AppPaths.ProfilesDirectory));
        _tray.ReconnectRequested += () =>
            _dispatcherQueue.TryEnqueue(async () => await ReconnectEngineAsync());
        _tray.RestoreDefaultRequested += () =>
            _dispatcherQueue.TryEnqueue(() => RestoreDefault_Click(this, new RoutedEventArgs()));
        _tray.ToggleScheduleRequested += () =>
            _dispatcherQueue.TryEnqueue(ToggleScheduleFromTray);
        _tray.ToggleAutostartRequested += () =>
            _dispatcherQueue.TryEnqueue(ToggleAutostartFromTray);
        _tray.ExitRequested += () =>
            _dispatcherQueue.TryEnqueue(ExitApplication);
    }

    private void InitializeHotkeys()
    {
        if (_hotkeys is not null || ! _settings.HotkeysEnabled)
        {
            return;
        }

        _hotkeys = new HotkeyService();
        _hotkeys.ProfileHotkeyPressed += index =>
            _dispatcherQueue.TryEnqueue(() => SelectProfileByIndex(index));
        _hotkeys.CycleHotkeyPressed += () =>
            _dispatcherQueue.TryEnqueue(CycleProfile);
        _hotkeys.RegistrationFailed += count =>
        {
            _dispatcherQueue.TryEnqueue(() =>
                SetStatus($"有 {count} 个全局快捷键注册失败，可能已被其它程序占用"));
        };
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

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (! _exiting && _settings.MinimizeToTray)
        {
            args.Cancel = true;
            HideToTray();

            if (! _firstHideHintShown)
            {
                _firstHideHintShown = true;
                _tray?.ShowBalloon(
                    "Status Bar Theme",
                    "已最小化到系统托盘。双击图标可重新打开，右键可切换配置档。");
            }

            return;
        }

        CleanupForExit();
    }

    private IntPtr WindowSubclassProc(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        UIntPtr uIdSubclass,
        IntPtr dwRefData)
    {
        if (msg == WmQueryEndSession)
        {
            // Let Windows log off / shut down instead of hiding to the tray.
            _exiting = true;
            return new IntPtr(1);
        }

        if (msg == WmSize && wParam == SizeMinimized
            && _uiReady && ! _exiting && ! _hidingToTray && _settings.MinimizeToTray)
        {
            _dispatcherQueue.TryEnqueue(HideToTray);
        }

        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    public void HideToTray()
    {
        if (_hidingToTray)
        {
            return;
        }

        _hidingToTray = true;
        try
        {
            _appWindow.IsShownInSwitchers = false;
            _appWindow.Hide();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to hide window to tray", ex);
        }
        finally
        {
            _hidingToTray = false;
        }
    }

    private void CleanupForExit()
    {
        if (_cleanupDone)
        {
            return;
        }

        _cleanupDone = true;
        Loc.LanguageChanged -= OnLanguageChanged;

        if (_windowSubclassProc is not null)
        {
            var handle = WindowNative.GetWindowHandle(this);
            if (handle != IntPtr.Zero)
            {
                RemoveWindowSubclass(handle, _windowSubclassProc, WindowSubclassId);
            }

            _windowSubclassProc = null;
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
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void ExitApplication()
    {
        if (! TryCommitCurrent())
        {
            return;
        }

        _exiting = true;
        CleanupForExit();
        Close();
        Application.Current.Exit();
    }

    public void ShowMainWindow()
    {
        if (_showingWindow)
        {
            return;
        }

        _showingWindow = true;
        try
        {
            _appWindow.IsShownInSwitchers = true;
            _appWindow.Show();

            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                if (presenter.State == OverlappedPresenterState.Minimized)
                {
                    presenter.Restore();
                }

                presenter.IsAlwaysOnTop = true;
                presenter.IsAlwaysOnTop = false;
            }

            var position = _appWindow.Position;
            if (! _hasShown || position.X < -10000 || position.Y < -10000)
            {
                _appWindow.Resize(_windowSize);
                _appWindow.Move(_windowPosition);
                _hasShown = true;
            }

            Activate();

            var handle = WindowNative.GetWindowHandle(this);
            if (handle != IntPtr.Zero)
            {
                SetForegroundWindow(handle);
            }
        }
        finally
        {
            _showingWindow = false;
        }
    }

    private void UpdateTitleBarTheme()
    {
        if (! AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        var isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        var background = isDark
            ? Color.FromArgb(255, 32, 32, 32)
            : Color.FromArgb(255, 243, 243, 243);
        var foreground = isDark
            ? Color.FromArgb(255, 255, 255, 255)
            : Color.FromArgb(255, 26, 26, 26);
        var inactiveForeground = isDark
            ? Color.FromArgb(255, 160, 160, 160)
            : Color.FromArgb(255, 96, 96, 96);
        var buttonHover = isDark
            ? Color.FromArgb(255, 50, 50, 50)
            : Color.FromArgb(255, 229, 229, 229);
        var buttonPressed = isDark
            ? Color.FromArgb(255, 62, 62, 62)
            : Color.FromArgb(255, 218, 218, 218);

        var titleBar = _appWindow.TitleBar;
        titleBar.BackgroundColor = background;
        titleBar.ForegroundColor = foreground;
        titleBar.InactiveBackgroundColor = background;
        titleBar.InactiveForegroundColor = inactiveForeground;
        titleBar.ButtonBackgroundColor = background;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonHoverBackgroundColor = buttonHover;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonPressedBackgroundColor = buttonPressed;
        titleBar.ButtonPressedForegroundColor = foreground;
        titleBar.ButtonInactiveBackgroundColor = background;
        titleBar.ButtonInactiveForegroundColor = inactiveForeground;
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (Math.Abs(sender.RasterizationScale - _lastScale) < 0.01)
        {
            return;
        }

        ApplyWindowPlacement();
        if (! _startMinimized && ! _exiting)
        {
            _hasShown = false;
            ShowMainWindow();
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

    private void SetStatus(string text)
    {
        _lastStatusText = text;
        StatusText.Text = $"{DateTime.Now:HH:mm:ss}  {Loc.Translate(text)}";
    }

    private void ShowError(string context, Exception ex)
    {
        Log.Error(context, ex);

        var message = Loc.Format(
            "{0}：\n\n{1}",
            "{0}:\n\n{1}",
            Loc.Translate(context),
            Loc.Translate(ex.Message));

        if (RootGrid.XamlRoot is null)
        {
            var handle = WindowNative.GetWindowHandle(this);
            MessageBoxW(handle, message, "Status Bar Theme", 0x00000010);
            return;
        }

        _ = ShowMessageAsync("Status Bar Theme", message);
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.Translate(title),
                Content = Loc.Translate(message),
                CloseButtonText = Loc.T("确定"),
                XamlRoot = RootGrid.XamlRoot,
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to show message dialog", ex);
        }
    }

    private async Task<bool> ConfirmAsync(
        string title,
        string message,
        string primaryButtonText = "确定")
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.Translate(title),
                Content = Loc.Translate(message),
                PrimaryButtonText = Loc.Translate(primaryButtonText),
                CloseButtonText = Loc.T("取消"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to show confirmation dialog", ex);
            return false;
        }
    }

    private delegate IntPtr SUBCLASSPROC(
        IntPtr hWnd,
        uint uMsg,
        IntPtr wParam,
        IntPtr lParam,
        UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(
        IntPtr hwnd,
        string text,
        string caption,
        uint type);
}

using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

/// <summary>
/// Fluent tray icon and its dynamically rebuilt profile menu.
/// The icon is hosted in the main window's visual tree so it has a XamlRoot,
/// but it is never visible as part of the window content.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _taskbarIcon;
    private readonly Icon _iconImage;
    private bool _disposed;

    public TrayIconService(Panel host)
    {
        _iconImage = LoadIcon();

        _taskbarIcon = new TaskbarIcon
        {
            Icon = _iconImage,
            ToolTipText = "Status Bar Theme",
            ContextMenuMode = ContextMenuMode.PopupMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(() => OpenRequested?.Invoke()),
            DoubleClickCommand = new RelayCommand(() => OpenRequested?.Invoke()),
            Width = 1,
            Height = 1,
            Opacity = 0,
            IsHitTestVisible = false,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Top,
        };

        host.Children.Add(_taskbarIcon);
        BuildMenu(Array.Empty<Profile>(), activeFile: null, DefaultStatus, false, false);
    }

    public event Action? OpenRequested;
    public event Action<string>? ProfileSelected;
    public event Action? OpenProfilesFolderRequested;
    public event Action? ReconnectRequested;
    public event Action? RestoreDefaultRequested;
    public event Action? ToggleScheduleRequested;
    public event Action? ToggleAutostartRequested;
    public event Action? ExitRequested;

    private static EngineStatus DefaultStatus => new(false, TaskbarType.Unknown, 0, Loc.T("尚未初始化"));

    public void Update(
        IReadOnlyList<Profile> profiles,
        string? activeFile,
        EngineStatus status,
        bool scheduleEnabled,
        bool launchAtStartup)
    {
        if (_disposed)
        {
            return;
        }

        BuildMenu(profiles, activeFile, status, scheduleEnabled, launchAtStartup);

        var active = profiles.FirstOrDefault(
            p => string.Equals(p.FileName, activeFile, StringComparison.OrdinalIgnoreCase));

        var tooltip = active is null
            ? "Status Bar Theme"
            : Loc.Format("Status Bar Theme - {0}", "Status Bar Theme - {0}", active.Name);

        _taskbarIcon.ToolTipText = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed)
        {
            return;
        }

        _taskbarIcon.ShowNotification(Loc.Translate(title), Loc.Translate(text), NotificationIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _taskbarIcon.Dispose();
        _iconImage.Dispose();
    }

    private static Icon LoadIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "StatusBarTheme.ico");
        if (File.Exists(path))
        {
            var size = GetSystemMetrics(SmCxSmIcon);
            if (size <= 0)
            {
                size = 16;
            }

            return new Icon(path, size, size);
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    private const int SmCxSmIcon = 49;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private void BuildMenu(
        IReadOnlyList<Profile> profiles,
        string? activeFile,
        EngineStatus status,
        bool scheduleEnabled,
        bool launchAtStartup)
    {
        var menu = new MenuFlyout();

        menu.Items.Add(new MenuFlyoutItem
        {
            Text = "Status Bar Theme",
            IsEnabled = false,
        });

        menu.Items.Add(new MenuFlyoutItem
        {
            Text = status.Connected
                ? Loc.Format("引擎已连接 · {0}", "Connected · {0}", status.TypeLabel)
                : Loc.T("引擎未连接"),
            IsEnabled = false,
        });

        var scheduleItem = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("按计划自动切换"),
            IsChecked = scheduleEnabled,
            Command = new RelayCommand(() => ToggleScheduleRequested?.Invoke()),
        };
        menu.Items.Add(scheduleItem);

        var autostartItem = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("开机自动启动"),
            IsChecked = launchAtStartup,
            Command = new RelayCommand(() => ToggleAutostartRequested?.Invoke()),
        };
        menu.Items.Add(autostartItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var openItem = new MenuFlyoutItem
        {
            Text = Loc.T("打开主窗口"),
            Icon = new SymbolIcon(Symbol.OpenPane),
            Command = new RelayCommand(() => OpenRequested?.Invoke()),
        };
        menu.Items.Add(openItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        menu.Items.Add(new MenuFlyoutItem
        {
            Text = Loc.T("配置档"),
            IsEnabled = false,
        });

        if (profiles.Count == 0)
        {
            menu.Items.Add(new MenuFlyoutItem
            {
                Text = Loc.T("（没有可用配置档）"),
                IsEnabled = false,
            });
        }
        else
        {
            foreach (var profile in profiles)
            {
                var fileName = profile.FileName;
                var item = new ToggleMenuFlyoutItem
                {
                    Text = profile.Name,
                    IsChecked = string.Equals(
                        fileName,
                        activeFile,
                        StringComparison.OrdinalIgnoreCase),
                    Command = new RelayCommand(() => ProfileSelected?.Invoke(fileName)),
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());

        var folderItem = new MenuFlyoutItem
        {
            Text = Loc.T("打开配置档文件夹"),
            Icon = new SymbolIcon(Symbol.Folder),
            Command = new RelayCommand(() => OpenProfilesFolderRequested?.Invoke()),
        };
        menu.Items.Add(folderItem);

        var reconnectItem = new MenuFlyoutItem
        {
            Text = Loc.T("重新连接任务栏引擎"),
            Icon = new SymbolIcon(Symbol.Refresh),
            Command = new RelayCommand(() => ReconnectRequested?.Invoke()),
        };
        menu.Items.Add(reconnectItem);

        var restoreItem = new MenuFlyoutItem
        {
            Text = Loc.T("恢复系统默认任务栏"),
            Icon = new SymbolIcon(Symbol.Undo),
            Command = new RelayCommand(() => RestoreDefaultRequested?.Invoke()),
        };
        menu.Items.Add(restoreItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var exitItem = new MenuFlyoutItem
        {
            Text = Loc.T("退出"),
            Icon = new SymbolIcon(Symbol.Cancel),
            Command = new RelayCommand(() => ExitRequested?.Invoke()),
        };
        menu.Items.Add(exitItem);

        _taskbarIcon.ContextFlyout = menu;
    }

    private sealed class RelayCommand : ICommand
    {
        private readonly Action _action;

        public RelayCommand(Action action)
        {
            _action = action;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _action();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

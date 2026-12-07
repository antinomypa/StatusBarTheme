using System.Drawing;
using System.Windows.Forms;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

/// <summary>
/// Tray icon and its profile menu. WinForms' NotifyIcon is still the least
/// fussy way to get a tray icon in a WPF application.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly IntPtr _iconHandle;
    private readonly Font _menuFont = new("Microsoft YaHei UI", 9f);
    private readonly Font _headerFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private ContextMenuStrip? _menu;
    private bool _disposed;

    public TrayIconService()
    {
        _icon = AppIcon.Create();
        _iconHandle = _icon.Handle;

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "Status Bar Theme",
            Visible = true,
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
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

    private static EngineStatus DefaultStatus => new(false, TaskbarType.Unknown, 0, "尚未初始化");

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
            : $"Status Bar Theme - {active.Name}";

        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed || ! _notifyIcon.Visible)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = text;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(2500);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu?.Dispose();
        _icon.Dispose();
        _menuFont.Dispose();
        _headerFont.Dispose();
        AppIcon.DestroyHandle(_iconHandle);
    }

    private void BuildMenu(
        IReadOnlyList<Profile> profiles,
        string? activeFile,
        EngineStatus status,
        bool scheduleEnabled,
        bool launchAtStartup)
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(23, 26, 35),
            ForeColor = Color.FromArgb(230, 233, 242),
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Font = _menuFont,
            Renderer = new ToolStripProfessionalRenderer(new DarkColorTable()),
        };

        menu.Items.Add(new ToolStripMenuItem("Status Bar Theme")
        {
            Enabled = false,
            Font = _headerFont,
            ForeColor = Color.FromArgb(230, 233, 242),
        });

        var engineItem = new ToolStripMenuItem(
            status.Connected
                ? $"引擎已连接 · {status.TypeLabel}"
                : "引擎未连接")
        {
            Enabled = false,
            ForeColor = status.Connected
                ? Color.FromArgb(67, 209, 124)
                : Color.FromArgb(255, 176, 80),
        };
        menu.Items.Add(engineItem);

        var scheduleItem = new ToolStripMenuItem("按计划自动切换")
        {
            Checked = scheduleEnabled,
            ForeColor = Color.FromArgb(230, 233, 242),
        };
        scheduleItem.Click += (_, _) => ToggleScheduleRequested?.Invoke();
        menu.Items.Add(scheduleItem);

        var autostartItem = new ToolStripMenuItem("开机自动启动")
        {
            Checked = launchAtStartup,
            ForeColor = Color.FromArgb(230, 233, 242),
        };
        autostartItem.Click += (_, _) => ToggleAutostartRequested?.Invoke();
        menu.Items.Add(autostartItem);

        menu.Items.Add(new ToolStripSeparator());

        var openItem = new ToolStripMenuItem("打开主窗口");
        openItem.Click += (_, _) => OpenRequested?.Invoke();
        menu.Items.Add(openItem);

        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("配置档")
        {
            Enabled = false,
            ForeColor = Color.FromArgb(154, 163, 181),
        });

        if (profiles.Count == 0)
        {
            menu.Items.Add(new ToolStripMenuItem("（没有可用配置档）") { Enabled = false });
        }
        else
        {
            foreach (var profile in profiles)
            {
                var item = new ToolStripMenuItem(profile.Name)
                {
                    Checked = string.Equals(
                        profile.FileName,
                        activeFile,
                        StringComparison.OrdinalIgnoreCase),
                    ToolTipText = profile.Summary,
                    ForeColor = Color.FromArgb(230, 233, 242),
                };

                var fileName = profile.FileName;
                item.Click += (_, _) => ProfileSelected?.Invoke(fileName);
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new ToolStripSeparator());

        var profilesFolder = new ToolStripMenuItem("打开配置档文件夹");
        profilesFolder.Click += (_, _) => OpenProfilesFolderRequested?.Invoke();
        menu.Items.Add(profilesFolder);

        var reconnect = new ToolStripMenuItem("重新连接任务栏引擎");
        reconnect.Click += (_, _) => ReconnectRequested?.Invoke();
        menu.Items.Add(reconnect);

        var restore = new ToolStripMenuItem("恢复系统默认任务栏");
        restore.Click += (_, _) => RestoreDefaultRequested?.Invoke();
        menu.Items.Add(restore);

        menu.Items.Add(new ToolStripSeparator());

        var exit = new ToolStripMenuItem("退出");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(exit);

        var previous = _menu;
        _menu = menu;
        _notifyIcon.ContextMenuStrip = menu;
        DisposeMenuLater(previous);
    }

    private static void DisposeMenuLater(ContextMenuStrip? menu)
    {
        if (menu is null)
        {
            return;
        }

        var timer = new System.Windows.Forms.Timer { Interval = 750 };
        timer.Tick += (_, _) =>
        {
            // Never pull the rug out from under an open context menu.
            if (menu.Visible)
            {
                return;
            }

            timer.Stop();
            timer.Dispose();
            menu.Dispose();
        };
        timer.Start();
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        private static readonly Color Background = Color.FromArgb(23, 26, 35);
        private static readonly Color Hover = Color.FromArgb(45, 52, 70);
        private static readonly Color Border = Color.FromArgb(42, 48, 64);

        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color CheckBackground => Background;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Background;
    }
}

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace StatusBarTheme.Services;

public enum AppLanguage
{
    System,
    Chinese,
    English,
}

/// <summary>
/// Lightweight runtime localization. XAML is translated by walking the visual
/// tree, while code-created messages go through Translate/Format. This keeps
/// the language switch instant, without recreating the window.
/// </summary>
public static class Loc
{
    public static AppLanguage Mode { get; private set; } = AppLanguage.System;
    public static string CurrentLanguage { get; private set; } = "zh-CN";
    public static bool IsEnglish => CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    public static event Action? LanguageChanged;

    private static int _applyDepth;

    public static bool IsApplying => _applyDepth > 0;

    private static readonly ConditionalWeakTable<DependencyObject, LocalizationState> States = new();

    private static readonly Dictionary<string, string> ZhToEn = new(StringComparer.Ordinal)
    {
        // Tabs, headers, common labels
        ["配置"] = "Profiles",
        ["计划"] = "Schedule",
        ["设置"] = "Settings",
        ["配置档"] = "Profiles",
        ["配置档列表"] = "Profile list",
        ["外观"] = "Appearance",
        ["任务栏外观"] = "Taskbar appearance",
        ["动态模式"] = "Dynamic modes",
        ["Windows 系统外观"] = "Windows appearance",
        ["应用设置"] = "Application settings",
        ["界面语言"] = "Interface language",
        ["跟随系统"] = "Follow system",
        ["中文"] = "Chinese",
        ["English"] = "English",
        ["启动"] = "Startup",
        ["快捷键"] = "Hotkeys",
        ["通知"] = "Notifications",
        ["就绪"] = "Ready",
        ["引擎："] = "Engine:",
        ["尚未连接"] = "Not connected",
        ["正在连接…"] = "Connecting…",
        ["独立任务栏主题引擎 · 多配置档"] = "Standalone taskbar theme engine · Multiple profiles",

        // Profiles
        ["0 个"] = "0 profiles",
        ["新建"] = "New",
        ["复制"] = "Duplicate",
        ["导入"] = "Import",
        ["删除"] = "Delete",
        ["保存"] = "Save",
        ["保存并应用"] = "Save and apply",
        ["应用"] = "Apply",
        ["从文件重新载入"] = "Reload from file",
        ["配置档名称"] = "Profile name",
        ["配置档目录"] = "Profiles folder",
        ["数据目录"] = "Data folder",
        ["当前"] = "Active",
        ["普通"] = "Normal",
        ["不透明"] = "Opaque",
        ["透明"] = "Transparent",
        ["模糊"] = "Blur",
        ["亚克力"] = "Acrylic",
        ["普通（关闭效果）"] = "Normal (effects off)",
        ["样式"] = "Style",
        ["颜色（#RRGGBBAA）"] = "Color (#RRGGBBAA)",
        ["不透明度"] = "Opacity",
        ["模糊半径"] = "Blur radius",
        ["显示任务栏分隔线"] = "Show taskbar divider",
        ["显示桌面预览按钮（Windows 10）"] = "Show desktop peek button (Windows 10)",
        ["有可见窗口"] = "Visible window",
        ["窗口最大化"] = "Maximized window",
        ["开始菜单打开"] = "Start menu open",
        ["搜索打开（暂未实现）"] = "Search open (not implemented)",
        ["任务视图（暂未实现）"] = "Task view (not implemented)",
        ["节电模式"] = "Battery saver",
        ["将当前外观同步到所有模式"] = "Sync current appearance to all modes",
        ["这些值对应配置档中的 desktop_appearance。保存或切换配置档后会立即应用到任务栏。"] =
            "These values map to desktop_appearance. Saving or switching profiles applies them to the taskbar immediately.",
        ["启用后，对应的动态模式会使用独立的 appearance。首次启用时会复制当前桌面外观，之后可以到 JSON 页细调。"] =
            "Enabled modes use their own appearance. They start as a copy of the desktop appearance; fine-tune them in the JSON tab.",
        ["当前 demo 暂未接入 ShellViewCoordinator；配置字段会保留。"] =
            "ShellViewCoordinator is not wired up in this demo; the fields are preserved.",
        ["随配置档修改 Windows 系统外观"] = "Modify Windows appearance with profile",
        ["应用深色/浅色模式"] = "Apps light/dark mode",
        ["系统/任务栏深色/浅色模式"] = "System/taskbar light/dark mode",
        ["系统主题色"] = "System accent color",
        ["在任务栏/开始菜单显示主题色"] = "Show accent color on taskbar/Start",
        ["自定义系统主题色（#RRGGBB）"] = "Custom system accent (#RRGGBB)",
        ["自定义颜色"] = "Custom color",
        ["跟随任务栏颜色"] = "Follow taskbar color",
        ["不修改"] = "Unchanged",
        ["深色"] = "Dark",
        ["浅色"] = "Light",
        ["白天"] = "Day",
        ["夜间"] = "Night",
        ["重启 Explorer 应用系统外观"] = "Restart Explorer to apply appearance",
        ["会关闭文件资源管理器窗口；任务栏会短暂消失后恢复。"] =
            "Closes File Explorer windows; the taskbar briefly disappears and returns.",
        ["可选：随配置档切换 Windows 的深色/浅色模式、系统主题色和主题色着色。写入当前用户设置，不需要管理员权限；部分效果需要重启 Explorer 才能完全生效。"] =
            "Optional: switch Windows light/dark mode, system accent, and accent prevalence with the profile. Writes current-user settings; no admin rights required. Some effects need an Explorer restart.",

        // Mouse pointer
        ["鼠标指针"] = "Mouse pointer",
        ["可选：随配置档切换 Windows 鼠标指针方案和大小。方案来自当前用户已安装的指针方案，不同设备上可能不同；不需要管理员权限。"] =
            "Optional: switch the Windows mouse pointer scheme and size with the profile. Schemes come from the current user's installed pointer sets and may differ across devices; no admin rights required.",
        ["随配置档修改 Windows 鼠标指针"] = "Modify Windows mouse pointer with profile",
        ["指针方案"] = "Pointer scheme",
        ["指针大小"] = "Pointer size",
        ["不修改方案"] = "Unchanged scheme",
        ["不修改大小"] = "Unchanged size",
        ["Windows 默认"] = "Windows Default",
        ["未安装"] = "not installed",
        ["恢复原始鼠标指针"] = "Restore original pointer",
        ["恢复首次修改前保存的 Windows 鼠标指针设置。"] =
            "Restore the pointer settings saved before the first change.",
        ["确定要恢复首次修改前保存的 Windows 鼠标指针设置吗？"] =
            "Restore the Windows mouse pointer settings saved before the first change?",
        ["鼠标指针设置已恢复"] = "Pointer settings restored",
        ["没有可恢复的原始鼠标指针设置"] = "No original pointer settings to restore",
        ["已恢复系统默认任务栏、Windows 外观和鼠标指针"] =
            "Restored the default taskbar, Windows appearance, and mouse pointer",
        ["任务栏、Windows 外观和鼠标指针已恢复。"] =
            "Taskbar, Windows appearance, and mouse pointer restored.",
        ["直接编辑完整的 TranslucentTB 配置。保存或应用前会校验 JSON；注释和尾随逗号允许存在。"] =
            "Edit the full TranslucentTB config. JSON is validated before saving/applying; comments and trailing commas are allowed.",

        // Schedule
        ["自动切换配置档"] = "Automatic profile switching",
        ["按固定时间或当地日出/日落自动切换白天/夜间配置档。日出日落使用 NOAA 算法，根据系统时区和经纬度计算。"] =
            "Switch day/night profiles by fixed time or local sunrise/sunset. Sunrise/sunset uses the NOAA algorithm with the system time zone and latitude/longitude.",
        ["启用自动切换"] = "Enable automatic switching",
        ["切换方式"] = "Switch method",
        ["日出日落（本地白天黑夜）"] = "Sunrise/sunset (local day/night)",
        ["固定时间"] = "Fixed time",
        ["白天配置档"] = "Day profile",
        ["夜间配置档"] = "Night profile",
        ["白天开始时间（HH:mm）"] = "Day starts (HH:mm)",
        ["夜间开始时间（HH:mm）"] = "Night starts (HH:mm)",
        ["纬度"] = "Latitude",
        ["经度"] = "Longitude",
        ["日出偏移（分钟，可为负数）"] = "Sunrise offset (minutes, may be negative)",
        ["日落偏移（分钟，可为负数）"] = "Sunset offset (minutes, may be negative)",
        ["使用系统定位"] = "Use system location",
        ["刷新预览"] = "Refresh preview",
        ["立即应用白天配置"] = "Apply day profile now",
        ["立即应用夜间配置"] = "Apply night profile now",
        ["自动切换未启用"] = "Automatic switching is off",
        ["提示：经纬度应填写你所在位置；如果定位不可用，可以手动输入。极昼/极夜地区会自动回退到固定时间。"] =
            "Enter your location; if location is unavailable, enter latitude/longitude manually. Polar day/night falls back to fixed time.",

        // Settings
        ["界面和启动行为在这里调整。语言切换会立即生效。"] =
            "Configure the interface and startup behavior. Language changes apply immediately.",
        ["默认跟随当前 Windows 显示语言；无法识别时使用英文。"] =
            "Defaults to the current Windows display language; falls back to English.",
        ["登录 Windows 后自动启动（最小化到托盘）"] = "Launch at sign-in (minimize to tray)",
        ["启动时应用当前配置档"] = "Apply active profile on startup",
        ["启用全局快捷键 Ctrl+Alt+1…9"] = "Enable hotkeys Ctrl+Alt+1…9",
        ["Ctrl+Alt+1…9 应用第 N 个配置档；Ctrl+Alt+Shift+R 循环下一个。"] =
            "Ctrl+Alt+1…9 applies the Nth profile; Ctrl+Alt+Shift+R cycles to the next.",
        ["切换配置档时显示右下角通知"] = "Show a notification when switching profiles",

        // Tooltips / dialog labels
        ["确定"] = "OK",
        ["取消"] = "Cancel",
        ["选择"] = "Choose",
        ["选择任务栏颜色"] = "Choose taskbar color",
        ["选择系统主题色"] = "Choose system accent",
        ["删除配置档"] = "Delete profile",
        ["恢复系统默认"] = "Restore system default",
        ["恢复系统默认任务栏"] = "Restore default taskbar",
        ["重新连接"] = "Reconnect",
        ["重新连接任务栏引擎"] = "Reconnect taskbar engine",
        ["打开主窗口"] = "Open main window",
        ["打开配置档文件夹"] = "Open profiles folder",
        ["按计划自动切换"] = "Automatic switching",
        ["开机自动启动"] = "Launch at startup",
        ["退出"] = "Exit",
        ["重启 Explorer"] = "Restart Explorer",
        ["重启"] = "Restart",
        ["自动切换"] = "Automatic switching",
        ["已切换配置档"] = "Profile switched",
        ["检测到 TranslucentTB"] = "TranslucentTB detected",

        // Profile model
        ["已创建新的配置档"] = "Created a new profile",
        ["新建配置档"] = "New profile",
        ["清透玻璃"] = "Clear glass",
        ["配置档已删除"] = "Profile deleted",
        ["（没有可用配置档）"] = "(No profiles available)",
        ["（未选择配置档）"] = "(No profile selected)",
        [" 副本"] = " copy",

        // Status / errors
        ["保存配置档失败"] = "Failed to save profile",
        ["创建配置档失败"] = "Failed to create profile",
        ["导入配置档失败"] = "Failed to import profile",
        ["复制配置档失败"] = "Failed to duplicate profile",
        ["删除配置档失败"] = "Failed to delete profile",
        ["应用配置档失败"] = "Failed to apply profile",
        ["重新载入配置档失败"] = "Failed to reload profile",
        ["设置开机自启动失败"] = "Failed to set startup",
        ["配置档名称不能为空。"] = "Profile name cannot be empty.",
        ["配置文件的根节点必须是一个 JSON 对象。"] = "The profile root must be a JSON object.",
        ["JSON 格式错误，无法切换到外观编辑"] = "Invalid JSON; cannot switch to appearance editing",
        ["JSON 已修改，保存或应用后生效"] = "JSON changed; save or apply to take effect",
        ["颜色格式无效，请使用 #RRGGBBAA（例如 #24273AFF）"] =
            "Invalid color; use #RRGGBBAA (for example #24273AFF)",
        ["系统主题色格式无效，请使用 #RRGGBB"] = "Invalid system accent; use #RRGGBB",
        ["纬度无效，应为 -90 到 90 之间的数字。"] = "Latitude must be between -90 and 90.",
        ["经度无效，应为 -180 到 180 之间的数字。"] = "Longitude must be between -180 and 180.",
        ["白天开始时间格式错误，应为 HH:mm。"] = "Day start time must be HH:mm.",
        ["夜间开始时间格式错误，应为 HH:mm。"] = "Night start time must be HH:mm.",
        ["日出偏移必须是整数分钟。"] = "Sunrise offset must be an integer number of minutes.",
        ["日落偏移必须是整数分钟。"] = "Sunset offset must be an integer number of minutes.",
        ["尚未选择白天配置档。"] = "No day profile selected.",
        ["尚未选择夜间配置档。"] = "No night profile selected.",
        ["计划未选择当前时段的配置档。"] = "The schedule has no profile for the current period.",
        ["尚未初始化"] = "Not initialized",
        ["未知"] = "Unknown",
        ["引擎未连接"] = "Engine not connected",
        ["混合 / WCA"] = "Mixed / WCA",
        ["经典 / WCA"] = "Classic / WCA",
        ["XAML 任务栏引擎已连接"] = "XAML taskbar engine connected",
        ["经典任务栏引擎已连接"] = "Classic taskbar engine connected",
        ["未找到任务栏窗口"] = "No taskbar window found",
        ["未找到 native\\ExplorerTAP.dll。请重新构建或从仓库的 native 目录复制该文件。"] =
            "native\\ExplorerTAP.dll was not found. Rebuild or copy it from the repository's native folder.",
        ["请尝试重启 Explorer 后点击“重新连接”。"] = "Restart Explorer, then click \"Reconnect\".",
        ["无法确定当前可执行文件路径。"] = "Could not determine the current executable path.",
        ["系统定位权限不可用，请手动输入经纬度。"] = "Location permission unavailable; enter latitude/longitude manually.",
        ["定位失败，请手动输入经纬度。"] = "Location failed; enter latitude/longitude manually.",
        ["已使用系统定位更新经纬度。"] = "Updated latitude/longitude from system location.",
        ["正在获取系统定位…"] = "Getting system location…",
        ["正在重启 Explorer…"] = "Restarting Explorer…",
        ["正在注入 XAML/TAP 或经典任务栏引擎…"] = "Connecting XAML/TAP or classic taskbar engine…",
        ["已启用全局快捷键"] = "Global hotkeys enabled",
        ["已停用全局快捷键"] = "Global hotkeys disabled",
        ["已开启开机自启动"] = "Launch at startup enabled",
        ["已关闭开机自启动"] = "Launch at startup disabled",
        ["已开启切换通知"] = "Switch notifications enabled",
        ["已关闭切换通知"] = "Switch notifications disabled",
        ["已关闭启动时自动应用"] = "Apply on startup disabled",
        ["启动时将自动应用当前配置档"] = "The active profile will be applied on startup",
        ["已启用按计划自动切换"] = "Automatic switching enabled",
        ["已关闭按计划自动切换"] = "Automatic switching disabled",
        ["已把当前桌面外观同步到所有动态模式"] = "Synced desktop appearance to all dynamic modes",
        ["已恢复系统默认"] = "Restored system default",
        ["已恢复系统默认任务栏和 Windows 外观"] = "Restored default taskbar and Windows appearance",
        ["任务栏和 Windows 外观已恢复。"] = "Taskbar and Windows appearance restored.",
        ["有未保存的更改"] = "Unsaved changes",
        ["已从文件重新载入"] = "Reloaded from file",
        ["已最小化到系统托盘。双击图标可重新打开，右键可切换配置档。"] =
            "Minimized to the system tray. Double-click the icon to reopen; right-click to switch profiles.",
        ["建议退出 TranslucentTB，避免两个程序争抢任务栏背景。"] =
            "Exit TranslucentTB to avoid both apps changing the taskbar.",
        ["提示：检测到 TranslucentTB 正在运行，建议退出它以避免两者同时修改任务栏。"] =
            "TranslucentTB is running; exit it to avoid both apps changing the taskbar.",
        ["至少需要保留一个配置档。"] = "At least one profile must remain.",
        ["重启 Explorer 会关闭所有文件资源管理器窗口，任务栏会短暂消失后恢复。\n\n"] =
            "Restarting Explorer closes all File Explorer windows; the taskbar briefly disappears and returns.\n\n",
        ["重启后 Status Bar Theme 会自动重新连接任务栏引擎。继续吗？"] =
            "Status Bar Theme will reconnect the taskbar engine afterwards. Continue?",
        ["确定要恢复 Windows 默认任务栏外观吗？\n\n当前配置档会保留，之后仍可再次应用。\n如果随配置档修改过鼠标指针，也会恢复首次修改前的设置。"] =
            "Restore the default Windows taskbar appearance?\n\nThe current profile is kept and can be applied again later.\nIf the profile changed the mouse pointer, the original pointer settings are restored too.",
        ["自动切换已关闭。"] = "Automatic switching is off.",
    };

    private static readonly Dictionary<string, string> EnToZh = BuildReverse();

    private static Dictionary<string, string> BuildReverse()
    {
        var reverse = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in ZhToEn)
        {
            if (!reverse.ContainsKey(pair.Value))
            {
                reverse[pair.Value] = pair.Key;
            }
        }

        return reverse;
    }

    private static readonly (Regex Pattern, string Replacement)[] DynamicPatterns =
    {
        (new Regex(@"^已应用「(.+)」到任务栏和 Windows 外观$"), "Applied \"$1\" to the taskbar and Windows appearance"),
        (new Regex(@"^已应用「(.+)」到任务栏$"), "Applied \"$1\" to the taskbar"),
        (new Regex(@"^已应用「(.+)」的 Windows 外观，任务栏引擎尚未连接$"), "Applied \"$1\" Windows appearance; taskbar engine is not connected"),
        (new Regex(@"^已选择「(.+)」，等待任务栏引擎连接$"), "Selected \"$1\"; waiting for the taskbar engine"),
        (new Regex(@"^已载入「(.+)」$"), "Loaded \"$1\""),
        (new Regex(@"^已保存「(.+)」$"), "Saved \"$1\""),
        (new Regex(@"^已复制「(.+)」$"), "Copied \"$1\""),
        (new Regex(@"^已导入「(.+)」$"), "Imported \"$1\""),
        (new Regex(@"^有 (\d+) 个全局快捷键注册失败，可能已被其它程序占用$"), "$1 global hotkey(s) failed to register; they may be in use by another app"),
        (new Regex(@"^任务栏引擎初始化失败：(.+)$"), "Taskbar engine initialization failed: $1"),
        (new Regex(@"^重新连接失败：(.+)$"), "Reconnect failed: $1"),
        (new Regex(@"^计划引用的配置档不存在：(.+)$"), "Scheduled profile does not exist: $1"),
        (new Regex(@"^任务栏引擎：(.+) · (\d+) 个任务栏$"), "Taskbar engine: $1 · $2 taskbar(s)"),
        (new Regex(@"^任务栏引擎未连接：(.+)$"), "Taskbar engine not connected: $1"),
        (new Regex(@"^TAP 注入失败 \(0x([0-9A-Fa-f]+)\)。$"), "TAP injection failed (0x$1)."),
        (new Regex(@"^TAP 注入失败 \(0x([0-9A-Fa-f]+)\)。请尝试重启 Explorer 后点击“重新连接”。$"),
            "TAP injection failed (0x$1). Restart Explorer, then click \"Reconnect\"."),
        (new Regex(@"^今天 (.+)$"), "Today $1"),
        (new Regex(@"^明天 (.+)$"), "Tomorrow $1"),
        (new Regex(@"^昨天 (.+)$"), "Yesterday $1"),
        (new Regex(@"^(\d+) 个$"), "$1 profiles"),
        (new Regex(@"^(\d+) / 255 \((\d+)%\)$"), "$1 / 255 ($2%)"),
        (new Regex(@"^(.+) · (\d+) 个任务栏$"), "$1 · $2 taskbar(s)"),
    };

    static Loc()
    {
        // Nothing to build eagerly; the table is intentionally small and static.
    }

    public static void Initialize(string? setting)
    {
        Mode = Parse(setting);
        CurrentLanguage = Resolve(Mode);
    }

    public static AppLanguage Parse(string? setting) => setting?.ToLowerInvariant() switch
    {
        "zh" => AppLanguage.Chinese,
        "en" => AppLanguage.English,
        _ => AppLanguage.System,
    };

    public static string ToTag(AppLanguage mode) => mode switch
    {
        AppLanguage.Chinese => "zh",
        AppLanguage.English => "en",
        _ => "system",
    };

    public static void SetMode(AppLanguage mode)
    {
        if (Mode == mode)
        {
            return;
        }

        Mode = mode;
        CurrentLanguage = Resolve(mode);
        LanguageChanged?.Invoke();
    }

    private static string Resolve(AppLanguage mode)
    {
        if (mode == AppLanguage.Chinese)
        {
            return "zh-CN";
        }

        if (mode == AppLanguage.English)
        {
            return "en-US";
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
            .Equals("zh", StringComparison.OrdinalIgnoreCase)
            ? "zh-CN"
            : "en-US";
    }

    public static string T(string zh) => Translate(zh);

    public static string T(string zh, string en) => IsEnglish ? en : zh;

    public static string Format(string zh, string en, params object[] args) =>
        string.Format(IsEnglish ? en : zh, args);

    public static string Translate(string text)
    {
        if (string.IsNullOrEmpty(text) || ! IsEnglish)
        {
            return text;
        }

        if (ZhToEn.TryGetValue(text, out var exact))
        {
            return exact;
        }

        foreach (var (pattern, replacement) in DynamicPatterns)
        {
            if (pattern.IsMatch(text))
            {
                return pattern.Replace(text, replacement);
            }
        }

        return text;
    }

    /// <summary>
    /// Walks the visual tree and translates static XAML text. Bound properties
    /// are skipped so data templates such as the profile list keep working.
    /// </summary>
    public static void ApplyTo(DependencyObject root)
    {
        _applyDepth++;
        try
        {
            ApplyCore(root);
        }
        finally
        {
            _applyDepth--;
        }
    }

    private static void ApplyCore(DependencyObject root)
    {
        if (root is FrameworkElement element)
        {
            ApplyElement(element);
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            ApplyCore(VisualTreeHelper.GetChild(root, index));
        }
    }

    private static void ApplyElement(FrameworkElement element)
    {
        if (element.Tag is string tag && tag == "LocSkip")
        {
            return;
        }

        var state = States.GetOrCreateValue(element);

        if (element is TextBlock textBlock
            && textBlock.GetBindingExpression(TextBlock.TextProperty) is null)
        {
            state.Text ??= textBlock.Text;
            textBlock.Text = TranslateOriginal(state.Text);
        }
        else if (element is TabViewItem tab
                 && tab.GetBindingExpression(TabViewItem.HeaderProperty) is null
                 && tab.Header is string header)
        {
            state.Header ??= header;
            tab.Header = TranslateOriginal(state.Header);
        }
        else if (element is Button button
                 && button.GetBindingExpression(ContentControl.ContentProperty) is null
                 && button.Content is string buttonText)
        {
            state.Content ??= buttonText;
            button.Content = TranslateOriginal(state.Content);
        }
        else if (element is CheckBox checkBox
                 && checkBox.GetBindingExpression(ContentControl.ContentProperty) is null
                 && checkBox.Content is string checkText)
        {
            state.Content ??= checkText;
            checkBox.Content = TranslateOriginal(state.Content);
        }
        else if (element is ComboBoxItem comboItem
                 && comboItem.GetBindingExpression(ContentControl.ContentProperty) is null
                 && comboItem.Content is string itemText)
        {
            state.Content ??= itemText;
            comboItem.Content = TranslateOriginal(state.Content);
        }
        else if (element is TextBox textBox)
        {
            state.Placeholder ??= textBox.PlaceholderText;
            textBox.PlaceholderText = TranslateOriginal(state.Placeholder);
        }

        if (ToolTipService.GetToolTip(element) is string toolTip)
        {
            state.ToolTip ??= toolTip;
            ToolTipService.SetToolTip(element, TranslateOriginal(state.ToolTip));
        }

        if (element is ComboBox combo)
        {
            foreach (var item in combo.Items)
            {
                if (item is ComboBoxItem itemCombo
                    && itemCombo.GetBindingExpression(ContentControl.ContentProperty) is null
                    && itemCombo.Content is string comboText)
                {
                    var itemState = States.GetOrCreateValue(itemCombo);
                    itemState.Content ??= comboText;
                    itemCombo.Content = TranslateOriginal(itemState.Content);
                }
            }

            if (combo.SelectedItem is ComboBoxItem && combo.SelectedIndex >= 0)
            {
                // The selection box caches its text; reset the selection so it
                // picks up the translated ComboBoxItem content.
                var selectedIndex = combo.SelectedIndex;
                combo.SelectedIndex = -1;
                combo.SelectedIndex = selectedIndex;
            }
        }
    }

    private static string TranslateOriginal(string? original)
    {
        if (string.IsNullOrEmpty(original))
        {
            return string.Empty;
        }

        if (IsEnglish)
        {
            return ZhToEn.TryGetValue(original, out var english) ? english : original;
        }

        return EnToZh.TryGetValue(original, out var chinese) ? chinese : original;
    }

    private sealed class LocalizationState
    {
        public string? Text;
        public string? Content;
        public string? Header;
        public string? Placeholder;
        public string? ToolTip;
    }
}

using System.Text.Json.Nodes;
using StatusBarTheme.Services;

namespace StatusBarTheme.Models;

public enum AccentStyle
{
    Normal,
    Opaque,
    Clear,
    Blur,
    Acrylic,
}

public enum ThemeMode
{
    Unchanged,
    Dark,
    Light,
}

public sealed class SystemAppearanceSettings
{
    public bool Enabled { get; init; }
    public ThemeMode AppsTheme { get; init; } = ThemeMode.Unchanged;
    public ThemeMode SystemTheme { get; init; } = ThemeMode.Unchanged;
    public string AccentColor { get; init; } = "unchanged";
    public bool? ColorPrevalence { get; init; }

    public static SystemAppearanceSettings FromJson(JsonObject? obj)
    {
        if (obj is null)
        {
            return new SystemAppearanceSettings();
        }

        bool? prevalence = null;
        if (obj["color_prevalence"] is JsonValue)
        {
            try
            {
                prevalence = obj["color_prevalence"]!.GetValue<bool>();
            }
            catch
            {
                prevalence = null;
            }
        }

        return new SystemAppearanceSettings
        {
            Enabled = ProfileDocument.GetBool(obj, "enabled", false),
            AppsTheme = ParseTheme(ProfileDocument.GetString(obj, "apps_theme", "unchanged")),
            SystemTheme = ParseTheme(ProfileDocument.GetString(obj, "system_theme", "unchanged")),
            AccentColor = ProfileDocument.GetString(obj, "accent_color", "unchanged"),
            ColorPrevalence = prevalence,
        };
    }

    public static ThemeMode ParseTheme(string value) => value.ToLowerInvariant() switch
    {
        "dark" => ThemeMode.Dark,
        "light" => ThemeMode.Light,
        _ => ThemeMode.Unchanged,
    };
}

/// <summary>
/// Optional Windows mouse pointer settings carried by a profile:
/// an installed cursor scheme name (or "system" for the Windows default)
/// and the pointer size slider index (0 = leave unchanged, 1..15).
/// </summary>
public sealed record CursorSettings
{
    public bool Enabled { get; init; }

    /// <summary>Scheme name as stored in HKCU\Control Panel\Cursors\Schemes; empty = unchanged, "system" = Windows default.</summary>
    public string Scheme { get; init; } = string.Empty;

    /// <summary>Pointer size slider index copied from Windows accessibility settings; 0 = unchanged.</summary>
    public int Size { get; init; }

    public static CursorSettings FromJson(JsonObject? obj)
    {
        if (obj is null)
        {
            return new CursorSettings();
        }

        return new CursorSettings
        {
            Enabled = ProfileDocument.GetBool(obj, "enabled", false),
            Scheme = ProfileDocument.GetString(obj, "scheme", string.Empty).Trim(),
            Size = (int)Math.Clamp(
                Math.Round(ProfileDocument.GetDouble(obj, "size", 0)),
                0,
                15),
        };
    }
}

public readonly record struct RgbaColor(byte R, byte G, byte B, byte A)
{
    public uint ToAbgr() => (uint)((A << 24) | (B << 16) | (G << 8) | R);

    public RgbaColor WithAlpha(byte alpha) => this with { A = alpha };

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";

    public string ToRgbHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbaColor FromHex(string? hex)
    {
        return ColorUtil.TryParse(hex, out var color)
            ? color
            : new RgbaColor(0, 0, 0, 0);
    }
}

public sealed record AppearanceSettings
{
    public AccentStyle Accent { get; init; } = AccentStyle.Normal;
    public RgbaColor Color { get; init; } = new(0, 0, 0, 0);
    public bool ShowPeek { get; init; } = true;
    public bool ShowLine { get; init; } = true;
    public float BlurRadius { get; init; } = 9f;

    public static AppearanceSettings FromJson(JsonObject? obj, AppearanceSettings? fallback = null)
    {
        fallback ??= new AppearanceSettings();
        if (obj is null)
        {
            return fallback;
        }

        return new AppearanceSettings
        {
            Accent = ParseAccent(
                ProfileDocument.GetString(obj, "accent", AccentToString(fallback.Accent)),
                fallback.Accent),
            Color = RgbaColor.FromHex(
                ProfileDocument.GetString(obj, "color", fallback.Color.ToHex())),
            ShowPeek = ProfileDocument.GetBool(obj, "show_peek", fallback.ShowPeek),
            ShowLine = ProfileDocument.GetBool(obj, "show_line", fallback.ShowLine),
            BlurRadius = (float)Math.Clamp(
                ProfileDocument.GetDouble(obj, "blur_radius", fallback.BlurRadius),
                0.0,
                750.0),
        };
    }

    public static string AccentToString(AccentStyle accent) => accent switch
    {
        AccentStyle.Opaque => "opaque",
        AccentStyle.Clear => "clear",
        AccentStyle.Blur => "blur",
        AccentStyle.Acrylic => "acrylic",
        _ => "normal",
    };

    public static AccentStyle ParseAccent(string value, AccentStyle fallback) => value.ToLowerInvariant() switch
    {
        "normal" => AccentStyle.Normal,
        "opaque" => AccentStyle.Opaque,
        "clear" => AccentStyle.Clear,
        "blur" => AccentStyle.Blur,
        "acrylic" => AccentStyle.Acrylic,
        _ => fallback,
    };
}

public sealed class RuleSettings
{
    public AppearanceSettings Active { get; init; } = new();
    public AppearanceSettings? Inactive { get; init; }

    public AppearanceSettings ForWindow(bool isForeground) =>
        ! isForeground && Inactive is not null ? Inactive : Active;
}

public sealed class RuledAppearanceSettings
{
    public bool Enabled { get; init; }
    public AppearanceSettings Appearance { get; init; } = new();
    public Dictionary<string, RuleSettings> ClassRules { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RuleSettings> ProcessRules { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RuleSettings> TitleRules { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasRules =>
        ClassRules.Count > 0 || ProcessRules.Count > 0 || TitleRules.Count > 0;

    public AppearanceSettings? FindRule(WindowSnapshot window, bool isForeground)
    {
        if (ClassRules.TryGetValue(window.ClassName, out var classRule))
        {
            return classRule.ForWindow(isForeground);
        }

        if (ProcessRules.TryGetValue(window.ProcessName, out var processRule))
        {
            return processRule.ForWindow(isForeground);
        }

        foreach (var (key, rule) in TitleRules)
        {
            if (window.Title.Contains(key, StringComparison.OrdinalIgnoreCase))
            {
                return rule.ForWindow(isForeground);
            }
        }

        return null;
    }
}

public sealed class OptionalAppearanceSettings
{
    public bool Enabled { get; init; }
    public AppearanceSettings Appearance { get; init; } = new();
}

public sealed class WindowFilterSettings
{
    public HashSet<string> Classes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Processes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> TitleParts { get; } = new();

    public bool IsFiltered(WindowSnapshot window)
    {
        if (Classes.Contains(window.ClassName))
        {
            return true;
        }

        if (Processes.Contains(window.ProcessName))
        {
            return true;
        }

        foreach (var part in TitleParts)
        {
            if (window.Title.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed record WindowSnapshot(
    IntPtr Handle,
    string ClassName,
    string Title,
    string ProcessName,
    bool IsMaximized,
    bool IsForeground,
    IntPtr Monitor);

public sealed class RuntimeProfile
{
    public AppearanceSettings Desktop { get; init; } = new();
    public RuledAppearanceSettings VisibleWindow { get; init; } = new();
    public RuledAppearanceSettings MaximizedWindow { get; init; } = new();
    public OptionalAppearanceSettings StartOpened { get; init; } = new();
    public OptionalAppearanceSettings SearchOpened { get; init; } = new();
    public OptionalAppearanceSettings TaskViewOpened { get; init; } = new();
    public OptionalAppearanceSettings BatterySaver { get; init; } = new();
    public WindowFilterSettings IgnoredWindows { get; init; } = new();
    public SystemAppearanceSettings SystemAppearance { get; init; } = new();
    public CursorSettings CursorAppearance { get; init; } = new();

    public static RuntimeProfile Parse(JsonObject root)
    {
        var desktop = AppearanceSettings.FromJson(root["desktop_appearance"] as JsonObject);

        return new RuntimeProfile
        {
            Desktop = desktop,
            SystemAppearance = SystemAppearanceSettings.FromJson(root["system_appearance"] as JsonObject),
            CursorAppearance = CursorSettings.FromJson(root["cursor_appearance"] as JsonObject),
            VisibleWindow = ParseRuled(root, "visible_window_appearance", desktop),
            MaximizedWindow = ParseRuled(root, "maximized_window_appearance", desktop),
            StartOpened = ParseOptional(root, "start_opened_appearance", desktop),
            SearchOpened = ParseOptional(root, "search_opened_appearance", desktop),
            TaskViewOpened = ParseOptional(root, "task_view_opened_appearance", desktop),
            BatterySaver = ParseOptional(root, "battery_saver_appearance", desktop),
            IgnoredWindows = ParseFilter(root["ignored_windows"] as JsonObject),
        };
    }

    private static RuledAppearanceSettings ParseRuled(
        JsonObject root,
        string key,
        AppearanceSettings desktop)
    {
        var obj = root[key] as JsonObject;
        var appearance = AppearanceSettings.FromJson(obj, desktop);
        var result = new RuledAppearanceSettings
        {
            Enabled = ProfileDocument.GetBool(obj, "enabled", false),
            Appearance = appearance,
        };

        if (obj?["rules"] is not JsonObject rules)
        {
            return result;
        }

        ParseRuleMap(rules["window_class"] as JsonObject, result.ClassRules, appearance);
        ParseRuleMap(rules["process_name"] as JsonObject, result.ProcessRules, appearance);
        ParseRuleMap(rules["window_title"] as JsonObject, result.TitleRules, appearance);

        return result;
    }

    private static void ParseRuleMap(
        JsonObject? map,
        Dictionary<string, RuleSettings> target,
        AppearanceSettings parent)
    {
        if (map is null)
        {
            return;
        }

        foreach (var (name, node) in map)
        {
            if (node is not JsonObject ruleObject)
            {
                continue;
            }

            var active = AppearanceSettings.FromJson(ruleObject, parent);
            var inactiveObject = ruleObject["inactive"] as JsonObject;
            target[name] = new RuleSettings
            {
                Active = active,
                Inactive = inactiveObject is null
                    ? null
                    : AppearanceSettings.FromJson(inactiveObject, active),
            };
        }
    }

    private static OptionalAppearanceSettings ParseOptional(
        JsonObject root,
        string key,
        AppearanceSettings desktop)
    {
        var obj = root[key] as JsonObject;
        return new OptionalAppearanceSettings
        {
            Enabled = ProfileDocument.GetBool(obj, "enabled", false),
            Appearance = AppearanceSettings.FromJson(obj, desktop),
        };
    }

    private static WindowFilterSettings ParseFilter(JsonObject? obj)
    {
        var filter = new WindowFilterSettings();
        AddStrings(obj?["window_class"] as JsonArray, filter.Classes);
        AddStrings(obj?["process_name"] as JsonArray, filter.Processes);

        if (obj?["window_title"] is JsonArray titles)
        {
            foreach (var node in titles)
            {
                try
                {
                    var value = node?.GetValue<string>();
                    if (! string.IsNullOrWhiteSpace(value))
                    {
                        filter.TitleParts.Add(value);
                    }
                }
                catch
                {
                    // ignored
                }
            }
        }

        return filter;
    }

    private static void AddStrings(JsonArray? array, HashSet<string> target)
    {
        if (array is null)
        {
            return;
        }

        foreach (var node in array)
        {
            try
            {
                var value = node?.GetValue<string>();
                if (! string.IsNullOrWhiteSpace(value))
                {
                    target.Add(value);
                }
            }
            catch
            {
                // ignored
            }
        }
    }
}

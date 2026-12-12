using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StatusBarTheme.Services;

/// <summary>
/// Helpers for working with a full TranslucentTB settings.json document.
/// The app intentionally keeps every key intact so rules, dynamic modes and
/// future options continue to work when a profile is switched in.
/// </summary>
public static class ProfileDocument
{
    public static readonly string[] ModeKeys =
    {
        "visible_window_appearance",
        "maximized_window_appearance",
        "start_opened_appearance",
        "search_opened_appearance",
        "task_view_opened_appearance",
        "battery_saver_appearance",
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string Header =
        "// Status Bar Theme profile - TranslucentTB-compatible settings\n" +
        "// https://TranslucentTB.github.io/config\n";

    public static JsonObject Parse(string raw)
    {
        var node = JsonNode.Parse(
            raw,
            new JsonNodeOptions { PropertyNameCaseInsensitive = false },
            new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });

        if (node is not JsonObject obj)
        {
            throw new JsonException("配置文件的根节点必须是一个 JSON 对象。");
        }

        return obj;
    }

    public static string Serialize(JsonObject root) => Header + root.ToJsonString(SerializerOptions);

    public static JsonObject? GetAppearance(JsonObject root, string key) => root[key] as JsonObject;

    public static JsonObject EnsureObject(JsonObject root, string key)
    {
        if (root[key] is JsonObject existing)
        {
            return existing;
        }

        var created = new JsonObject();
        root[key] = created;
        return created;
    }

    public static JsonObject EnsureAppearance(JsonObject root, string key, JsonObject? template)
    {
        if (root[key] is JsonObject existing)
        {
            return existing;
        }

        var appearance = template is null
            ? NewAppearance("clear", "#00000000")
            : (JsonObject)template.DeepClone();

        if (IsRuled(key))
        {
            EnsureRules(appearance);
        }

        root[key] = appearance;
        return appearance;
    }

    public static void SetModeEnabled(JsonObject root, string key, bool enabled, JsonObject? desktop)
    {
        if (root[key] is not JsonObject appearance)
        {
            if (! enabled)
            {
                return;
            }

            appearance = desktop is null
                ? NewAppearance("clear", "#00000000", true)
                : (JsonObject)desktop.DeepClone();

            appearance.Remove("enabled");
            appearance["enabled"] = true;

            if (IsRuled(key))
            {
                EnsureRules(appearance);
            }

            root[key] = appearance;
            return;
        }

        appearance["enabled"] = enabled;
    }

    public static int GetEnabledModeCount(JsonObject root)
    {
        var count = 0;
        foreach (var key in ModeKeys)
        {
            if (GetBool(GetAppearance(root, key), "enabled", false))
            {
                count++;
            }
        }

        return count;
    }

    public static void CopyDesktopToModes(JsonObject root, bool createMissing)
    {
        var desktop = GetAppearance(root, "desktop_appearance");
        if (desktop is null)
        {
            return;
        }

        foreach (var key in ModeKeys)
        {
            if (root[key] is JsonObject mode)
            {
                CopyAppearanceValues(desktop, mode);
            }
            else if (createMissing)
            {
                var clone = (JsonObject)desktop.DeepClone();
                clone.Remove("enabled");
                clone["enabled"] = true;
                if (IsRuled(key))
                {
                    EnsureRules(clone);
                }

                root[key] = clone;
            }
        }
    }

    public static JsonObject NewAppearance(string accent, string color, bool? enabled = null, bool ruled = false)
    {
        var appearance = new JsonObject();
        if (enabled.HasValue)
        {
            appearance["enabled"] = enabled.Value;
        }

        appearance["accent"] = accent;
        appearance["color"] = color;
        appearance["show_peek"] = false;
        appearance["show_line"] = true;
        appearance["blur_radius"] = 9.0;

        if (ruled)
        {
            appearance["rules"] = NewRules();
        }

        return appearance;
    }

    public static JsonObject CreateTemplate(string accent = "clear", string color = "#12141ACC")
    {
        return new JsonObject
        {
            ["$schema"] = "https://TranslucentTB.github.io/settings.schema.json",
            ["desktop_appearance"] = NewAppearance(accent, color),
            ["visible_window_appearance"] = NewAppearance(accent, color, false, true),
            ["maximized_window_appearance"] = NewAppearance(accent, color, false, true),
            ["start_opened_appearance"] = NewAppearance(accent, color, false),
            ["search_opened_appearance"] = NewAppearance(accent, color, false),
            ["task_view_opened_appearance"] = NewAppearance(accent, color, false),
            ["battery_saver_appearance"] = NewAppearance(accent, color, false),
            ["ignored_windows"] = new JsonObject
            {
                ["window_class"] = new JsonArray(),
                ["window_title"] = new JsonArray(),
                ["process_name"] = new JsonArray(),
            },
            ["system_appearance"] = new JsonObject
            {
                ["enabled"] = false,
                ["apps_theme"] = "unchanged",
                ["system_theme"] = "unchanged",
                ["accent_color"] = "unchanged",
                ["color_prevalence"] = null,
            },
            ["cursor_appearance"] = new JsonObject
            {
                ["enabled"] = false,
                ["scheme"] = string.Empty,
                ["size"] = 0,
            },
            ["disable_saving"] = false,
            ["verbosity"] = "warn",
        };
    }

    public static string CreateTemplateJson(string accent = "clear", string color = "#12141ACC") =>
        Serialize(CreateTemplate(accent, color));

    public static string GetString(JsonObject? obj, string key, string fallback)
    {
        try
        {
            return obj?[key]?.GetValue<string>() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static bool GetBool(JsonObject? obj, string key, bool fallback)
    {
        try
        {
            return obj?[key]?.GetValue<bool>() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static double GetDouble(JsonObject? obj, string key, double fallback)
    {
        try
        {
            return obj?[key]?.GetValue<double>() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static bool IsRuled(string key) =>
        key is "visible_window_appearance" or "maximized_window_appearance";

    private static JsonObject NewRules() => new()
    {
        ["window_class"] = new JsonObject(),
        ["window_title"] = new JsonObject(),
        ["process_name"] = new JsonObject(),
    };

    private static void EnsureRules(JsonObject appearance)
    {
        if (appearance["rules"] is JsonObject rules)
        {
            rules["window_class"] ??= new JsonObject();
            rules["window_title"] ??= new JsonObject();
            rules["process_name"] ??= new JsonObject();
        }
        else
        {
            appearance["rules"] = NewRules();
        }
    }

    private static void CopyAppearanceValues(JsonObject from, JsonObject to)
    {
        foreach (var key in new[] { "accent", "color", "show_peek", "show_line", "blur_radius" })
        {
            if (from[key] is { } value)
            {
                to[key] = value.DeepClone();
            }
        }
    }
}

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StatusBarTheme.Models;

public sealed class AppSettings
{
    // 0 means the file predates the standalone engine (or is brand new).
    public int SettingsVersion { get; set; }
    public string? ActiveProfileFile { get; set; }
    public string Language { get; set; } = "system";
    public bool MinimizeToTray { get; set; } = true;
    public bool HotkeysEnabled { get; set; } = true;
    public bool ApplyActiveProfileOnStartup { get; set; } = true;
    public bool LaunchAtStartup { get; set; }
    public bool ShowSwitchNotification { get; set; } = true;
    public ScheduleSettings Schedule { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings { SettingsVersion = 2 };
            }

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();

            // Migrate settings written by the old companion-tool demo.
            if (settings.SettingsVersion < 2)
            {
                settings.SettingsVersion = 2;
                settings.ApplyActiveProfileOnStartup = true;
                settings.Save(path);
            }

            return settings;
        }
        catch (Exception ex)
        {
            Services.Log.Error("Failed to load app settings", ex);
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (! string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex)
        {
            Services.Log.Error("Failed to save app settings", ex);
        }
    }
}

public sealed class ScheduleSettings
{
    public bool Enabled { get; set; }

    /// <summary>"sun" or "fixed".</summary>
    public string Mode { get; set; } = "sun";

    public string? DayProfileFile { get; set; }
    public string? NightProfileFile { get; set; }

    /// <summary>HH:mm local time, used in fixed mode and as a polar fallback.</summary>
    public string DayTime { get; set; } = "07:00";

    /// <summary>HH:mm local time, used in fixed mode and as a polar fallback.</summary>
    public string NightTime { get; set; } = "19:00";

    public double Latitude { get; set; } = 39.9042;
    public double Longitude { get; set; } = 116.4074;
    public int SunriseOffsetMinutes { get; set; }
    public int SunsetOffsetMinutes { get; set; }
}

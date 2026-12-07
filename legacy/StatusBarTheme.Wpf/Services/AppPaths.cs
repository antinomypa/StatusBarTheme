using System.IO;

namespace StatusBarTheme.Services;

/// <summary>
/// Central place for every path used by the app.
/// Everything user-modifiable lives under %APPDATA%\StatusBarTheme so the
/// executable can sit in a read-only folder (Program Files, a package, ...).
/// </summary>
public static class AppPaths
{
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StatusBarTheme");

    public static string ProfilesDirectory { get; } = Path.Combine(DataDirectory, "profiles");
    public static string SettingsFile { get; } = Path.Combine(DataDirectory, "appsettings.json");
    public static string LogFile { get; } = Path.Combine(DataDirectory, "statusbar-theme.log");

    /// <summary>Sample profiles shipped next to the executable.</summary>
    public static string SeedProfilesDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "profiles");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
    }
}

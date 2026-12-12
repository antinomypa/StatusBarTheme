using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

/// <summary>
/// Applies the optional Windows mouse pointer part of a profile: an installed
/// cursor scheme and/or the pointer size. Everything is per-user (HKCU) and
/// needs no administrator rights. The original settings are backed up once so
/// they can be restored later.
/// </summary>
public sealed class CursorAppearanceService
{
    private const string CursorsPath = @"Control Panel\Cursors";
    private const string SchemesPath = @"Control Panel\Cursors\Schemes";
    private const string AccessibilityPath = @"Software\Microsoft\Accessibility";

    // Ordinal position of each cursor in a scheme string, matching the Mouse
    // Properties "Pointers" list.
    public static readonly string[] CursorValueNames =
    {
        "Arrow",
        "Help",
        "AppStarting",
        "Wait",
        "Crosshair",
        "IBeam",
        "NWPen",
        "No",
        "SizeNS",
        "SizeWE",
        "SizeNWSE",
        "SizeNESW",
        "SizeAll",
        "UpArrow",
        "Hand",
        "Pin",
        "Person",
    };

    private const uint SpiSetCursors = 0x0057;

    // Undocumented action the Settings app uses to apply the pointer size live.
    // pvParam is the pixel size (32..256), not the 1..15 slider index.
    private const uint SpiSetCursorSize = 0x2029;

    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendChange = 0x0002;

    private const int MinCursorBaseSize = 32;
    private const int MaxCursorBaseSize = 256;
    private const int CursorSizeStep = 16;

    private static readonly string BackupFile =
        Path.Combine(AppPaths.DataDirectory, "cursor-original.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly object _gate = new();

    public bool HasBackup => File.Exists(BackupFile);

    public static int BaseSizeForSlider(int index) =>
        Math.Clamp(
            MinCursorBaseSize + (Math.Clamp(index, 1, 15) - 1) * CursorSizeStep,
            MinCursorBaseSize,
            MaxCursorBaseSize);

    /// <summary>Installed cursor schemes that contain at least one cursor path.</summary>
    public IReadOnlyList<string> GetSchemeNames()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SchemesPath);
            if (key is null)
            {
                return Array.Empty<string>();
            }

            var names = new List<string>();
            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (key.GetValue(name) is string data && ! string.IsNullOrWhiteSpace(data))
                {
                    names.Add(name);
                }
            }

            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return names;
        }
        catch (Exception ex)
        {
            Log.Error("Failed to read cursor schemes", ex);
            return Array.Empty<string>();
        }
    }

    public void CaptureOriginalOnce()
    {
        lock (_gate)
        {
            if (File.Exists(BackupFile))
            {
                return;
            }

            try
            {
                var snapshot = Capture();
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.WriteAllText(BackupFile, JsonSerializer.Serialize(snapshot, JsonOptions));
                Log.Write($"Captured original mouse pointer settings to {BackupFile}");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to capture original mouse pointer settings", ex);
            }
        }
    }

    public bool Apply(CursorSettings settings)
    {
        if (! settings.Enabled)
        {
            return false;
        }

        lock (_gate)
        {
            CaptureOriginalOnce();

            var scheme = settings.Scheme?.Trim() ?? string.Empty;
            var sizeIndex = Math.Clamp(settings.Size, 0, 15);

            try
            {
                var changed = false;

                if (scheme.Length > 0 && ApplyScheme(scheme))
                {
                    changed = true;
                }

                if (sizeIndex > 0)
                {
                    ApplySize(sizeIndex);
                    changed = true;
                }

                if (changed)
                {
                    Log.Write(
                        $"Applied mouse pointer settings: scheme={scheme}, " +
                        $"size={sizeIndex} ({BaseSizeForSlider(sizeIndex)} px)");
                }

                return changed;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to apply mouse pointer settings", ex);
                return false;
            }
        }
    }

    public bool RestoreOriginal()
    {
        lock (_gate)
        {
            if (! File.Exists(BackupFile))
            {
                return false;
            }

            try
            {
                var snapshot = JsonSerializer.Deserialize<CursorSnapshot>(
                    File.ReadAllText(BackupFile),
                    JsonOptions);

                if (snapshot is null)
                {
                    return false;
                }

                using var key = Registry.CurrentUser.CreateSubKey(CursorsPath, writable: true);
                if (key is null)
                {
                    return false;
                }

                foreach (var name in CursorValueNames)
                {
                    RestoreString(key, name, snapshot.Cursors.TryGetValue(name, out var value) ? value : null);
                }

                RestoreString(key, string.Empty, snapshot.DefaultScheme);
                RestoreDword(key, "Scheme Source", snapshot.SchemeSource);
                RestoreDword(key, "CursorBaseSize", snapshot.CursorBaseSize);
                RestoreDwordValue(AccessibilityPath, "CursorSize", snapshot.AccessibilityCursorSize);

                ReloadCursors();

                if (snapshot.CursorBaseSize.HasValue)
                {
                    var baseSize = (int)Math.Clamp(
                        snapshot.CursorBaseSize.Value,
                        MinCursorBaseSize,
                        MaxCursorBaseSize);
                    ApplyLiveSize(baseSize);
                }

                Log.Write("Restored original mouse pointer settings");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to restore original mouse pointer settings", ex);
                return false;
            }
        }
    }

    private static bool ApplyScheme(string scheme)
    {
        using var key = Registry.CurrentUser.CreateSubKey(CursorsPath, writable: true);
        if (key is null)
        {
            return false;
        }

        if (string.Equals(scheme, "system", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var name in CursorValueNames)
            {
                key.SetValue(name, string.Empty, RegistryValueKind.String);
            }

            key.SetValue(string.Empty, "Windows Default", RegistryValueKind.String);
            ReloadCursors();
            return true;
        }

        using var schemes = Registry.CurrentUser.OpenSubKey(SchemesPath);
        var data = schemes?.GetValue(scheme) as string;

        if (string.IsNullOrWhiteSpace(data))
        {
            Log.Write($"Cursor scheme '{scheme}' is not installed; keeping the current pointer");
            return false;
        }

        var paths = data.Split(',');
        for (var index = 0; index < CursorValueNames.Length; index++)
        {
            var path = index < paths.Length ? paths[index].Trim() : string.Empty;
            if (path.Length > 0)
            {
                path = Environment.ExpandEnvironmentVariables(path.Trim('"'));
            }

            key.SetValue(CursorValueNames[index], path, RegistryValueKind.String);
        }

        key.SetValue(string.Empty, scheme, RegistryValueKind.String);
        ReloadCursors();
        return true;
    }

    private static void ApplySize(int index)
    {
        var baseSize = BaseSizeForSlider(index);

        WriteDword(CursorsPath, "CursorBaseSize", (uint)baseSize);
        WriteDword(AccessibilityPath, "CursorSize", (uint)index);
        ApplyLiveSize(baseSize);
    }

    private static void ApplyLiveSize(int baseSize)
    {
        // SPI_SETCURSORS does not refresh the magnification factor, so use the
        // same undocumented action the Settings app uses. If it is missing on
        // older builds, fall back to reloading the cursors; the size then takes
        // effect after signing out.
        if (! SystemParametersInfo(
                SpiSetCursorSize,
                0,
                new IntPtr(baseSize),
                SpifUpdateIniFile))
        {
            ReloadCursors();
        }
    }

    private static void ReloadCursors()
    {
        _ = SystemParametersInfo(
            SpiSetCursors,
            0,
            IntPtr.Zero,
            SpifUpdateIniFile | SpifSendChange);
    }

    private static CursorSnapshot Capture()
    {
        var snapshot = new CursorSnapshot();

        using (var key = Registry.CurrentUser.OpenSubKey(CursorsPath))
        {
            foreach (var name in CursorValueNames)
            {
                snapshot.Cursors[name] = key?.GetValue(name) as string;
            }

            snapshot.DefaultScheme = key?.GetValue(string.Empty) as string;
            snapshot.SchemeSource = ReadDword(key, "Scheme Source");
            snapshot.CursorBaseSize = ReadDword(key, "CursorBaseSize");
        }

        using (var key = Registry.CurrentUser.OpenSubKey(AccessibilityPath))
        {
            snapshot.AccessibilityCursorSize = ReadDword(key, "CursorSize");
        }

        return snapshot;
    }

    private static uint? ReadDword(RegistryKey? key, string name)
    {
        try
        {
            return key?.GetValue(name) switch
            {
                int intValue => unchecked((uint)intValue),
                uint uintValue => uintValue,
                long longValue => unchecked((uint)longValue),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static void WriteDword(string path, string name, uint value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
        key?.SetValue(name, unchecked((int)value), RegistryValueKind.DWord);
    }

    private static void RestoreDword(RegistryKey key, string name, uint? value)
    {
        if (value.HasValue)
        {
            key.SetValue(name, unchecked((int)value.Value), RegistryValueKind.DWord);
        }
        else
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    private static void RestoreDwordValue(string path, string name, uint? value)
    {
        using var key = value.HasValue
            ? Registry.CurrentUser.CreateSubKey(path, writable: true)
            : Registry.CurrentUser.OpenSubKey(path, writable: true);

        if (key is null)
        {
            return;
        }

        if (value.HasValue)
        {
            key.SetValue(name, unchecked((int)value.Value), RegistryValueKind.DWord);
        }
        else
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    private static void RestoreString(RegistryKey key, string name, string? value)
    {
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(name, value, RegistryValueKind.String);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(
        uint uiAction,
        uint uiParam,
        IntPtr pvParam,
        uint fWinIni);
}

public sealed class CursorSnapshot
{
    public Dictionary<string, string?> Cursors { get; set; } = new();
    public string? DefaultScheme { get; set; }
    public uint? SchemeSource { get; set; }
    public uint? CursorBaseSize { get; set; }
    public uint? AccessibilityCursorSize { get; set; }
}

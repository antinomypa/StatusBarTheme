using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

/// <summary>
/// Applies the optional Windows-wide part of a profile: app/system light or
/// dark mode, the system accent colour and colour prevalence. Everything is
/// per-user (HKCU), so no administrator rights are required.
/// </summary>
public sealed class SystemAppearanceService
{
    private const string PersonalizePath =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string DwmPath = @"Software\Microsoft\Windows\DWM";
    private const string AccentPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string AdvancedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string DesktopPath = @"Control Panel\Desktop";

    private const uint WmSettingChange = 0x001A;
    private const uint WmThemeChanged = 0x031A;
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    private static readonly string BackupFile =
        Path.Combine(AppPaths.DataDirectory, "system-original.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private string? _lastSignature;

    public bool HasBackup => File.Exists(BackupFile);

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
                Save(snapshot);
                Log.Write($"Captured original Windows appearance to {BackupFile}");
            }
            catch (Exception ex)
            {
                Log.Error("Failed to capture original Windows appearance", ex);
            }
        }
    }

    public bool Apply(SystemAppearanceSettings settings, RgbaColor taskbarColor)
    {
        if (! settings.Enabled)
        {
            return false;
        }

        lock (_gate)
        {
            CaptureOriginalOnce();

            var accent = ResolveAccent(settings.AccentColor, taskbarColor);
            var signature =
                $"{settings.AppsTheme}|{settings.SystemTheme}|{settings.ColorPrevalence}|" +
                $"{accent?.ToRgbHex() ?? "none"}";

            if (string.Equals(signature, _lastSignature, StringComparison.Ordinal))
            {
                return false;
            }

            var changed = false;

            try
            {
                if (settings.AppsTheme != ThemeMode.Unchanged)
                {
                    WriteDword(
                        PersonalizePath,
                        "AppsUseLightTheme",
                        settings.AppsTheme == ThemeMode.Light ? 1u : 0u);
                    changed = true;
                }

                if (settings.SystemTheme != ThemeMode.Unchanged)
                {
                    WriteDword(
                        PersonalizePath,
                        "SystemUsesLightTheme",
                        settings.SystemTheme == ThemeMode.Light ? 1u : 0u);
                    changed = true;
                }

                if (settings.ColorPrevalence.HasValue)
                {
                    var value = settings.ColorPrevalence.Value ? 1u : 0u;
                    WriteDword(PersonalizePath, "ColorPrevalence", value);
                    WriteDword(DwmPath, "ColorPrevalence", value);
                    WriteDword(AccentPath, "ColorPrevalence", value);
                    WriteDword(AdvancedPath, "ColorPrevalence", value);
                    changed = true;
                }

                if (accent is not null)
                {
                    WriteAccent(accent.Value);
                    changed = true;
                }

                if (changed)
                {
                    _lastSignature = signature;
                    BroadcastThemeChange();
                    Log.Write(
                        $"Applied Windows appearance: apps={settings.AppsTheme}, " +
                        $"system={settings.SystemTheme}, accent={settings.AccentColor}, " +
                        $"resolved={(accent is null ? "none" : accent.Value.ToRgbHex())}, " +
                        $"prevalence={settings.ColorPrevalence}");
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to apply Windows appearance", ex);
            }

            return changed;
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
                var snapshot = Load();
                if (snapshot is null)
                {
                    return false;
                }

                RestoreDword(PersonalizePath, "AppsUseLightTheme", snapshot.AppsUseLightTheme);
                RestoreDword(PersonalizePath, "SystemUsesLightTheme", snapshot.SystemUsesLightTheme);
                RestoreDword(PersonalizePath, "ColorPrevalence", snapshot.ColorPrevalence);
                RestoreDword(PersonalizePath, "EnableTransparency", snapshot.EnableTransparency);
                RestoreDword(DwmPath, "ColorPrevalence", snapshot.DwmColorPrevalence);
                RestoreDword(AccentPath, "ColorPrevalence", snapshot.ExplorerAccentColorPrevalence);
                RestoreDword(AdvancedPath, "ColorPrevalence", snapshot.ExplorerAdvancedColorPrevalence);
                RestoreDword(DesktopPath, "AutoColorization", snapshot.AutoColorization);
                RestoreDword(DwmPath, "AccentColor", snapshot.DwmAccentColor);
                RestoreDword(DwmPath, "ColorizationColor", snapshot.DwmColorizationColor);
                RestoreDword(DwmPath, "ColorizationAfterglow", snapshot.DwmColorizationAfterglow);
                RestoreDword(AccentPath, "AccentColor", snapshot.ExplorerAccentColor);
                RestoreDword(AccentPath, "AccentColorMenu", snapshot.ExplorerAccentColorMenu);
                RestoreDword(AccentPath, "StartColorMenu", snapshot.ExplorerStartColorMenu);
                RestoreBinary(AccentPath, "AccentPalette", snapshot.ExplorerAccentPalette);

                _lastSignature = null;
                BroadcastThemeChange();
                Log.Write("Restored original Windows appearance");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to restore original Windows appearance", ex);
                return false;
            }
        }
    }

    public static void RestartExplorer()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex)
                {
                    Log.Error("Failed to stop Explorer", ex);
                }
                finally
                {
                    process.Dispose();
                }
            }

            Thread.Sleep(700);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = true,
            });
            Log.Write("Restarted Explorer");
        }
        catch (Exception ex)
        {
            Log.Error("Failed to restart Explorer", ex);
        }
    }

    private static RgbaColor? ResolveAccent(string accent, RgbaColor taskbarColor)
    {
        if (string.Equals(accent, "taskbar", StringComparison.OrdinalIgnoreCase))
        {
            return taskbarColor;
        }

        if (string.Equals(accent, "unchanged", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(accent))
        {
            return null;
        }

        return ColorUtil.TryParse(accent, out var color)
            ? new RgbaColor(color.R, color.G, color.B, color.A)
            : null;
    }

    private static void WriteAccent(RgbaColor color)
    {
        var abgr = 0xFF000000u
            | ((uint)color.B << 16)
            | ((uint)color.G << 8)
            | color.R;

        var argb = 0xC4000000u
            | ((uint)color.R << 16)
            | ((uint)color.G << 8)
            | color.B;

        WriteDword(DwmPath, "AccentColor", abgr);
        WriteDword(DwmPath, "ColorizationColor", argb);
        WriteDword(DwmPath, "ColorizationAfterglow", argb);
        WriteDword(AccentPath, "AccentColor", abgr);
        WriteDword(AccentPath, "AccentColorMenu", abgr);
        WriteDword(AccentPath, "StartColorMenu", abgr);
        WriteDword(DesktopPath, "AutoColorization", 0);
        WriteBinary(AccentPath, "AccentPalette", BuildAccentPalette(color));
    }

    private static byte[] BuildAccentPalette(RgbaColor color)
    {
        // AccentPalette is eight RGBA entries (32 bytes). The old BGR order
        // made red profiles show up blue, so keep R,G,B,A explicit.
        var palette = new byte[8 * 4];
        for (var index = 0; index < 8; index++)
        {
            palette[index * 4] = color.R;
            palette[index * 4 + 1] = color.G;
            palette[index * 4 + 2] = color.B;
            palette[index * 4 + 3] = 0xFF;
        }

        return palette;
    }

    private static void BroadcastThemeChange()
    {
        // SendNotifyMessage returns immediately. The previous
        // SendMessageTimeout(..., 1000) calls blocked profile switching for
        // up to two seconds and made the UI feel sluggish.
        _ = SendNotifyMessage(
            HwndBroadcast,
            WmSettingChange,
            IntPtr.Zero,
            "ImmersiveColorSet");

        _ = SendNotifyMessagePtr(
            HwndBroadcast,
            WmThemeChanged,
            IntPtr.Zero,
            IntPtr.Zero);
    }

    private static SystemThemeSnapshot Capture() => new()
    {
        AppsUseLightTheme = ReadInt(PersonalizePath, "AppsUseLightTheme"),
        SystemUsesLightTheme = ReadInt(PersonalizePath, "SystemUsesLightTheme"),
        ColorPrevalence = ReadInt(PersonalizePath, "ColorPrevalence"),
        EnableTransparency = ReadInt(PersonalizePath, "EnableTransparency"),
        AutoColorization = ReadInt(DesktopPath, "AutoColorization"),
        DwmColorPrevalence = ReadDword(DwmPath, "ColorPrevalence"),
        ExplorerAccentColorPrevalence = ReadDword(AccentPath, "ColorPrevalence"),
        ExplorerAdvancedColorPrevalence = ReadDword(AdvancedPath, "ColorPrevalence"),
        DwmAccentColor = ReadDword(DwmPath, "AccentColor"),
        DwmColorizationColor = ReadDword(DwmPath, "ColorizationColor"),
        DwmColorizationAfterglow = ReadDword(DwmPath, "ColorizationAfterglow"),
        ExplorerAccentColor = ReadDword(AccentPath, "AccentColor"),
        ExplorerAccentColorMenu = ReadDword(AccentPath, "AccentColorMenu"),
        ExplorerStartColorMenu = ReadDword(AccentPath, "StartColorMenu"),
        ExplorerAccentPalette = ReadBinary(AccentPath, "AccentPalette"),
    };

    private static SystemThemeSnapshot? Load()
    {
        if (! File.Exists(BackupFile))
        {
            return null;
        }

        var json = File.ReadAllText(BackupFile);
        return JsonSerializer.Deserialize<SystemThemeSnapshot>(json, JsonOptions);
    }

    private static void Save(SystemThemeSnapshot snapshot)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        File.WriteAllText(BackupFile, JsonSerializer.Serialize(snapshot, JsonOptions));
    }

    private static int? ReadInt(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        var value = key?.GetValue(name);
        return value switch
        {
            int intValue => intValue,
            uint uintValue => unchecked((int)uintValue),
            long longValue => unchecked((int)longValue),
            _ => null,
        };
    }

    private static uint? ReadDword(string path, string name)
    {
        var value = ReadInt(path, name);
        return value is null ? null : unchecked((uint)value.Value);
    }

    private static byte[]? ReadBinary(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as byte[];
    }

    private static void WriteDword(string path, string name, uint value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
        key.SetValue(name, unchecked((int)value), RegistryValueKind.DWord);
    }

    private static void WriteBinary(string path, string name, byte[] value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
        key.SetValue(name, value, RegistryValueKind.Binary);
    }

    private static void RestoreDword(string path, string name, uint? value)
    {
        if (value.HasValue)
        {
            WriteDword(path, name, value.Value);
        }
        else
        {
            DeleteValue(path, name);
        }
    }

    private static void RestoreDword(string path, string name, int? value)
    {
        if (value.HasValue)
        {
            WriteDword(path, name, unchecked((uint)value.Value));
        }
        else
        {
            DeleteValue(path, name);
        }
    }

    private static void RestoreBinary(string path, string name, byte[]? value)
    {
        if (value is not null)
        {
            WriteBinary(path, name, value);
        }
        else
        {
            DeleteValue(path, name);
        }
    }

    private static void DeleteValue(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    [DllImport("user32.dll", EntryPoint = "SendNotifyMessageW", CharSet = CharSet.Unicode)]
    private static extern bool SendNotifyMessage(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        string? lParam);

    [DllImport("user32.dll", EntryPoint = "SendNotifyMessageW")]
    private static extern bool SendNotifyMessagePtr(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam);
}

public sealed class SystemThemeSnapshot
{
    public int? AppsUseLightTheme { get; set; }
    public int? SystemUsesLightTheme { get; set; }
    public int? ColorPrevalence { get; set; }
    public int? EnableTransparency { get; set; }
    public int? AutoColorization { get; set; }
    public uint? DwmColorPrevalence { get; set; }
    public uint? ExplorerAccentColorPrevalence { get; set; }
    public uint? ExplorerAdvancedColorPrevalence { get; set; }
    public uint? DwmAccentColor { get; set; }
    public uint? DwmColorizationColor { get; set; }
    public uint? DwmColorizationAfterglow { get; set; }
    public uint? ExplorerAccentColor { get; set; }
    public uint? ExplorerAccentColorMenu { get; set; }
    public uint? ExplorerStartColorMenu { get; set; }
    public byte[]? ExplorerAccentPalette { get; set; }
}

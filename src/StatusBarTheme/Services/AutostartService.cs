using System.Diagnostics;
using Microsoft.Win32;

namespace StatusBarTheme.Services;

public static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "StatusBarTheme";
    private const string StartupArgument = "--startup";

    public static string ExecutablePath =>
        Environment.ProcessPath
        ?? Process.GetCurrentProcess().MainModule?.FileName
        ?? string.Empty;

    public static string BuildCommand() => $"\"{ExecutablePath}\" {StartupArgument}";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string command
                && command.Contains(StartupArgument, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to read autostart registration", ex);
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(ExecutablePath))
                {
                    throw new InvalidOperationException("无法确定当前可执行文件路径。");
                }

                key.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
                Log.Write($"Autostart enabled: {BuildCommand()}");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                Log.Write("Autostart disabled");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to update autostart registration", ex);
            throw;
        }
    }

    /// <summary>
    /// Keeps the Run entry in sync when the executable path changes (for
    /// example after moving the publish folder).
    /// </summary>
    public static void EnsureRegistered(bool enabled)
    {
        try
        {
            if (enabled)
            {
                SetEnabled(true);
            }
            else if (IsEnabled())
            {
                SetEnabled(false);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to synchronize autostart registration", ex);
        }
    }
}

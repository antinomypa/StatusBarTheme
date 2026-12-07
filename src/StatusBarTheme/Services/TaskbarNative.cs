using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

public enum TaskbarType
{
    Unknown,
    Classic,
    Mixed,
    Xaml,
}

public static class TaskbarNative
{
    public const int WmDwmCompositionChanged = 0x031E;
    private const int WcaAccentPolicy = 19;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;

    public delegate int InjectExplorerTapDelegate(IntPtr window, ref Guid riid, out IntPtr ppv);

    [ComImport]
    [Guid("5bcf9150-c28a-4ef2-913c-4c3ea2f5ead0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITaskbarAppearanceService
    {
        [PreserveSig]
        int SetTaskbarAppearance(IntPtr taskbar, int brush, uint color);

        [PreserveSig]
        int SetTaskbarBlur(IntPtr taskbar, uint color, float blurAmount);

        [PreserveSig]
        int ReturnTaskbarToDefaultAppearance(IntPtr taskbar);

        [PreserveSig]
        int SetTaskbarBorderVisibility(IntPtr taskbar, [MarshalAs(UnmanagedType.Bool)] bool visible);

        [PreserveSig]
        int RestoreAllTaskbarsToDefault();

        [PreserveSig]
        int RestoreAllTaskbarsToDefaultWhenProcessDies(uint pid);

        [PreserveSig]
        int KillExplorerWhenPackageUninstalls([MarshalAs(UnmanagedType.LPWStr)] string packageFullName);
    }

    [ComImport]
    [Guid("2246EA2D-CAEA-4444-A3C4-6DE827E44313")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAppVisibility
    {
        [PreserveSig]
        int GetMonitorVisibility(IntPtr monitor, out int visibility);

        [PreserveSig]
        int IsLauncherVisible([MarshalAs(UnmanagedType.Bool)] out bool visible);

        [PreserveSig]
        int Advise(IntPtr events, out uint cookie);

        [PreserveSig]
        int Unadvise(uint cookie);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Shell_Dim",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "XamlExplorerHostIslandWindow",
        "Shell_InputSwitchTopLevelWindow",
        "ApplicationManager_DesktopShellWindow",
    };

    private static readonly object AppVisibilityGate = new();
    private static IAppVisibility? _appVisibility;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    public static IReadOnlyList<IntPtr> FindTaskbars()
    {
        var handles = new List<IntPtr>();
        var seen = new HashSet<IntPtr>();

        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero && seen.Add(main))
        {
            handles.Add(main);
        }

        EnumWindows((hwnd, _) =>
        {
            var className = GetClassName(hwnd);
            if (string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase)
                && seen.Add(hwnd))
            {
                handles.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);

        return handles;
    }

    public static TaskbarType DetectTaskbarType()
    {
        if (! HasTaskbarDll())
        {
            return TaskbarType.Classic;
        }

        var islands = FindTaskbars().Sum(CountXamlIslands);
        return islands switch
        {
            >= 2 => TaskbarType.Mixed,
            1 => TaskbarType.Xaml,
            _ => TaskbarType.Unknown,
        };
    }

    public static bool HasTaskbarDll()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    foreach (ProcessModule module in process.Modules)
                    {
                        if (string.Equals(module.ModuleName, "Taskbar.dll", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // Explorer may be exiting or protected; try the next one.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to inspect Explorer modules", ex);
        }

        return false;
    }

    public static int CountXamlIslands(IntPtr taskbar)
    {
        var count = 0;
        EnumChildWindows(taskbar, (hwnd, _) =>
        {
            var className = GetClassName(hwnd);
            var title = GetWindowText(hwnd);
            if (string.Equals(className, "Windows.UI.Composition.DesktopWindowContentBridge", StringComparison.OrdinalIgnoreCase)
                && string.Equals(title, "DesktopWindowXamlSource", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }

            return true;
        }, IntPtr.Zero);

        return count;
    }

    public static ITaskbarAppearanceService? InjectTap(
        string dllPath,
        IntPtr taskbar,
        out IntPtr moduleHandle,
        out int hresult)
    {
        moduleHandle = IntPtr.Zero;
        hresult = unchecked((int)0x80004005);

        try
        {
            moduleHandle = NativeLibrary.Load(dllPath);
            var export = NativeLibrary.GetExport(moduleHandle, "InjectExplorerTAP");
            var inject = Marshal.GetDelegateForFunctionPointer<InjectExplorerTapDelegate>(export);

            var iid = typeof(ITaskbarAppearanceService).GUID;
            hresult = inject(taskbar, ref iid, out var ppv);
            if (hresult < 0 || ppv == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return (ITaskbarAppearanceService)Marshal.GetObjectForIUnknown(ppv);
            }
            finally
            {
                Marshal.Release(ppv);
            }
        }
        catch (Exception ex)
        {
            Log.Error("TAP injection failed", ex);
            hresult = ex.HResult;
            return null;
        }
    }

    public static IReadOnlyList<WindowSnapshot> GetUserWindows()
    {
        var foreground = GetForegroundWindow();
        var result = new List<WindowSnapshot>();
        var processNames = new Dictionary<uint, string>();

        EnumWindows((hwnd, _) =>
        {
            if (! IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return true;
            }

            var className = GetClassName(hwnd);
            if (IgnoredClasses.Contains(className))
            {
                return true;
            }

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId)
            {
                return true;
            }

            var exStyle = GetWindowLong(hwnd, GwlExStyle);
            if ((exStyle & WsExToolWindow) != 0)
            {
                return true;
            }

            if (IsWindowCloaked(hwnd))
            {
                return true;
            }

            if (! GetWindowRect(hwnd, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            {
                return true;
            }

            var title = GetWindowText(hwnd);
            if (string.IsNullOrEmpty(title))
            {
                return true;
            }

            if (! processNames.TryGetValue(pid, out var processName))
            {
                processName = GetProcessName(pid);
                processNames[pid] = processName;
            }

            result.Add(new WindowSnapshot(
                hwnd,
                className,
                title,
                processName,
                IsZoomed(hwnd),
                hwnd == foreground,
                MonitorFromWindow(hwnd, 2)));

            return true;
        }, IntPtr.Zero);

        return result;
    }

    public static bool IsBatterySaverOn()
    {
        try
        {
            return GetSystemPowerStatus(out var status) && status.SystemStatusFlag != 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsStartMenuVisible()
    {
        try
        {
            lock (AppVisibilityGate)
            {
                if (_appVisibility is null)
                {
                    var clsid = new Guid("7E5FE3D9-985F-4908-91F9-EE19F9FD1514");
                    var iid = typeof(IAppVisibility).GUID;
                    var hr = CoCreateInstance(ref clsid, IntPtr.Zero, 23, ref iid, out var ppv);
                    if (hr < 0 || ppv == IntPtr.Zero)
                    {
                        return false;
                    }

                    try
                    {
                        _appVisibility = (IAppVisibility)Marshal.GetObjectForIUnknown(ppv);
                    }
                    finally
                    {
                        Marshal.Release(ppv);
                    }
                }

                return _appVisibility.IsLauncherVisible(out var visible) >= 0 && visible;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Failed to query Start menu visibility", ex);
            return false;
        }
    }

    public static void ApplyClassic(
        IntPtr taskbar,
        AppearanceSettings appearance)
    {
        if (appearance.Accent == AccentStyle.Normal)
        {
            SendMessage(taskbar, WmDwmCompositionChanged, (IntPtr)1, IntPtr.Zero);
            return;
        }

        var color = appearance.Color;
        if (appearance.Accent == AccentStyle.Opaque)
        {
            color = color.WithAlpha(255);
        }
        else if (appearance.Accent == AccentStyle.Acrylic && color.A == 0)
        {
            color = color.WithAlpha(1);
        }

        var policy = new AccentPolicy
        {
            AccentState = appearance.Accent switch
            {
                AccentStyle.Opaque => 1,
                AccentStyle.Clear => 2,
                AccentStyle.Blur => 3,
                AccentStyle.Acrylic => 4,
                _ => 0,
            },
            AccentFlags = appearance.Accent == AccentStyle.Acrylic ? 0 : 2,
            GradientColor = color.ToAbgr(),
            AnimationId = 0,
        };

        var size = Marshal.SizeOf<AccentPolicy>();
        var dataPointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, dataPointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = dataPointer,
                SizeOfData = size,
            };

            if (! SetWindowCompositionAttribute(taskbar, ref data))
            {
                Log.Write($"SetWindowCompositionAttribute failed: {Marshal.GetLastWin32Error()}");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(dataPointer);
        }

        SetClassicLine(taskbar, appearance.ShowLine);
        SetClassicPeek(taskbar, appearance.ShowPeek);
    }

    public static void RestoreClassic(IntPtr taskbar)
    {
        SendMessage(taskbar, WmDwmCompositionChanged, (IntPtr)1, IntPtr.Zero);
        SetClassicLine(taskbar, true);
        SetClassicPeek(taskbar, true);
    }

    private static void SetClassicLine(IntPtr taskbar, bool show)
    {
        var workerW = FindWindowEx(taskbar, IntPtr.Zero, "WorkerW", null);
        if (workerW != IntPtr.Zero)
        {
            ShowWindow(workerW, show ? 8 : 0);
        }
    }

    private static void SetClassicPeek(IntPtr taskbar, bool show)
    {
        var trayNotify = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        var peek = trayNotify == IntPtr.Zero
            ? IntPtr.Zero
            : FindWindowEx(trayNotify, IntPtr.Zero, "TrayShowDesktopButtonWClass", null);

        if (peek == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLong(peek, GwlExStyle);
        var newStyle = show ? style & ~WsExLayered : style | WsExLayered;
        if (newStyle != style)
        {
            SetWindowLong(peek, GwlExStyle, newStyle);
            if (! show)
            {
                SetLayeredWindowAttributes(peek, 0, 1, 2);
            }
        }
    }

    public static bool IsWindowCloaked(IntPtr hwnd)
    {
        try
        {
            return DwmGetWindowAttribute(hwnd, 14, out var cloaked, sizeof(int)) >= 0 && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string GetProcessName(uint pid)
    {
        var handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var builder = new StringBuilder(1024);
            var size = builder.Capacity;
            return QueryFullProcessImageName(handle, 0, builder, ref size)
                ? Path.GetFileName(builder.ToString())
                : string.Empty;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string GetClassName(IntPtr hwnd)
    {
        var builder = new StringBuilder(256);
        return GetClassNameW(hwnd, builder, builder.Capacity) > 0 ? builder.ToString() : string.Empty;
    }

    private static string GetWindowText(IntPtr hwnd)
    {
        var builder = new StringBuilder(512);
        return GetWindowTextW(hwnd, builder, builder.Capacity) > 0 ? builder.ToString() : string.Empty;
    }

    #region P/Invoke

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowCompositionAttribute(
        IntPtr hwnd,
        ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(
        IntPtr process,
        int flags,
        StringBuilder exeName,
        ref int size);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid clsid,
        IntPtr outer,
        uint context,
        ref Guid iid,
        out IntPtr ppv);

    #endregion
}

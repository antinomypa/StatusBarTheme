using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

public sealed record EngineStatus(
    bool Connected,
    TaskbarType Type,
    int TaskbarCount,
    string Message)
{
    public string TypeLabel => Type switch
    {
        TaskbarType.Xaml => "XAML / TAP",
        TaskbarType.Mixed => "混合 / WCA",
        TaskbarType.Classic => "经典 / WCA",
        _ => "未知",
    };

    public string Display => Connected
        ? $"任务栏引擎：{TypeLabel} · {TaskbarCount} 个任务栏"
        : $"任务栏引擎未连接：{Message}";
}

/// <summary>
/// Owns the native theming backend. All COM/TAP calls happen on a dedicated
/// STA thread because the XAML diagnostics object is apartment-sensitive and
/// initial injection can take a while on a slow Explorer startup.
/// </summary>
public sealed class TaskbarEngine : IDisposable
{
    private readonly object _lifecycleGate = new();
    private Thread? _thread;
    private Dispatcher? _dispatcher;
    private TaskCompletionSource<EngineStatus>? _initialization;
    private TaskbarNative.ITaskbarAppearanceService? _tapService;
    private List<IntPtr> _taskbars = new();
    private TaskbarType _type;
    private bool _useTap;
    private bool _disposed;
    private EngineStatus _status = new(false, TaskbarType.Unknown, 0, "尚未初始化");

    public EngineStatus Status => _status;

    public IReadOnlyList<IntPtr> Taskbars => _taskbars;

    public event Action? StatusChanged;

    public Task<EngineStatus> InitializeAsync()
    {
        lock (_lifecycleGate)
        {
            if (_thread is not null)
            {
                return Task.FromResult(_status);
            }

            _initialization = new TaskCompletionSource<EngineStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _thread = new Thread(EngineThreadMain)
            {
                IsBackground = true,
                Name = "StatusBarTheme.TaskbarEngine",
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();

            return _initialization.Task;
        }
    }

    public Task<EngineStatus> ReconnectAsync()
    {
        if (_thread is null)
        {
            return InitializeAsync();
        }

        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            return Task.FromResult(_status);
        }

        var completion = new TaskCompletionSource<EngineStatus>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                completion.TrySetResult(InitializeCore());
            }
            catch (Exception ex)
            {
                completion.TrySetResult(SetStatus(
                    new EngineStatus(false, _type, _taskbars.Count, ex.Message)));
            }
        }));

        return completion.Task;
    }

    public void Apply(AppearanceSettings appearance)
    {
        Post(() => ApplyCore(appearance));
    }

    public void RestoreSystemDefault()
    {
        Post(RestoreDefaultCore);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var dispatcher = _dispatcher;
        var thread = _thread;

        if (dispatcher is not null)
        {
            try
            {
                dispatcher.Invoke(new Action(() =>
                {
                    try
                    {
                        RestoreDefaultCore();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Failed to restore taskbar on exit", ex);
                    }

                    CleanupTap();
                }));
            }
            catch (Exception ex)
            {
                Log.Error("Engine shutdown dispatch failed", ex);
            }

            try
            {
                dispatcher.InvokeShutdown();
            }
            catch
            {
                // ignored
            }
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromSeconds(3));
        }

        _thread = null;
        _dispatcher = null;
    }

    private void EngineThreadMain()
    {
        CoInitializeEx(IntPtr.Zero, 2); // COINIT_APARTMENTTHREADED
        _dispatcher = Dispatcher.CurrentDispatcher;

        try
        {
            var status = InitializeCore();
            _initialization?.TrySetResult(status);
        }
        catch (Exception ex)
        {
            Log.Error("Taskbar engine initialization failed", ex);
            _initialization?.TrySetResult(SetStatus(
                new EngineStatus(false, _type, _taskbars.Count, ex.Message)));
        }

        try
        {
            Dispatcher.Run();
        }
        finally
        {
            CleanupTap();
            CoUninitialize();
        }
    }

    private EngineStatus InitializeCore()
    {
        Log.Write("InitializeCore start");
        CleanupTap();
        _taskbars = TaskbarNative.FindTaskbars().ToList();
        _type = TaskbarNative.DetectTaskbarType();

        if (_taskbars.Count == 0)
        {
            _useTap = false;
            return SetStatus(new EngineStatus(false, _type, 0, "未找到任务栏窗口"));
        }

        var hasTaskbarDll = _type != TaskbarType.Classic;

        if (hasTaskbarDll)
        {
            try
            {
                var dllPath = EnsureNativeDll();
                var service = TaskbarNative.InjectTap(
                    dllPath,
                    _taskbars[0],
                    out _,
                    out var hr);

                if (service is not null)
                {
                    _tapService = service;
                    _useTap = true;
                    _type = TaskbarType.Xaml;
                    Log.Write("TAP service connected successfully");

                    var watch = service.RestoreAllTaskbarsToDefaultWhenProcessDies(
                        (uint)Environment.ProcessId);
                    if (watch < 0)
                    {
                        Log.Write($"Restore-on-death registration failed: 0x{watch:X8}");
                    }

                    return SetStatus(new EngineStatus(
                        true,
                        _type,
                        _taskbars.Count,
                        "XAML 任务栏引擎已连接"));
                }

                Log.Write($"TAP injection failed with HRESULT 0x{hr:X8}");

                if (_type == TaskbarType.Xaml)
                {
                    _useTap = false;
                    return SetStatus(new EngineStatus(
                        false,
                        _type,
                        _taskbars.Count,
                        $"TAP 注入失败 (0x{hr:X8})。" +
                        "请尝试重启 Explorer 后点击“重新连接”。"));
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to load the TAP helper", ex);

                if (_type == TaskbarType.Xaml)
                {
                    _useTap = false;
                    return SetStatus(new EngineStatus(
                        false,
                        _type,
                        _taskbars.Count,
                        ex.Message));
                }
            }
        }

        // Classic or mixed taskbar: use the old window composition attribute.
        _useTap = false;
        if (_type == TaskbarType.Unknown)
        {
            _type = TaskbarType.Classic;
        }

        return SetStatus(new EngineStatus(
            true,
            _type,
            _taskbars.Count,
            "经典任务栏引擎已连接"));
    }

    private void ApplyCore(AppearanceSettings appearance)
    {
        if (_disposed || _taskbars.Count == 0)
        {
            return;
        }

        Log.Write(
            $"Applying {appearance.Accent} {appearance.Color.ToHex()} " +
            $"line={appearance.ShowLine} via {(_useTap ? "TAP" : "WCA")} " +
            $"to {_taskbars.Count} taskbar(s)");

        if (_useTap && _tapService is not null)
        {
            foreach (var taskbar in _taskbars)
            {
                ApplyTap(taskbar, appearance);
            }

            return;
        }

        foreach (var taskbar in _taskbars)
        {
            TaskbarNative.ApplyClassic(taskbar, appearance);
        }
    }

    private void ApplyTap(IntPtr taskbar, AppearanceSettings appearance)
    {
        if (_tapService is null)
        {
            return;
        }

        int hr;
        switch (appearance.Accent)
        {
            case AccentStyle.Normal:
                hr = _tapService.ReturnTaskbarToDefaultAppearance(taskbar);
                break;

            case AccentStyle.Blur:
                hr = _tapService.SetTaskbarBlur(
                    taskbar,
                    appearance.Color.ToAbgr(),
                    Math.Max(appearance.BlurRadius, 0f) / 3f);
                break;

            case AccentStyle.Acrylic:
            {
                var color = appearance.Color.A == 0
                    ? appearance.Color.WithAlpha(1)
                    : appearance.Color;
                hr = _tapService.SetTaskbarAppearance(taskbar, 0, color.ToAbgr());
                break;
            }

            case AccentStyle.Opaque:
                hr = _tapService.SetTaskbarAppearance(
                    taskbar,
                    1,
                    appearance.Color.WithAlpha(255).ToAbgr());
                break;

            default:
                hr = _tapService.SetTaskbarAppearance(
                    taskbar,
                    1,
                    appearance.Color.ToAbgr());
                break;
        }

        if (hr < 0)
        {
            Log.Write($"TAP apply failed for 0x{taskbar:X}: 0x{hr:X8}");
        }

        var border = _tapService.SetTaskbarBorderVisibility(taskbar, appearance.ShowLine);
        if (border < 0)
        {
            Log.Write($"TAP border apply failed for 0x{taskbar:X}: 0x{border:X8}");
        }
    }

    private void RestoreDefaultCore()
    {
        Log.Write("Restoring system default taskbar appearance");

        if (_tapService is not null)
        {
            var hr = _tapService.RestoreAllTaskbarsToDefault();
            if (hr < 0)
            {
                Log.Write($"RestoreAllTaskbarsToDefault failed: 0x{hr:X8}");
            }

            return;
        }

        foreach (var taskbar in _taskbars)
        {
            TaskbarNative.RestoreClassic(taskbar);
        }
    }

    private void CleanupTap()
    {
        if (_tapService is null)
        {
            return;
        }

        try
        {
            _tapService.RestoreAllTaskbarsToDefault();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to restore taskbars during cleanup", ex);
        }

        try
        {
            Marshal.ReleaseComObject(_tapService);
        }
        catch
        {
            // ignored
        }

        _tapService = null;
        _useTap = false;
    }

    private void Post(Action action)
    {
        if (_disposed)
        {
            return;
        }

        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    private EngineStatus SetStatus(EngineStatus status)
    {
        _status = status;
        try
        {
            StatusChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Engine status handler failed", ex);
        }

        return status;
    }

    private static string EnsureNativeDll()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "native", "ExplorerTAP.dll");
        if (! File.Exists(source))
        {
            source = Path.Combine(AppContext.BaseDirectory, "ExplorerTAP.dll");
        }

        if (! File.Exists(source))
        {
            throw new FileNotFoundException(
                "未找到 native\\ExplorerTAP.dll。请重新构建或从仓库的 native 目录复制该文件。",
                source);
        }

        var directory = Path.Combine(Path.GetTempPath(), "StatusBarTheme");
        Directory.CreateDirectory(directory);

        var destination = Path.Combine(directory, $"ExplorerTAP-{Environment.ProcessId}.dll");
        if (! File.Exists(destination)
            || new FileInfo(destination).Length != new FileInfo(source).Length)
        {
            try
            {
                File.Copy(source, destination, overwrite: true);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // The current process already has this copy loaded; reuse it.
            }
        }

        return destination;
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}

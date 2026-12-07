using System.Windows;
using System.Windows.Threading;
using StatusBarTheme.Services;

namespace StatusBarTheme;

public partial class App : Application
{
    private const string ShowWindowEventName = @"Local\StatusBarTheme.ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private Thread? _showWindowThread;
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        var startMinimized = e.Args.Any(argument =>
            argument.Equals("--startup", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        _instanceMutex = new Mutex(
            initiallyOwned: true,
            name: @"Local\StatusBarTheme.SingleInstance",
            createdNew: out var createdNew);

        if (! createdNew)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;

            if (! startMinimized)
            {
                try
                {
                    using var showEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                    showEvent.Set();
                }
                catch
                {
                    // The other instance is shutting down; nothing else to do.
                }
            }

            Shutdown();
            return;
        }

        _ownsMutex = true;

        _showWindowEvent = new EventWaitHandle(
            initialState: false,
            mode: EventResetMode.AutoReset,
            name: ShowWindowEventName);

        _showWindowThread = new Thread(() =>
        {
            try
            {
                while (_showWindowEvent.WaitOne())
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (MainWindow is MainWindow window)
                        {
                            window.ShowMainWindow();
                        }
                    }));
                }
            }
            catch
            {
                // Event disposed during shutdown.
            }
        })
        {
            IsBackground = true,
            Name = "StatusBarTheme.ShowWindowListener",
        };
        _showWindowThread.Start();

        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        var window = new MainWindow(startMinimized);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsMutex && _instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch
            {
                // ignored
            }
        }

        _instanceMutex?.Dispose();
        _instanceMutex = null;

        _showWindowEvent?.Dispose();
        _showWindowEvent = null;

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        MessageBox.Show(
            $"发生未处理的错误：\n\n{e.Exception.Message}\n\n详细信息已写入日志：\n{AppPaths.LogFile}",
            "Status Bar Theme",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Log.Error("Unhandled exception", ex);
        }
    }
}

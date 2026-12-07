using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using StatusBarTheme.Models;
using StatusBarTheme.Services;

namespace StatusBarTheme;

public partial class App : Application
{
    private const string ShowWindowEventName = @"Local\StatusBarTheme.ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private Thread? _showWindowThread;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    public MainWindow? MainWindow { get; private set; }

    public static App Instance => (App)Current;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var startMinimized = Environment.GetCommandLineArgs().Any(argument =>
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

            Exit();
            return;
        }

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
                    MainWindow?.DispatcherQueue.TryEnqueue(() => MainWindow?.ShowMainWindow());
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

        AppPaths.EnsureCreated();
        var startupSettings = AppSettings.Load(AppPaths.SettingsFile);
        Loc.Initialize(startupSettings.Language);

        MainWindow = new MainWindow(startMinimized);
        MainWindow.Activate();

        if (startMinimized)
        {
            MainWindow.HideToTray();
        }

        Log.Write("Application started");
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        e.Handled = true;
    }
}

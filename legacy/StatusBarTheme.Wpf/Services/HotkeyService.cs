using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StatusBarTheme.Services;

/// <summary>
/// Registers Ctrl+Alt+1..9 and Ctrl+Alt+Shift+R while the window exists.
/// The HWND survives Hide(), so hotkeys keep working from the tray.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;

    private const int ProfileHotkeyBase = 0x200;
    private const int CycleHotkeyId = 0x300;

    private IntPtr _windowHandle;
    private HwndSource? _source;
    private bool _hooked;
    private bool _disposed;
    private int _failedRegistrations;

    public event Action<int>? ProfileHotkeyPressed;
    public event Action? CycleHotkeyPressed;
    public event Action<int>? RegistrationFailed;

    public void Attach(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _windowHandle = handle;
        _source = HwndSource.FromHwnd(handle);
        if (_source is null)
        {
            return;
        }

        _source.AddHook(WndProc);
        _hooked = true;
        RegisterAll();
    }

    public void RegisterAll()
    {
        if (_windowHandle == IntPtr.Zero || _disposed)
        {
            return;
        }

        UnregisterAll();
        _failedRegistrations = 0;

        for (var index = 0; index < 9; index++)
        {
            if (! RegisterHotKey(
                    _windowHandle,
                    ProfileHotkeyBase + index,
                    ModControl | ModAlt | ModNoRepeat,
                    (uint)('1' + index)))
            {
                _failedRegistrations++;
            }
        }

        if (! RegisterHotKey(
                _windowHandle,
                CycleHotkeyId,
                ModControl | ModAlt | ModShift | ModNoRepeat,
                (uint)'R'))
        {
            _failedRegistrations++;
        }

        if (_failedRegistrations > 0)
        {
            RegistrationFailed?.Invoke(_failedRegistrations);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();

        if (_hooked && _source is not null)
        {
            _source.RemoveHook(WndProc);
            _hooked = false;
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg != WmHotkey)
        {
            return IntPtr.Zero;
        }

        var id = wParam.ToInt32();
        handled = true;

        if (id >= ProfileHotkeyBase && id < ProfileHotkeyBase + 9)
        {
            ProfileHotkeyPressed?.Invoke(id - ProfileHotkeyBase);
        }
        else if (id == CycleHotkeyId)
        {
            CycleHotkeyPressed?.Invoke();
        }

        return IntPtr.Zero;
    }

    private void UnregisterAll()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        for (var index = 0; index < 9; index++)
        {
            UnregisterHotKey(_windowHandle, ProfileHotkeyBase + index);
        }

        UnregisterHotKey(_windowHandle, CycleHotkeyId);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

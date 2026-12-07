using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace StatusBarTheme.Services;

/// <summary>
/// Registers Ctrl+Alt+1..9 and Ctrl+Alt+Shift+R while the window exists.
/// The HWND survives AppWindow.Hide(), so hotkeys keep working from the tray.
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
    private static readonly UIntPtr SubclassId = new(0x53544254); // "STBT"

    private IntPtr _windowHandle;
    private SUBCLASSPROC? _subclassProc;
    private bool _attached;
    private bool _disposed;
    private int _failedRegistrations;

    public event Action<int>? ProfileHotkeyPressed;
    public event Action? CycleHotkeyPressed;
    public event Action<int>? RegistrationFailed;

    public void Attach(Window window)
    {
        var handle = WindowNative.GetWindowHandle(window);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _windowHandle = handle;
        _subclassProc = WndProc;
        _attached = SetWindowSubclass(handle, _subclassProc, SubclassId, IntPtr.Zero);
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

        if (_attached && _windowHandle != IntPtr.Zero && _subclassProc is not null)
        {
            RemoveWindowSubclass(_windowHandle, _subclassProc, SubclassId);
            _attached = false;
        }

        _subclassProc = null;
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        UIntPtr uIdSubclass,
        IntPtr dwRefData)
    {
        if (msg != WmHotkey)
        {
            return DefSubclassProc(hwnd, msg, wParam, lParam);
        }

        var id = wParam.ToInt32();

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

    private delegate IntPtr SUBCLASSPROC(
        IntPtr hWnd,
        uint uMsg,
        IntPtr wParam,
        IntPtr lParam,
        UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        UIntPtr uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

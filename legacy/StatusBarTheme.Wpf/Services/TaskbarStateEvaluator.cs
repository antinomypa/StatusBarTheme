using System.Windows.Threading;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

/// <summary>
/// Lightweight version of TranslucentTB's dynamic state machine.
/// Desktop, visible-window, maximized-window, Start menu and battery saver
/// states are evaluated here. Search and Task View are kept in the profile
/// format but are not evaluated by this demo yet.
/// </summary>
public sealed class TaskbarStateEvaluator : IDisposable
{
    private readonly TaskbarEngine _engine;
    private readonly DispatcherTimer _timer;
    private RuntimeProfile? _profile;
    private AppearanceSettings? _lastApplied;
    private bool _disposed;

    public TaskbarStateEvaluator(TaskbarEngine engine)
    {
        _engine = engine;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(750),
        };
        _timer.Tick += (_, _) => Evaluate();
    }

    public AppearanceSettings? CurrentAppearance => _lastApplied;

    public void Start()
    {
        if (! _disposed)
        {
            _timer.Start();
        }
    }

    public void Stop()
    {
        _timer.Stop();
    }

    public void SetProfile(RuntimeProfile? profile, bool force = false)
    {
        if (force || ! ReferenceEquals(profile, _profile))
        {
            _lastApplied = null;
        }

        _profile = profile;
        Evaluate();
    }

    public void Evaluate()
    {
        if (_disposed || _profile is null || ! _engine.Status.Connected)
        {
            return;
        }

        var windows = TaskbarNative
            .GetUserWindows()
            .Where(window => ! _profile.IgnoredWindows.IsFiltered(window))
            .ToList();

        var appearance = SelectAppearance(windows);
        if (appearance is null)
        {
            return;
        }

        if (_lastApplied is not null && HasSameVisual(_lastApplied, appearance))
        {
            return;
        }

        _lastApplied = appearance;
        _engine.Apply(appearance);
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }

    private AppearanceSettings? SelectAppearance(IReadOnlyList<WindowSnapshot> windows)
    {
        var profile = _profile;
        if (profile is null)
        {
            return null;
        }

        if (profile.BatterySaver.Enabled && TaskbarNative.IsBatterySaverOn())
        {
            return profile.BatterySaver.Appearance;
        }

        if (profile.StartOpened.Enabled && TaskbarNative.IsStartMenuVisible())
        {
            return profile.StartOpened.Appearance;
        }

        var maximized = windows.FirstOrDefault(window => window.IsMaximized);
        if (profile.MaximizedWindow.Enabled && maximized is not null)
        {
            if (profile.MaximizedWindow.HasRules)
            {
                var rule = profile.MaximizedWindow.FindRule(
                    maximized,
                    maximized.IsForeground);
                if (rule is not null)
                {
                    return rule;
                }
            }

            return profile.MaximizedWindow.Appearance;
        }

        if (profile.VisibleWindow.Enabled && windows.Count > 0)
        {
            var foreground = windows.FirstOrDefault(window => window.IsForeground);
            if (profile.VisibleWindow.HasRules && foreground is not null)
            {
                var rule = profile.VisibleWindow.FindRule(foreground, true);
                if (rule is not null)
                {
                    return rule;
                }
            }

            return profile.VisibleWindow.Appearance;
        }

        return profile.Desktop;
    }

    private static bool HasSameVisual(AppearanceSettings left, AppearanceSettings right) =>
        left.Accent == right.Accent
        && left.Color == right.Color
        && left.ShowLine == right.ShowLine
        && left.ShowPeek == right.ShowPeek
        && Math.Abs(left.BlurRadius - right.BlurRadius) < 0.01f;
}

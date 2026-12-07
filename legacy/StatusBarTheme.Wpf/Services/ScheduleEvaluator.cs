using System.Globalization;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

public sealed record ScheduleEvaluation(
    bool IsDay,
    string? CurrentProfileFile,
    bool NextIsDay,
    string? NextProfileFile,
    DateTime? NextTransition,
    DateTime? Sunrise,
    DateTime? Sunset,
    bool UsedFixedFallback);

public static class ScheduleEvaluator
{
    public static ScheduleEvaluation Evaluate(
        ScheduleSettings settings,
        DateTime now,
        TimeZoneInfo timeZone)
    {
        var useSun = string.Equals(settings.Mode, "sun", StringComparison.OrdinalIgnoreCase);
        var events = new List<(DateTime Time, bool IsDay)>();
        DateTime? sunrise = null;
        DateTime? sunset = null;
        var usedFixedFallback = false;

        if (useSun)
        {
            var today = SolarCalculator.Compute(
                now.Date,
                settings.Latitude,
                settings.Longitude,
                timeZone);

            if (today.Sunrise.HasValue && today.Sunset.HasValue)
            {
                sunrise = today.Sunrise.Value.AddMinutes(settings.SunriseOffsetMinutes);
                sunset = today.Sunset.Value.AddMinutes(settings.SunsetOffsetMinutes);
            }
            else
            {
                usedFixedFallback = true;
            }

            for (var dayOffset = -2; dayOffset <= 2; dayOffset++)
            {
                var date = now.Date.AddDays(dayOffset);
                var sun = dayOffset == 0
                    ? today
                    : SolarCalculator.Compute(date, settings.Latitude, settings.Longitude, timeZone);

                if (sun.Sunrise.HasValue)
                {
                    events.Add((sun.Sunrise.Value.AddMinutes(settings.SunriseOffsetMinutes), true));
                }

                if (sun.Sunset.HasValue)
                {
                    events.Add((sun.Sunset.Value.AddMinutes(settings.SunsetOffsetMinutes), false));
                }
            }
        }

        if (! useSun || usedFixedFallback || events.Count < 2)
        {
            usedFixedFallback = useSun;
            events.Clear();

            var dayTime = ParseTime(settings.DayTime, new TimeSpan(7, 0, 0));
            var nightTime = ParseTime(settings.NightTime, new TimeSpan(19, 0, 0));

            for (var dayOffset = -2; dayOffset <= 2; dayOffset++)
            {
                var date = now.Date.AddDays(dayOffset);
                events.Add((date + dayTime, true));
                events.Add((date + nightTime, false));
            }
        }

        events.Sort((left, right) => left.Time.CompareTo(right.Time));

        (DateTime Time, bool IsDay)? previous = null;
        (DateTime Time, bool IsDay)? next = null;

        foreach (var item in events)
        {
            if (item.Time <= now)
            {
                previous = item;
            }
            else
            {
                next = item;
                break;
            }
        }

        var isDay = previous?.IsDay ?? false;
        var nextIsDay = next?.IsDay ?? isDay;

        var currentProfile = isDay
            ? settings.DayProfileFile
            : settings.NightProfileFile;

        var nextProfile = nextIsDay
            ? settings.DayProfileFile
            : settings.NightProfileFile;

        return new ScheduleEvaluation(
            isDay,
            currentProfile,
            nextIsDay,
            nextProfile,
            next?.Time,
            sunrise,
            sunset,
            usedFixedFallback);
    }

    public static TimeSpan ParseTime(string? value, TimeSpan fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (TimeSpan.TryParseExact(
                value.Trim(),
                new[] { @"h\:mm", @"hh\:mm" },
                CultureInfo.InvariantCulture,
                out var exact)
            && exact >= TimeSpan.Zero
            && exact < TimeSpan.FromDays(1))
        {
            return exact;
        }

        if (TimeSpan.TryParse(value.Trim(), CultureInfo.InvariantCulture, out var parsed)
            && parsed >= TimeSpan.Zero
            && parsed < TimeSpan.FromDays(1))
        {
            return parsed;
        }

        return fallback;
    }
}

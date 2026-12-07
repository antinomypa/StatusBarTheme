namespace StatusBarTheme.Services;

public readonly record struct SunTimes(DateTime? Sunrise, DateTime? Sunset);

/// <summary>
/// NOAA solar calculation (the same family of formulas used by many
/// sunrise/sunset implementations, including desktop auto dark-mode tools).
/// </summary>
public static class SolarCalculator
{
    private const double ZenithDegrees = 90.833;
    private const double DegreesToRadians = Math.PI / 180.0;
    private const double RadiansToDegrees = 180.0 / Math.PI;

    public static SunTimes Compute(DateTime date, double latitude, double longitude, TimeZoneInfo timeZone)
    {
        if (latitude is < -89.8 or > 89.8
            || longitude is < -180 or > 180
            || double.IsNaN(latitude)
            || double.IsNaN(longitude))
        {
            return new SunTimes(null, null);
        }

        return new SunTimes(
            ComputeEvent(date, latitude, longitude, timeZone, sunrise: true),
            ComputeEvent(date, latitude, longitude, timeZone, sunrise: false));
    }

    private static DateTime? ComputeEvent(
        DateTime date,
        double latitude,
        double longitude,
        TimeZoneInfo timeZone,
        bool sunrise)
    {
        try
        {
            var dayOfYear = date.DayOfYear;
            var longitudeHour = longitude / 15.0;

            // Approximate time of the event.
            var approximateTime = dayOfYear + (((sunrise ? 6.0 : 18.0) - longitudeHour) / 24.0);

            // Sun's mean anomaly.
            var meanAnomaly = (0.9856 * approximateTime) - 3.289;

            // Sun's true longitude.
            var trueLongitude = meanAnomaly
                + (1.916 * SinDeg(meanAnomaly))
                + (0.020 * SinDeg(2.0 * meanAnomaly))
                + 282.634;
            trueLongitude = Normalize(trueLongitude);

            // Sun's right ascension.
            var rightAscension = RadiansToDegrees * Math.Atan(0.91764 * TanDeg(trueLongitude));
            rightAscension = Normalize(rightAscension);

            // Right ascension needs to be in the same quadrant as true longitude.
            var longitudeQuadrant = Math.Floor(trueLongitude / 90.0) * 90.0;
            var rightAscensionQuadrant = Math.Floor(rightAscension / 90.0) * 90.0;
            rightAscension += longitudeQuadrant - rightAscensionQuadrant;
            rightAscension /= 15.0;

            // Sun's declination.
            var sinDeclination = 0.39782 * SinDeg(trueLongitude);
            var cosDeclination = Math.Cos(Math.Asin(sinDeclination));

            // Sun's local hour angle.
            var cosHourAngle =
                (CosDeg(ZenithDegrees) - (sinDeclination * SinDeg(latitude)))
                / (cosDeclination * CosDeg(latitude));

            if (cosHourAngle > 1.0 || cosHourAngle < -1.0)
            {
                // Polar day or polar night.
                return null;
            }

            var hourAngle = sunrise
                ? 360.0 - (RadiansToDegrees * Math.Acos(cosHourAngle))
                : RadiansToDegrees * Math.Acos(cosHourAngle);
            hourAngle /= 15.0;

            var localMeanTime = hourAngle + rightAscension - (0.06571 * approximateTime) - 6.622;

            // Keep the raw UTC hour (it may be negative or larger than 24).
            // Normalizing it to 0..24 and then converting as a UTC instant
            // shifts sunrise to the next day in eastern timezones.
            var rawUtcHours = localMeanTime - longitudeHour;
            var offset = timeZone.GetUtcOffset(date.AddHours(12));
            var localHours = Normalize(rawUtcHours + offset.TotalHours, 24.0);
            return date.Date.AddHours(localHours);
        }
        catch
        {
            return null;
        }
    }

    private static double Normalize(double value, double range = 360.0)
    {
        value %= range;
        return value < 0 ? value + range : value;
    }

    private static double SinDeg(double degrees) => Math.Sin(degrees * DegreesToRadians);

    private static double CosDeg(double degrees) => Math.Cos(degrees * DegreesToRadians);

    private static double TanDeg(double degrees) => Math.Tan(degrees * DegreesToRadians);
}

using System;
using UnityEngine;

/// <summary>
/// The five daily prayer times for a place and date, by the usual astronomical method: the sun's
/// declination and the equation of time give midday, and the times are where the sun stands at a set
/// angle. Defaults follow what is used in Pakistan: Fajr and Isha at 18 degrees below the horizon
/// (University of Islamic Sciences, Karachi) and the Hanafi time for Asr (shadow twice the height).
/// Times are local clock hours for the given time zone, without daylight saving.
/// </summary>
public static class PrayerTimes
{
    public enum Prayer { Fajr, Dhuhr, Asr, Maghrib, Isha }
    public enum AsrRule { Hanafi, Standard }

    public static readonly string[] Names = { "Fajr", "Dhuhr", "Asr", "Maghrib", "Isha" };

    /// <summary>The Friday prayer, prayed at a masjid in place of Dhuhr and at its time.</summary>
    public const string Friday = "Jumu'ah";

    /// <summary>What a prayer is called: Dhuhr is Jumu'ah on a Friday, where there is a congregation to pray it with.</summary>
    public static string Name(Prayer p, DateTime date, bool atMasjid) =>
        p == Prayer.Dhuhr && atMasjid && date.DayOfWeek == DayOfWeek.Friday ? Friday : Names[(int)p];

    /// <summary>Islamabad: the map's origin, Pakistan Standard Time.</summary>
    public const double Latitude = 33.71952, Longitude = 73.06534, TimeZone = 5.0;
    /// <summary>The way to the Kaaba from here, in degrees from north (great circle): a little south of west.</summary>
    public static readonly float Qibla = Bearing(Latitude, Longitude, 21.4225, 39.8262);

    static float Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, d = (lon2 - lon1) * r;
        double y = Math.Sin(d) * Math.Cos(lat2 * r), x = Math.Cos(lat1 * r) * Math.Sin(lat2 * r) - Math.Sin(lat1 * r) * Math.Cos(lat2 * r) * Math.Cos(d);
        return (float)((Math.Atan2(y, x) / r + 360) % 360);
    }

    public const double FajrAngle = 18.0, IshaAngle = 18.0, RiseSetAngle = 0.833;

    /// <summary>One day's times, in hours after local midnight (Sunrise is not a prayer, but ends Fajr).</summary>
    public struct Day
    {
        public double fajr, sunrise, dhuhr, asr, maghrib, isha;

        public double this[Prayer p] => p switch
        {
            Prayer.Fajr => fajr, Prayer.Dhuhr => dhuhr, Prayer.Asr => asr, Prayer.Maghrib => maghrib, _ => isha,
        };

        /// <summary>When the time for a prayer ends: Fajr at sunrise, Isha at the next Fajr (taken as midnight + Fajr).</summary>
        public double End(Prayer p) => p switch
        {
            Prayer.Fajr => sunrise, Prayer.Dhuhr => asr, Prayer.Asr => maghrib, Prayer.Maghrib => isha, _ => 24.0 + fajr,
        };

        public override string ToString() =>
            $"Fajr {Clock(fajr)}, sunrise {Clock(sunrise)}, Dhuhr {Clock(dhuhr)}, Asr {Clock(asr)}, Maghrib {Clock(maghrib)}, Isha {Clock(isha)}";
    }

    public static Day For(DateTime date, AsrRule asr = AsrRule.Hanafi, double lat = Latitude, double lon = Longitude, double zone = TimeZone)
    {
        double jd = Julian(date.Year, date.Month, date.Day) - lon / (15.0 * 24.0);
        // first guesses, as fractions of a day, then one refinement with the sun where it is at those times
        double[] t = { 5, 6, 12, 13, 18, 18 };
        for (int pass = 0; pass < 2; pass++)
        {
            double[] f = Array.ConvertAll(t, h => h / 24.0);
            t = new[]
            {
                SunAngleTime(jd, FajrAngle, f[0], lat, true),
                SunAngleTime(jd, RiseSetAngle, f[1], lat, true),
                MidDay(jd, f[2]),
                AsrTime(jd, asr == AsrRule.Hanafi ? 2 : 1, f[3], lat),
                SunAngleTime(jd, RiseSetAngle, f[4], lat, false),
                SunAngleTime(jd, IshaAngle, f[5], lat, false),
            };
        }
        double shift = zone - lon / 15.0;
        return new Day
        {
            fajr = Hour(t[0] + shift), sunrise = Hour(t[1] + shift), dhuhr = Hour(t[2] + shift),
            asr = Hour(t[3] + shift), maghrib = Hour(t[4] + shift), isha = Hour(t[5] + shift),
        };
    }

    // ------------------------------------------------------------------ astronomy
    static double Julian(int year, int month, int day)
    {
        if (month <= 2) { year--; month += 12; }
        double a = Math.Floor(year / 100.0), b = 2 - a + Math.Floor(a / 4.0);
        return Math.Floor(365.25 * (year + 4716)) + Math.Floor(30.6001 * (month + 1)) + day + b - 1524.5;
    }

    /// <summary>The sun's declination (degrees) and the equation of time (hours) at a Julian day.</summary>
    static (double decl, double eqt) Sun(double jd)
    {
        double d = jd - 2451545.0;
        double g = Fix(357.529 + 0.98560028 * d, 360);
        double q = Fix(280.459 + 0.98564736 * d, 360);
        double l = Fix(q + 1.915 * Sin(g) + 0.020 * Sin(2 * g), 360);
        double e = 23.439 - 0.00000036 * d;
        double ra = Fix(ATan2(Cos(e) * Sin(l), Cos(l)) / 15.0, 24);
        return (ASin(Sin(e) * Sin(l)), q / 15.0 - ra);
    }

    static double MidDay(double jd, double time) => Fix(12 - Sun(jd + time).eqt, 24);

    static double SunAngleTime(double jd, double angle, double time, double lat, bool beforeNoon)
    {
        double decl = Sun(jd + time).decl, noon = MidDay(jd, time);
        double c = (-Sin(angle) - Sin(decl) * Sin(lat)) / (Cos(decl) * Cos(lat));
        double h = ACos(Math.Clamp(c, -1.0, 1.0)) / 15.0;
        return noon + (beforeNoon ? -h : h);
    }

    static double AsrTime(double jd, int factor, double time, double lat)
    {
        double decl = Sun(jd + time).decl;
        double angle = -ACot(factor + Tan(Math.Abs(lat - decl)));
        return SunAngleTime(jd, angle, time, lat, false);
    }

    const double Rad = Math.PI / 180.0;
    static double Sin(double d) => Math.Sin(d * Rad);
    static double Cos(double d) => Math.Cos(d * Rad);
    static double Tan(double d) => Math.Tan(d * Rad);
    static double ASin(double x) => Math.Asin(x) / Rad;
    static double ACos(double x) => Math.Acos(x) / Rad;
    static double ATan2(double y, double x) => Math.Atan2(y, x) / Rad;
    static double ACot(double x) => Math.Atan(1.0 / x) / Rad;
    static double Fix(double a, double b) { a -= b * Math.Floor(a / b); return a < 0 ? a + b : a; }
    static double Hour(double h) => Fix(h, 24);

    /// <summary>Hours after midnight as a 24-hour clock, rounded to the minute.</summary>
    public static string Clock(double hours)
    {
        int m = (int)Math.Round(Fix(hours, 24) * 60.0) % (24 * 60);
        return $"{m / 60:00}:{m % 60:00}";
    }
}

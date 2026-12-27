using System.Globalization;
using UnityEngine;

/// <summary>
/// What a delivery pays, in Pakistani rupees: a fare for the distance, a little more for arriving early
/// without incident, less for being late or for a damaged parcel, and a small tip when trust is high.
/// </summary>
public static class Fare
{
    public const int Base = 120, PerKm = 90;
    /// <summary>Most extra for arriving early (share of the fare), earned in full at half the allowance or sooner.</summary>
    public const float EarlyShare = 0.15f;
    /// <summary>Most taken off for lateness, reached when the job would be cancelled (1.5x the allowance).</summary>
    public const float LateShare = 0.5f;
    /// <summary>Tip at trust 100 (share of the fare), nothing at 50 or below.</summary>
    public const float TipShare = 0.1f;

    public struct Result
    {
        public int distance, early, late, care, tip, total;

        public override string ToString()
        {
            var s = $"fare {Rs(distance)}";
            if (early > 0) s += $" + early {Rs(early)}";
            if (late > 0) s += $" - late {Rs(late)}";
            if (care > 0) s += $" - damage {Rs(care)}";
            if (tip > 0) s += $" + tip {Rs(tip)}";
            return s + $" = {Rs(total)}";
        }
    }

    /// <summary>The fare for the distance alone, as offered before the job is taken.</summary>
    public static int ForDistance(float metres) => Mathf.RoundToInt(Base + PerKm * metres / 1000f);

    /// <param name="metres">route length along the lanes</param>
    /// <param name="seconds">time from taking the parcel to delivering it</param>
    /// <param name="allowance">time allowed for the route</param>
    /// <param name="parcel">condition of the parcel, 0..1</param>
    /// <param name="trust">trust rating at delivery, before this delivery changes it</param>
    /// <param name="incidents">people or vehicles hit and red lights run on the way: no early bonus then</param>
    public static Result Compute(float metres, float seconds, float allowance, float parcel, int trust, int incidents)
    {
        var r = new Result { distance = ForDistance(metres) };
        float f = r.distance;
        if (seconds <= allowance && incidents == 0)
            r.early = Mathf.RoundToInt(f * EarlyShare * Mathf.Clamp01((allowance - seconds) / (allowance * 0.5f)));
        if (seconds > allowance)
            r.late = Mathf.RoundToInt(f * LateShare * Mathf.Clamp01((seconds - allowance) / (allowance * 0.5f)));
        r.care = Mathf.RoundToInt(f * (1f - Mathf.Clamp01(parcel)));
        r.tip = Mathf.RoundToInt(f * TipShare * Mathf.Clamp01((trust - 50) / 50f));
        r.total = Mathf.Max(0, r.distance + r.early - r.late - r.care + r.tip);
        return r;
    }

    public static string Rs(long rupees) => "Rs " + rupees.ToString("N0", CultureInfo.InvariantCulture);
}

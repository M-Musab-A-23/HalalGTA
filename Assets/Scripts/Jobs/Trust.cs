using UnityEngine;

/// <summary>
/// The trust rating, 0 to 100: what customers and the parcel desk think of the driver. It rises for
/// careful, punctual work and falls for lateness and for endangering people. Each rule is one number here.
/// </summary>
public static class Trust
{
    public const int Start = 50, Min = 0, Max = 100;

    public enum Event { OnTime, Careful, Late, Cancelled, HitPerson, HitCar, RedLight }

    public static int Change(Event e) => e switch
    {
        Event.OnTime => 5,          // delivered within the allowance
        Event.Careful => 3,         // and with no incident and the parcel at 90 % or better
        Event.Late => -4,           // delivered after the allowance
        Event.Cancelled => -10,     // not delivered at all: it went back to the sender
        Event.HitPerson => -15,     // struck someone on foot with the vehicle
        Event.HitCar => -5,         // struck another vehicle
        Event.RedLight => -4,       // drove through a red signal
        _ => 0,
    };

    public static int Apply(int trust, Event e) => Mathf.Clamp(trust + Change(e), Min, Max);

    public static string Describe(Event e) => e switch
    {
        Event.OnTime => "on time",
        Event.Careful => "careful driving, parcel in good shape",
        Event.Late => "late",
        Event.Cancelled => "parcel not delivered",
        Event.HitPerson => "you hit someone on foot",
        Event.HitCar => "you hit another vehicle",
        Event.RedLight => "you drove through a red light",
        _ => e.ToString(),
    };

    /// <summary>Knocks below this (m/s, along the contact) do the parcel no harm: kerbs, a nudge while parking.</summary>
    public const float KnockFree = 4f;

    /// <summary>Share of the parcel's condition lost to one knock of the given speed (8 m/s, about 30 km/h into a wall, costs a quarter).</summary>
    public static float Damage(float knock) => knock <= KnockFree ? 0f : Mathf.Min(1f, (knock - KnockFree) * 0.06f);

    /// <summary>The delivery counts as careful: no incident on the way and the parcel at 90 % or more.</summary>
    public static bool Careful(int incidents, float parcel) => incidents == 0 && parcel >= 0.9f;
}

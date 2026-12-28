using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Short hints for a new player: what J, G, M, P, L and Q/E are for, each shown once, at the first moment it
/// is of use, and not at all if the key has been used already. Which ones have been shown is kept with the
/// settings; a new game shows them again.
/// </summary>
public class FirstHints : MonoBehaviour
{
    public enum Hint { Job, Map, Missions, Pray, Lights, Indicators }

    public PlayerDriver player;
    /// <summary>At least this long (seconds) between two hints.</summary>
    public const float Pause = 12f;
    float since = Pause - 4f, driven;

    public static bool Seen(Hint h) => (GameSettings.Current.hintsSeen & (1 << (int)h)) != 0;

    static void Mark(Hint h)
    {
        if (Seen(h)) return;
        var s = GameSettings.Current;
        s.hintsSeen |= 1 << (int)h;
        if (Application.isPlaying && SaveStore.Allowed(Environment.GetCommandLineArgs())) s.Save(GameSettings.Path, out _);
    }

    public static string Text(Hint h) => h switch
    {
        Hint.Job => $"Deliveries: go to the green light, then {GameKeys.Name(GameKeys.Act.Job)} takes the parcel",
        Hint.Map => $"{GameKeys.Name(GameKeys.Act.Map)} opens the map of the city; click on it to set a waypoint",
        Hint.Missions => $"{GameKeys.Name(GameKeys.Act.Missions)} shows the missions: ambulance runs, a rescue and community work",
        Hint.Pray => $"It is a prayer time. {GameKeys.Name(GameKeys.Act.Pray)} prays, on foot; at a masjid with the congregation",
        Hint.Lights => $"It is dark: {GameKeys.Name(GameKeys.Act.Headlights)} turns the headlights on",
        _ => $"{GameKeys.Name(GameKeys.Act.IndicateLeft)} and {GameKeys.Name(GameKeys.Act.IndicateRight)} show left and right before a turn",
    };

    void Update()
    {
        if (!player || !player.enabled || Hud.Hidden || Prayers.Busy) return;
        if (GameKeys.Down(GameKeys.Act.Job)) Mark(Hint.Job);
        if (GameKeys.Down(GameKeys.Act.Map)) Mark(Hint.Map);
        if (GameKeys.Down(GameKeys.Act.Missions)) Mark(Hint.Missions);
        if (GameKeys.Down(GameKeys.Act.Pray)) Mark(Hint.Pray);
        if (player.Vehicle && GameKeys.Down(GameKeys.Act.Headlights)) Mark(Hint.Lights);
        if (player.Vehicle && (GameKeys.Down(GameKeys.Act.IndicateLeft) || GameKeys.Down(GameKeys.Act.IndicateRight))) Mark(Hint.Indicators);
        Tick(Time.deltaTime);
    }

    /// <summary>One step (public for tests): shows the next hint that is of use now.</summary>
    public Hint? Tick(float dt)
    {
        since += dt;
        var car = player ? player.Vehicle : null;
        driven = car && car.SpeedKmh > 10f ? driven + dt : driven;
        if (since < Pause || HudText.Messages.Now != null) return null;
        foreach (Hint h in Enum.GetValues(typeof(Hint)))
        {
            if (Seen(h) || !Useful(h, car)) continue;
            HudText.Messages.Post(Text(h), 7f);
            Mark(h);
            since = 0f;
            return h;
        }
        return null;
    }

    bool Useful(Hint h, CarController car)
    {
        var jobs = JobBoard.Current;
        switch (h)
        {
            case Hint.Job: return jobs && jobs.Job != null && jobs.Now == JobBoard.State.Offered && !jobs.Suspended;
            case Hint.Map: return MapHud.Current;
            case Hint.Missions: return MissionBoard.Current && MissionBoard.Current.Active == null && !(jobs && jobs.Now == JobBoard.State.Carrying);
            case Hint.Pray: return !car && Prayers.Current && Prayers.Current.Offer() != null;
            case Hint.Lights: return car && DayNight.Current && DayNight.Current.Night > 0.5f && car.TryGetComponent<VehicleLights>(out var l) && !l.headlights;
            default: return car && driven > 15f;
        }
    }
}

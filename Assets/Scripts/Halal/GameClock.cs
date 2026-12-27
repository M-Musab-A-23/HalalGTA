using System;
using System.Globalization;
using UnityEngine;

/// <summary>
/// The game's own date and time of day. It runs while the game runs (not while a menu pauses it): one
/// game day takes Settings.dayMinutes real minutes (48 by default, so a game minute is two seconds).
/// A new game starts at 08:00 on the computer's date. Only the clock moves: the sun and lighting stay
/// as they are. Prayer times and the zakat year follow this clock.
/// </summary>
public class GameClock : MonoBehaviour
{
    static GameClock current;
    public static GameClock Current => current ? current : current = FindFirstObjectByType<GameClock>();

    /// <summary>Whole days since 1 January of year 1 (DateTime's day number).</summary>
    public int Day { get; private set; }
    /// <summary>Minutes after midnight, 0 to 1440.</summary>
    public double Minute { get; private set; }
    [Tooltip("Real minutes for one game day.")]
    public float dayMinutes = 48f;
    /// <summary>Set by the benchmark and the menus: the clock stands still.</summary>
    public bool frozen;

    public const double StartMinute = 8 * 60;
    public DateTime Date => new DateTime((long)Day * TimeSpan.TicksPerDay);
    public DateTime Now => Date.AddMinutes(Minute);
    public double Hours => Minute / 60.0;
    /// <summary>Game minutes per real second.</summary>
    public double Rate => 1440.0 / (Mathf.Max(1f, dayMinutes) * 60.0);

    void Awake() { current = this; if (Day == 0) NewGame(DateTime.Now.Date); }
    void OnDestroy() { if (current == this) current = null; }

    public void NewGame(DateTime date) => Set(date.Date, StartMinute);

    public void Set(DateTime date, double minute)
    {
        Day = (int)(date.Date.Ticks / TimeSpan.TicksPerDay);
        Minute = 0;
        Advance(minute);
    }

    public void Set(int day, double minute)
    {
        Day = Mathf.Max(1, day);
        Minute = 0;
        Advance(Math.Max(0, minute));
    }

    void Update()
    {
        if (!frozen) Advance(Time.deltaTime * Rate);
    }

    /// <summary>Moves the clock on by game minutes (tests run it with their own steps).</summary>
    public void Advance(double minutes)
    {
        if (minutes <= 0 || double.IsNaN(minutes)) return;
        Minute += minutes;
        while (Minute >= 1440) { Minute -= 1440; Day++; }
    }

    public string Text => Now.ToString("ddd d MMM  HH:mm", CultureInfo.InvariantCulture);
}

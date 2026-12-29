using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

/// <summary>
/// Prayer-time reminders. The five times come from PrayerTimes for Islamabad on the game clock's date.
/// A reminder shows a few game minutes before each time ("Asr in 10 min, nearest masjid ..."), and again
/// when the time comes. On foot, while a prayer's time lasts, P prays it: the player stands still for a
/// few seconds and the clock moves on by the time a prayer takes. At a masjid it is prayed with the
/// congregation. Delivery and mission timers do not run while praying. Nothing is lost by not praying:
/// the game reminds, it never scolds.
/// On Fridays the Dhuhr reminder is for Jumu'ah and names the nearest masjid; at a masjid Jumu'ah is prayed,
/// elsewhere Dhuhr. Both are kept as Dhuhr in the save.
/// Optionally (settings) the real prayer times in Islamabad are shown too, from the computer's clock.
/// </summary>
public class Prayers : MonoBehaviour
{
    [Serializable]
    public class Masjid
    {
        public string name;
        public Vector2 near;
        [Tooltip("Middle of the masjid's own ground and how far it reaches (0: only the door counts).")]
        public Vector2 plot;
        public float plotRadius;
    }

    public List<Masjid> masjids = new();
    public PlayerDriver player;
    static string prayKey => GameKeys.Name(GameKeys.Act.Pray);
    [Tooltip("Real seconds the prayer takes on screen.")]
    public float praySeconds = 10f;
    [Tooltip("Game minutes the clock moves on for a prayer.")]
    public double prayMinutes = 10;
    [Tooltip("How close (m) to a masjid's door counts as praying there.")]
    public float masjidReach = 25f;

    static Prayers current;
    public static Prayers Current => current ? current : current = FindFirstObjectByType<Prayers>();

    /// <summary>A masjid as it lies on this map: the open ground at its door, beside the footway.</summary>
    public class Place { public string name; public Vector3 point; public Vector2 plot; public float plotRadius; }
    public List<Place> Places { get; private set; } = new();

    // settings
    public bool reminders = true;
    public int leadMinutes = 10;
    public PrayerTimes.AsrRule asrRule = PrayerTimes.AsrRule.Hanafi;
    public bool realReminders;

    // record (saved)
    public int prayed, prayedAtMasjid;

    /// <summary>While true the player is praying: job and mission clocks stand still.</summary>
    public static bool Busy => current && current.busyUntil > 0f;

    PrayerTimes.Day today;
    int todayNumber = -1;
    PrayerTimes.AsrRule todayRule;
    readonly HashSet<string> said = new();           // reminders already shown, "day:prayer:kind"
    readonly HashSet<string> done = new();           // prayers prayed, "day:prayer"
    float busyUntil, busyTimer;
    PrayerTimes.Prayer praying;
    bool prayingAtMasjid;
    public string Message { get; private set; }
    float messageUntil;
    public readonly List<string> Log = new();

    void Awake() { current = this; useGUILayout = false; }
    void OnDestroy() { if (current == this) current = null; }

    void Start()
    {
        var net = FindFirstObjectByType<SliceNetwork>();
        if (net && net.Built != null) Setup(net.Built.footways, null);
    }

    /// <summary>Puts every masjid door on open ground at the nearest footway point. Returns how many were placed.</summary>
    public int Setup(IList<WalkNode> footways, System.Text.StringBuilder log)
    {
        Places = new List<Place>();
        foreach (var m in masjids)
        {
            var stop = JobBoard.SnapPlace(new JobBoard.Place { name = m.name, near = m.near }, footways, null, 0f, log);
            if (stop == null) { log?.AppendLine($"INFO  {m.name}: no open footway point near {m.near}"); continue; }
            // no footway leads to some masjids: there the point is the open ground before the gate
            if (m.plotRadius > 0f && (new Vector2(stop.point.x, stop.point.z) - m.near).magnitude > masjidReach)
            {
                var gate = new Vector3(m.near.x, SliceBenchmark.GroundY(m.near.x, m.near.y), m.near.y);
                if (!float.IsNaN(gate.y) && JobBoard.OpenGround(gate, out _)) stop.point = gate;
                else log?.AppendLine($"INFO  {m.name}: the ground before the gate cannot be used");
            }
            Places.Add(new Place { name = m.name, point = stop.point, plot = m.plot, plotRadius = m.plotRadius });
        }
        return Places.Count;
    }

    // ------------------------------------------------------------------ times
    public PrayerTimes.Day Today(int day)
    {
        if (day != todayNumber || todayRule != asrRule)
        {
            todayNumber = day;
            todayRule = asrRule;
            today = PrayerTimes.For(new DateTime((long)day * TimeSpan.TicksPerDay), asrRule);
        }
        return today;
    }

    /// <summary>The prayer whose time it is now (and the day it belongs to), or null between Fajr's end at sunrise and Dhuhr.</summary>
    public PrayerTimes.Prayer? Within(int day, double hours, out int ofDay)
    {
        ofDay = day;
        var t = Today(day);
        foreach (PrayerTimes.Prayer p in Enum.GetValues(typeof(PrayerTimes.Prayer)))
            if (hours >= t[p] && hours < t.End(p)) return p;
        // after midnight, before Fajr: still the night of yesterday's Isha
        if (hours < t.fajr) { ofDay = day - 1; return PrayerTimes.Prayer.Isha; }
        return null;
    }

    /// <summary>The next prayer time from now, with its day and hour.</summary>
    public (PrayerTimes.Prayer p, int day, double at) Next(int day, double hours)
    {
        var t = Today(day);
        foreach (PrayerTimes.Prayer p in Enum.GetValues(typeof(PrayerTimes.Prayer)))
            if (t[p] > hours) return (p, day, t[p]);
        return (PrayerTimes.Prayer.Fajr, day + 1, PrayerTimes.For(new DateTime((long)(day + 1) * TimeSpan.TicksPerDay), asrRule).fajr);
    }

    static DateTime DateOf(int day) => new((long)day * TimeSpan.TicksPerDay);

    /// <summary>The player is at a masjid's door (praying there is with the congregation).</summary>
    public bool AtMasjid(out Place place)
    {
        float away = 0f;
        place = player ? Nearest(player.transform.position, out away) : null;
        if (place != null && away > masjidReach) place = null;
        return place != null;
    }

    public bool Prayed(int day, PrayerTimes.Prayer p) => done.Contains($"{day}:{p}");

    // ------------------------------------------------------------------ each frame
    void Update()
    {
        var clock = GameClock.Current;
        if (!clock || !player) return;
        if (GameKeys.Down(GameKeys.Act.Pray) && Time.timeScale > 0f) TryPray();
        Tick(Time.deltaTime, clock.Day, clock.Hours, DateTime.Now);
    }

    /// <summary>One step (public for tests): reminders for the game clock and, if set, the real one; the prayer under way.</summary>
    public void Tick(float dt, int day, double hours, DateTime real)
    {
        if (Message != null && Application.isPlaying && Time.time > messageUntil) Message = null;
        if (busyUntil > 0f)
        {
            busyTimer += dt;
            if (busyTimer >= busyUntil) Finish();
            else if (player && player.TryGetComponent<PlayerCharacter>(out var praying)) praying.Pray(Progress);
            return;
        }
        if (reminders) Remind(day, hours);
        if (realReminders) RemindReal(real);
    }

    void Remind(int day, double hours)
    {
        var t = Today(day);
        foreach (PrayerTimes.Prayer p in Enum.GetValues(typeof(PrayerTimes.Prayer)))
        {
            double at = t[p];
            string name = PrayerTimes.Name(p, DateOf(day), true);      // on a Friday the reminder is for Jumu'ah
            bool friday = name == PrayerTimes.Friday;
            if (hours >= at - leadMinutes / 60.0 && hours < at && said.Add($"{day}:{p}:soon"))
                Say($"{name} in {Mathf.CeilToInt((float)((at - hours) * 60.0))} min ({PrayerTimes.Clock(at)}).{NearestText()}", 8f);
            else if (hours >= at && hours < Math.Min(t.End(p), at + 0.25) && !Prayed(day, p) && said.Add($"{day}:{p}:now"))
                Say($"It is time for {name} ({PrayerTimes.Clock(at)}).{(friday ? $"{NearestText()} There, on foot, {prayKey}: pray." : $" On foot, {prayKey}: pray.{NearestText()}")}", 8f);
        }
    }

    readonly HashSet<string> realSaid = new();

    void RemindReal(DateTime real)
    {
        var t = PrayerTimes.For(real.Date, asrRule);
        double hours = real.TimeOfDay.TotalHours;
        foreach (PrayerTimes.Prayer p in Enum.GetValues(typeof(PrayerTimes.Prayer)))
        {
            double at = t[p];
            if (hours >= at - leadMinutes / 60.0 && hours < at + 0.05 && realSaid.Add($"{real:yyyyMMdd}:{p}"))
                Say($"Real time: {PrayerTimes.Name(p, real, true)} in Islamabad is at {PrayerTimes.Clock(at)}. A good moment for a break (Esc pauses the game).", 12f);
        }
    }

    public Place Nearest(Vector3 at, out float metres)
    {
        Place best = null;
        metres = float.MaxValue;
        foreach (var m in Places)
        {
            float d = SliceGeo.Flat(m.point - at).magnitude;
            if (m.plotRadius > 0f) d = Mathf.Min(d, Mathf.Max(0f, (new Vector2(at.x, at.z) - m.plot).magnitude - m.plotRadius));   // in its courtyard is at the masjid
            if (d < metres) { metres = d; best = m; }
        }
        return best;
    }

    string NearestText()
    {
        if (!player) return "";
        var m = Nearest(player.transform.position, out float d);
        return m == null ? "" : $" Nearest masjid: {m.name}, {JobBoard.Distance(d)}.";
    }

    // ------------------------------------------------------------------ praying
    /// <summary>What P would do now, for the hint line (null when nothing).</summary>
    public string Offer()
    {
        var clock = GameClock.Current;
        if (!clock || !player || player.Vehicle || Busy) return null;
        var p = Within(clock.Day, clock.Hours, out int ofDay);
        if (p == null || Prayed(ofDay, p.Value)) return null;
        bool there = AtMasjid(out var m);
        return $"{prayKey}: pray {PrayerTimes.Name(p.Value, DateOf(ofDay), there)}{(there ? $" at {m.name}" : "")}";
    }

    /// <summary>Starts praying the prayer whose time it is, on foot. False (and why, on screen) if not now.</summary>
    public bool TryPray()
    {
        var clock = GameClock.Current;
        if (!clock || !player || Busy) return false;
        if (player.Vehicle) { Say("Stop and get out to pray"); return false; }
        var p = Within(clock.Day, clock.Hours, out int ofDay);
        bool there = AtMasjid(out var m);
        if (p == null) { var n = Next(clock.Day, clock.Hours); Say($"The next prayer is {PrayerTimes.Name(n.p, DateOf(n.day), there)} at {PrayerTimes.Clock(n.at)}"); return false; }
        if (Prayed(ofDay, p.Value)) { Say($"{PrayerTimes.Name(p.Value, DateOf(ofDay), there)} is already prayed"); return false; }
        praying = p.Value;
        prayDay = ofDay;
        prayingAtMasjid = there;
        prayingWhere = there ? m.name : null;
        prayingName = PrayerTimes.Name(praying, DateOf(ofDay), there);
        busyTimer = 0f;
        busyUntil = Mathf.Max(0.01f, praySeconds);
        var pc = player.GetComponent<PlayerCharacter>();
        if (pc) { inputWas = pc.acceptInput; pc.acceptInput = false; pc.wish = Vector3.zero; pc.Pray(0f); }
        return true;
    }

    /// <summary>How far the prayer under way has come, 0 to 1.</summary>
    public float Progress => busyUntil > 0f ? Mathf.Clamp01(busyTimer / busyUntil) : 0f;

    int prayDay;
    string prayingWhere, prayingName;
    bool inputWas = true;

    void Finish()
    {
        busyUntil = 0f;
        done.Add($"{prayDay}:{praying}");
        prayed++;
        if (prayingAtMasjid) prayedAtMasjid++;
        var clock = GameClock.Current;
        if (clock) clock.Advance(prayMinutes);
        var pc = player ? player.GetComponent<PlayerCharacter>() : null;
        if (pc) { pc.acceptInput = inputWas; pc.StopPraying(); }
        string text = $"{prayingName} prayed{(prayingWhere != null ? $" with the congregation at {prayingWhere}" : "")}";
        Log.Add(text);
        Say(text, 5f);
        JobBoard.Current?.SaveGame();
    }

    /// <summary>Prayers done on the given day and the day before, for the save ("day:prayer"); older ones no longer matter.</summary>
    public string[] DoneList(int today) => done.Where(s => int.TryParse(s.Split(':')[0], out int d) && d >= today - 1).ToArray();
    public void Restore(string[] list, int prayedCount, int atMasjid)
    {
        done.Clear();
        said.Clear();
        if (list != null) foreach (var s in list) done.Add(s);
        prayed = prayedCount;
        prayedAtMasjid = atMasjid;
    }

    public void Say(string text, float seconds = 4f)
    {
        Message = text;
        messageUntil = Application.isPlaying ? Time.time + seconds : float.MaxValue;
        HudText.Messages.Post(text, seconds);
    }

    // ------------------------------------------------------------------ on screen
    /// <summary>The game time and the next prayer (HudText draws it at the top right).</summary>
    public string ClockLine()
    {
        var clock = GameClock.Current;
        if (!clock) return null;
        var n = Next(clock.Day, clock.Hours);
        return $"{clock.Text}   Next: {PrayerTimes.Name(n.p, DateOf(n.day), AtMasjid(out _))} {PrayerTimes.Clock(n.at)}";
    }

    /// <summary>While praying: the name of the prayer and how far it has come, above the figure.</summary>
    public void DrawProgress(GUIStyle style, float line)
    {
        float w = Mathf.Min(Screen.width * 0.5f, style.fontSize * 30f);
        var box = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.2f, w, line * 1.9f);
        Hud.Box(box, new Color(0.02f, 0.05f, 0.04f, 0.6f));
        Hud.Label(style, new Rect(box.x, box.y + line * 0.1f, w, line), $"Praying {prayingName}{(prayingWhere != null ? $" at {prayingWhere}" : "")}", TextAnchor.MiddleCenter, Color.white);
        var bar = new Rect(box.x + 16f, box.y + line * 1.35f, w - 32f, Mathf.Max(4f, line * 0.18f));
        Hud.Box(bar, new Color(1f, 1f, 1f, 0.2f));
        bar.width *= Progress;
        Hud.Box(bar, new Color(0.55f, 0.95f, 0.7f, 0.95f));
    }
}

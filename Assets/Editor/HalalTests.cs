using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests for the halal systems: prayer times and reminders, praying, the game clock (and, in the later
/// parts, zakat and sadaqah, missions, menus and settings). Reports in Verification/Halal.
/// Batch: -executeMethod HalalTests.RunAll
/// </summary>
public static partial class HalalTests
{
    internal const string Folder = "Verification/Halal";

    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }
    static void Info(string what) => log.AppendLine("INFO  " + what);

    static bool Report(string title, string file, Action body)
    {
        log = new StringBuilder();
        ok = true;
        try { body(); }
        catch (Exception e) { Check(false, "stopped by an error: " + e); }
        finally { SaveStore.PathOverride = null; }
        Directory.CreateDirectory(Folder);
        log.Insert(0, $"{title} - {(ok ? "PASS" : "FAIL")}  ({DateTime.Now:yyyy-MM-dd HH:mm})\n");
        File.WriteAllText($"{Folder}/{file}", log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    internal static string TestSave => Path.GetFullPath($"{Folder}/test_save.json");

    static void UseTestSave()
    {
        Directory.CreateDirectory(Folder);
        SaveStore.PathOverride = TestSave;
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(TestSave), Path.GetFileName(TestSave) + "*")) File.Delete(f);      // with .tmp, .bak and .bad copies
    }

    /// <summary>The map with lanes and footways built, the player on foot at the start, the job board and the halal systems set up as the builders make them.</summary>
    static SliceNetwork OpenMap(out PlayerDriver driver, out JobBoard board, out GameObject halal)
    {
        UseTestSave();
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, true);
        Physics.SyncTransforms();
        driver = Object.FindFirstObjectByType<PlayerDriver>();
        driver.GetComponent<PlayerCharacter>().Init();
        foreach (var c in Object.FindFirstObjectByType<VehicleSwitcher>().cars) { c.Prepare(); c.brake = 1f; }
        board = JobBuilder.Ensure();
        board.Setup(net.Built.footways, net.Built.lanes.SelectMany(l => l.nodes), null);
        board.player = driver;
        board.TrustScore = Trust.Start; board.Wallet = 0; board.JobsDone = 0;
        halal = HalalBuilder.Ensure();
        var prayers = halal.GetComponent<Prayers>();
        var setup = new StringBuilder();
        int placed = prayers.Setup(net.Built.footways, setup);
        log.Append(setup);
        Check(placed == prayers.masjids.Count, $"every masjid door placed on the footway ({placed} of {prayers.masjids.Count})");
        return net;
    }

    static void Close(SliceNetwork net) { if (net) net.Clear(); }

    static Vector3 Flat(Vector3 v) => SliceGeo.Flat(v);

    [MenuItem("Margalla Drive/Halal/Run Halal Tests")]
    public static void RunAll()
    {
        bool pass = PrayerTests() & GivingTests() & MissionTests() & MenuTests() & AmbulanceDriveTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    /// <summary>Only the ambulance drive (batch: -executeMethod HalalTests.RunAmbulanceDrive).</summary>
    public static void RunAmbulanceDrive()
    {
        bool pass = AmbulanceDriveTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    /// <summary>Only the menus (batch: -executeMethod HalalTests.RunMenus).</summary>
    public static void RunMenus()
    {
        bool pass = MenuTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    // ================================================================== prayer times, reminders, praying
    /// <summary>
    /// Reference times for Islamabad (33.71952 N, 73.06534 E, UTC+5) from an independent calculation (NOAA
    /// solar formulas, Spencer series), in minutes after midnight: Fajr (18 deg), sunrise, Dhuhr (midday),
    /// Asr (Hanafi), Maghrib (sunset), Isha (18 deg).
    /// </summary>
    static readonly (DateTime date, double[] minutes)[] Reference =
    {
        (new DateTime(2026, 12, 24), new[] { 340.15, 429.44, 726.87, 926.43, 1024.32, 1113.61 }),
        (new DateTime(2026, 3, 20), new[] { 290.71, 373.74, 735.97, 995.09, 1098.72, 1181.91 }),
        (new DateTime(2026, 6, 21), new[] { 193.02, 297.08, 729.02, 1029.59, 1160.99, 1265.06 }),
        (new DateTime(2026, 9, 23), new[] { 271.75, 355.12, 720.17, 980.79, 1084.70, 1167.90 }),
        (new DateTime(2027, 1, 15), new[] { 344.48, 432.25, 736.29, 942.71, 1040.58, 1128.35 }),
    };

    internal static bool PrayerTests() => Report("Prayer times and reminders test", "PrayerTest.txt", () =>
    {
        // ---- the times themselves
        foreach (var (refDate, refMin) in Reference)
        {
            var t = PrayerTimes.For(refDate);
            double[] got = { t.fajr, t.sunrise, t.dhuhr, t.asr, t.maghrib, t.isha };
            double worst = got.Select((h, i) => Math.Abs(h * 60.0 - refMin[i])).Max();
            Check(worst <= 3.0, $"{refDate:d MMM yyyy}: {t}; largest difference from the reference {worst:0.0} min (3 allowed)");
            bool order = t.fajr < t.sunrise && t.sunrise < t.dhuhr && t.dhuhr < t.asr && t.asr < t.maghrib && t.maghrib < t.isha;
            var std = PrayerTimes.For(refDate, PrayerTimes.AsrRule.Standard);
            double later = (t.asr - std.asr) * 60.0;
            Check(order && later > 25 && later < 80, $"{refDate:d MMM}: times in order {order}; Hanafi Asr {later:0} min after the standard Asr ({PrayerTimes.Clock(std.asr)})");
        }
        var winter = PrayerTimes.For(new DateTime(2026, 12, 21));
        var summer = PrayerTimes.For(new DateTime(2026, 6, 21));
        Check((summer.maghrib - summer.sunrise) - (winter.maghrib - winter.sunrise) > 3.5, $"days are longer in summer: {(summer.maghrib - summer.sunrise):0.0} h on 21 June, {(winter.maghrib - winter.sunrise):0.0} h on 21 December");

        // ---- the clock
        var net = OpenMap(out var d, out var board, out var halal);
        var clock = halal.GetComponent<GameClock>();
        var prayers = halal.GetComponent<Prayers>();
        Check(GameClock.Current == clock && Prayers.Current == prayers && prayers.player == d, "the clock and the reminders are found, and know the player");
        clock.dayMinutes = 48f;
        Check(Math.Abs(clock.Rate - 0.5) < 1e-9, $"48 real minutes a day: a game minute every {1.0 / clock.Rate:0.0} s");
        clock.Set(new DateTime(2026, 12, 24), 23 * 60 + 50);
        clock.Advance(20);
        Check(clock.Date == new DateTime(2026, 12, 25) && Math.Abs(clock.Minute - 10) < 1e-6, $"the clock goes over midnight: {clock.Text}");
        clock.NewGame(new DateTime(2026, 12, 24));
        Check(clock.Text == "Thu 24 Dec  08:00", $"a new game starts at 08:00: \"{clock.Text}\"");

        // ---- masjid doors on open ground
        foreach (var m in prayers.Places)
        {
            float ground = SliceBenchmark.GroundY(m.point.x, m.point.z);
            bool onGround = !float.IsNaN(ground) && Mathf.Abs(ground - m.point.y) < 0.3f;
            bool roof = Physics.RaycastAll(m.point + Vector3.up * 60f, Vector3.down, 59f, ~0, QueryTriggerInteraction.Ignore).Any(h => h.collider.name.EndsWith("_Buildings"));
            var given = prayers.masjids.First(x => x.name == m.name).near;
            float off = Flat(m.point - new Vector3(given.x, 0f, given.y)).magnitude;
            Check(onGround && !roof && !SliceGeo.OnRoad(m.point) && off < 40f, $"{m.name}: door at {m.point:F0}, on open ground {onGround}, under a roof {roof}, {off:0} m from the given place");
        }

        // ---- a whole game day of reminders, a minute at a time
        prayers.reminders = true; prayers.leadMinutes = 10; prayers.realReminders = false; prayers.asrRule = PrayerTimes.AsrRule.Hanafi;
        prayers.Restore(null, 0, 0);
        var date = new DateTime(2026, 12, 24);
        int day = (int)(date.Ticks / TimeSpan.TicksPerDay);
        var seen = new List<(double at, string text)>();
        string last = null;
        for (double m = 0; m < 1440; m += 1)
        {
            prayers.Tick(0f, day, m / 60.0, new DateTime(2000, 1, 1));
            if (prayers.Message != last && prayers.Message != null) seen.Add((m, prayers.Message));
            last = prayers.Message;
        }
        var today = prayers.Today(day);
        int soon = seen.Count(s => s.text.Contains(" in ") && s.text.Contains(" min (")), now = seen.Count(s => s.text.StartsWith("It is time for"));
        Check(soon == 5 && now == 5, $"one reminder before and one at each of the five times: {soon} before, {now} at the time");
        var asrSoon = seen.FirstOrDefault(s => s.text.StartsWith("Asr in"));
        double lead = today.asr * 60.0 - asrSoon.at;
        Check(asrSoon.text != null && lead >= 9 && lead <= 10 && asrSoon.text.Contains("Nearest masjid"), $"the Asr reminder comes {lead:0} min before {PrayerTimes.Clock(today.asr)}: \"{asrSoon.text}\"");
        prayers.Restore(null, 0, 0);
        prayers.reminders = false;
        int quiet = 0; last = prayers.Message;          // what was on screen before counts as nothing new
        for (double m = 0; m < 1440; m += 1) { prayers.Tick(0f, day + 1, m / 60.0, new DateTime(2000, 1, 1)); if (prayers.Message != last && prayers.Message != null) quiet++; last = prayers.Message; }
        Check(quiet == 0, $"reminders off: {quiet} reminders in a day");
        prayers.reminders = true;

        // ---- which prayer's time it is
        var w1 = prayers.Within(day, today.asr + 0.1, out int d1);
        var w2 = prayers.Within(day, (today.sunrise + today.dhuhr) / 2, out _);
        var w3 = prayers.Within(day, 2.0, out int d3);
        Check(w1 == PrayerTimes.Prayer.Asr && d1 == day && w2 == null && w3 == PrayerTimes.Prayer.Isha && d3 == day - 1,
              $"just after Asr: {w1}; between sunrise and Dhuhr: {(w2 == null ? "none" : w2.ToString())}; at 02:00: {w3} of the day before");

        // ---- praying
        var masjid = prayers.Places.First(m => m.name == "Masjid, Jinnah Avenue");
        var pc = d.GetComponent<PlayerCharacter>();
        pc.Teleport(masjid.point, Quaternion.identity);
        Physics.SyncTransforms();
        clock.Set(date, 10 * 60);
        Check(!prayers.TryPray() && prayers.Message.StartsWith("The next prayer is Dhuhr"), $"at 10:00 there is nothing to pray yet: \"{prayers.Message}\"");
        clock.Set(date, today.asr * 60.0 + 5);
        Check(prayers.Offer() != null && prayers.Offer().Contains("at Masjid, Jinnah Avenue"), $"on foot at the masjid in Asr's time: \"{prayers.Offer()}\"");
        double before = clock.Minute;
        bool started = prayers.TryPray();
        Check(started && Prayers.Busy && !pc.acceptInput, "P starts the prayer: the player stands still");

        // the delivery clock stands still meanwhile
        board.SetLeg(0);
        pc.Teleport(board.Job.pickup.point, Quaternion.identity);
        Physics.SyncTransforms();
        board.Tick(0f);
        board.TryAccept();
        float e0 = board.Elapsed;
        for (int i = 0; i < 30; i++) board.Tick(0.1f);
        Check(board.Now == JobBoard.State.Carrying && Mathf.Abs(board.Elapsed - e0) < 1e-4f, $"while praying the parcel's clock does not run ({board.Elapsed - e0:0.0} s in 3 s)");
        pc.Teleport(masjid.point, Quaternion.identity);
        Physics.SyncTransforms();
        for (float t = 0f; t < prayers.praySeconds + 0.2f; t += 0.1f) prayers.Tick(0.1f, clock.Day, clock.Hours, new DateTime(2000, 1, 1));
        Check(!Prayers.Busy && prayers.prayed == 1 && prayers.prayedAtMasjid == 1 && pc.acceptInput && Math.Abs(clock.Minute - before - prayers.prayMinutes) < 1e-6,
              $"after {prayers.praySeconds:0} s: \"{prayers.Message}\"; prayed {prayers.prayed}, at a masjid {prayers.prayedAtMasjid}; clock +{clock.Minute - before:0} min");
        for (int i = 0; i < 30; i++) board.Tick(0.1f);
        Check(board.Elapsed - e0 > 2.9f, $"after the prayer the parcel's clock runs again (+{board.Elapsed - e0:0.0} s)");
        Check(!prayers.TryPray() && prayers.Message.Contains("already prayed"), $"the same prayer twice: \"{prayers.Message}\"");
        var saved = SaveStore.Load(SaveStore.Path, out string note);
        Check(File.Exists(SaveStore.Path) && SaveStore.Path == TestSave, $"the prayer saved the game to the test save ({note})");

        // elsewhere, alone; and not from a car
        clock.Set(date, today.maghrib * 60.0 + 3);
        Vector3 away = board.Job.dropoff.point;
        pc.Teleport(away, Quaternion.identity);
        Physics.SyncTransforms();
        var near = prayers.Nearest(away, out float dist);
        Check(prayers.Offer() == "P: pray Maghrib" && dist > prayers.masjidReach, $"away from any masjid ({near.name} is {JobBoard.Distance(dist)} away): \"{prayers.Offer()}\"");
        var own = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0];
        d.Take(own);
        Check(!prayers.TryPray() && prayers.Message == "Stop and get out to pray" && prayers.Offer() == null, $"in a car: \"{prayers.Message}\"");

        // ---- Fridays: Jumu'ah at a masjid, Dhuhr elsewhere
        {
            if (d.Vehicle) d.TryExit();
            var friday = new DateTime(2026, 12, 25);
            var fri = PrayerTimes.For(friday, prayers.asrRule);
            int friDay = (int)(friday.Ticks / TimeSpan.TicksPerDay);
            prayers.Restore(null, 0, 0);
            pc.Teleport(away, Quaternion.identity);
            Physics.SyncTransforms();
            var none = new DateTime(2000, 1, 1);
            prayers.Tick(0f, friDay, fri.dhuhr - 5 / 60.0, none);
            string soonText = prayers.Message;
            prayers.Tick(0f, friDay, fri.dhuhr + 1 / 60.0, none);
            string nowText = prayers.Message;
            Check(soonText.StartsWith("Jumu'ah in 5 min") && soonText.Contains($"Nearest masjid: {near.name}") && nowText.StartsWith("It is time for Jumu'ah") && nowText.Contains($"Nearest masjid: {near.name}"),
                  $"the Friday reminders are for Jumu'ah and name the nearest masjid: \"{soonText}\" / \"{nowText}\"");
            clock.Set(friday, fri.dhuhr * 60.0 + 5);
            Check(prayers.Offer() == "P: pray Dhuhr", $"Friday away from a masjid: \"{prayers.Offer()}\"");
            pc.Teleport(masjid.point, Quaternion.identity);
            Physics.SyncTransforms();
            string offerFri = prayers.Offer();
            Check(offerFri == $"P: pray Jumu'ah at {masjid.name}", $"Friday at a masjid: \"{offerFri}\"");
            Check(prayers.TryPray(), "Jumu'ah begins");
            for (float t = 0f; t < prayers.praySeconds + 0.2f; t += 0.1f) prayers.Tick(0.1f, clock.Day, clock.Hours, none);
            var kept = prayers.DoneList(friDay);
            Check(prayers.Log.Last().StartsWith("Jumu'ah prayed with the congregation") && prayers.Prayed(friDay, PrayerTimes.Prayer.Dhuhr) && kept.Contains($"{friDay}:Dhuhr"),
                  $"\"{prayers.Log.Last()}\", kept in the save as {string.Join(", ", kept)}");
            Check(!prayers.TryPray() && prayers.Message == "Jumu'ah is already prayed", $"twice: \"{prayers.Message}\"");
            prayers.Restore(null, 0, 0);
            clock.Set(date, PrayerTimes.For(date, prayers.asrRule).dhuhr * 60.0 + 5);
            Check(prayers.Offer() == $"P: pray Dhuhr at {masjid.name}", $"{date:dddd} at the masjid: \"{prayers.Offer()}\"");
            prayers.realReminders = true;
            prayers.Tick(0f, day + 7, 10.5, friday.AddHours(fri.dhuhr).AddMinutes(-5));
            Check(prayers.Message.StartsWith("Real time: Jumu'ah in Islamabad is at " + PrayerTimes.Clock(fri.dhuhr)), $"the real-time reminder on a Friday: \"{prayers.Message}\"");
            prayers.realReminders = false;
        }

        // ---- the real time in Islamabad, when chosen
        prayers.realReminders = true;
        var real = PrayerTimes.For(new DateTime(2026, 12, 24));
        prayers.Tick(0f, day + 5, 10.5, new DateTime(2026, 12, 24).AddHours(real.asr).AddMinutes(-5));
        Check(prayers.Message != null && prayers.Message.StartsWith("Real time: Asr in Islamabad is at " + PrayerTimes.Clock(real.asr)), $"real time reminder: \"{prayers.Message}\"");
        prayers.realReminders = false;
        Close(net);
    });
}

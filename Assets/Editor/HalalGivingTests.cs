using System;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>Zakat and sadaqah, and the save with the clock, the giving and the prayer record.</summary>
public static partial class HalalTests
{
    internal static bool GivingTests() => Report("Zakat and sadaqah test", "GivingTest.txt", () =>
    {
        const long nisab = 150000;
        // ---- the amount
        Check(Giving.Zakat(149999, nisab) == 0 && Giving.Zakat(150000, nisab) == 3750 && Giving.Zakat(200001, nisab) == 5001 && Giving.Zakat(0, nisab) == 0,
              $"zakat is 2.5 % of all the savings at or above the nisab, rounded up: Rs 149,999 -> {Giving.Zakat(149999, nisab)}, Rs 150,000 -> {Giving.Zakat(150000, nisab)}, Rs 200,001 -> {Giving.Zakat(200001, nisab)}");

        // ---- the year
        var g = new Giving();
        int day0 = 740000;
        g.Update(100000, nisab, day0);
        Check(g.hawlStart == -1 && !g.Due(100000, nisab, day0 + 400), "below the nisab no zakat year starts and nothing is ever due");
        g.Update(160000, nisab, day0 + 10);
        Check(g.hawlStart == day0 + 10 && g.DaysLeft(day0 + 10) == 354, $"the year starts the day the savings reach the nisab ({g.DaysLeft(day0 + 10)} days left)");
        g.Update(90000, nisab, day0 + 100);
        Check(g.hawlStart == day0 + 10, "dipping below the nisab during the year does not end it (only its start and end count)");
        Check(!g.Due(160000, nisab, day0 + 363), "not due a day before the year ends");
        Check(g.Due(160000, nisab, day0 + 364), "due when a full lunar year (354 days) has passed with the savings at or above the nisab");
        var g2 = new Giving { hawlStart = day0 };
        g2.Update(120000, nisab, day0 + 354);
        Check(g2.hawlStart == -1 && !g2.Due(120000, nisab, day0 + 354), "below the nisab when the year ends: nothing due, and no year runs");
        g2.Update(155000, nisab, day0 + 360);
        Check(g2.hawlStart == day0 + 360, "a new year starts when the nisab is reached again");

        // ---- paying when due
        long wallet = 160000;
        long paid = g.PayZakat(ref wallet, nisab, day0 + 364);
        Check(paid == 4000 && wallet == 156000 && g.zakatPaid == 4000 && g.zakatTimes == 1 && g.hawlStart == day0 + 364 && !g.Due(wallet, nisab, day0 + 364),
              $"paid when due: Rs {paid}, savings Rs {wallet}; the next year began on the anniversary ({g.DaysLeft(day0 + 364)} days left)");
        // early payment
        long early = g.PayZakat(ref wallet, nisab, day0 + 400);
        Check(early == 3900 && g.PaidThisYear && g.PayZakat(ref wallet, nisab, day0 + 401) == 0, $"paid early during the year: Rs {early}; a second payment for the same year is refused");
        g.Update(wallet, nisab, day0 + 364 + 354);
        Check(!g.Due(wallet, nisab, day0 + 364 + 354) && g.hawlStart == day0 + 364 + 354 && !g.PaidThisYear, "at the end of a year paid early nothing is due and the next year begins");
        long none = 100000;
        var poor = new Giving();
        Check(poor.PayZakat(ref none, nisab, day0) == 0 && none == 100000, "below the nisab nothing can be paid");

        // ---- sadaqah
        long w = 1000;
        var s = new Giving();
        Check(s.GiveSadaqah(ref w, 500) && w == 500 && s.sadaqahGiven == 500 && s.sadaqahTimes == 1, "sadaqah Rs 500 from Rs 1,000 leaves Rs 500");
        Check(!s.GiveSadaqah(ref w, 600) && !s.GiveSadaqah(ref w, 0) && !s.GiveSadaqah(ref w, -5) && w == 500, "more than the savings, nothing, or less than nothing cannot be given");

        // ---- in the game: reminders, paying from the wallet, the save
        var net = OpenMap(out var d, out var board, out var go);
        var halal = go.GetComponent<Halal>();
        var clock = go.GetComponent<GameClock>();
        var prayers = go.GetComponent<Prayers>();
        halal.Hook();
        Check(Halal.Current == halal && halal.nisab == Giving.DefaultNisab, $"the halal systems are in the scene; nisab Rs {halal.nisab:N0}");
        Check(Giving.DefaultNisab == 503529, "the default nisab is the official figure for 2026");
        halal.nisab = nisab;                               // the amounts below are worked out for this one
        halal.giving = new Giving();
        clock.Set(new DateTime(2026, 12, 24), 9 * 60);
        board.Wallet = 200000;
        halal.Check(board, halal.nisab, clock.Day);
        Check(halal.giving.hawlStart == clock.Day, "the zakat year starts with the savings at the nisab");
        prayers.Say("-");
        halal.Check(board, halal.nisab, clock.Day + 354);
        string msg = prayers.Message;
        prayers.Say("-");
        halal.Check(board, halal.nisab, clock.Day + 354);
        Check(msg != null && msg.StartsWith("Zakat is due: Rs 5,000") && prayers.Message == "-", $"reminded once on the day zakat falls due: \"{msg}\"");
        clock.Set(clock.Day + 354, 9 * 60);
        long z = halal.PayZakat();
        Check(z == 5000 && board.Wallet == 195000 && File.Exists(SaveStore.Path), $"paid from the wallet: Rs {z}; savings {Fare.Rs(board.Wallet)}; saved");
        Check(halal.GiveSadaqah(1000) && board.Wallet == 194000 && !halal.GiveSadaqah(10000000) && board.Wallet == 194000, $"sadaqah from the wallet: {Fare.Rs(halal.giving.sadaqahGiven)} given, savings {Fare.Rs(board.Wallet)}");

        // round trip of everything saved
        prayers.Restore(new[] { $"{clock.Day}:Asr", $"{clock.Day - 5}:Fajr" }, 7, 3);
        clock.Set(clock.Day, 17 * 60 + 30);
        board.TrustScore = 66; board.JobsDone = 4;
        Check(board.SaveGame(), "saved");
        var file = SaveStore.Load(SaveStore.Path, out string note);
        Check(file.version == 2 && file.clockDay == clock.Day && Math.Abs(file.clockMinute - (17 * 60 + 30)) < 1e-6 && file.giving.zakatPaid == 5000 && file.giving.sadaqahGiven == 1000 && file.prayed == 7 && file.prayersDone.Length == 1,
              $"the save file has version {file.version}, the clock, zakat {Fare.Rs(file.giving.zakatPaid)}, sadaqah {Fare.Rs(file.giving.sadaqahGiven)}, {file.prayed} prayers, {file.prayersDone.Length} recent prayer kept (older ones dropped)");
        int savedDay = clock.Day;
        halal.giving = new Giving(); clock.Set(savedDay + 30, 60); prayers.Restore(null, 0, 0); board.Wallet = 1;
        board.LoadSave();
        Check(board.Wallet == 194000 && board.TrustScore == 66 && clock.Day == savedDay && Math.Abs(clock.Minute - (17 * 60 + 30)) < 1e-6 && halal.giving.zakatPaid == 5000 && halal.giving.hawlStart == savedDay
              && prayers.prayed == 7 && prayers.prayedAtMasjid == 3 && prayers.Prayed(savedDay, PrayerTimes.Prayer.Asr),
              $"loaded back: {board.Status()}, {clock.Text}, zakat {Fare.Rs(halal.giving.zakatPaid)} (year from day {halal.giving.hawlStart - savedDay:+0;-0}), prayers {prayers.prayed}, today's Asr prayed {prayers.Prayed(savedDay, PrayerTimes.Prayer.Asr)}");

        // a save from Phase 7 (version 1)
        File.WriteAllText(SaveStore.Path, "{\n    \"version\": 1,\n    \"wallet\": 849,\n    \"trust\": 74,\n    \"jobsDone\": 3,\n    \"nextRoute\": 1\n}");
        board.LoadSave();
        Check(board.Wallet == 849 && board.TrustScore == 74 && board.SaveNote == "loaded" && halal.giving.zakatPaid == 0 && halal.giving.hawlStart == -1 && prayers.prayed == 0 && clock.Minute == GameClock.StartMinute && clock.Date == DateTime.Now.Date,
              $"an old save (version 1) loads: {board.Status()}; giving, prayers at the start, clock {clock.Text} ({board.SaveNote})");
        File.WriteAllText(SaveStore.Path, "{\"version\":2,\"wallet\":10,\"clockDay\":-4,\"clockMinute\":99999,\"prayed\":-2,\"prayedAtMasjid\":9,\"giving\":{\"hawlStart\":-1,\"paidFor\":-1,\"zakatPaid\":-7,\"sadaqahGiven\":-1}}");
        var bad = SaveStore.Load(SaveStore.Path, out string badNote);
        Check(bad.clockDay == 0 && bad.clockMinute < 1440 && bad.prayed == 0 && bad.prayedAtMasjid == 0 && bad.giving.zakatPaid == 0 && badNote.Contains("out of range"), $"values out of range are set back within it ({badNote})");

        // a new game
        board.Wallet = 5000; halal.giving.sadaqahGiven = 100; prayers.prayed = 3;
        board.ResetProgress(); halal.ResetProgress();
        Check(board.Wallet == 0 && board.TrustScore == Trust.Start && board.JobsDone == 0 && board.LegIndex == 0 && halal.giving.sadaqahGiven == 0 && prayers.prayed == 0 && clock.Minute == GameClock.StartMinute,
              $"a new game starts from nothing: {board.Status()}, {clock.Text}");
        Close(net);
    });
}

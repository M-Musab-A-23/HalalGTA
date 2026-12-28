using System;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>The title and pause menus, their pages, the settings and their file, a new game.</summary>
public static partial class HalalTests
{
    static string TestSettings => Path.GetFullPath($"{Folder}/test_settings.json");

    internal static bool MenuTests() => Report("Menus and settings test", "MenuTest.txt", () =>
    {
        foreach (var f in new[] { TestSettings, TestSettings + ".tmp" }) if (File.Exists(f)) File.Delete(f);
        GameSettings.PathOverride = TestSettings;
        GameSettings.Current = GameSettings.Load(TestSettings, out string sNote);

        var net = OpenMap(out var d, out var board, out var go);
        var menu = go.GetComponent<GameMenu>();
        var mb = Missions(net, go);
        var halal = go.GetComponent<Halal>(); halal.Hook();
        var clock = go.GetComponent<GameClock>();
        var prayers = go.GetComponent<Prayers>();
        var foot = d.footCamera;
        try
        {
            Check(menu && menu.player == d && menu.titleAtStart && GameMenu.Current == menu, "the menus are in the scene and open with the title menu");
            Check(GameMenu.Allowed(new[] { "game.exe" }) && !GameMenu.Allowed(new[] { "game.exe", "-margalla-bench", "out" }), "no menus in the frame-rate benchmark");
            Check(sNote.StartsWith("no settings file"), $"no settings yet: defaults ({sNote})");

            // ---- title
            clock.Set(new DateTime(2026, 12, 24), 600);
            menu.Show(GameMenu.Page.Title);
            var items = menu.Items();
            Check(GameMenu.IsOpen && clock.frozen && items[0].text == "Start" && !items.Any(i => i.text == "New game"),
                  $"title menu with no save: {string.Join(", ", items.Select(i => i.text))}; the game stands still");
            Check(Cursor.visible || Application.isBatchMode, "the mouse pointer shows");
            menu.Back();
            Check(menu.Open == GameMenu.Page.Title, "Esc does not leave the title menu: it is left by choosing");
            menu.Choose();
            Check(!GameMenu.IsOpen && !clock.frozen, "Start: the game runs");
            board.Wallet = 1234; board.SaveGame();
            menu.Show(GameMenu.Page.Title);
            items = menu.Items();
            Check(items[0].text == "Continue" && items[1].text == "New game", $"with a save: {string.Join(", ", items.Select(i => i.text))}");

            // ---- a save that cannot be read: told so, the last good one offered, nothing written over until the player chooses
            board.Wallet = 777; board.JobsDone = 1; board.SaveGame();           // the save before it (Rs 1,234) becomes the backup
            File.WriteAllText(SaveStore.Path, "{ broken");
            board.LoadSave();
            menu.Close(); menu.Show(GameMenu.Page.Title);
            items = menu.Items();
            Check(board.SaveLost && items[0].heading && items[0].text == $"Your save could not be read. A copy was kept as {Path.GetFileName(SaveStore.Path)}.bad." && items[menu.Selected].text == "Restore last good save",
                  $"a corrupt save: \"{items[0].text}\" / {string.Join(", ", items.Skip(1).Select(i => i.text))}");
            menu.Choose();
            items = menu.Items();
            Check(!board.SaveLost && board.Wallet == 1234 && items[0].text == "Continue" && menu.Note.StartsWith("Restored: Rs 1,234"), $"restored: \"{menu.Note}\"");
            File.WriteAllText(SaveStore.Path, "");
            board.LoadSave();
            menu.Close(); menu.Show(GameMenu.Page.Title);
            menu.Select("Start from the beginning"); menu.Choose();
            Check(!GameMenu.IsOpen && !board.SaveLost && board.Wallet == 0 && File.Exists(SaveStore.BackupOf(SaveStore.Path) + ".old"), "starting from the beginning instead sets the last good save aside (.bak.old)");
            board.JobsDone = 1; board.Wallet = 1234;
            board.SaveGame(); board.LoadSave();
            menu.Show(GameMenu.Page.Title);

            // ---- new game, with confirmation
            Check(menu.Select("New game"), "New game selected");
            menu.Choose();
            items = menu.Items();
            Check(menu.Open == GameMenu.Page.ConfirmNew && items[0].heading && items[0].text.Contains("Rs 1,234") && items[0].text.Contains("1 delivery)") && items[menu.Selected].text == "Keep my progress",
                  $"asked first, keeping the progress offered first: \"{items[0].text}\" / {string.Join(", ", items.Skip(1).Select(i => i.text))}");
            menu.Choose();
            Check(menu.Open == GameMenu.Page.Title && board.Wallet == 1234, "keeping the progress goes back to the title menu, nothing changed");
            menu.Select("New game"); menu.Choose(); menu.Select("Start a new game"); menu.Choose();
            var fresh = SaveStore.Load(SaveStore.Path, out _);
            Check(!GameMenu.IsOpen && board.Wallet == 0 && fresh.wallet == 0 && fresh.jobsDone == 0 && clock.Minute == GameClock.StartMinute, $"a new game: {board.Status()}, {clock.Text}, saved");

            // ---- pause menu and moving through it
            menu.Show(GameMenu.Page.Pause);
            items = menu.Items();
            Check(string.Join("|", items.Select(i => i.text)) == "Resume|Missions|Map|Zakat and sadaqah|Record|Controls|Settings|Save and go to the title menu|Save and quit", $"pause menu: {string.Join(", ", items.Select(i => i.text))}");
            menu.Navigate(1); menu.Navigate(1);
            Check(items[menu.Selected].text == "Zakat and sadaqah", "down twice: Zakat and sadaqah");
            menu.Navigate(-1); menu.Navigate(-1); menu.Navigate(-1);
            Check(items[menu.Selected].text == "Save and quit", "up from the top goes round to the bottom");

            // ---- missions page
            menu.Select("Missions"); menu.Choose();
            items = menu.Items();
            Check(menu.Open == GameMenu.Page.Missions && items.Count(i => i.text.StartsWith("Ambulance:") || i.text.StartsWith("Rescue:") || i.text.StartsWith("Community:")) == 5,
                  $"missions page: {string.Join(" / ", items.Select(i => i.text))}");
            menu.Select("Community: Clean-up"); menu.Choose();
            Check(!GameMenu.IsOpen && mb.Active != null && mb.Active.spec.title == "Clean-up on the green" && !clock.frozen, "choosing a mission starts it and goes back to the game");
            menu.Show(GameMenu.Page.Pause); menu.Select("Missions"); menu.Choose();
            items = menu.Items();
            Check(items[0].heading && items[0].text == "Now: Clean-up on the green" && items.Where(i => i.text.Contains(":") && !i.heading && !i.text.StartsWith("Cancel")).All(i => !i.enabled),
                  "while one runs: shown at the top, the others cannot be chosen");
            menu.Select("Cancel"); menu.Choose();
            Check(mb.Active == null && !GameMenu.IsOpen && !board.Suspended, "cancelled from the menu");

            // ---- zakat and sadaqah page
            Check(Words.Count(1, "delivery", "deliveries") == "1 delivery" && Words.Count(0, "delivery", "deliveries") == "0 deliveries" && Words.Count(1, "game day") == "1 game day" && Words.Count(354, "game day") == "354 game days", "counts agree with their nouns");
            board.Wallet = 600000;
            halal.giving = new Giving { hawlStart = clock.Day - 354 };
            menu.Show(GameMenu.Page.Pause); menu.Select("Zakat and sadaqah"); menu.Choose();
            items = menu.Items();
            var pay = items.FirstOrDefault(i => i.text.StartsWith("Pay zakat"));
            Check(items.Any(i => i.heading && i.text.StartsWith("Zakat is due: Rs 15,000")) && pay != null && pay.enabled && pay.text == "Pay zakat Rs 15,000",
                  $"zakat due: {string.Join(" / ", items.Select(i => i.text))}");
            menu.Select("Pay zakat"); menu.Choose();
            items = menu.Items();
            Check(board.Wallet == 600000 && menu.Open == GameMenu.Page.ConfirmGive && items[menu.Selected].text == "Go back" && items.Any(i => i.heading && i.text.Contains("Rs 600,000") && i.text.Contains("Rs 585,000 will be left")),
                  $"asked before paying, \"Go back\" first: {string.Join(" / ", items.Select(i => i.text))}");
            menu.Choose();
            Check(board.Wallet == 600000 && menu.Open == GameMenu.Page.Giving, "Enter once more only goes back: nothing is paid by pressing Enter twice");
            menu.Select("Pay zakat"); menu.Choose(); menu.Select("Yes, pay"); menu.Choose();
            var next = menu.Items().First(i => i.text.StartsWith("Pay zakat"));
            Check(board.Wallet == 585000 && menu.Note.StartsWith("Zakat paid: Rs 15,000") && next.text.EndsWith("(early)"), $"paid: \"{menu.Note}\"; savings {Fare.Rs(board.Wallet)}; the new year can be paid early: \"{next.text}\"");
            menu.Select("Give Rs 500"); menu.Choose();
            Check(board.Wallet == 585000 && menu.Open == GameMenu.Page.ConfirmGive, "sadaqah is asked about too");
            menu.Select("Yes, give Rs 500"); menu.Choose();
            Check(menu.Open == GameMenu.Page.Giving && board.Wallet == 584500 && halal.giving.sadaqahGiven == 500 && menu.Note.StartsWith("Given Rs 500"), $"sadaqah: \"{menu.Note}\"");
            board.Wallet = 300;
            items = menu.Items();
            Check(items.First(i => i.text == "Give Rs 100").enabled && !items.First(i => i.text == "Give Rs 500").enabled && items.Any(i => i.heading && i.text.StartsWith("Your zakat year ends in")) && !items.First(i => i.text.StartsWith("Pay zakat")).enabled,
                  "with Rs 300 only Rs 100 can be given; the zakat year runs on, but nothing can be paid below the nisab");
            menu.Back();
            Check(menu.Open == GameMenu.Page.Pause && menu.Items()[menu.Selected].text == "Zakat and sadaqah", "Esc: back to the pause menu, on the line it was left from");

            // ---- record
            menu.Select("Record"); menu.Choose();
            items = menu.Items();
            Check(items.Count(i => i.heading) == 4 && items.Any(i => i.text.Contains("Sadaqah given Rs 500")) && items.Any(i => i.text.StartsWith("Ambulance runs")), $"record: {string.Join(" / ", items.Where(i => i.heading).Select(i => i.text))}");
            menu.Back();

            // ---- settings, applied at once and kept in their file
            menu.Select("Settings"); menu.Choose();
            items = menu.Items();
            Check(items.Count == 12 && items.Take(11).All(i => i.change != null), $"settings: {string.Join(" / ", items.Select(i => i.text))}");
            void Change(string start, int dir) { menu.Select(start); menu.Items()[menu.Selected].change(dir); }
            float speed = GameSettings.Current.mouseSpeed;
            Change("Mouse speed", 1);
            Check(Mathf.Abs(GameSettings.Current.mouseSpeed - speed - 0.2f) < 1e-4f && Mathf.Abs(foot.mouseSpeed - GameSettings.Current.mouseSpeed) < 1e-4f, $"mouse speed {speed:0.0} -> {foot.mouseSpeed:0.0}, applied to the camera");
            Change("Invert mouse", 1);
            Check(foot.invertY, "invert mouse: on");
            Change("Asr time", 1);
            Check(prayers.asrRule == PrayerTimes.AsrRule.Standard, $"Asr time: {menu.Items().First(i => i.text.StartsWith("Asr")).text}");
            Change("Remind before", 1);
            Check(prayers.leadMinutes == 15, $"remind before: {prayers.leadMinutes} min");
            Change("Prayer reminders", 1);
            Check(!prayers.reminders, "prayer reminders: off");
            Change("Also remind", 1);
            Check(prayers.realReminders, "real Islamabad prayer times: on");
            Change("Length of a game day", 1);
            Check(clock.dayMinutes == 96f, $"a game day: {clock.dayMinutes:0} real minutes");
            string own = menu.Items().First(i => i.text.StartsWith("Nisab")).text;
            Check(halal.nisab == 503529 && own.EndsWith("(official 2026 figure)"), $"the default nisab: \"{own}\"");
            Change("Nisab", 1);
            long up = halal.nisab;
            Change("Nisab", -1);
            long backAgain = halal.nisab;
            Change("Nisab", -1);
            Check(up == 510000 && backAgain == 503529 && halal.nisab == 500000, $"steps of 10,000 with the official figure between them: {Fare.Rs(up)}, {Fare.Rs(backAgain)}, {Fare.Rs(halal.nisab)}");
            Check(GameSettings.NextNisab(500000, 1) == 503529 && GameSettings.NextNisab(155000, 1) == 160000 && GameSettings.NextNisab(155000, -1) == 150000 && GameSettings.NextNisab(10000, -1) == 10000, "from any other value: to the next multiple of 10,000");
            Change("Nisab", 1); Change("Nisab", 1);
            Check(halal.nisab == 510000, $"nisab {Fare.Rs(halal.nisab)}");

            // ---- the < and > of each value stop at the ends of its range
            GameMenu.Item Line(string start) => menu.Items().First(i => i.text.StartsWith(start));
            Check(!Line("Length of a game day").Can(1) && Line("Length of a game day").Can(-1), "a game day is at its longest: only < can be used");
            Change("Length of a game day", -1); Change("Length of a game day", -1);
            Check(!Line("Length of a game day").Can(-1) && clock.dayMinutes == 24f, "and at its shortest: only >");
            menu.Select("Length of a game day"); menu.Choose(); menu.Choose(); menu.Choose();
            Check(clock.dayMinutes == 96f, "Enter goes up and stops at the end");
            float was = GameSettings.Current.mouseSpeed;
            GameSettings.Current.mouseSpeed = GameSettings.MaxMouse;
            Check(!Line("Mouse speed").Can(1) && Line("Mouse speed").Can(-1), "mouse speed at its highest: only <");
            GameSettings.Current.mouseSpeed = GameSettings.MinMouse;
            Check(Line("Mouse speed").Can(1) && !Line("Mouse speed").Can(-1), "at its lowest: only >");
            GameSettings.Current.mouseSpeed = was;
            Check(Line("Full screen").Can(1) && Line("Full screen").Can(-1), "on and off change either way");
            int q = QualitySettings.GetQualityLevel();
            Change("Graphics quality", -1);
            Check(GameSettings.Current.quality == Mathf.Max(0, q - 1) && QualitySettings.GetQualityLevel() == q,
                  $"graphics quality {QualitySettings.names[q]} -> {QualitySettings.names[GameSettings.Current.quality]} (applied in play mode; the project's setting is untouched here)");
            menu.Back();
            var file = GameSettings.Load(TestSettings, out string fNote);
            Check(fNote == "loaded" && !file.prayerReminders && file.realPrayerTimes && !file.hanafiAsr && file.reminderMinutes == 15 && file.dayMinutes == 96f && file.nisab == 510000 && file.invertMouseY,
                  $"leaving the settings saves them ({fNote}): {File.ReadAllText(TestSettings).Replace("\n", " ").Replace("  ", "")}");
            File.WriteAllText(TestSettings, "{ not json");
            var broken = GameSettings.Load(TestSettings, out string bNote);
            Check(broken.prayerReminders && broken.hanafiAsr && broken.nisab == Giving.DefaultNisab, $"an unreadable settings file gives the defaults ({bNote})");
            File.WriteAllText(TestSettings, "{\"mouseSpeed\": 99, \"reminderMinutes\": 7, \"dayMinutes\": 3, \"nisab\": -5}");
            var odd = GameSettings.Load(TestSettings, out _);
            Check(odd.mouseSpeed == 6f && odd.reminderMinutes == 10 && odd.dayMinutes == 48f && odd.nisab == 10000, "values the menu does not offer are set back to ones it does");

            // ---- a settings file from before the official nisab
            File.WriteAllText(TestSettings, "{\"version\": 1, \"mouseSpeed\": 3.0, \"nisab\": 150000}");
            var older = GameSettings.Load(TestSettings, out _);
            File.WriteAllText(TestSettings, "{\"version\": 1, \"nisab\": 220000}");
            var chosen = GameSettings.Load(TestSettings, out _);
            File.WriteAllText(TestSettings, "{\"version\": 2, \"nisab\": 150000}");
            var newer = GameSettings.Load(TestSettings, out _);
            Check(older.nisab == 503529 && older.mouseSpeed == 3f && older.version == 2 && chosen.nisab == 220000 && newer.nisab == 150000,
                  $"an old file still at the old default moves to {Fare.Rs(older.nisab)}; a nisab the player chose stays ({Fare.Rs(chosen.nisab)}, {Fare.Rs(newer.nisab)} chosen since)");

            // ---- keys wait while a menu is open
            menu.Show(GameMenu.Page.Pause);
            Check(GameMenu.IsOpen && clock.frozen, "paused");
            menu.Back();
            Check(!GameMenu.IsOpen && !clock.frozen, "Esc from the pause menu: back to the game");
        }
        finally
        {
            menu.Close();

            GameSettings.PathOverride = null;
            GameSettings.Current = null;
            Close(net);
        }
    });
}

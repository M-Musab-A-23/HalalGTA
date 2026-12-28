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

            // ---- new game, with confirmation
            Check(menu.Select("New game"), "New game selected");
            menu.Choose();
            items = menu.Items();
            Check(menu.Open == GameMenu.Page.ConfirmNew && items[0].heading && items[0].text.Contains("Rs 1,234") && items[menu.Selected].text == "Keep my progress",
                  $"asked first, keeping the progress offered first: \"{items[0].text}\" / {string.Join(", ", items.Skip(1).Select(i => i.text))}");
            menu.Choose();
            Check(menu.Open == GameMenu.Page.Title && board.Wallet == 1234, "keeping the progress goes back to the title menu, nothing changed");
            menu.Select("New game"); menu.Choose(); menu.Select("Start a new game"); menu.Choose();
            var fresh = SaveStore.Load(SaveStore.Path, out _);
            Check(!GameMenu.IsOpen && board.Wallet == 0 && fresh.wallet == 0 && fresh.jobsDone == 0 && clock.Minute == GameClock.StartMinute, $"a new game: {board.Status()}, {clock.Text}, saved");

            // ---- pause menu and moving through it
            menu.Show(GameMenu.Page.Pause);
            items = menu.Items();
            Check(string.Join("|", items.Select(i => i.text)) == "Resume|Missions|Map|Zakat and sadaqah|Record|Settings|Save and go to the title menu|Save and quit", $"pause menu: {string.Join(", ", items.Select(i => i.text))}");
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
            board.Wallet = 200000;
            halal.giving = new Giving { hawlStart = clock.Day - 354 };
            menu.Show(GameMenu.Page.Pause); menu.Select("Zakat and sadaqah"); menu.Choose();
            items = menu.Items();
            var pay = items.FirstOrDefault(i => i.text.StartsWith("Pay zakat"));
            Check(items.Any(i => i.heading && i.text.StartsWith("Zakat is due: Rs 5,000")) && pay != null && pay.enabled && pay.text == "Pay zakat Rs 5,000",
                  $"zakat due: {string.Join(" / ", items.Select(i => i.text))}");
            menu.Select("Pay zakat"); menu.Choose();
            var next = menu.Items().First(i => i.text.StartsWith("Pay zakat"));
            Check(board.Wallet == 195000 && menu.Note.StartsWith("Zakat paid: Rs 5,000") && next.text.EndsWith("(early)"), $"paid: \"{menu.Note}\"; savings {Fare.Rs(board.Wallet)}; the new year can be paid early: \"{next.text}\"");
            menu.Select("Give Rs 500"); menu.Choose();
            Check(board.Wallet == 194500 && halal.giving.sadaqahGiven == 500 && menu.Note.StartsWith("Given Rs 500"), $"sadaqah: \"{menu.Note}\"");
            board.Wallet = 300;
            items = menu.Items();
            Check(items.First(i => i.text == "Give Rs 100").enabled && !items.First(i => i.text == "Give Rs 500").enabled && items.Any(i => i.heading && i.text.StartsWith("Your zakat year ends in")) && !items.First(i => i.text.StartsWith("Pay zakat")).enabled,
                  "with Rs 300 only Rs 100 can be given; the zakat year runs on, but nothing can be paid below the nisab");
            menu.Back();
            Check(menu.Open == GameMenu.Page.Pause, "Esc: back to the pause menu");

            // ---- record
            menu.Select("Record"); menu.Choose();
            items = menu.Items();
            Check(items.Count(i => i.heading) == 4 && items.Any(i => i.text.Contains("Sadaqah given Rs 500")) && items.Any(i => i.text.StartsWith("Ambulance runs")), $"record: {string.Join(" / ", items.Where(i => i.heading).Select(i => i.text))}");
            menu.Back();

            // ---- settings, applied at once and kept in their file
            menu.Select("Settings"); menu.Choose();
            items = menu.Items();
            Check(items.Count == 11 && items.Take(10).All(i => i.change != null), $"settings: {string.Join(" / ", items.Select(i => i.text))}");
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
            Change("Nisab", 1);
            Check(halal.nisab == Giving.DefaultNisab + 10000, $"nisab {Fare.Rs(halal.nisab)}");
            int q = QualitySettings.GetQualityLevel();
            Change("Graphics quality", -1);
            Check(GameSettings.Current.quality == Mathf.Max(0, q - 1) && QualitySettings.GetQualityLevel() == q,
                  $"graphics quality {QualitySettings.names[q]} -> {QualitySettings.names[GameSettings.Current.quality]} (applied in play mode; the project's setting is untouched here)");
            menu.Back();
            var file = GameSettings.Load(TestSettings, out string fNote);
            Check(fNote == "loaded" && !file.prayerReminders && file.realPrayerTimes && !file.hanafiAsr && file.reminderMinutes == 15 && file.dayMinutes == 96f && file.nisab == 160000 && file.invertMouseY,
                  $"leaving the settings saves them ({fNote}): {File.ReadAllText(TestSettings).Replace("\n", " ").Replace("  ", "")}");
            File.WriteAllText(TestSettings, "{ not json");
            var broken = GameSettings.Load(TestSettings, out string bNote);
            Check(broken.prayerReminders && broken.hanafiAsr && broken.nisab == Giving.DefaultNisab, $"an unreadable settings file gives the defaults ({bNote})");
            File.WriteAllText(TestSettings, "{\"mouseSpeed\": 99, \"reminderMinutes\": 7, \"dayMinutes\": 3, \"nisab\": -5}");
            var odd = GameSettings.Load(TestSettings, out _);
            Check(odd.mouseSpeed == 6f && odd.reminderMinutes == 10 && odd.dayMinutes == 48f && odd.nisab == 10000, "values the menu does not offer are set back to ones it does");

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

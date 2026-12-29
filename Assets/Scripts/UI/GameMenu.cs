using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>
/// The menus: the title menu at the start (continue, new game, settings, credits, quit) and the pause
/// menu on Esc (resume, missions, zakat and sadaqah, record, settings, title). The game stands still
/// while a menu is open. Keyboard (arrows, Enter, Esc) and mouse both work. Not shown in the frame-rate
/// benchmark.
/// </summary>
public class GameMenu : MonoBehaviour
{
    public enum Page { None, Title, Pause, Missions, Giving, Record, Settings, Controls, Credits, ConfirmNew, ConfirmGive }

    static GameMenu current;
    public static GameMenu Current => current ? current : current = FindFirstObjectByType<GameMenu>();

    public PlayerDriver player;
    public Page Open { get; private set; } = Page.None;
    public int Selected { get; private set; }
    public string Note { get; private set; }
    [Tooltip("Show the title menu when the game starts (off in tests and the benchmark).")]
    public bool titleAtStart = true;

    readonly Stack<(Page page, int line)> back = new();
    float timeScaleWas = 1f;
    bool active = true;

    /// <summary>One menu line: its text, what Enter does, and what left/right do (settings).</summary>
    public class Item
    {
        public string text;
        public Action enter;
        public Action<int> change;
        /// <summary>Whether left (-1) or right (1) can change it further (null: always).</summary>
        public Func<int, bool> can;
        public bool Can(int dir) => change != null && (can == null || can(dir));
        public bool enabled = true;
        public bool heading;
        /// <summary>What follows the first ": " is a value, shown in its own column.</summary>
        public bool columns;
    }

    void Awake() { current = this; useGUILayout = false; }
    void OnDestroy() { if (current == this) current = null; if (Open != Page.None && Application.isPlaying) Time.timeScale = 1f; }

    /// <summary>Quitting from the settings or the controls keeps what was changed there.</summary>
    void OnApplicationQuit() { if (Open == Page.Settings || Open == Page.Controls) SaveSettings(); }

    /// <summary>A menu is open: game keys (driving, walking, J, P, E) wait.</summary>
    public static bool IsOpen => current && current.Open != Page.None;

    /// <summary>Menus and settings are not used in the frame-rate benchmark.</summary>
    public static bool Allowed(string[] args) => SaveStore.Allowed(args);

    void Start()
    {
        active = Allowed(Environment.GetCommandLineArgs());
        if (!active) return;
        GameSettings.Current.Apply();
        if (titleAtStart && Application.isPlaying) Show(Page.Title);
    }

    // ------------------------------------------------------------------ opening and closing
    public void Show(Page page)
    {
        if (!active) return;
        if (Open == Page.None) { timeScaleWas = Time.timeScale > 0f ? Time.timeScale : 1f; back.Clear(); }
        else if (page != Open) back.Push((Open, Selected));
        Open = page;
        listening = null;
        Selected = FirstEnabled(Items());
        Note = null;
        follow = true;
        scroll = 0f;
        mouseKnown = false;
        if (Application.isPlaying) Time.timeScale = 0f;     // (in the editor's edit mode there is nothing to pause, and the project's time setting stays untouched)
        var clock = GameClock.Current;
        if (clock) clock.frozen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    /// <summary>Closes every menu and lets the game run.</summary>
    public void Close()
    {
        if (Open == Page.None) return;
        Open = Page.None;
        back.Clear();
        if (Application.isPlaying) Time.timeScale = timeScaleWas;
        var clock = GameClock.Current;
        if (clock) clock.frozen = false;
        if (Application.isPlaying) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    }

    /// <summary>Esc: one page back; from the pause or title menu, back to the game.</summary>
    public void Back()
    {
        if (Open == Page.Title) return;                    // the title menu is left by choosing
        if (Open == Page.Settings || Open == Page.Controls) SaveSettings();
        listening = null;
        if (back.Count > 0) {
            int line;
            (Open, line) = back.Pop();
            var items = Items();
            Selected = line < items.Count && items[line].enabled && !items[line].heading ? line : FirstEnabled(items);      // where the player left it
            Note = null; follow = true; scroll = 0f; mouseKnown = false;
        }
        else Close();
    }

    void Update()
    {
        if (!active) return;
        if (Open == Page.None)
        {
            if (MapHud.FullOpen || MapHud.EscUsedFrame == Time.frameCount) return;    // Esc closed the full map
            if (Input.GetKeyDown(KeyCode.Escape) || GameKeys.Down(GameKeys.Act.Missions) && Missions()) Show(Input.GetKeyDown(KeyCode.Escape) ? Page.Pause : Page.Missions);
            return;
        }
        var items = Items();
        if (listening.HasValue)                             // the next key pressed becomes the key of that action
        {
            var k = GameKeys.Pressed();
            if (k != KeyCode.None) Assign(k);
            return;
        }
        float wheel = Input.mouseScrollDelta.y;
        if (Mathf.Abs(wheel) > 0.01f) { scroll -= wheel * 60f; follow = false; }
        if (Input.GetKeyDown(KeyCode.Escape)) Back();
        else if (Input.GetKeyDown(KeyCode.DownArrow) || GameKeys.Down(GameKeys.Act.Back)) Move(items, 1);
        else if (Input.GetKeyDown(KeyCode.UpArrow) || GameKeys.Down(GameKeys.Act.Forward)) Move(items, -1);
        else if (Input.GetKeyDown(KeyCode.LeftArrow) || GameKeys.Down(GameKeys.Act.Left)) Change(items, -1);
        else if (Input.GetKeyDown(KeyCode.RightArrow) || GameKeys.Down(GameKeys.Act.Right)) Change(items, 1);
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space)) Choose(items);
    }

    bool Missions() => MissionBoard.Current;

    static int FirstEnabled(List<Item> items) { int i = items.FindIndex(x => x.enabled && !x.heading); return i < 0 ? 0 : i; }

    /// <summary>Arrow up or down (public for tests): the next line that can be chosen.</summary>
    public void Navigate(int dir) => Move(Items(), dir);

    void Move(List<Item> items, int dir)
    {
        if (items.Count == 0) return;
        int i = Selected;
        for (int k = 0; k < items.Count; k++)
        {
            i = (i + dir + items.Count) % items.Count;
            if (items[i].enabled && !items[i].heading) { Selected = i; follow = true; CitySound.Tick(false); return; }
        }
    }

    void Change(List<Item> items, int dir) { if (Selected < items.Count && items[Selected].Can(dir)) { items[Selected].change(dir); CitySound.Tick(false); } }

    /// <summary>Enter on the selected line (public for tests).</summary>
    public void Choose(List<Item> items = null)
    {
        items ??= Items();
        if (Selected >= items.Count) return;
        var it = items[Selected];
        if (!it.enabled || it.heading) return;
        CitySound.Tick(true);
        if (it.enter != null) it.enter(); else if (it.Can(1)) it.change(1);
    }

    /// <summary>Selects the line whose text starts with this (tests and the play test).</summary>
    public bool Select(string start)
    {
        var items = Items();
        int i = items.FindIndex(x => x.text.StartsWith(start, StringComparison.OrdinalIgnoreCase) && !x.heading);
        if (i < 0) return false;
        Selected = i;
        return true;
    }

    // ------------------------------------------------------------------ pages
    public List<Item> Items()
    {
        var jobs = JobBoard.Current;
        var list = new List<Item>();
        void Add(string text, Action enter, bool enabled = true) => list.Add(new Item { text = text, enter = enter, enabled = enabled });
        void Head(string text) => list.Add(new Item { text = text, heading = true, enabled = false });
        switch (Open)
        {
            case Page.Title:
                if (jobs && jobs.SaveLost)
                {
                    Head($"Your save could not be read.{(jobs.BadCopy != null ? $" A copy was kept as {jobs.BadCopy}." : "")}");
                    if (SaveStore.CanRestore(SaveStore.Path)) Add("Restore last good save", RestoreSave);
                    Add("Start from the beginning", () => { jobs.StartFresh(); Close(); });
                    Add("Controls", () => Show(Page.Controls));
                    Add("Settings", () => Show(Page.Settings));
                    Add("Credits", () => Show(Page.Credits));
                    Add("Quit", Quit);
                    break;
                }
                bool saved = File.Exists(SaveStore.Path);
                Add(saved ? "Continue" : "Start", Close);
                if (saved) Add("New game", () => Show(Page.ConfirmNew));
                else if (jobs && SaveStore.CanRestore(SaveStore.Path)) Add("Restore last good save", RestoreSave);
                Add("Controls", () => Show(Page.Controls));
                Add("Settings", () => Show(Page.Settings));
                Add("Credits", () => Show(Page.Credits));
                Add("Quit", Quit);
                break;
            case Page.Pause:
                Add("Resume", Close);
                Add("Missions", () => Show(Page.Missions), Missions());
                Add("Map", () => { Close(); MapHud.Current?.SetFull(true); }, MapHud.Current);
                Add("Zakat and sadaqah", () => Show(Page.Giving), Halal.Current);
                Add("Record", () => Show(Page.Record));
                Add("Controls", () => Show(Page.Controls));
                Add("Settings", () => Show(Page.Settings));
                Add("Save and go to the title menu", () => { jobs?.SaveGame(); back.Clear(); Open = Page.None; Show(Page.Title); });
                Add("Save and quit", () => { jobs?.SaveGame(); Quit(); });
                break;
            case Page.ConfirmNew:
                Head(jobs ? $"Start again? Your progress ({Fare.Rs(jobs.Wallet)}, trust {jobs.TrustScore}, {Words.Count(jobs.JobsDone, "delivery", "deliveries")}) will be replaced." : "Start again?");
                Add("Keep my progress", Back);
                Add("Start a new game", () => { NewGame(); Close(); });
                break;
            case Page.Missions: MissionItems(list); break;
            case Page.Giving: GivingItems(list); break;
            case Page.Record: RecordItems(list); break;
            case Page.Settings: SettingsItems(list); break;
            case Page.Controls: ControlItems(list); break;
            case Page.ConfirmGive: ConfirmGiveItems(list); break;
            case Page.Credits:
                Head("Margalla Drive, by Muhammad Musab Abdullah");
                Head(MapCredit.Text);
                Head("Prayer times: astronomical method, Fajr and Isha at 18 degrees, Asr by the Hanafi or standard shadow rule.");
                Add("Back", Back);
                break;
        }
        return list;
    }

    void RestoreSave()
    {
        var jobs = JobBoard.Current;
        bool back = jobs && jobs.RestoreBackup();
        Selected = FirstEnabled(Items());
        Note = back ? $"Restored: {Fare.Rs(jobs.Wallet)}, trust {jobs.TrustScore}, {Words.Count(jobs.JobsDone, "delivery", "deliveries")}" : "The last good save could not be restored";
    }

    void MissionItems(List<Item> list)
    {
        var mb = MissionBoard.Current;
        if (!mb || mb.Missions == null) { list.Add(new Item { text = "No missions on this map", heading = true, enabled = false }); list.Add(new Item { text = "Back", enter = Back }); return; }
        if (mb.Active != null)
        {
            list.Add(new Item { text = $"Now: {mb.Active.spec.title}", heading = true, enabled = false });
            list.Add(new Item { text = $"Cancel '{mb.Active.spec.title}'", enter = () => { mb.Cancel(); Close(); } });
        }
        Vector3 at = player ? player.transform.position : Vector3.zero;
        for (int i = 0; i < mb.Missions.Count; i++)
        {
            int k = i;
            var m = mb.Missions[i];
            var first = m.steps.FirstOrDefault(s => s.stop != null);
            string dist = first != null ? $", {JobBoard.Distance(SliceGeo.Flat(first.stop.point - at).magnitude)} away" : "";
            string what = m.spec.kind switch { MissionBoard.Kind.Ambulance => "Ambulance", MissionBoard.Kind.Rescue => "Rescue", _ => "Community" };
            string why = mb.Blocked(i);
            list.Add(new Item { text = $"{what}: {m.spec.title}{dist}{(m.spec.urgent ? ", urgent" : "")}", enter = () => { if (mb.Accept(k)) Close(); else Note = mb.Blocked(k) ?? mb.Message; }, enabled = why == null || mb.Active == null && why.StartsWith("Deliver") });
        }
        list.Add(new Item { text = "Back", enter = Back });
    }

    void GivingItems(List<Item> list)
    {
        var h = Halal.Current;
        var jobs = JobBoard.Current;
        if (!h || !jobs) { list.Add(new Item { text = "Back", enter = Back }); return; }
        long nisab = h.nisab;
        int today = h.Today;
        h.giving.Update(jobs.Wallet, nisab, today);
        void Head(string t) => list.Add(new Item { text = t, heading = true, enabled = false });
        Head($"Savings {Fare.Rs(jobs.Wallet)}   Nisab {Fare.Rs(nisab)} (set in Settings)");
        long z = Giving.Zakat(jobs.Wallet, nisab);
        if (h.giving.Due(jobs.Wallet, nisab, today)) Head($"Zakat is due: {Fare.Rs(z)} (2.5 % of {Fare.Rs(jobs.Wallet)}).");
        else if (h.giving.hawlStart < 0) Head("No zakat due: your savings are below the nisab.");
        else if (h.giving.PaidThisYear) Head($"Zakat for this year is paid. The next year begins in {Words.Count(h.giving.DaysLeft(today), "game day")}.");
        else Head($"Your zakat year ends in {Words.Count(h.giving.DaysLeft(today), "game day")}. On today's savings it would be {Fare.Rs(z)}.");
        bool canZakat = z > 0 && h.giving.hawlStart >= 0 && !h.giving.PaidThisYear;
        list.Add(new Item { text = canZakat ? $"Pay zakat {Fare.Rs(z)}{(h.giving.Due(jobs.Wallet, nisab, today) ? "" : " (early)")}" : "Pay zakat (nothing to pay now)", enabled = canZakat, enter = () => AskToGive(z, true) });
        Head($"Sadaqah, to the Margalla Welfare Trust (given so far {Fare.Rs(h.giving.sadaqahGiven)}):");
        foreach (long amount in new long[] { 100, 500, 1000, 5000 })
            list.Add(new Item { text = $"Give {Fare.Rs(amount)}", enabled = jobs.Wallet >= amount, enter = () => AskToGive(amount, false) });
        list.Add(new Item { text = "Back", enter = Back });
    }

    long giving;
    bool givingZakat;

    void AskToGive(long amount, bool zakat) { giving = amount; givingZakat = zakat; Show(Page.ConfirmGive); }

    /// <summary>Nothing is paid on one press of Enter: the amount and what is left are shown first, with "Go back" chosen.</summary>
    void ConfirmGiveItems(List<Item> list)
    {
        var h = Halal.Current;
        var jobs = JobBoard.Current;
        if (h && jobs)
        {
            list.Add(new Item { heading = true, enabled = false, text = givingZakat ? $"Pay {Fare.Rs(giving)} in zakat?" : $"Give {Fare.Rs(giving)} in sadaqah to the Margalla Welfare Trust?" });
            list.Add(new Item { heading = true, enabled = false, text = $"Your savings are {Fare.Rs(jobs.Wallet)}; {Fare.Rs(jobs.Wallet - giving)} will be left." });
        }
        list.Add(new Item { text = "Go back", enter = Back });
        if (h && jobs) list.Add(new Item { text = givingZakat ? $"Yes, pay {Fare.Rs(giving)}" : $"Yes, give {Fare.Rs(giving)}", enabled = jobs.Wallet >= giving, enter = GiveNow });
    }

    void GiveNow()
    {
        var h = Halal.Current;
        string said;
        if (givingZakat) { long paid = h.PayZakat(); said = paid > 0 ? $"Zakat paid: {Fare.Rs(paid)}. May it be accepted." : "Nothing paid"; }
        else said = h.GiveSadaqah(giving) ? $"Given {Fare.Rs(giving)} in sadaqah. May it be accepted." : "Not enough in your savings";
        Back();
        Note = said;
    }

    // ------------------------------------------------------------------ controls
    GameKeys.Act? listening;
    /// <summary>The menu waits for the new key of an action.</summary>
    public bool Listening => listening.HasValue;

    void ControlItems(List<Item> list)
    {
        foreach (var (when, title) in new[] { (GameKeys.When.OnFoot, "On foot"), (GameKeys.When.Driving, "Driving"), (GameKeys.When.Anywhere, "Anywhere") })
        {
            list.Add(new Item { text = title, heading = true, enabled = false });
            foreach (var d in GameKeys.All.Where(d => d.when == when))
            {
                var act = d.act;
                list.Add(new Item { text = $"{d.text}: {(listening == act ? "press a key" : GameKeys.Name(act))}", columns = true, enter = () => { listening = act; Note = $"Press the new key for \"{d.text}\". Esc: leave it as it is"; } });
            }
        }
        list.Add(new Item { text = "The arrow keys walk and drive too, the mouse looks round, and Esc is always the menu.", heading = true, enabled = false });
        list.Add(new Item { text = "Reset to defaults", enabled = GameKeys.AnyChanged, enter = () => { GameKeys.Reset(); KeepKeys(); Note = "All keys are back to the game's own"; Select("Back"); } });
        list.Add(new Item { text = "Back", enter = Back });
    }

    /// <summary>The key pressed for the action being changed (public for tests).</summary>
    public void Assign(KeyCode k)
    {
        if (!listening.HasValue) return;
        var act = listening.Value;
        if (k == KeyCode.Escape) { listening = null; Note = "Left as it was"; return; }
        if (GameKeys.Set(act, k, out string said)) { listening = null; KeepKeys(); }
        Note = said;
    }

    static void KeepKeys() => GameSettings.Current.keys = GameKeys.Save();

    void RecordItems(List<Item> list)
    {
        var jobs = JobBoard.Current;
        var mb = MissionBoard.Current;
        var p = Prayers.Current;
        var h = Halal.Current;
        void Head(string t) => list.Add(new Item { text = t, heading = true, enabled = false });
        if (jobs) Head($"Savings {Fare.Rs(jobs.Wallet)}   Trust {jobs.TrustScore}/100   Deliveries {jobs.JobsDone}");
        if (mb) Head($"Ambulance runs {mb.ambulanceRuns}   Rescues {mb.rescues}   Community work {mb.communityJobs}");
        if (p) Head($"Prayers {p.prayed} (at a masjid {p.prayedAtMasjid})");
        if (h) Head($"Zakat paid {Fare.Rs(h.giving.zakatPaid)}   Sadaqah given {Fare.Rs(h.giving.sadaqahGiven)}");
        list.Add(new Item { text = "Back", enter = Back });
    }

    void SettingsItems(List<Item> list)
    {
        var s = GameSettings.Current;
        string[] q = QualitySettings.names;
        int ql = s.quality < 0 ? QualitySettings.GetQualityLevel() : s.quality;
        void Setting(string text, Action<int> change, Func<int, bool> can = null) => list.Add(new Item { text = text, can = can, change = d => { change(d); s.Clamp(); s.Apply(); } });
        void Choice<T>(string text, T[] all, T now, Action<T> set) =>
            Setting(text, d => set(all[Mathf.Clamp(Array.IndexOf(all, now) + d, 0, all.Length - 1)]), d => Array.IndexOf(all, now) + d >= 0 && Array.IndexOf(all, now) + d < all.Length);
        Setting($"Graphics quality: {(ql >= 0 && ql < q.Length ? q[ql] : "default")}", d => s.quality = Mathf.Clamp(ql + d, 0, q.Length - 1), d => ql + d >= 0 && ql + d < q.Length);
        Setting($"Full screen: {(s.fullScreen ? "on" : "off")}", d => s.fullScreen = !s.fullScreen);
        void Volume(string text, int now, Action<int> set) => Setting($"{text}: {(now == 0 ? "off" : $"{now} %")}", d => set(Mathf.Clamp(now + d * 10, 0, 100)), d => d < 0 ? now > 0 : now < 100);
        Volume("Volume", s.masterVolume, v => s.masterVolume = v);
        Volume("Effects volume", s.effectsVolume, v => s.effectsVolume = v);
        Volume("Surroundings volume", s.ambienceVolume, v => s.ambienceVolume = v);
        Choice($"Text size: {s.textSize} %", GameSettings.TextChoices, s.textSize, v => s.textSize = v);
        Setting($"Mouse speed: {s.mouseSpeed:0.0}", d => s.mouseSpeed = Mathf.Round((s.mouseSpeed + d * 0.2f) * 10f) / 10f, d => d < 0 ? s.mouseSpeed > GameSettings.MinMouse + 0.01f : s.mouseSpeed < GameSettings.MaxMouse - 0.01f);
        Setting($"Invert mouse up and down: {(s.invertMouseY ? "on" : "off")}", d => s.invertMouseY = !s.invertMouseY);
        Setting($"Prayer reminders: {(s.prayerReminders ? "on" : "off")}", d => s.prayerReminders = !s.prayerReminders);
        Choice($"Remind before: {s.reminderMinutes} min", GameSettings.ReminderChoices, s.reminderMinutes, v => s.reminderMinutes = v);
        Setting($"Asr time: {(s.hanafiAsr ? "Hanafi (later)" : "standard (earlier)")}", d => s.hanafiAsr = !s.hanafiAsr);
        Setting($"Also remind of real prayer times: {(s.realPrayerTimes ? "on" : "off")}", d => s.realPrayerTimes = !s.realPrayerTimes);
        Choice($"Length of a game day: {s.dayMinutes:0} real minutes", GameSettings.DayChoices, s.dayMinutes, v => s.dayMinutes = v);
        Setting($"Nisab for zakat: {Fare.Rs(s.nisab)}{(s.nisab == Giving.DefaultNisab ? " (official 2026 figure)" : "")}", d => s.nisab = GameSettings.NextNisab(s.nisab, d),
                d => d < 0 ? s.nisab > GameSettings.MinNisab : s.nisab < GameSettings.MaxNisab);
        list.Add(new Item { text = "Back", enter = Back });
    }

    public bool SaveSettings()
    {
        if (GameSettings.Current.Save(GameSettings.Path, out string error)) return true;
        Note = $"The settings could not be saved: {error}";
        return false;
    }

    /// <summary>Starts again: savings, trust, deliveries, record and the clock back to the start. Settings stay.</summary>
    public void NewGame()
    {
        JobBoard.Current?.ResetProgress();
        Halal.Current?.ResetProgress();
        GameSettings.Current.hintsSeen = 0;
        HudText.Messages.Clear();
        JobBoard.Current?.SaveGame();
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ------------------------------------------------------------------ drawing
    GUIStyle style;
    Vector2 mouseWas;
    bool mouseKnown;                                       // a pointer that only lies there when a page opens selects nothing
    float scroll;
    bool follow = true;                                    // keep the selected line in view (until the wheel is turned)

    /// <summary>Where every line goes: rows as tall as their wrapped text, scrolled so that the page fits (public for tests).</summary>
    public class Layout
    {
        public List<Rect> rows = new();                    // on the screen; rows not wholly inside the page are not drawn
        public Rect page;
        public float total, line;
        public bool Shown(int i) => rows[i].yMin >= page.yMin - 0.5f && rows[i].yMax <= page.yMax + 0.5f;
        public float MostScroll => Mathf.Max(0f, total - page.height);
    }

    static void Split(Item it, out string label, out string value)
    {
        int colon = it.change != null || it.columns ? it.text.IndexOf(": ") : -1;
        label = colon > 0 ? it.text.Substring(0, colon) : it.text;
        value = colon > 0 ? it.text.Substring(colon + 2) : null;
    }

    public static Layout Arrange(List<Item> items, GUIStyle style, float width, float height, int selected, bool follow, ref float scroll)
    {
        float line = style.fontSize * 1.9f, w = Mathf.Min(width - 32f, style.fontSize * 46f);
        var l = new Layout { line = line };
        float top = height * 0.10f + line * 1.9f;
        l.page = new Rect((width - w) * 0.5f, top, w, height - top - line * 3.4f);
        style.wordWrap = true;
        var tall = new float[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            Split(items[i], out string label, out string value);
            float room = value != null ? w * 0.5f : w;
            tall[i] = Mathf.Max(line, style.CalcHeight(new GUIContent("> " + label), room) + line * 0.3f);
            if (value != null) tall[i] = Mathf.Max(tall[i], style.CalcHeight(new GUIContent(value), w * 0.5f - line * 2f) + line * 0.2f);
            l.total += tall[i];
        }
        if (follow && selected < items.Count)
        {
            float before = 0f;
            for (int i = 0; i < selected; i++) before += tall[i];
            // the headings just above the first line that can be chosen stay in view with it
            if (selected == FirstEnabled(items)) before = 0f;
            float after = 0f;
            for (int i = 0; i <= selected; i++) after += tall[i];
            scroll = Mathf.Clamp(scroll, after - l.page.height, before);
        }
        scroll = Mathf.Clamp(scroll, 0f, l.MostScroll);
        float y = l.page.y - scroll;
        for (int i = 0; i < items.Count; i++) { l.rows.Add(new Rect(l.page.x, y, w, tall[i])); y += tall[i]; }
        return l;
    }

    void OnGUI()
    {
        if (Open == Page.None) return;
        GUI.depth = -100;                                  // over the game's own lines
        style ??= new GUIStyle(GUI.skin.label) { padding = new RectOffset(0, 0, 0, 0) };
        style.fontSize = Hud.FontSize(14, 42);
        var items = Items();
        bool paint = Event.current.type == EventType.Repaint;
        if (paint) Hud.Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.05f, 0.06f, Open == Page.Title ? 0.62f : 0.72f));
        var l = Arrange(items, style, Screen.width, Screen.height, Selected, follow, ref scroll);
        float line = l.line, x = l.page.x, w = l.page.width;
        string title = Open switch
        {
            Page.Title => "Margalla Drive", Page.Pause => "Paused", Page.Missions => "Missions", Page.Giving => "Zakat and sadaqah", Page.ConfirmGive => "Zakat and sadaqah",
            Page.Record => "Record", Page.Settings => "Settings", Page.Controls => "Controls", Page.Credits => "Credits", Page.ConfirmNew => "New game", _ => "",
        };
        Vector2 mouse = Event.current.mousePosition;
        if (paint)
        {
            int big = style.fontSize;
            style.fontSize = Mathf.RoundToInt(big * (Open == Page.Title ? 2f : 1.4f));
            Hud.Label(style, new Rect(x, Screen.height * 0.10f - line * 0.4f, w, line * 2f), title, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.6f));
            style.fontSize = big;
            var faint = new Color(1f, 1f, 1f, 0.6f);
            if (scroll > 1f) Hud.Label(style, new Rect(x, l.page.y - line * 0.9f, w, line * 0.8f), "more above", TextAnchor.MiddleRight, faint);
            if (scroll < l.MostScroll - 1f) Hud.Label(style, new Rect(x, l.page.yMax, w, line * 0.8f), "more below", TextAnchor.MiddleRight, faint);
        }
        for (int i = 0; i < items.Count; i++)
        {
            if (!l.Shown(i)) continue;
            var r = l.rows[i];
            var it = items[i];
            bool can = it.enabled && !it.heading;
            // a built game gets no MouseMove events, so the pointer is followed from one drawing to the next
            if (paint && !Listening && mouseKnown && mouse != mouseWas && r.Contains(mouse) && can && Selected != i) { Selected = i; follow = false; }
            Split(it, out string label, out string value);
            Rect less = new(x + w * 0.5f, r.y, line, r.height), more = new(x + w - line, r.y, line, r.height);
            if (Event.current.type == EventType.MouseDown && !Listening && r.Contains(mouse) && can)
            {
                Selected = i;
                int dir = Event.current.button == 1 || value != null && less.Contains(mouse) ? -1 : 1;
                if (it.change != null) { if (it.Can(dir)) { it.change(dir); CitySound.Tick(false); } }
                else Choose(items);
                Event.current.Use();
                return;
            }
            if (!paint) continue;
            bool sel = i == Selected && can;
            if (sel) Hud.Box(new Rect(r.x - 10f, r.y + 2f, w + 20f, r.height - 4f), new Color(1f, 1f, 1f, 0.12f));
            Color c = it.heading ? new Color(0.78f, 0.86f, 0.9f) : !it.enabled ? new Color(1f, 1f, 1f, 0.38f) : sel ? new Color(1f, 0.92f, 0.6f) : Color.white;
            if (value == null) { Hud.Label(style, r, (it.heading ? "" : sel ? "> " : "  ") + label, TextAnchor.MiddleLeft, c); continue; }
            Hud.Label(style, new Rect(r.x, r.y, w * 0.5f, r.height), (sel ? "> " : "  ") + label, TextAnchor.MiddleLeft, c);
            Hud.Label(style, new Rect(less.xMax, r.y, more.x - less.xMax, r.height), value, TextAnchor.MiddleCenter, c);
            if (it.change == null) continue;
            foreach (var (box, dir, sign) in new[] { (less, -1, "<"), (more, 1, ">") })
            {
                bool on = it.Can(dir), over = on && box.Contains(mouse);
                Hud.Box(new Rect(box.x + 3f, box.y + 4f, box.width - 6f, box.height - 8f), new Color(1f, 1f, 1f, over ? 0.35f : on ? 0.16f : 0.05f));
                Hud.Label(style, box, sign, TextAnchor.MiddleCenter, on ? Color.white : new Color(1f, 1f, 1f, 0.25f));
            }
        }
        if (!paint) return;
        mouseWas = mouse;
        mouseKnown = true;
        float foot = l.page.yMax + line * 0.7f;
        if (Note != null) Hud.Label(style, new Rect(x, foot, w, line * 1.3f), Note, TextAnchor.MiddleLeft, new Color(0.65f, 0.95f, 0.75f));
        string help = Listening ? "Press a key. Esc: leave it as it is"
            : Open == Page.Title ? "Arrows and Enter, or the mouse"
            : Open == Page.Settings ? "Up and down choose, left and right change, or click < and >. Esc: back"
            : Open == Page.Controls ? "Enter or a click, then the new key. Esc: back" : "Arrows and Enter, or the mouse. Esc: back";
        Hud.Label(style, new Rect(x, Screen.height - line * 1.4f, w, line * 1.3f), help, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.6f));
    }
}

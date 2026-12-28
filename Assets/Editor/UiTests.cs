using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Keys and changing them, the menu pages' layout, messages and prompts, first hints, lamps shown while driving, beacons, the prayer figure.</summary>
public static partial class HalalTests
{
    /// <summary>Only these (batch: -executeMethod HalalTests.RunUi).</summary>
    public static void RunUi()
    {
        bool pass = KeyTests() & ScreenTests() & MenuTests() & PrayerFigureTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    static void UseTestSettings()
    {
        foreach (var f in new[] { TestSettings, TestSettings + ".tmp" }) if (File.Exists(f)) File.Delete(f);
        GameSettings.PathOverride = TestSettings;
        GameSettings.Current = GameSettings.Load(TestSettings, out _);
    }

    static void LeaveTestSettings() { GameSettings.PathOverride = null; GameSettings.Current = null; }

    // ================================================================== keys
    internal static bool KeyTests() => Report("Keys test", "KeyTest.txt", () =>
    {
        UseTestSettings();
        try
        {
            GameKeys.Reset();
            Check(GameKeys.All.Length == Enum.GetValues(typeof(GameKeys.Act)).Length && GameKeys.All.All(d => GameKeys.Clashes(d.act, d.key).Count == 0), $"{GameKeys.All.Length} actions, no two that are used together on one key");
            Check(GameKeys.MoveNames == "WASD" && GameKeys.Name(KeyCode.LeftShift) == "Left Shift" && GameKeys.Name(KeyCode.Alpha7) == "7", "key names as a player knows them");
            Check(GameKeys.Set(GameKeys.Act.Job, KeyCode.K, out string said) && GameKeys.Of(GameKeys.Act.Job) == KeyCode.K, $"a free key: \"{said}\"");
            Check(GameKeys.Set(GameKeys.Act.Job, KeyCode.G, out said) && GameKeys.Of(GameKeys.Act.Job) == KeyCode.G && GameKeys.Of(GameKeys.Act.Map) == KeyCode.K, $"a key in use: the two change places: \"{said}\"");
            Check(!GameKeys.Set(GameKeys.Act.Job, KeyCode.E, out said) && GameKeys.Of(GameKeys.Act.Job) == KeyCode.G, $"E is used twice (on foot and driving): refused: \"{said}\"");
            Check(!GameKeys.Set(GameKeys.Act.Map, KeyCode.Escape, out said) && !GameKeys.Set(GameKeys.Act.Map, KeyCode.UpArrow, out _), $"Esc and the arrows stay what they are: \"{said}\"");
            Check(GameKeys.Set(GameKeys.Act.Pray, KeyCode.L, out _) && GameKeys.Of(GameKeys.Act.Headlights) == KeyCode.L && GameKeys.Clashes(GameKeys.Act.Pray, KeyCode.L).Count == 0, "one key may do one thing on foot and another at the wheel");
            Check(!GameKeys.Set(GameKeys.Act.Enter, KeyCode.L, out said), $"but not something used everywhere as well: \"{said}\"");
            Check(All(), "after all that nothing clashes");

            // kept with the settings
            GameSettings.Current.keys = GameKeys.Save();
            GameSettings.Current.Save(TestSettings, out _);
            GameKeys.Reset();
            GameSettings.Current = GameSettings.Load(TestSettings, out _);
            Check(GameKeys.Of(GameKeys.Act.Job) == KeyCode.G && GameKeys.Of(GameKeys.Act.Map) == KeyCode.K && GameKeys.Of(GameKeys.Act.Pray) == KeyCode.L, $"kept in the settings file: {string.Join(", ", GameSettings.Current.keys)}");
            GameKeys.Load(new[] { "Job:Nonsense", "What:K", "Map:Escape", null, "Siren:B" });
            Check(GameKeys.Of(GameKeys.Act.Job) == KeyCode.J && GameKeys.Of(GameKeys.Act.Map) == KeyCode.G && GameKeys.Of(GameKeys.Act.Siren) == KeyCode.B, "lines that make no sense are left out");
            GameKeys.Load(new[] { "Job:G" });
            Check(GameKeys.Of(GameKeys.Act.Job) == KeyCode.J, "a file with a clash: the game's own keys");
            File.WriteAllText(TestSettings, "{\"version\": 1, \"mouseSpeed\": 3.0}");
            GameSettings.Current = GameSettings.Load(TestSettings, out _);
            Check(!GameKeys.AnyChanged && GameSettings.Current.textSize == 100 && GameSettings.Current.hintsSeen == 0, "an older settings file: the game's own keys, text at 100 %");

            // pedals and steering follow the keys
            float v = 0f;
            for (int i = 0; i < 10; i++) v = GameKeys.Follow(v, 1f, 0.02f);
            Check(Mathf.Abs(v - 0.6f) < 0.01f && GameKeys.Follow(1f, -1f, 0.02f) < 0f && GameKeys.Follow(0.03f, 0f, 0.02f) == 0f, "pedals and steering follow the keys within a third of a second");

            // every key goes through GameKeys: only the menu's and the map's own fixed keys are named elsewhere
            var allowed = new Regex(@"KeyCode\.(Escape|Return|KeypadEnter|Space|UpArrow|DownArrow|LeftArrow|RightArrow|Tab|Backspace|Equals|Minus|KeypadPlus|KeypadMinus|None)\b");
            var bad = Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories).Where(f => !f.EndsWith("GameKeys.cs") && !f.EndsWith("DriveGame.cs"))
                .SelectMany(f => File.ReadAllLines(f).Where(l => l.Contains("KeyCode.") && allowed.Replace(l, "").Contains("KeyCode.")).Select(l => $"{Path.GetFileName(f)}: {l.Trim()}")).ToList();
            Check(bad.Count == 0, $"no other key is fixed in the code{(bad.Count > 0 ? ": " + string.Join(" | ", bad) : "")}");
        }
        finally { GameKeys.Reset(); LeaveTestSettings(); }
        static bool All() => GameKeys.All.All(d => GameKeys.Clashes(d.act, GameKeys.Of(d.act)).Count == 0);
    });

    // ================================================================== what the screen shows
    static GUIStyle TestStyle(int size) => new() { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), fontSize = size };

    internal static bool ScreenTests() => Report("Screen text test", "ScreenTest.txt", () =>
    {
        UseTestSettings();
        var net = OpenMap(out var d, out var board, out var go);
        var menu = go.GetComponent<GameMenu>();
        var mb = Missions(net, go);
        var halal = go.GetComponent<Halal>(); halal.Hook();
        var clock = go.GetComponent<GameClock>();
        var prayers = go.GetComponent<Prayers>();
        try
        {
            // ---- every menu page fits, wrapped and scrolled, at every text size
            board.Wallet = 1234567; board.JobsDone = 123;
            board.SaveGame();
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (1366, 768) })
                foreach (int percent in GameSettings.TextChoices)
                {
                    var style = TestStyle(Hud.FontSize(14, 42, h, percent));
                    var wrong = new List<string>();
                    int wrapped = 0, scrolled = 0;
                    foreach (GameMenu.Page page in Enum.GetValues(typeof(GameMenu.Page)))
                    {
                        if (page == GameMenu.Page.None) continue;
                        menu.Close();
                        menu.Show(page);
                        var items = menu.Items();
                        float scroll = 0f;
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (!items[i].enabled || items[i].heading) continue;
                            var l = GameMenu.Arrange(items, style, w, h, i, true, ref scroll);
                            if (!l.Shown(i)) wrong.Add($"{page}: \"{items[i].text}\" out of view when selected");
                            if (l.page.yMax + l.line * 3.2f > h || l.page.xMax > w - 15f) wrong.Add($"{page}: page off the screen");
                            if (l.MostScroll > 0f) scrolled++;
                        }
                        var all = GameMenu.Arrange(items, style, w, h, 0, false, ref scroll);
                        for (int i = 0; i < items.Count; i++)
                        {
                            bool columns = (items[i].change != null || items[i].columns) && items[i].text.Contains(": ");
                            string text = columns ? items[i].text.Substring(0, items[i].text.IndexOf(": ")) : items[i].text;
                            if (style.CalcHeight(new GUIContent(text), columns ? all.page.width * 0.5f : all.page.width) > all.rows[i].height + 0.5f) wrong.Add($"{page}: \"{text}\" cut off");
                            if (all.rows[i].height > all.line * 1.3f) wrapped++;
                            if (i > 0 && all.rows[i].yMin < all.rows[i - 1].yMax - 0.5f) wrong.Add($"{page}: rows overlap");
                        }
                    }
                    Check(wrong.Count == 0, $"{w}x{h}, text {percent} %: every line of every page can be read ({wrapped} wrapped, {(scrolled > 0 ? "long pages scroll" : "nothing scrolls")}){(wrong.Count > 0 ? ": " + string.Join("; ", wrong.Distinct().Take(6)) : "")}");
                }
            menu.Close(); menu.Show(GameMenu.Page.Credits);
            Check(menu.Items().Any(i => i.text.EndsWith("standard shadow rule.")), "the credits line is whole");

            // ---- the controls page
            menu.Close(); menu.Show(GameMenu.Page.Title);
            Check(menu.Select("Controls"), "Controls on the title menu");
            menu.Choose();
            var c = menu.Items();
            Check(menu.Open == GameMenu.Page.Controls && string.Join("|", c.Where(i => i.heading).Take(3).Select(i => i.text)) == "On foot|Driving|Anywhere" && c.Count(i => i.columns) == GameKeys.All.Length,
                  $"controls: {string.Join(" / ", c.Select(i => i.text))}");
            menu.Select("Take the parcel"); menu.Choose();
            Check(menu.Listening && menu.Items()[menu.Selected].text.EndsWith("press a key"), $"waits for a key: \"{menu.Note}\"");
            menu.Assign(KeyCode.Escape);
            Check(!menu.Listening && GameKeys.Of(GameKeys.Act.Job) == KeyCode.J, "Esc leaves it as it was");
            menu.Choose(); menu.Assign(KeyCode.K);
            Check(!menu.Listening && menu.Items()[menu.Selected].text == "Take the parcel: K", $"changed: \"{menu.Note}\"");
            menu.Back();
            Check(GameSettings.Load(TestSettings, out _).keys.SequenceEqual(new[] { "Job:K" }), "leaving the page saves the keys");
            d.GetComponent<PlayerCharacter>().Teleport(board.Job.pickup.point, Quaternion.identity);
            board.Tick(0f);
            Check(board.Objective().StartsWith("K: take the parcel"), $"the hint on screen shows the new key: \"{board.Objective()}\"");
            menu.Select("Controls"); menu.Choose(); menu.Select("Reset to defaults"); menu.Choose();
            Check(GameKeys.Of(GameKeys.Act.Job) == KeyCode.J && !GameKeys.AnyChanged && !menu.Items().First(i => i.text == "Reset to defaults").enabled, "reset to defaults");
            menu.Back(); menu.Close();

            // ---- text size
            Check(Hud.FontSize(13, 50, 720, 100) == 14 && Hud.FontSize(13, 50, 720, 150) == 22 && Hud.FontSize(13, 50, 400, 125) == 16, "text sizes 100, 125 and 150 %");

            // ---- where things are
            foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f) })
            {
                Rect area = HudText.MessageArea(w, h), map = MapHud.RadarRect(w, h);
                Check(!area.Overlaps(map) && area.yMin >= h * 0.79f && area.yMax < h && area.width > w * 0.5f, $"{w:0}x{h:0}: messages beside the minimap and below the car ({area.xMin:0}..{area.xMax:0}, {area.yMin:0}..{area.yMax:0}; map to {map.xMax:0})");
            }

            // ---- messages wait for one another
            HudText.Messages.Clear();
            HudText.Messages.Post("one", 4f); HudText.Messages.Post("two", 4f); HudText.Messages.Post("two", 4f); HudText.Messages.Post("three", 5f);
            var seen = new List<string>();
            float t = 0f;
            while (HudText.Messages.Now != null && t < 60f) { if (seen.Count == 0 || seen[^1] != HudText.Messages.Now) seen.Add(HudText.Messages.Now); HudText.Messages.Tick(0.1f); t += 0.1f; }
            Check(string.Join(",", seen) == "one,two,three" && t > 9.5f && t < 10.6f, $"three messages one after another ({t:0.0} s), a repeated one only once");
            for (int i = 0; i < 20; i++) HudText.Messages.Post("m" + i);
            Check(HudText.Messages.Waiting == HudText.Messages.Most - 1, "never more than a few waiting");
            HudText.Messages.Clear();

            // ---- J away from the pickup
            var leg = board.Job;
            var pc = d.GetComponent<PlayerCharacter>();
            pc.Teleport(leg.pickup.point + Vector3.forward * 30f, Quaternion.identity);
            Check(!board.TryAccept() && board.Message.StartsWith("No parcel here. The pickup is 30 m ") && HudText.Messages.Now == board.Message, $"J away from the pickup: \"{board.Message}\"");
            Check(JobBoard.Way(Vector3.forward, Vector3.forward * 50f) == "ahead" && JobBoard.Way(Vector3.forward, new Vector3(-50f, 0f, -50f)) == "behind you, to the left", "which way, in words");
            mb.Accept(3);
            Check(!board.TryAccept() && board.Message.Contains("mission"), $"J during a mission: \"{board.Message}\"");
            mb.Cancel();

            // ---- what the vehicle's lamps and brakes are doing
            var car = Object.FindFirstObjectByType<VehicleSwitcher>().cars.First(x => x.GetComponent<VehicleAccess>() && x.GetComponent<VehicleAccess>().right == VehicleAccess.Right.Owned);
            Check(d.VehicleState().Count == 0, "on foot no lamps are shown");
            d.Take(car);
            string State() => string.Join(", ", d.VehicleState().Where(s => s.on).Select(s => s.name));
            var lights = car.GetComponent<VehicleLights>();
            car.handbrake = 0f;
            Check(State() == "" && d.VehicleState().Select(s => s.name).SequenceEqual(new[] { "Headlights", "< Left", "Right >", "Hazard", "Handbrake" }), "driving: headlights, indicators, hazards and handbrake, all off");
            lights.headlights = true; lights.indicator = VehicleLights.Indicator.Left; car.handbrake = 1f;
            Check(State() == "Headlights, < Left, Handbrake", $"on: {State()}");
            lights.headlights = false; lights.indicator = VehicleLights.Indicator.Hazard; car.handbrake = 0f;
            Check(State() == "< Left, Right >, Hazard", $"on: {State()}");
            lights.indicator = VehicleLights.Indicator.Off;

            // ---- upside down
            Check(d.Hint() == null, "no hint while the car stands on its wheels");
            var up = car.transform.rotation;
            car.transform.rotation = up * Quaternion.Euler(0f, 0f, 170f);
            Check(d.Hint() == "F: get out, then F again to set it upright", $"in an overturned car: \"{d.Hint()}\"");
            car.transform.rotation = up;
            Check(d.TopLine().Contains("(WASD: drive, Space: brake, F: get out)"), $"\"{d.TopLine()}\"");

            // ---- first-time hints, each once
            var hints = d.gameObject.AddComponent<FirstHints>();
            hints.player = d;
            d.TryExit();
            HudText.Messages.Clear();
            GameSettings.Current.hintsSeen = 0;
            clock.Set(new DateTime(2026, 12, 24), 10 * 60);
            var shown = new List<FirstHints.Hint>();
            float first = -1f;
            for (t = 0f; t < 120f; t += 0.5f)
            {
                var k = hints.Tick(0.5f);
                if (k.HasValue) { shown.Add(k.Value); if (first < 0f) first = t; }
                HudText.Messages.Tick(0.5f);
            }
            Check(first < 6f && shown.Contains(FirstHints.Hint.Job) && shown.Contains(FirstHints.Hint.Missions) && shown.Distinct().Count() == shown.Count && !shown.Contains(FirstHints.Hint.Indicators) && !shown.Contains(FirstHints.Hint.Pray),
                  $"on foot at 10:00, in two minutes: {string.Join(", ", shown)}");
            clock.Set(new DateTime(2026, 12, 24), 13 * 60);
            for (t = 0f; t < 30f; t += 0.5f) { var k = hints.Tick(0.5f); if (k.HasValue) shown.Add(k.Value); HudText.Messages.Tick(0.5f); }
            Check(shown[^1] == FirstHints.Hint.Pray && FirstHints.Text(FirstHints.Hint.Pray).Contains("P prays"), $"at a prayer time: \"{FirstHints.Text(FirstHints.Hint.Pray)}\"");
            Object.DestroyImmediate(hints);
            menu.NewGame();
            Check(GameSettings.Current.hintsSeen == 0, "a new game shows the hints again");

            // ---- beacons: thin, and gone close by
            Check(Hud.BeaconShare(3f) == 0f && Hud.BeaconShare(6f) == 0f && Hud.BeaconShare(14f) < 0.5f && Hud.BeaconShare(25f) == 1f && Hud.BeaconShare(400f) == 1f, "a beacon fades within 25 m and is gone at 6 m");
            var cam = Camera.main;
            float Alpha(float away) { cam.transform.position = board.Job.pickup.point + new Vector3(away, 2f, 0f); board.Tick(0f); return board.ActiveBeacon.GetComponent<Renderer>().sharedMaterial.color.a; }
            float far = Alpha(200f), close = Alpha(4f);
            Check(far > 0.3f && close < 0.01f && board.ActiveBeacon.transform.localScale.x < 1f, $"the pickup beacon from 200 m: {far:0.00}, from 4 m: {close:0.00}; {board.ActiveBeacon.transform.localScale.x:0.0} m wide");

            // ---- nothing of the game under a menu or the full map
            menu.Show(GameMenu.Page.Pause);
            Check(GameMenu.Current == menu && Hud.Hidden, "under a menu the game's lines are hidden");
            menu.Close();
            Check(!Hud.Hidden, "and back afterwards");
            Check(File.ReadAllText("Assets/Scripts/UI/HudText.cs").Contains("Hud.Hidden") && new[] { "Jobs/JobBoard", "Missions/MissionBoard", "Halal/Prayers", "Player/PlayerDriver" }.All(f => !File.ReadAllText($"Assets/Scripts/{f}.cs").Contains("void OnGUI")), "only HudText draws the game's lines");
        }
        finally
        {
            menu.Close();
            GameKeys.Reset();
            HudText.Messages.Clear();
            LeaveTestSettings();
            Close(net);
        }
    });

    // ================================================================== the figure in prayer
    internal static bool PrayerFigureTests() => Report("Prayer figure test", "PrayerFigureTest.txt", () =>
    {
        Check(Mathf.Abs(PrayerTimes.Qibla - 255.9f) < 0.5f, $"the qibla from Islamabad: {PrayerTimes.Qibla:0.0} degrees");
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        var pc = Object.FindFirstObjectByType<PlayerCharacter>();
        pc.Init();
        var model = pc.model;
        Transform F(string n) => model.GetComponentsInChildren<Transform>(true).First(x => x.name == n || x.name.StartsWith(n + "."));
        Transform head = F("Head"), hips = F("Hips"), shin = F("Shin_L"), hand = F("LowerArm_L");
        float ground = pc.transform.position.y;
        float Low(Transform t) => t.GetComponent<Renderer>().bounds.min.y - ground;
        var cam = new GameObject("Camera").AddComponent<Camera>();
        var rt = new RenderTexture(1500, 420, 24);
        cam.targetTexture = rt;
        cam.fieldOfView = 24f;
        var read = new Texture2D(1500, 420, TextureFormat.RGB24, false);
        var strip = new[] { 0.15f, 0.40f, 0.60f, 0.70f, 0.95f };
        var shots = new List<Color[]>();
        float standing = 0f;
        foreach (float p in strip)
        {
            pc.Pray(p);
            Vector3 fwd = pc.transform.forward;
            float headUp = head.position.y - ground, hipsUp = hips.position.y - ground, ahead = Vector3.Dot(head.position - hips.position, fwd);
            string what = $"{p:0.00}: head {headUp:0.00} m up and {ahead:0.00} m ahead of the hips, hips {hipsUp:0.00} m, head to {Low(head):0.00}, knee at {shin.position.y - ground:0.00}, forearm to {Low(hand):0.00}";
            if (p == 0.15f) { standing = headUp; Check(headUp > 1.3f && Mathf.Abs(ahead) < 0.1f, "standing " + what); }
            else if (p == 0.40f) Check(headUp < standing * 0.85f && ahead > 0.35f && hipsUp > 0.8f, "bowing " + what);
            else if (p == 0.60f) Check(Low(head) < 0.12f && Low(head) > -0.1f && ahead > 0.4f && shin.position.y - ground < 0.18f && shin.position.y > ground && Low(hand) < 0.12f && Low(hand) > -0.12f, "prostrating " + what);
            else Check(headUp > 0.6f && headUp < standing * 0.7f && hipsUp < 0.35f, "sitting " + what);
            cam.transform.position = pc.transform.position + pc.transform.right * 5.5f + pc.transform.up * 1.2f + fwd * 0.2f;
            cam.transform.LookAt(pc.transform.position + Vector3.up * 0.75f + fwd * 0.2f);
            cam.aspect = 300f / 420f;
            cam.rect = new Rect(shots.Count / 5f, 0f, 0.2f, 1f);
            cam.Render();
            shots.Add(null);
        }
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, 1500, 420), 0, 0);
        RenderTexture.active = null;
        File.WriteAllBytes($"{Folder}/prayer_figure.png", read.EncodeToPNG());
        Check(Mathf.Abs(Mathf.DeltaAngle(pc.transform.eulerAngles.y, PrayerTimes.Qibla)) < 0.5f && pc.Praying, "faces the qibla");
        pc.StopPraying();
        Check(!pc.Praying && Mathf.Abs(head.position.y - ground - standing) < 0.06f, $"and stands up again afterwards (head {head.position.y - ground:0.00} m)");
        cam.targetTexture = null;
    });
}

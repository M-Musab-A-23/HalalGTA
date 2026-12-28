using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Draws the game's own lines, all in one place so that they never lie over one another:
///  - top left: the vehicle, its lamps and brakes, the job or mission;
///  - top right: savings, trust, the clock and the next prayer;
///  - bottom middle, beside the minimap and below the car: messages, one after another, and what the keys do here;
///  - upper middle: the summary after a job or mission.
/// Hidden under the menus and the full map. The other parts only say what there is to show.
/// </summary>
public class HudText : MonoBehaviour
{
    public PlayerDriver player;

    static readonly Color Gold = new(1f, 0.92f, 0.6f), Late = new(1f, 0.55f, 0.4f), Sky = new(0.65f, 0.85f, 1f), Mint = new(0.8f, 0.95f, 0.85f);

    void Awake() => useGUILayout = false;
    void OnDestroy() => Messages.Clear();
    void Update() => Messages.Tick(Time.deltaTime);

    /// <summary>
    /// Messages wait for one another. Each stays for the time it asks for, less when others are waiting;
    /// the same text twice in a row is one message.
    /// </summary>
    public static class Messages
    {
        class Entry { public string text; public float seconds; }
        static readonly List<Entry> list = new();
        static float shown;
        public const float Least = 2.5f;
        public const int Most = 6;

        public static string Now => list.Count > 0 ? list[0].text : null;
        public static int Waiting => Mathf.Max(0, list.Count - 1);

        public static void Post(string text, float seconds = 4f)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (list.Count > 0 && list[^1].text == text) { list[^1].seconds = Mathf.Max(list[^1].seconds, seconds); if (list.Count == 1) shown = 0f; return; }
            if (list.Count >= Most) list.RemoveAt(1);
            if (list.Count == 0) shown = 0f;
            list.Add(new Entry { text = text, seconds = seconds });
        }

        public static void Tick(float dt)
        {
            if (list.Count == 0) return;
            shown += dt;
            if (shown < (list.Count > 1 ? Mathf.Min(list[0].seconds, Least) : list[0].seconds)) return;
            list.RemoveAt(0);
            shown = 0f;
        }

        public static void Clear() { list.Clear(); shown = 0f; }
    }

    /// <summary>What the keys do here and now, most pressing first.</summary>
    public List<(string text, Color color)> Prompts()
    {
        var list = new List<(string, Color)>();
        void Add(string t, Color c) { if (!string.IsNullOrEmpty(t)) list.Add((t, c)); }
        if (!player) return list;
        if (MissionBoard.Current) Add(MissionBoard.Current.HelpHint(), Sky);
        Add(player.Hint(), Color.white);
        if (Prayers.Current && !Prayers.Busy) Add(Prayers.Current.Offer(), Mint);
        return list;
    }

    // ------------------------------------------------------------------ drawing
    GUIStyle style;

    /// <summary>Where the messages go: between the minimap and its mirror image on the right, down to just over the bottom edge.</summary>
    public static Rect MessageArea(float width, float height)
    {
        float map = MapHud.RadarRect(width, height).xMax + height * 0.03f;
        return new Rect(map, height * 0.80f, width - map * 2f, height * 0.165f);
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Hud.Hidden || !player || !player.enabled) return;
        style ??= new GUIStyle(GUI.skin.label) { padding = new RectOffset(0, 0, 0, 0) };
        style.fontSize = Hud.FontSize(13, 50);
        float line = style.fontSize * 1.7f, w = Screen.width, h = Screen.height;
        var jobs = JobBoard.Current;
        var missions = MissionBoard.Current;
        var prayers = Prayers.Current;

        // top left
        var left = new List<(string, Color)> { (player.TopLine(), Color.white) };
        bool carrying = jobs && jobs.Now == JobBoard.State.Carrying;
        if (jobs && jobs.Job != null && (carrying || !jobs.Suspended)) left.Add((jobs.Objective(), carrying && jobs.TimeLeft < 0f ? Late : Gold));
        if (missions && missions.Active != null)
        {
            left.Add((missions.Objective(), missions.Overdue ? Late : Sky));
            if (missions.Active.spec.kind == MissionBoard.Kind.Ambulance && missions.Aboard)
                left.Add(($"Patient comfort {missions.Comfort * 100f:0} %", missions.Comfort >= 0.7f ? Color.white : Late));
        }
        float y = Column(left, new Rect(16f, 10f, w * 0.6f, h), TextAnchor.UpperLeft);
        if (player.Vehicle) Lamps(player.VehicleState(), 16f, y + line * 0.2f, line);

        // top right
        var right = new List<(string, Color)>();
        if (jobs && jobs.Job != null) right.Add((jobs.Status(), Color.white));
        if (prayers) right.Add((prayers.ClockLine(), Mint));
        Column(right, new Rect(w * 0.6f + 24f, 10f, w * 0.4f - 40f, h), TextAnchor.UpperRight);

        // markers over the goal, the summary, messages and prompts
        if (jobs) jobs.DrawMarker(style, line);
        if (missions) missions.DrawMarker(style, line);
        if (jobs && jobs.SummaryShown) Hud.Panel(style, jobs.Last.Lines(), line);
        else if (missions && missions.SummaryShown && missions.Active == null) Hud.Panel(style, missions.Last.lines, line);
        if (Prayers.Busy) { prayers.DrawProgress(style, line); return; }
        var bottom = Prompts();
        if (Messages.Now != null) bottom.Insert(0, (Messages.Now, Color.white));
        Bottom(bottom, MessageArea(w, h));
    }

    /// <summary>Lines under one another, each wrapped to the width, on a dark backing. Returns the y below them.</summary>
    float Column(List<(string text, Color color)> lines, Rect area, TextAnchor anchor)
    {
        style.wordWrap = true;
        float y = area.y, gap = style.fontSize * 0.25f;
        foreach (var (text, color) in lines)
        {
            if (string.IsNullOrEmpty(text)) continue;
            var c = new GUIContent(text);
            style.CalcMinMaxWidth(c, out _, out float wide);
            wide = Mathf.Min(area.width, wide + 2f);
            float tall = style.CalcHeight(c, wide);
            float x = anchor == TextAnchor.UpperRight ? area.xMax - wide : anchor == TextAnchor.UpperCenter ? area.x + (area.width - wide) * 0.5f : area.x;
            Hud.Box(new Rect(x - 6f, y - 2f, wide + 12f, tall + 4f), Hud.Backing);
            Hud.Label(style, new Rect(x, y, wide, tall), text, anchor, color);
            y += tall + gap + 4f;
        }
        style.wordWrap = false;
        return y;
    }

    /// <summary>The same from the bottom of the area upwards.</summary>
    void Bottom(List<(string text, Color color)> lines, Rect area)
    {
        if (lines.Count == 0) return;
        style.wordWrap = true;
        float gap = style.fontSize * 0.25f + 4f, tall = 0f;
        foreach (var l in lines) tall += style.CalcHeight(new GUIContent(l.text), area.width) + gap;
        Column(lines, new Rect(area.x, Mathf.Max(area.y - Mathf.Max(0f, tall - area.height), area.yMax - tall), area.width, area.height), TextAnchor.UpperCenter);
    }

    /// <summary>Headlights, indicators, hazards, handbrake and siren: bright when on, dim when off.</summary>
    void Lamps(List<(string name, bool on, Color color)> state, float x, float y, float line)
    {
        int big = style.fontSize;
        style.fontSize = Mathf.Max(10, Mathf.RoundToInt(big * 0.82f));
        foreach (var (name, on, color) in state)
        {
            style.CalcMinMaxWidth(new GUIContent(name), out _, out float w);
            var r = new Rect(x - 6f, y, w + 14f, line * 0.95f);
            Hud.Box(r, on ? new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 0.85f) : new Color(0f, 0f, 0f, 0.35f));
            Hud.Label(style, r, name, TextAnchor.MiddleCenter, on ? color : new Color(1f, 1f, 1f, 0.45f));
            x += r.width + 5f;
        }
        style.fontSize = big;
    }
}

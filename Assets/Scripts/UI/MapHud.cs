using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The minimap in the bottom-left corner and the full map (G, or Map in the pause menu).
///  - Minimap: round, centred on the player and turned with the camera, zooming out with speed. Shows the
///    way to the current goal along the real lanes (mission step, else the delivery, else your own
///    waypoint), the goal itself (kept on the rim when out of range), masjids, your car when on foot,
///    and north.
///  - Full map: the whole city. Mouse wheel or +/- zoom, drag or WASD/arrows pan, left click sets a
///    waypoint, right click or Backspace clears it, G or Esc closes. The game stands still while it is open.
/// The map picture is baked from the map chunks by MapAtlasBuilder (Assets/Art/Map/MapAtlas.png).
/// </summary>
[DefaultExecutionOrder(-40)]
public class MapHud : MonoBehaviour
{
    public Texture2D atlas;
    [Tooltip("World area of the atlas: x min, z min, width, depth (metres).")]
    public Vector4 area = new(-3000, -3000, 4000, 4500);
    public PlayerDriver player;
    public SliceNetwork network;
    [Tooltip("Hidden/Margalla/Radar. Assigned here so the build keeps it: a shader only found by name is stripped.")]
    public Shader radarShader;

    public static MapHud Current { get; private set; }
    public static bool FullOpen => Current && Current.full;
    /// <summary>The frame the full map was closed with Esc (the pause menu must not take that Esc too).</summary>
    public static int EscUsedFrame { get; private set; } = -1;

    public Vector3? Waypoint { get; set; }
    public List<Vector3> Route { get; private set; } = new();
    public float RouteLength { get; private set; }
    public string GoalName { get; private set; }
    public Vector3? Goal { get; private set; }
    public Color GoalColor { get; private set; }

    /// <summary>The map can be drawn: its picture and its shader are both there.</summary>
    public bool Available => atlas && radarMat;
    public bool IsFull => full;
    /// <summary>What the map has to say (it could not be opened).</summary>
    public string Message { get; private set; }
    float messageUntil;

    bool full, shown = true;
    float timeScaleWas = 1f;
    Material radarMat, lineMat;
    GUIStyle style;
    float radiusM = 140f;
    // full map view: centre (world x, z) and metres per screen pixel
    Vector2 viewCentre;
    float viewScale = 4f;
    bool dragging;
    Vector2 dragFrom;
    float nextRoute;
    Vector3 routeFrom, routeGoal;
    List<LaneNode> laneNodes;
    readonly List<(string name, Vector2 at)> labels = new();

    static readonly Color Amber = new(1f, 0.72f, 0.15f), Mint = new(0.35f, 0.95f, 0.7f), Violet = new(0.78f, 0.45f, 1f),
                          MissionRed = new(1f, 0.35f, 0.32f), MasjidGreen = new(0.3f, 0.85f, 0.45f), CarBlue = new(0.45f, 0.7f, 1f);

    void Awake()
    {
        Current = this;
        useGUILayout = false;
        if (!SaveStore.Allowed(Environment.GetCommandLineArgs())) shown = false;   // the benchmark flies without a HUD
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
        if (full && Application.isPlaying) Time.timeScale = timeScaleWas;
    }

    /// <summary>Makes the materials the map is drawn with (Start; editor tests call it).</summary>
    public void MakeMaterials()
    {
        var radar = radarShader ? radarShader : Shader.Find("Hidden/Margalla/Radar");
        radarMat = radar ? new Material(radar) { hideFlags = HideFlags.HideAndDontSave } : null;
        // both are in every build: Internal-Colored with the engine, Sprites/Default in Always Included Shaders
        var line = Shader.Find("Hidden/Internal-Colored");
        if (!line) line = Shader.Find("Sprites/Default");
        lineMat = line ? new Material(line) { hideFlags = HideFlags.HideAndDontSave } : null;
        if (lineMat)
        {
            lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            lineMat.SetInt("_Cull", 0);
        }
        if (!Available || !lineMat)
            Debug.LogError($"MapHud: the map cannot be drawn (picture {(atlas ? "ok" : "missing")}, map shader {(radarMat ? "ok" : "missing")}, line shader {(lineMat ? "ok" : "missing")})");
    }

    void Start()
    {
        MakeMaterials();
        if (!player) player = FindAnyObjectByType<PlayerDriver>();
        if (!network) network = FindAnyObjectByType<SliceNetwork>();
        viewCentre = new Vector2(area.x + area.z * 0.5f, area.y + area.w * 0.5f);
        // labels for the main roads: the middle of each long named road
        if (network && network.roadsJson)
        {
            var data = SliceRoadData.Parse(network.roadsJson.text);
            var seen = new HashSet<string>();
            foreach (var r in data.roads.Where(r => !string.IsNullOrEmpty(r.name) && (r.highway is "primary" or "secondary" or "trunk" or "tertiary"))
                                        .OrderByDescending(r => SliceGeo.Length(SliceRoadData.Points(r))))
            {
                if (!seen.Add(r.name)) continue;
                var pts = SliceRoadData.Points(r);
                var mid = pts[pts.Count / 2];
                labels.Add((r.name, new Vector2(mid.x, mid.z)));
            }
            foreach (var lm in data.landmarks)
                labels.Add((lm.prefab == "FaisalMasjid" ? "Faisal Masjid" : lm.prefab == "PakistanMonument" ? "Pakistan Monument" : lm.prefab, new Vector2(lm.x, lm.y)));
        }
    }

    // ------------------------------------------------------------------ state
    Transform Me => player ? (player.Vehicle ? player.Vehicle.transform : player.transform) : null;

    void Update()
    {
        if (!shown || !Me) return;
        if (Message != null && Time.unscaledTime > messageUntil) Message = null;
        if (GameKeys.Down(GameKeys.Act.Map) && !GameMenu.IsOpen) SetFull(!full);
        else if (full && Input.GetKeyDown(KeyCode.Escape)) { SetFull(false); EscUsedFrame = Time.frameCount; }
        if (full) FullInput();

        float kmh = player && player.Vehicle ? player.Vehicle.GetComponent<Rigidbody>().linearVelocity.magnitude * 3.6f : 0f;
        radiusM = Mathf.Lerp(radiusM, Mathf.Lerp(120f, 280f, Mathf.InverseLerp(10f, 90f, kmh)), Time.unscaledDeltaTime * 1.5f);
        UpdateGoal();
    }

    public void SetFull(bool on)
    {
        if (on == full) return;
        if (on && !Available)                    // never stop the game for a map that cannot be shown
        {
            Message = "The map is not available";
            messageUntil = Time.unscaledTime + 4f;
            HudText.Messages.Post(Message);
            Debug.LogError($"MapHud: the full map was not opened (picture {(atlas ? "ok" : "missing")}, map shader {(radarMat ? "ok" : "missing")})");
            return;
        }
        full = on;
        if (on)
        {
            timeScaleWas = Time.timeScale > 0f ? Time.timeScale : 1f;
            if (Application.isPlaying) Time.timeScale = 0f;
            var p = Me ? Me.position : Vector3.zero;
            viewCentre = new Vector2(p.x, p.z);
            viewScale = 2.5f;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }
        else if (Application.isPlaying)
        {
            Time.timeScale = timeScaleWas;
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;      // the mouse looks round again
        }
    }

    void FullInput()
    {
        float pan = viewScale * 600f * Time.unscaledDeltaTime;
        if (GameKeys.Forwards > 0f) viewCentre.y += pan;
        if (GameKeys.Forwards < 0f) viewCentre.y -= pan;
        if (GameKeys.Sideways > 0f) viewCentre.x += pan;
        if (GameKeys.Sideways < 0f) viewCentre.x -= pan;
        float wheel = Input.mouseScrollDelta.y;
        if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) wheel += 1;
        if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) wheel -= 1;
        if (Mathf.Abs(wheel) > 0.01f)
        {
            // zoom about the mouse
            var before = ScreenToWorld(Input.mousePosition);
            viewScale = Mathf.Clamp(viewScale * Mathf.Pow(0.8f, wheel), 0.6f, 12f);
            var after = ScreenToWorld(Input.mousePosition);
            viewCentre += before - after;
        }
        if (Input.GetMouseButtonDown(0)) { dragging = false; dragFrom = Input.mousePosition; }
        if (Input.GetMouseButton(0) && ((Vector2)Input.mousePosition - dragFrom).magnitude > 6f)
        {
            dragging = true;
            Vector2 now = Input.mousePosition;
            viewCentre -= (now - dragFrom) * viewScale;
            dragFrom = now;
        }
        if (Input.GetMouseButtonUp(0) && !dragging)
        {
            var w = ScreenToWorld(Input.mousePosition);
            float y = SliceBenchmark.GroundY(w.x, w.y);
            if (!float.IsNaN(y))                    // (outside the city there is nowhere to go)
            {
                Waypoint = new Vector3(w.x, y, w.y);
                nextRoute = 0f;
            }
        }
        if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Backspace)) { Waypoint = null; nextRoute = 0f; }
        viewCentre.x = Mathf.Clamp(viewCentre.x, area.x, area.x + area.z);
        viewCentre.y = Mathf.Clamp(viewCentre.y, area.y, area.y + area.w);
    }

    /// <summary>Mouse (pixels, y up) to world x, z on the full map.</summary>
    Vector2 ScreenToWorld(Vector2 px) => viewCentre + (px - new Vector2(Screen.width, Screen.height) * 0.5f) * viewScale;

    void UpdateGoal()
    {
        Goal = null; GoalName = null;
        var mb = MissionBoard.Current;
        var jb = JobBoard.Current;
        if (mb && mb.Now != null && mb.Now.stop != null)
        {
            Goal = mb.Now.stop.point; GoalName = mb.Now.stop.name; GoalColor = MissionRed;
            if (mb.Now.items.Count > 0)
            {
                // the nearest item still to pick up
                var me = Me.position;
                var left = mb.Now.items.Where((_, i) => !mb.Collected.Contains(i)).ToList();
                if (left.Count > 0) Goal = left.OrderBy(p => (p - me).sqrMagnitude).First();
            }
        }
        else if (jb && !jb.Suspended && jb.Target != null)
        {
            Goal = jb.Target.point; GoalName = jb.Target.name;
            GoalColor = jb.Now == JobBoard.State.Offered ? Mint : Amber;
        }
        else if (Waypoint.HasValue) { Goal = Waypoint; GoalName = "Waypoint"; GoalColor = Violet; }

        if (!Goal.HasValue) { Route.Clear(); RouteLength = 0f; return; }
        var at = Me.position;
        bool moved = (at - routeFrom).sqrMagnitude > 25f * 25f, newGoal = (Goal.Value - routeGoal).sqrMagnitude > 4f;
        if (Time.unscaledTime < nextRoute && !newGoal && !moved) { TrimRoute(at); return; }
        nextRoute = Time.unscaledTime + 3f;
        routeFrom = at; routeGoal = Goal.Value;
        FindRoute(at, Goal.Value);
    }

    void FindRoute(Vector3 from, Vector3 to)
    {
        Route.Clear(); RouteLength = 0f;
        if (laneNodes == null || laneNodes.Count == 0)
            laneNodes = network && network.Built != null ? network.Built.lanes.SelectMany(l => l.nodes).Where(n => n).ToList() : new List<LaneNode>();
        if (laneNodes.Count == 0 || (to - from).sqrMagnitude < 30f * 30f) { Route.Add(from); Route.Add(to); RouteLength = Vector3.Distance(from, to); return; }
        Vector3 fwd = Me.forward;
        bool driving = player && player.Vehicle;
        var starts = laneNodes.Where(n => (n.transform.position - from).sqrMagnitude < 45f * 45f && Mathf.Abs(n.transform.position.y - from.y) < 4f)
            .Where(n => !driving || n.next.Count == 0 || n.next[0] == null || Vector3.Dot((n.next[0].transform.position - n.transform.position).normalized, fwd) > 0.2f)
            .OrderBy(n => (n.transform.position - from).sqrMagnitude).Take(8).ToList();
        if (starts.Count == 0) starts = laneNodes.OrderBy(n => (n.transform.position - from).sqrMagnitude).Take(4).ToList();
        var goals = laneNodes.Where(n => (n.transform.position - to).sqrMagnitude < 40f * 40f).ToList();
        if (goals.Count == 0) goals = laneNodes.OrderBy(n => (n.transform.position - to).sqrMagnitude).Take(4).ToList();
        var path = LaneRoute.Find(starts, goals, out float len);
        Route.Add(from);
        if (path != null) foreach (var n in path) Route.Add(n.transform.position);
        Route.Add(to);
        for (int i = 1; i < Route.Count; i++) RouteLength += Vector3.Distance(Route[i - 1], Route[i]);
    }

    void TrimRoute(Vector3 at)
    {
        // drop the points already passed, so the line starts at the player
        if (Route.Count < 3) { if (Route.Count > 0) Route[0] = at; return; }
        int best = 0; float bd = float.MaxValue;
        for (int i = 1; i < Mathf.Min(Route.Count - 1, 12); i++)
        {
            float d = (Route[i] - at).sqrMagnitude;
            if (d < bd) { bd = d; best = i; }
        }
        if (best > 1) Route.RemoveRange(1, best - 1);
        Route[0] = at;
        RouteLength = 0f;
        for (int i = 1; i < Route.Count; i++) RouteLength += Vector3.Distance(Route[i - 1], Route[i]);
    }

    // ------------------------------------------------------------------ drawing
    void OnGUI()
    {
        if (!shown || !Me || Event.current.type != EventType.Repaint) return;
        style ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        style.fontSize = Hud.FontSize(12, 60);
        if (!Available) return;
        GUI.depth = -50;          // over the rest of the HUD (the full map covers it)
        if (full) DrawFull();
        else if (!GameMenu.IsOpen) DrawRadar();
    }

    float CamYaw()
    {
        var cam = Camera.main;
        return (cam ? cam.transform.eulerAngles.y : Me.eulerAngles.y) * Mathf.Deg2Rad;
    }

    /// <summary>Where the minimap is drawn, with room for the line under it.</summary>
    public static Rect RadarRect(float width, float height)
    {
        float d = Mathf.Round(height * 0.25f), m = Mathf.Round(height * 0.025f);
        return new Rect(m, height - d - m - Hud.FontSize(12, 60, height, GameSettings.Current.textSize) * 1.6f, d, d);
    }

    void DrawRadar()
    {
        var rect = RadarRect(Screen.width, Screen.height);
        float d = rect.width;
        var me = Me.position;
        float ang = CamYaw();
        radarMat.SetVector("_Center", new Vector4((me.x - area.x) / area.z, (me.z - area.y) / area.w, 0, 0));
        radarMat.SetVector("_Span", new Vector4(radiusM / area.z, radiusM / area.w, 0, 0));
        radarMat.SetFloat("_Angle", ang);
        radarMat.SetFloat("_Round", 1f);
        Graphics.DrawTexture(rect, atlas, radarMat);

        Vector2 c = rect.center;
        float R = d * 0.5f * 0.93f, k = R / radiusM;
        float s = Mathf.Sin(ang), co = Mathf.Cos(ang);
        Vector2 ToGui(Vector3 w)
        {
            float dx = w.x - me.x, dz = w.z - me.z;
            float px = dx * co - dz * s, py = dx * s + dz * co;
            return new Vector2(c.x + px * k, c.y - py * k);
        }

        Begin();
        // route
        if (Route.Count > 1)
        {
            var col = GoalColor; col.a = 0.95f;
            for (int i = 1; i < Route.Count; i++)
                ClippedSegment(ToGui(Route[i - 1]), ToGui(Route[i]), c, R, Mathf.Max(3f, d / 55f), col);
        }
        // masjids, own car on foot
        if (Prayers.Current)
            foreach (var p in Prayers.Current.Places) Blip(ToGui(p.point), c, R, MasjidGreen, d / 40f, false, 0);
        if (player && !player.Vehicle && PlayerCar) Blip(ToGui(PlayerCar.position), c, R, CarBlue, d / 36f, false, 1);
        if (Waypoint.HasValue && GoalName != "Waypoint") Blip(ToGui(Waypoint.Value), c, R, Violet, d / 34f, true, 0);
        if (Goal.HasValue) Blip(ToGui(Goal.Value), c, R, GoalColor, d / 26f, true, 2);
        // north marker on the rim, player arrow in the middle
        var north = c + new Vector2(-s, -co) * R;
        Disc(north, d / 24f, new Color(0.08f, 0.09f, 0.1f, 1f));
        float heading = Me.eulerAngles.y * Mathf.Deg2Rad - ang;
        Arrow(c, d / 20f, heading, Color.white);
        End();
        Hud.Label(style, new Rect(north.x - 20f, north.y - style.fontSize * 0.7f, 40f, style.fontSize * 1.4f), "N", TextAnchor.MiddleCenter, Color.white);

        string line = Goal.HasValue ? $"{GoalName}  {Distance(RouteLength)}" : $"{GameKeys.Name(GameKeys.Act.Map)}: map";
        Hud.Label(style, new Rect(rect.x, rect.yMax + 2f, Mathf.Max(rect.width * 3f, 800f), style.fontSize * 1.5f), line, TextAnchor.UpperLeft,
                  Goal.HasValue ? GoalColor : new Color(1f, 1f, 1f, 0.7f));
    }

    static string Distance(float m) => m >= 1000f ? $"{m / 1000f:0.0} km" : $"{Mathf.Round(m / 10f) * 10f:0} m";

    VehicleAccess ownCar;
    float ownCarCheck;
    Transform PlayerCar
    {
        get
        {
            if (!player) return null;
            if ((!ownCar || ownCar.right != VehicleAccess.Right.Owned) && Time.unscaledTime > ownCarCheck)
            {
                ownCarCheck = Time.unscaledTime + 5f;
                ownCar = FindObjectsByType<VehicleAccess>(FindObjectsSortMode.None).FirstOrDefault(a => a.right == VehicleAccess.Right.Owned);
            }
            return ownCar ? ownCar.transform : null;
        }
    }

    void DrawFull()
    {
        Hud.Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0.03f, 0.04f, 0.05f, 1f));
        // the atlas drawn square (no turn) covering the view
        float wM = Screen.width * viewScale, hM = Screen.height * viewScale;
        float x0 = viewCentre.x - wM * 0.5f, z0 = viewCentre.y - hM * 0.5f;
        var r = new Rect(0, 0, Screen.width, Screen.height);
        radarMat.SetVector("_Center", new Vector4((viewCentre.x - area.x) / area.z, (viewCentre.y - area.y) / area.w, 0, 0));
        radarMat.SetVector("_Span", new Vector4(wM * 0.5f / area.z, hM * 0.5f / area.w, 0, 0));
        radarMat.SetFloat("_Angle", 0f);
        radarMat.SetFloat("_Round", 0f);
        Graphics.DrawTexture(r, atlas, radarMat);

        Vector2 ToGui(Vector3 w) => new((w.x - x0) / viewScale, Screen.height - (w.z - z0) / viewScale);
        Begin();
        if (Route.Count > 1)
            for (int i = 1; i < Route.Count; i++) Segment(ToGui(Route[i - 1]), ToGui(Route[i]), 4f, GoalColor);
        if (Prayers.Current) foreach (var p in Prayers.Current.Places) Disc(ToGui(p.point), 7f, MasjidGreen);
        if (player && !player.Vehicle && PlayerCar) Square(ToGui(PlayerCar.position), 8f, CarBlue);
        if (Waypoint.HasValue) Diamond(ToGui(Waypoint.Value), 11f, Violet);
        if (Goal.HasValue) Diamond(ToGui(Goal.Value), 12f, GoalColor);
        Arrow(ToGui(Me.position), 13f, Me.eulerAngles.y * Mathf.Deg2Rad, Color.white);
        End();

        var small = new GUIStyle(style) { fontSize = Mathf.Max(11, style.fontSize - 3), fontStyle = FontStyle.Normal };
        if (viewScale < 5f)
            foreach (var (name, at) in labels)
            {
                var g = ToGui(new Vector3(at.x, 0, at.y));
                if (g.x < 0 || g.y < 0 || g.x > Screen.width || g.y > Screen.height) continue;
                Hud.Label(small, new Rect(g.x - 150f, g.y - 10f, 300f, 20f), name, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.85f));
            }
        if (Prayers.Current && viewScale < 2.5f)
            foreach (var p in Prayers.Current.Places)
            {
                var g = ToGui(p.point);
                Hud.Label(small, new Rect(g.x - 150f, g.y + 6f, 300f, 20f), p.name, TextAnchor.UpperCenter, MasjidGreen);
            }
        float line = style.fontSize * 1.5f;
        var legend = new[]
        {
            ("Map of Islamabad", Color.white),
            ("You (white arrow)", Color.white),
            (Goal.HasValue ? $"Goal: {GoalName}, {Distance(RouteLength)} along the roads" : "No goal: click to set a waypoint", Goal.HasValue ? GoalColor : Violet),
            ("Masjid", MasjidGreen), ("Your car", CarBlue),
            ($"Wheel or +/-: zoom    Drag or {GameKeys.MoveNames}: move", new Color(1, 1, 1, 0.8f)),
            ($"Left click: waypoint    Right click: clear    {GameKeys.Name(GameKeys.Act.Map)} or Esc: close", new Color(1, 1, 1, 0.8f)),
        };
        Hud.Box(new Rect(16f, 16f, style.fontSize * 30f, line * legend.Length + 16f), new Color(0, 0, 0, 0.6f));
        for (int i = 0; i < legend.Length; i++)
            Hud.Label(i == 0 ? style : small, new Rect(28f, 24f + i * line, style.fontSize * 29f, line), legend[i].Item1, TextAnchor.MiddleLeft, legend[i].Item2);
    }

    // ------------------------------------------------------------------ primitives (GUI pixels, y down)
    void Begin() { GL.PushMatrix(); if (lineMat) lineMat.SetPass(0); GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0); }
    static void End() => GL.PopMatrix();

    static void Segment(Vector2 a, Vector2 b, float w, Color col)
    {
        var d = b - a;
        if (d.sqrMagnitude < 0.01f) return;
        var n = new Vector2(-d.y, d.x).normalized * w * 0.5f;
        GL.Begin(GL.QUADS); GL.Color(col);
        GL.Vertex3(a.x - n.x, a.y - n.y, 0); GL.Vertex3(a.x + n.x, a.y + n.y, 0);
        GL.Vertex3(b.x + n.x, b.y + n.y, 0); GL.Vertex3(b.x - n.x, b.y - n.y, 0);
        GL.End();
        Disc(b, w * 0.5f, col, 8);
    }

    /// <summary>The part of a segment inside the circle (c, R).</summary>
    static void ClippedSegment(Vector2 a, Vector2 b, Vector2 c, float R, float w, Color col)
    {
        float r = R - w;
        bool ia = (a - c).sqrMagnitude <= r * r, ib = (b - c).sqrMagnitude <= r * r;
        if (ia && ib) { Segment(a, b, w, col); return; }
        var d = b - a; var f = a - c;
        float A = Vector2.Dot(d, d), B = 2 * Vector2.Dot(f, d), C = Vector2.Dot(f, f) - r * r;
        float disc = B * B - 4 * A * C;
        if (disc < 0 || A < 1e-6f) return;
        float sq = Mathf.Sqrt(disc), t0 = (-B - sq) / (2 * A), t1 = (-B + sq) / (2 * A);
        t0 = Mathf.Clamp01(t0); t1 = Mathf.Clamp01(t1);
        if (t1 <= t0) return;
        Segment(a + d * t0, a + d * t1, w, col);
    }

    static void Disc(Vector2 c, float r, Color col, int seg = 16)
    {
        GL.Begin(GL.TRIANGLES); GL.Color(col);
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.PI * 2 * i / seg, a1 = Mathf.PI * 2 * (i + 1) / seg;
            GL.Vertex3(c.x, c.y, 0);
            GL.Vertex3(c.x + Mathf.Cos(a0) * r, c.y + Mathf.Sin(a0) * r, 0);
            GL.Vertex3(c.x + Mathf.Cos(a1) * r, c.y + Mathf.Sin(a1) * r, 0);
        }
        GL.End();
    }

    static void Square(Vector2 c, float r, Color col)
    {
        GL.Begin(GL.QUADS); GL.Color(Color.black);
        GL.Vertex3(c.x - r - 1, c.y - r - 1, 0); GL.Vertex3(c.x + r + 1, c.y - r - 1, 0); GL.Vertex3(c.x + r + 1, c.y + r + 1, 0); GL.Vertex3(c.x - r - 1, c.y + r + 1, 0);
        GL.Color(col);
        GL.Vertex3(c.x - r, c.y - r, 0); GL.Vertex3(c.x + r, c.y - r, 0); GL.Vertex3(c.x + r, c.y + r, 0); GL.Vertex3(c.x - r, c.y + r, 0);
        GL.End();
    }

    static void Diamond(Vector2 c, float r, Color col)
    {
        GL.Begin(GL.QUADS);
        GL.Color(Color.black);
        GL.Vertex3(c.x, c.y - r - 2, 0); GL.Vertex3(c.x + r + 2, c.y, 0); GL.Vertex3(c.x, c.y + r + 2, 0); GL.Vertex3(c.x - r - 2, c.y, 0);
        GL.Color(col);
        GL.Vertex3(c.x, c.y - r, 0); GL.Vertex3(c.x + r, c.y, 0); GL.Vertex3(c.x, c.y + r, 0); GL.Vertex3(c.x - r, c.y, 0);
        GL.End();
    }

    /// <summary>An arrow pointing along heading (radians, 0 = up the screen, clockwise).</summary>
    static void Arrow(Vector2 c, float r, float heading, Color col)
    {
        Vector2 P(float a, float len) => c + new Vector2(Mathf.Sin(heading + a), -Mathf.Cos(heading + a)) * len;
        GL.Begin(GL.TRIANGLES);
        GL.Color(new Color(0, 0, 0, 0.85f));
        var t = P(0, r * 1.25f); var l = P(2.5f, r * 1.05f); var rr = P(-2.5f, r * 1.05f); var b = P(Mathf.PI, r * 0.45f);
        GL.Vertex3(t.x, t.y, 0); GL.Vertex3(l.x, l.y, 0); GL.Vertex3(b.x, b.y, 0);
        GL.Vertex3(t.x, t.y, 0); GL.Vertex3(b.x, b.y, 0); GL.Vertex3(rr.x, rr.y, 0);
        GL.Color(col);
        t = P(0, r); l = P(2.5f, r * 0.85f); rr = P(-2.5f, r * 0.85f); b = P(Mathf.PI, r * 0.3f);
        GL.Vertex3(t.x, t.y, 0); GL.Vertex3(l.x, l.y, 0); GL.Vertex3(b.x, b.y, 0);
        GL.Vertex3(t.x, t.y, 0); GL.Vertex3(b.x, b.y, 0); GL.Vertex3(rr.x, rr.y, 0);
        GL.End();
    }

    /// <summary>A blip, kept on the rim when out of range when pinned; shape 0 disc, 1 square, 2 diamond.</summary>
    static void Blip(Vector2 p, Vector2 c, float R, Color col, float size, bool pin, int shape)
    {
        var d = p - c;
        float lim = R - size;
        if (d.magnitude > lim)
        {
            if (!pin) return;
            p = c + d.normalized * lim;
        }
        if (shape == 0) { Disc(p, size * 0.75f, Color.black); Disc(p, size * 0.55f, col); }
        else if (shape == 1) Square(p, size * 0.5f, col);
        else Diamond(p, size * 0.7f, col);
    }
}

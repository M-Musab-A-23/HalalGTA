using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Street-level detail built when the map loads, from the same road data as the lane graph:
///  - road paint: centre lines, lane dividers, edge lines and zebra crossings, draped on the road;
///  - trees along the avenues and in the green belts, and street lamps along the main roads,
///    drawn by GPU instancing in 100 m cells (full trees near the camera, simple ones further out),
///    with trunk and pole colliders.
/// Runs after SliceNetwork (it needs the lanes and footways). Deterministic for a given seed.
/// </summary>
[DefaultExecutionOrder(50)]
public class StreetDetail : MonoBehaviour
{
    [Serializable]
    public class Kind
    {
        public string name;
        public Mesh lod0, lod1;
        public Material[] materials = Array.Empty<Material>();   // by submesh of lod0
        public Material[] materials1 = Array.Empty<Material>();  // by submesh of lod1
        public float avenue, park;                                // placement weights
        public bool trunk = true;
        public float minScale = 0.85f, maxScale = 1.2f;
        [Tooltip("Mesh space to model space (the FBX keeps Blender's axes and units under a turned, scaled node).")]
        public Matrix4x4 mesh0 = Matrix4x4.identity, mesh1 = Matrix4x4.identity;
        public float height = 10f;
    }

    public SliceNetwork network;
    public Kind[] kinds = Array.Empty<Kind>();
    public Material paintWhite, paintYellow, lampPole, lampHead;
    public int seed = 2026;
    public float treeSpacing = 13f, parkGrid = 17f, parkDensity = 0.5f, lampSpacing = 34f;
    [Tooltip("Full trees within this distance (m, scaled by the quality LOD bias).")]
    public float nearDistance = 80f;
    public float farDistance = 750f, lampDistance = 350f;
    public bool buildOnStart = true;

    public int TreeCount { get; private set; }
    /// <summary>Wall time of the paint, tree and lamp passes (ms; includes frames between slices in the game).</summary>
    public readonly float[] PhaseMs = new float[3];
    public int LampCount { get; private set; }
    public int PaintQuads { get; private set; }
    /// <summary>Why lamp places were left out (tests read it).</summary>
    public readonly Dictionary<string, int> LampRejects = new();
    void Reject(string why) { LampRejects.TryGetValue(why, out int n); LampRejects[why] = n + 1; }
    public float BuildMs { get; private set; }
    public static StreetDetail Instance { get; private set; }

    // instances per 100 m cell
    class Cell { public Bounds bounds; public readonly List<Matrix4x4>[] near, far; public Cell(int k) { near = new List<Matrix4x4>[k]; far = new List<Matrix4x4>[k]; for (int i = 0; i < k; i++) { near[i] = new(); far[i] = new(); } } }
    readonly Dictionary<(int, int), Cell> cells = new();
    Mesh lampMesh;
    int lampSlot;                     // index after the tree kinds
    readonly List<Matrix4x4>[] drawNear = new List<Matrix4x4>[16], drawFar = new List<Matrix4x4>[16];
    readonly Matrix4x4[] batch = new Matrix4x4[1023];
    readonly Plane[] planes = new Plane[6];
    readonly List<GameObject> made = new();
    public readonly List<Vector3> treePositions = new();
    public readonly List<Vector3> lampPositions = new();
    public static readonly string[] PaintedClasses = { "trunk", "primary", "secondary", "tertiary", "unclassified", "residential",
                                                       "trunk_link", "primary_link", "secondary_link", "tertiary_link" };

    /// <summary>True once the paint, trees and lamps are all in place.</summary>
    public bool Ready { get; private set; }
    int work;

    void Start()
    {
        Instance = this;
        // In the game it builds a few milliseconds per frame (behind the title menu), so loading never stalls.
        if (buildOnStart && Application.isPlaying) StartCoroutine(BuildInSlices());
    }

    System.Collections.IEnumerator BuildInSlices()
    {
        var watch = new System.Diagnostics.Stopwatch();
        double busy = 0;
        int frames = 0;
        var steps = Steps();
        bool more = true;
        while (more)
        {
            watch.Restart();
            // bigger slices while a menu is up (the title menu at the start) and nobody is driving
            double slice = GameMenu.IsOpen || MapHud.FullOpen ? 30.0 : 6.0;
            while (watch.Elapsed.TotalMilliseconds < slice && (more = steps.MoveNext())) { }
            busy += watch.Elapsed.TotalMilliseconds;
            frames++;
            if (more) yield return null;
        }
        BuildMs = (float)busy;
        // the build leaves a lot of short-lived memory: collect it now rather than in the middle of a drive
        System.GC.Collect();
        // compile every shader variant now (behind the title menu), not the first time each is seen on the road
        Shader.WarmupAllShaders();
        Debug.Log($"StreetDetail: {TreeCount} trees, {LampCount} lamps, {PaintQuads} paint quads; {busy:0} ms of work over {frames} frames");
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    /// <summary>Builds everything at once (tests, editor).</summary>
    public void Build()
    {
        float t0 = Time.realtimeSinceStartup;
        var steps = Steps();
        while (steps.MoveNext()) { }
        BuildMs = (Time.realtimeSinceStartup - t0) * 1000f;
        Debug.Log($"StreetDetail: {TreeCount} trees, {LampCount} lamps, {PaintQuads} paint quads in {BuildMs:0} ms");
    }

    IEnumerator<int> Steps()
    {
        Ready = false;
        Clear();
        Physics.SyncTransforms();
        var net = network ? network : FindAnyObjectByType<SliceNetwork>();
        if (!net || net.Built == null) { Debug.LogWarning("StreetDetail: no road network built"); yield break; }
        var data = SliceRoadData.Parse(net.roadsJson ? net.roadsJson.text : "{}");
        var edges = net.Built.lanes.Select(l => l.edge).Distinct().ToList();
        var rnd = new System.Random(seed);
        var footSegs = FootwaySegments(net.Built.footways);
        laneSegs = new SegGrid();
        foreach (var l in net.Built.lanes)
            foreach (var n in l.nodes)
                if (n) foreach (var m in n.next) if (m) laneSegs.Add(n.transform.position, m.transform.position);
        yield return 0;
        var phase = System.Diagnostics.Stopwatch.StartNew();
        foreach (var w in BuildPaint(edges, net.Built.footways)) yield return w;
        PhaseMs[0] = (float)phase.Elapsed.TotalMilliseconds; phase.Restart();
        foreach (var w in PlaceTrees(data, edges, footSegs, rnd)) yield return w;
        PhaseMs[1] = (float)phase.Elapsed.TotalMilliseconds; phase.Restart();
        foreach (var w in PlaceLamps(edges, footSegs, rnd)) yield return w;
        PhaseMs[2] = (float)phase.Elapsed.TotalMilliseconds;
        Ready = true;
    }

    public void Clear()
    {
        foreach (var g in made) if (g) { if (Application.isPlaying) Destroy(g); else DestroyImmediate(g); }
        made.Clear(); cells.Clear(); treePositions.Clear(); lampPositions.Clear();
        TreeCount = LampCount = PaintQuads = 0;
    }

    // ------------------------------------------------------------------ road paint
    class PaintMesh { public readonly List<Vector3> v = new(); public readonly List<Vector3> n = new(); public readonly List<int> w = new(), y = new(); }
    readonly Dictionary<(int, int), PaintMesh> paint = new();

    PaintMesh PaintAt(Vector3 p)
    {
        var k = (Mathf.FloorToInt(p.x / 250f), Mathf.FloorToInt(p.z / 250f));
        if (!paint.TryGetValue(k, out var m)) paint[k] = m = new PaintMesh();
        return m;
    }

    static readonly RaycastHit[] hits = new RaycastHit[32];
    Vector3 lastEnd = new(float.NaN, 0, 0);
    float lastEndY;
    bool lastSunk;
    SegGrid laneSegs;

    /// <summary>Road surface height: one cast, the highest road hit (sunk roads take the careful way).</summary>
    static float SurfaceY(Vector3 p, bool sunk)
    {
        if (sunk)
        {
            float ys = SliceGeo.RoadSurfaceY(p.x, p.z, true);
            return float.IsNaN(ys) ? p.y : ys;
        }
        int n = Physics.RaycastNonAlloc(new Ray(new Vector3(p.x, 1500f, p.z), Vector3.down), hits, 3000f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NaN, any = float.NaN;
        for (int i = 0; i < n; i++)
        {
            string name = hits[i].collider.name;
            float y = hits[i].point.y;
            if (name.EndsWith("_Roads") && (float.IsNaN(best) || y > best)) best = y;
            if ((name.EndsWith("_Ground") || name.EndsWith("_Paths") || name.EndsWith("_Green")) && (float.IsNaN(any) || y > any)) any = y;
        }
        return !float.IsNaN(best) ? best : !float.IsNaN(any) ? any : p.y;
    }

    void Strip(Vector3 a, Vector3 b, float halfW, bool yellow, bool sunk)
    {
        var d = b - a; d.y = 0;
        if (d.sqrMagnitude < 0.01f) return;
        var side = Vector3.Cross(Vector3.up, d.normalized) * halfW;
        float ya = a == lastEnd && sunk == lastSunk ? lastEndY : SurfaceY(a, sunk) + 0.025f, yb = SurfaceY(b, sunk) + 0.025f;
        lastEnd = b; lastEndY = yb; lastSunk = sunk;
        // a stripe that would hang in the air (a gap or a road edge) is left out
        if (Mathf.Abs(ya - yb) > Mathf.Max(0.6f, d.magnitude * 0.15f)) return;
        var pm = PaintAt(a);
        int i = pm.v.Count;
        pm.v.Add(new Vector3(a.x, ya, a.z) - side); pm.v.Add(new Vector3(a.x, ya, a.z) + side);
        pm.v.Add(new Vector3(b.x, yb, b.z) + side); pm.v.Add(new Vector3(b.x, yb, b.z) - side);
        for (int k = 0; k < 4; k++) pm.n.Add(Vector3.up);
        var list = yellow ? pm.y : pm.w;
        list.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
        PaintQuads++;
    }

    void Line(List<Vector3> pts, float dash, float gap, float halfW, bool yellow, bool sunk)
    {
        float pos = 0f; bool on = true; float left = dash;
        for (int i = 1; i < pts.Count; i++)
        {
            Vector3 a = pts[i - 1], b = pts[i];
            float seg = Vector3.Distance(a, b), t = 0f;
            while (t < seg - 1e-3f)
            {
                float step = Mathf.Min(left, seg - t, gap <= 0 ? 6f : 99f);
                if (on) Strip(Vector3.Lerp(a, b, t / seg), Vector3.Lerp(a, b, (t + step) / seg), halfW, yellow, sunk);
                t += step; pos += step; left -= step;
                if (left <= 1e-3f)
                {
                    if (gap > 0) { on = !on; left = on ? dash : gap; }
                    else left = dash;
                }
            }
        }
    }

    IEnumerable<int> BuildPaint(List<SliceLanes.Edge> edges, List<WalkNode> footways)
    {
        paint.Clear();
        foreach (var e in edges)
        {
            yield return 0;
            if (!SliceLanes.Classes.TryGetValue(e.highway, out var cls)) continue;
            var pts = SliceGeo.Trim(e.pts.Select(SliceGeo.Flat).ToList(), 7f, 7f, true);
            if (pts.Count < 2 || SliceGeo.Length(pts) < 6f) continue;
            float w = cls.width;
            bool main = e.highway.StartsWith("trunk") || e.highway.StartsWith("primary") || e.highway.StartsWith("secondary");
            int lanes = Mathf.Max(1, e.lanesTag > 0 ? e.lanesTag : (e.oneway ? (w >= 8f ? 2 : 1) : 2));
            if (e.oneway)
            {
                for (int k = 1; k < lanes; k++)
                    Line(SliceGeo.Offset(pts, -w / 2f + k * w / lanes), 3f, 6f, 0.06f, false, e.sunk);
            }
            else if (w >= 6f)
            {
                // left-hand traffic: the centre line, solid on the main roads
                if (main) Line(pts, 6f, 0f, 0.07f, false, e.sunk);
                else Line(pts, 3f, 5f, 0.06f, false, e.sunk);
                int perSide = Mathf.Max(1, lanes / 2);
                for (int k = 1; k < perSide; k++)
                    foreach (float s in new[] { -1f, 1f })
                        Line(SliceGeo.Offset(pts, s * k * (w / 2f) / perSide), 3f, 6f, 0.06f, false, e.sunk);
            }
            if (main)
                foreach (float s in new[] { -1f, 1f })
                    Line(SliceGeo.Offset(pts, s * (w / 2f - 0.35f)), 6f, 0f, 0.06f, e.oneway && s < 0, e.sunk);
        }
        // zebra crossings where footways cross a carriageway
        var done = new HashSet<(WalkNode, WalkNode)>();
        var zebras = new List<Vector3>();
        foreach (var a in footways)
        {
            yield return 0;
            if (!a) continue;
            for (int i = 0; i < a.links.Count; i++)
            {
                var b = a.links[i];
                if (!b || !a.IsCrossing(b) || done.Contains((b, a))) continue;
                done.Add((a, b));
                Vector3 pa = a.transform.position, pb = b.transform.position;
                var d = SliceGeo.Flat(pb - pa);
                float len = d.magnitude;
                if (len < 3f || len > 40f) continue;
                // several footway links can cross at one place: one zebra per crossing
                var mid = (pa + pb) * 0.5f;
                if (zebras.Any(z => (z - mid).sqrMagnitude < 6f * 6f)) continue;
                zebras.Add(mid);
                d /= len;
                var across = Vector3.Cross(Vector3.up, d);
                for (float s = 1.2f; s < len - 1.2f; s += 0.9f)
                {
                    var c = pa + d * s;
                    if (!SliceGeo.OnRoad(c)) continue;
                    Strip(c - across * 1.5f, c + across * 1.5f, 0.25f, false, false);
                }
            }
        }
        var root = new GameObject("Road paint");
        root.transform.SetParent(transform, false);
        made.Add(root);
        foreach (var (k, pm) in paint)
        {
            if (pm.v.Count == 0) continue;
            var mesh = new Mesh { name = $"Road paint {k.Item1}_{k.Item2}", indexFormat = pm.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(pm.v); mesh.SetNormals(pm.n);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(pm.w, 0); mesh.SetTriangles(pm.y, 1);
            mesh.RecalculateBounds();
            var go = new GameObject(mesh.name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { paintWhite, paintYellow ? paintYellow : paintWhite };
            r.shadowCastingMode = ShadowCastingMode.Off;
        }
        paint.Clear();
    }

    // ------------------------------------------------------------------ placement helpers
    class SegGrid
    {
        public readonly Dictionary<(int, int), List<(Vector3, Vector3)>> g = new();
        public static (int, int) K(Vector3 p) => (Mathf.FloorToInt(p.x / 20f), Mathf.FloorToInt(p.z / 20f));
        public void Add(Vector3 a, Vector3 b)
        {
            int steps = Mathf.CeilToInt(Vector3.Distance(a, b) / 10f);
            var keys = new HashSet<(int, int)>();
            for (int i = 0; i <= steps; i++) keys.Add(K(Vector3.Lerp(a, b, i / (float)Mathf.Max(1, steps))));
            foreach (var k in keys) { if (!g.TryGetValue(k, out var l)) g[k] = l = new(); l.Add((a, b)); }
        }
        public float Distance(Vector3 p)
        {
            float best = 99f;
            var (x, z) = K(p);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    if (g.TryGetValue((x + i, z + j), out var l))
                        foreach (var (a, b) in l)
                        {
                            Vector3 ab = SliceGeo.Flat(b - a), ap = SliceGeo.Flat(p - a);
                            float t = Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                            best = Mathf.Min(best, (ap - ab * t).magnitude);
                        }
            return best;
        }
    }

    static SegGrid FootwaySegments(List<WalkNode> nodes)
    {
        var g = new SegGrid();
        foreach (var a in nodes)
            if (a) foreach (var b in a.links) if (b && a.GetInstanceID() < b.GetInstanceID()) g.Add(a.transform.position, b.transform.position);
        return g;
    }

    /// <summary>The top surface at (x, z) and the name of what it belongs to.</summary>
    static bool Top(float x, float z, out float y, out string name)
    {
        y = 0; name = null;
        float best = float.NegativeInfinity;
        int n = Physics.RaycastNonAlloc(new Ray(new Vector3(x, 1500f, z), Vector3.down), hits, 3000f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].point.y > best) { best = hits[i].point.y; name = hits[i].collider.name; }
        if (name == null) return false;
        y = best;
        return true;
    }

    static bool InPolygon(float[] xy, float x, float z)
    {
        if (xy == null || xy.Length < 6) return false;
        bool inside = false;
        for (int i = 0, j = xy.Length / 2 - 1; i < xy.Length / 2; j = i++)
        {
            float xi = xy[2 * i], zi = xy[2 * i + 1], xj = xy[2 * j], zj = xy[2 * j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    readonly HashSet<(int, int)> taken = new();

    bool FreeSpot(SliceRoadData data, SegGrid foot, Vector3 p, float clearRoad, float clearFoot, bool needGreen, out float y)
    {
        y = 0;
        if (!data.Inside(p.x, p.z) || data.NearEdge(p, 15f)) return false;
        var key = (Mathf.FloorToInt(p.x / 5f), Mathf.FloorToInt(p.z / 5f));
        if (taken.Contains(key)) return false;
        foreach (var lm in data.landmarks)
            if (new Vector2(p.x - lm.x, p.z - lm.y).magnitude < (lm.prefab == "FaisalMasjid" ? 150f : 70f)) return false;
        if (foot.Distance(p) < clearFoot) return false;
        if (laneSegs != null && laneSegs.Distance(p) < clearRoad + 2.0f) return false;    // a lane can run off the road mesh at a junction
        if (!Top(p.x, p.z, out y, out var name)) return false;
        bool green = name.EndsWith("_Green"), ground = name.EndsWith("_Ground");
        if (!(green || (ground && !needGreen))) return false;
        foreach (var pk in data.parking)
            if (InPolygon(pk.xy, p.x, p.z)) return false;
        for (int k = 0; k < 4; k++)
        {
            float a = k * Mathf.PI / 2f + 0.4f;
            var q = p + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * clearRoad;
            if (!Top(q.x, q.z, out float qy, out var qn)) return false;
            if (qn.EndsWith("_Roads") || qn.EndsWith("_Paths") || qn.EndsWith("_Water") || qn.EndsWith("_Buildings") || qn.EndsWith("_Bridges")) return false;
            if (Mathf.Abs(qy - y) > 2.5f) return false;              // steep cut side
        }
        taken.Add(key);
        return true;
    }

    int Pick(System.Random rnd, bool avenue)
    {
        float total = 0;
        for (int i = 0; i < kinds.Length; i++) total += avenue ? kinds[i].avenue : kinds[i].park;
        float r = (float)rnd.NextDouble() * total;
        for (int i = 0; i < kinds.Length; i++)
        {
            r -= avenue ? kinds[i].avenue : kinds[i].park;
            if (r <= 0) return i;
        }
        return kinds.Length - 1;
    }

    Cell CellAt(Vector3 p)
    {
        var k = (Mathf.FloorToInt(p.x / 100f), Mathf.FloorToInt(p.z / 100f));
        if (!cells.TryGetValue(k, out var c))
        {
            cells[k] = c = new Cell(kinds.Length + 1);
            c.bounds = new Bounds(new Vector3(k.Item1 * 100f + 50f, p.y, k.Item2 * 100f + 50f), new Vector3(100f, 1f, 100f));
        }
        return c;
    }

    void AddTree(int kind, Vector3 p, System.Random rnd, Transform colliders)
    {
        var kd = kinds[kind];
        float s = Mathf.Lerp(kd.minScale, kd.maxScale, (float)rnd.NextDouble());
        var m = Matrix4x4.TRS(p - Vector3.up * 0.1f, Quaternion.Euler(0, (float)rnd.NextDouble() * 360f, 0), Vector3.one * s);
        var c = CellAt(p);
        c.near[kind].Add(m * kd.mesh0); c.far[kind].Add(m * kd.mesh1);
        float h = kd.height * s;
        c.bounds.Encapsulate(new Bounds(p + Vector3.up * h * 0.5f, new Vector3(10f * s, h, 10f * s)));
        treePositions.Add(p);
        TreeCount++;
        if (kd.trunk && colliders)
        {
            var go = new GameObject("Trunk");
            go.transform.SetParent(colliders, false);
            go.transform.position = p + Vector3.up * 1.5f;
            var cc = go.AddComponent<CapsuleCollider>();
            cc.radius = 0.22f * s; cc.height = 3f;
            go.isStatic = true;
        }
    }

    IEnumerable<int> PlaceTrees(SliceRoadData data, List<SliceLanes.Edge> edges, SegGrid foot, System.Random rnd)
    {
        if (kinds.Length == 0) yield break;
        taken.Clear();
        var colliders = new GameObject("Tree trunks").transform;
        colliders.SetParent(transform, false);
        made.Add(colliders.gameObject);
        // avenues: both verges, beyond the footway
        foreach (var e in edges)
        {
            yield return 0;
            if (!SliceLanes.Classes.TryGetValue(e.highway, out var cls)) continue;
            var pts = SliceGeo.Trim(e.pts.Select(SliceGeo.Flat).ToList(), 10f, 10f, true);
            if (pts.Count < 2) continue;
            foreach (float side in new[] { -1f, 1f })
            {
                if (e.oneway && side < 0 && cls.width >= 8f) continue;   // the median side of a dual road: the park pass fills it
                var line = SliceGeo.Offset(pts, side * (cls.width / 2f + 4.2f));
                float walked = 0, next = (float)rnd.NextDouble() * treeSpacing;
                for (int i = 1; i < line.Count; i++)
                {
                    float seg = Vector3.Distance(line[i - 1], line[i]);
                    while (next < walked + seg)
                    {
                        var p = Vector3.Lerp(line[i - 1], line[i], (next - walked) / seg);
                        next += treeSpacing * (0.8f + 0.4f * (float)rnd.NextDouble());
                        if (!FreeSpot(data, foot, p, 2.6f, 1.6f, false, out float y)) continue;
                        AddTree(Pick(rnd, true), new Vector3(p.x, y, p.z), rnd, colliders);
                    }
                    walked += seg;
                }
            }
        }
        // green belts and parks: a jittered grid
        float x0 = data.cells.Where((_, i) => i % 2 == 1).Min() * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float x1 = (data.cells.Where((_, i) => i % 2 == 1).Max() + 1) * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float z0 = data.cells.Where((_, i) => i % 2 == 0).Min() * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float z1 = (data.cells.Where((_, i) => i % 2 == 0).Max() + 1) * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        for (float x = x0; x < x1; x += parkGrid)
            for (float z = z0; z < z1; z += parkGrid)
            {
                if (++work % 64 == 0) yield return 0;
                double r = rnd.NextDouble();
                var p = new Vector3(x + (float)rnd.NextDouble() * parkGrid, 0, z + (float)rnd.NextDouble() * parkGrid);
                if (r > parkDensity) continue;
                if (!FreeSpot(data, foot, p, 3.2f, 2.0f, r > parkDensity * 0.3, out float y)) continue;      // open ground: fewer trees than parks
                AddTree(Pick(rnd, false), new Vector3(p.x, y, p.z), rnd, colliders);
            }
    }

    // ------------------------------------------------------------------ street lamps
    static Mesh LampMesh()
    {
        var v = new List<Vector3>(); var t0 = new List<int>(); var t1 = new List<int>();
        void Tube(Vector3 a, Vector3 b, float r, List<int> tris, int seg = 8)
        {
            var d = (b - a).normalized;
            var u = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var w = Vector3.Cross(d, u);
            int s = v.Count;
            for (int k = 0; k < seg; k++)
            {
                float ang = Mathf.PI * 2 * k / seg;
                var o = (u * Mathf.Cos(ang) + w * Mathf.Sin(ang)) * r;
                v.Add(a + o); v.Add(b + o);
            }
            for (int k = 0; k < seg; k++)
            {
                int i0 = s + 2 * k, i1 = s + 2 * ((k + 1) % seg);
                tris.AddRange(new[] { i0, i1 + 1, i0 + 1, i0, i1, i1 + 1 });
            }
        }
        void Box(Vector3 c, Vector3 size, List<int> tris)
        {
            int s = v.Count;
            var h = size * 0.5f;
            for (int i = 0; i < 8; i++) v.Add(c + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z));
            int[] f = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
            foreach (int i in f) tris.Add(s + i);
        }
        Tube(new Vector3(0, 0, 0), new Vector3(0, 0.6f, 0), 0.16f, t0);          // base
        Tube(new Vector3(0, 0.6f, 0), new Vector3(0, 8.6f, 0), 0.085f, t0);      // pole
        Tube(new Vector3(0, 8.4f, 0), new Vector3(0, 8.9f, 0.9f), 0.05f, t0);     // arm, toward +Z (the road)
        Tube(new Vector3(0, 8.9f, 0.9f), new Vector3(0, 8.95f, 1.6f), 0.05f, t0);
        Box(new Vector3(0, 8.95f, 1.85f), new Vector3(0.32f, 0.12f, 0.6f), t0);  // housing
        Box(new Vector3(0, 8.88f, 1.85f), new Vector3(0.26f, 0.03f, 0.5f), t1);  // lamp glass
        var m = new Mesh { name = "Street lamp" };
        m.SetVertices(v);
        m.subMeshCount = 2;
        m.SetTriangles(t0, 0); m.SetTriangles(t1, 1);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    IEnumerable<int> PlaceLamps(List<SliceLanes.Edge> edges, SegGrid foot, System.Random rnd)
    {
        if (!lampPole) yield break;
        lampMesh = LampMesh();
        lampSlot = kinds.Length;
        var colliders = new GameObject("Lamp posts").transform;
        colliders.SetParent(transform, false);
        made.Add(colliders.gameObject);
        foreach (var e in edges)
        {
            yield return 0;
            bool main = e.highway == "trunk" || e.highway == "primary" || e.highway == "secondary" || e.highway == "tertiary";
            if (!main || !SliceLanes.Classes.TryGetValue(e.highway, out var cls)) continue;
            var pts = SliceGeo.Trim(e.pts.Select(SliceGeo.Flat).ToList(), 12f, 12f, true);
            if (pts.Count < 2) continue;
            // left-hand traffic: lamps on the left kerb of each carriageway
            float side = -1f;
            var line = SliceGeo.Offset(pts, side * (cls.width / 2f + 0.9f));   // the verge between kerb and footway
            float walked = 0, next = lampSpacing * 0.5f;
            for (int i = 1; i < line.Count; i++)
            {
                float seg = Vector3.Distance(line[i - 1], line[i]);
                var dir = SliceGeo.Flat(line[i] - line[i - 1]).normalized;
                while (next < walked + seg)
                {
                    var p = Vector3.Lerp(line[i - 1], line[i], (next - walked) / seg);
                    next += lampSpacing;
                    if (foot.Distance(p) < 0.6f) { Reject("footway"); continue; }
                    if (laneSegs.Distance(p) < 2.0f) { Reject("lane"); continue; }
                    if (!Top(p.x, p.z, out float y, out var name)) { Reject("nothing"); continue; }
                    if (!(name.EndsWith("_Ground") || name.EndsWith("_Green") || name.EndsWith("_Paths"))) { Reject("on " + name.Substring(name.LastIndexOf('_') + 1)); continue; }
                    bool clear = true;
                    for (int k = 0; k < 4 && clear; k++)
                    {
                        var q = p + Quaternion.Euler(0f, k * 90f, 0f) * Vector3.forward * 0.3f;
                        clear = Top(q.x, q.z, out _, out var qn) && !qn.EndsWith("_Roads") && !qn.EndsWith("_Bridges");
                    }
                    if (!clear) { Reject("road within 0.3 m"); continue; }
                    if (Mathf.Abs(SurfaceY(p - Vector3.Cross(Vector3.up, dir) * side * 2f, e.sunk) - y) > 1.5f) continue;
                    var toRoad = Vector3.Cross(Vector3.up, dir) * -side;
                    var m = Matrix4x4.TRS(new Vector3(p.x, y, p.z), Quaternion.LookRotation(toRoad, Vector3.up), Vector3.one);
                    var c = CellAt(p);
                    c.near[lampSlot].Add(m);
                    c.bounds.Encapsulate(new Bounds(new Vector3(p.x, y + 4.5f, p.z), new Vector3(4f, 9f, 4f)));
                    lampPositions.Add(new Vector3(p.x, y, p.z) + toRoad * 1.85f + Vector3.up * 8.85f);   // the lamp head
                    LampCount++;
                    var go = new GameObject("Lamp post");
                    go.transform.SetParent(colliders, false);
                    go.transform.position = new Vector3(p.x, y + 2f, p.z);
                    var cc = go.AddComponent<CapsuleCollider>();
                    cc.radius = 0.12f; cc.height = 4f;
                    go.isStatic = true;
                }
                walked += seg;
            }
        }
    }

    // ------------------------------------------------------------------ drawing
    void LateUpdate()
    {
        var cam = Camera.main;
        if (!cam || cells.Count == 0) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        Vector3 cp = cam.transform.position;
        int slots = kinds.Length + 1;
        for (int i = 0; i < slots; i++) { (drawNear[i] ??= new(4096)).Clear(); (drawFar[i] ??= new(8192)).Clear(); }
        float bias = Mathf.Max(0.5f, QualitySettings.lodBias);
        float near = nearDistance * bias, far = Mathf.Min(farDistance, cam.farClipPlane), lamp = lampDistance * bias;
        foreach (var c in cells.Values)
        {
            float d = Mathf.Sqrt(c.bounds.SqrDistance(cp));
            if (d > far || !GeometryUtility.TestPlanesAABB(planes, c.bounds)) continue;
            bool isNear = d < near;
            for (int k = 0; k < kinds.Length; k++)
            {
                if (kinds[k].park <= 0 && kinds[k].avenue <= 0) continue;
                if (isNear) drawNear[k].AddRange(c.near[k]);
                else if (kinds[k].trunk || d < near * 2.5f) drawFar[k].AddRange(c.far[k]);   // shrubs drop out early
            }
            if (lampMesh && d < lamp) drawNear[lampSlot].AddRange(c.near[lampSlot]);
        }
        var world = new Bounds(cp, Vector3.one * (far * 2f + 200f));
        for (int k = 0; k < kinds.Length; k++)
        {
            Draw(kinds[k].lod0, kinds[k].materials, drawNear[k], ShadowCastingMode.On, world);
            if (kinds[k].lod1) Draw(kinds[k].lod1, kinds[k].materials1, drawFar[k], ShadowCastingMode.Off, world);
            else Draw(kinds[k].lod0, kinds[k].materials, drawFar[k], ShadowCastingMode.Off, world);
        }
        lampMats[0] = lampPole; lampMats[1] = lampHead ? lampHead : lampPole;
        if (lampMesh) Draw(lampMesh, lampMats, drawNear[lampSlot], ShadowCastingMode.On, world);
    }

    readonly Material[] lampMats = new Material[2];

    void Draw(Mesh mesh, Material[] mats, List<Matrix4x4> list, ShadowCastingMode shadows, Bounds world)
    {
        if (!mesh || list.Count == 0) return;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            var mat = sub < mats.Length ? mats[sub] : mats.LastOrDefault();
            if (!mat) continue;
            // the main camera only (with its shadows): not every reflection-probe face as well
            var rp = new RenderParams(mat) { shadowCastingMode = shadows, receiveShadows = true, worldBounds = world, camera = Camera.main };
            for (int s = 0; s < list.Count; s += batch.Length)
            {
                int n = Mathf.Min(batch.Length, list.Count - s);
                list.CopyTo(s, batch, 0, n);
                Graphics.RenderMeshInstanced(rp, mesh, sub, batch, n);
            }
        }
    }

    /// <summary>Instances drawn this frame (tests and the benchmark log).</summary>
    public (int near, int far) DrawnCounts()
    {
        int a = 0, b = 0;
        for (int k = 0; k < kinds.Length + 1; k++) { a += drawNear[k]?.Count ?? 0; b += drawFar[k]?.Count ?? 0; }
        return (a, b);
    }
}

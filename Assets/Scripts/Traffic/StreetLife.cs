using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Keeps the streets round the player busy without more cars or people: forty cars and sixty walkers spread
/// over eleven square kilometres are hardly ever met. While the game runs, some of those far away (over 400 m)
/// are moved to a street 120 to 350 m from the player. Nothing in view is ever taken away or put down, and
/// people of missions are not touched. Walkers come most often to the shops and masjids. Also fills the car
/// parks with parked cars (one simple mesh each, no physics of their own).
/// Works from the camera, so that the frame-rate benchmark sees the same streets as a player.
/// </summary>
public class StreetLife : MonoBehaviour
{
    public SliceNetwork network;
    [Tooltip("Cars and walkers kept within Far of the player.")]
    public int carsNear = 18, peopleNear = 26;
    public float far = 400f, least = 120f, most = 350f;

    [System.Serializable]
    public class ParkedKind { public string name; public Mesh mesh; public Vector3 size; public float weight = 1f; }
    [Header("Parked cars")]
    public ParkedKind[] parkedKinds = System.Array.Empty<ParkedKind>();
    public Material parkedMaterial;
    public int parkedMost = 170, parkedPerLot = 16;
    public int seed = 77;

    public int CarsMoved { get; private set; }
    public int PeopleMoved { get; private set; }
    public readonly List<GameObject> parked = new();

    static readonly Color[] Paints =
    {
        new(0.86f, 0.86f, 0.84f), new(0.86f, 0.86f, 0.84f), new(0.55f, 0.57f, 0.59f), new(0.12f, 0.12f, 0.13f), new(0.30f, 0.31f, 0.33f),
        new(0.45f, 0.06f, 0.07f), new(0.08f, 0.16f, 0.34f), new(0.52f, 0.47f, 0.36f), new(0.10f, 0.26f, 0.18f),
    };

    readonly Dictionary<(int, int), List<LaneNode>> lanes = new();
    readonly Dictionary<(int, int), List<WalkNode>> walks = new();
    readonly Plane[] planes = new Plane[6];
    System.Random rng;
    float next;

    static (int, int) Cell(Vector3 p) => (Mathf.FloorToInt(p.x / 100f), Mathf.FloorToInt(p.z / 100f));

    void Start()
    {
        Prepare();
        if (Application.isPlaying) StartCoroutine(ParkInSlices());
    }

    /// <summary>Sorts the lane and footway points into squares of 100 m (Start; editor tests call it).</summary>
    public void Prepare()
    {
        rng = new System.Random(seed);
        lanes.Clear(); walks.Clear();
        if (!network) network = FindFirstObjectByType<SliceNetwork>();
        if (!network || network.Built == null) { enabled = false; return; }
        void Add<T>(Dictionary<(int, int), List<T>> to, Vector3 p, T n) { var k = Cell(p); if (!to.TryGetValue(k, out var l)) to[k] = l = new List<T>(); l.Add(n); }
        foreach (var n in network.Built.spawnNodes) if (n && n.next.Count > 0 && n.next[0]) Add(lanes, n.transform.position, n);
        // where people go: shops have car parks beside them, and masjids
        var data = SliceRoadData.Parse(network.roadsJson ? network.roadsJson.text : "{}");
        var busy = data.parking.Select(p => new Vector3(p.cx, 0f, p.cy)).ToList();
        if (Prayers.Current) busy.AddRange(Prayers.Current.masjids.Select(m => new Vector3(m.near.x, 0f, m.near.y)));
        foreach (var w in network.Built.footways)
        {
            if (!w || w.links.Count == 0) continue;
            Vector3 p = w.transform.position;
            bool popular = busy.Any(b => SliceGeo.Flat(b - p).sqrMagnitude < 90f * 90f);
            for (int i = 0; i < (popular ? 4 : 1); i++) Add(walks, p, w);
        }
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        bool behindMenu = Time.timeScale == 0f;                     // filled at once behind the title menu
        next = Time.unscaledTime + (behindMenu ? 0.05f : 0.2f);
        var cam = Camera.main;
        if (cam) Step(cam);
    }

    /// <summary>One look round (public for tests): at most one car and two walkers move.</summary>
    public void Step(Camera cam)
    {
        if (network.Built == null) return;
        Vector3 eye = cam.transform.position;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var spawner = network.spawner;
        if (spawner)
        {
            int near = 0;
            // any one of those far away and out of sight (not always the farthest: a bus finds no place among houses)
            TrafficAgent away = null; int others = 0;
            foreach (var a in spawner.spawned)
            {
                if (!a) continue;
                float d = SliceGeo.Flat(a.transform.position - eye).sqrMagnitude;
                if (d < far * far) near++;
                else if (rng.Next(++others) == 0 && !Seen(eye, a.transform.position, 6f)) away = a;
            }
            if (near < carsNear && away)
            {
                var node = Pick(lanes, eye, n => n.transform.position, n => (!away.mainRoadsOnly || n.mainRoad)
                    && !spawner.spawned.Exists(a => a && (a.transform.position - n.transform.position).sqrMagnitude < 28f * 28f)
                    && !(PlayerDriver.Driven && (PlayerDriver.Driven.transform.position - n.transform.position).sqrMagnitude < 60f * 60f), 6f);
                if (node) { spawner.Put(away, node); CarsMoved++; }
            }
        }
        for (int k = 0; k < 2; k++)
        {
            int near = 0;
            PedestrianWalker away = null; int others = 0;
            foreach (var w in network.Built.walkers)
            {
                if (!w) continue;
                float d = SliceGeo.Flat(w.transform.position - eye).sqrMagnitude;
                if (d < far * far) near++;
                else if (rng.Next(++others) == 0 && !Seen(eye, w.transform.position, 2f)) away = w;
            }
            if (near >= peopleNear || !away) break;
            var node = Pick(walks, eye, n => n.transform.position, n => !network.Built.walkers.Exists(w => w && (w.transform.position - n.transform.position).sqrMagnitude < 6f * 6f), 2f);
            if (!node) break;
            away.Place(node, node.links[rng.Next(node.links.Count)]);
            PeopleMoved++;
        }
    }

    /// <summary>In the camera's view, and not behind a building.</summary>
    public bool Seen(Vector3 eye, Vector3 at, float size)
    {
        var b = new Bounds(at + Vector3.up * 1f, Vector3.one * size);
        if (!GeometryUtility.TestPlanesAABB(planes, b)) return false;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 side = Vector3.Cross(Vector3.up, at - eye).normalized * (i * size * 0.5f), to = at + Vector3.up * 1.6f + side;
            if (!Physics.Linecast(eye, to, out var hit, ~0, QueryTriggerInteraction.Ignore) || !hit.collider.name.EndsWith("_Buildings")) return true;
        }
        return false;
    }

    /// <summary>A free point 120 to 350 m away and out of sight, or null.</summary>
    T Pick<T>(Dictionary<(int, int), List<T>> from, Vector3 eye, System.Func<T, Vector3> where, System.Func<T, bool> free, float size) where T : Object
    {
        var (cx, cz) = Cell(eye);
        int r = Mathf.CeilToInt(most / 100f);
        for (int tries = 0; tries < 24; tries++)
        {
            if (!from.TryGetValue((cx + rng.Next(-r, r + 1), cz + rng.Next(-r, r + 1)), out var list)) continue;
            var n = list[rng.Next(list.Count)];
            if (!n) continue;
            Vector3 p = where(n);
            float d = SliceGeo.Flat(p - eye).magnitude;
            if (d < least || d > most || network.spawner && network.spawner.area != null && network.spawner.area.NearEdge(p, 80f)) continue;
            if (!free(n) || Seen(eye, p, size)) continue;
            return n;
        }
        return null;
    }

    // ------------------------------------------------------------------ parked cars
    System.Collections.IEnumerator ParkInSlices()
    {
        var watch = new System.Diagnostics.Stopwatch();
        var steps = Park();
        while (true)
        {
            watch.Restart();
            bool more = true;
            while (watch.Elapsed.TotalMilliseconds < 4.0 && (more = steps.MoveNext())) { }
            if (!more) yield break;
            yield return null;
        }
    }

    /// <summary>Fills the car parks now (tests).</summary>
    public void ParkAll() { var s = Park(); while (s.MoveNext()) { } }

    static readonly Collider[] touching = new Collider[16];
    static readonly int Paint = Shader.PropertyToID("_Paint");

    IEnumerator<int> Park()
    {
        if (parkedKinds.Length == 0 || !parkedMaterial || !network || network.Built == null) yield break;
        var data = SliceRoadData.Parse(network.roadsJson ? network.roadsJson.text : "{}");
        var r = new System.Random(seed + 1);
        var root = new GameObject("Parked cars").transform;
        if (!Application.isPlaying) root.gameObject.hideFlags = HideFlags.DontSave;
        root.SetParent(transform, false);
        // the player's own car park stays as it is: the other vehicles stand there, and the way out must be clear
        var own = FindObjectsByType<VehicleAccess>(FindObjectsSortMode.None).Select(a => a.transform.position).ToList();
        var block = new MaterialPropertyBlock();
        foreach (var lot in data.parking.OrderByDescending(p => p.area))
        {
            if (lot.xy == null || lot.xy.Length < 6 || own.Any(o => Inside(lot.xy, o.x, o.z))) continue;
            Vector3 u = new Vector3(lot.axisX, 0f, lot.axisY).normalized, v = Vector3.Cross(Vector3.up, u), c = new(lot.cx, 0f, lot.cy);
            float reachU = 0f, reachV = 0f;
            for (int i = 0; i + 1 < lot.xy.Length; i += 2)
            {
                var o = new Vector3(lot.xy[i], 0f, lot.xy[i + 1]) - c;
                reachU = Mathf.Max(reachU, Mathf.Abs(Vector3.Dot(o, u))); reachV = Mathf.Max(reachV, Mathf.Abs(Vector3.Dot(o, v)));
            }
            // pairs of rows, nose to nose, with an aisle between the pairs
            var slots = new List<(Vector3 p, bool turned)>();
            for (float row = -reachV + 3f; row < reachV - 2f; row += 16f)
                for (int half = 0; half < 2; half++)
                    for (float along = -reachU + 2f; along < reachU - 1f; along += 2.75f)
                        slots.Add((c + u * along + v * (row + half * 5.1f), half == 1));
            int here = 0;
            foreach (var (p, turned) in slots.OrderBy(_ => r.Next()))
            {
                if (here >= parkedPerLot || parked.Count >= parkedMost) break;
                if (r.NextDouble() > 0.75) continue;
                yield return 0;
                var kind = Choose(r);
                var turn = Quaternion.LookRotation(turned ? -v : v);
                if (!Fits(lot.xy, p, turn, kind.size, out float y)) continue;
                var go = new GameObject("Parked " + kind.name);
                if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(new Vector3(p.x, y, p.z), turn * Quaternion.Euler(0f, (float)r.NextDouble() * 4f - 2f, 0f));
                go.AddComponent<MeshFilter>().sharedMesh = kind.mesh;
                var m = go.AddComponent<MeshRenderer>();
                m.sharedMaterial = parkedMaterial;
                block.SetColor(Paint, Paints[r.Next(Paints.Length)]);
                m.SetPropertyBlock(block);
                m.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var shade = new GameObject("Shadow").AddComponent<MeshRenderer>();      // two boxes are shadow enough
                shade.transform.SetParent(go.transform, false);
                shade.gameObject.AddComponent<MeshFilter>().sharedMesh = ShadowOf(kind);
                shade.sharedMaterial = parkedMaterial;
                shade.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                var box = go.AddComponent<BoxCollider>();
                box.center = Vector3.up * (kind.size.y * 0.5f + 0.1f);
                box.size = kind.size;
                var lod = go.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.02f, new Renderer[] { m, shade }) });
                parked.Add(go);
                here++;
            }
        }
    }

    readonly Dictionary<ParkedKind, Mesh> shadowMeshes = new();

    /// <summary>The body and the cabin of a parked car as two boxes, for its shadow.</summary>
    Mesh ShadowOf(ParkedKind k)
    {
        if (shadowMeshes.TryGetValue(k, out var m)) return m;
        var v = new List<Vector3>(); var tri = new List<int>();
        void Box(float x, float y0, float y1, float z0, float z1)
        {
            int i = v.Count;
            foreach (float y in new[] { y0, y1 }) { v.Add(new(-x, y, z0)); v.Add(new(x, y, z0)); v.Add(new(x, y, z1)); v.Add(new(-x, y, z1)); }
            foreach (int t in new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 5, 1, 0, 4, 5, 1, 6, 2, 1, 5, 6, 2, 7, 3, 2, 6, 7, 3, 4, 0, 3, 7, 4 }) tri.Add(i + t);
        }
        float w = k.size.x * 0.46f, l = k.size.z * 0.49f, h = k.size.y + 0.1f;
        Box(w, 0.22f, h * 0.60f, -l, l);
        Box(w * 0.88f, h * 0.55f, h * 0.97f, k.name == "Dhoke" ? -l : -l * 0.8f, k.name == "Dhoke" ? l * 0.9f : l * 0.35f);
        shadowMeshes[k] = m = new Mesh { name = k.name + " shadow" };
        if (!Application.isPlaying) m.hideFlags = HideFlags.DontSave;
        m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    ParkedKind Choose(System.Random r)
    {
        float roll = (float)r.NextDouble() * parkedKinds.Sum(k => k.weight);
        foreach (var k in parkedKinds) if ((roll -= k.weight) <= 0f) return k;
        return parkedKinds[^1];
    }

    static bool Inside(float[] xy, float x, float z)
    {
        bool inside = false;
        for (int i = 0, j = xy.Length / 2 - 1; i < xy.Length / 2; j = i++)
            if ((xy[2 * i + 1] > z) != (xy[2 * j + 1] > z) && x < (xy[2 * j] - xy[2 * i]) * (z - xy[2 * i + 1]) / (xy[2 * j + 1] - xy[2 * i + 1]) + xy[2 * i]) inside = !inside;
        return inside;
    }

    /// <summary>The whole car is inside the car park, on level open ground, clear of lanes, footways, trees and lamps.</summary>
    bool Fits(float[] lot, Vector3 p, Quaternion turn, Vector3 size, out float y)
    {
        y = SliceBenchmark.GroundY(p.x, p.z);
        if (float.IsNaN(y)) return false;
        foreach (var (a, b) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            Vector3 q = p + turn * new Vector3(a * (size.x * 0.5f + 0.2f), 0f, b * (size.z * 0.5f + 0.2f));
            float g = SliceBenchmark.GroundY(q.x, q.z);
            if (!Inside(lot, q.x, q.z) || float.IsNaN(g) || Mathf.Abs(g - y) > 0.25f) return false;
        }
        int n = Physics.OverlapBoxNonAlloc(new Vector3(p.x, y + 1.3f, p.z), new Vector3(size.x * 0.5f + 0.25f, 0.8f, size.z * 0.5f + 0.4f), touching, turn, ~0, QueryTriggerInteraction.Ignore);
        if (n > 0) return false;
        var (cx, cz) = Cell(p);
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                if (lanes.TryGetValue((cx + i, cz + j), out var l) && l.Any(k => k && k.next.Any(o => o && ToSegment(p, k.transform.position, o.transform.position) < 4.6f))) return false;
                if (walks.TryGetValue((cx + i, cz + j), out var w) && w.Any(k => k && k.links.Any(o => o && ToSegment(p, k.transform.position, o.transform.position) < 3f))) return false;
            }
        return true;
    }

    static float ToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = SliceGeo.Flat(b - a), ap = SliceGeo.Flat(p - a);
        return (ap - ab * Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude))).magnitude;
    }
}

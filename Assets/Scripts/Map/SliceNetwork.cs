using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Builds the Islamabad slice's road network when the scene loads: the left-hand-traffic lane
/// graph (LaneNodes), traffic lights at the OSM-signalled junctions, the footway graph (WalkNodes)
/// and the pedestrians, all from the OpenStreetMap data in slice_roads.json. Keeping these
/// ~19,000 objects out of the scene file keeps it small (it was 26 MB with them saved in).
/// The editor tests call Build() with a log and a check callback, which also runs the slower
/// structural checks; in the game those are skipped.
/// </summary>
public class SliceNetwork : MonoBehaviour
{
    public TextAsset roadsJson;
    [Tooltip("Signal pole, red, amber, green lamp materials.")]
    public Material[] signalMaterials = new Material[4];
    [Tooltip("Segmented people models (Assets/Art/People).")]
    public GameObject[] people = Array.Empty<GameObject>();
    public int pedestrianCount = 40;
    public int pedestrianSeed = 1998;
    [Tooltip("Gets the lane nodes AI cars may start on.")]
    public TrafficSpawner spawner;
    public bool buildOnAwake = true;

    public class Result
    {
        public List<SliceLanes.Lane> lanes = new();
        public List<LaneNode> spawnNodes = new();
        public List<TrafficLight> lights = new();
        public List<WalkNode> footways = new();
        public List<PedestrianWalker> walkers = new();
    }

    public Result Built { get; private set; }

    static readonly string[] Roots = { "Lane graph", "Traffic signals", "Footways", "Pedestrians" };

    void Awake()
    {
        SeatedDriver.Models = people;           // drivers for the cars come from the same people
        if (!buildOnAwake || !Application.isPlaying) return;
        var t = Time.realtimeSinceStartup;
        Build(null, null, true);
        // Building allocates a lot of short-lived memory; collect it now, while the level loads,
        // instead of letting the collector stall a frame once driving (seen as 160 ms hitches).
        System.GC.Collect();
        Debug.Log($"SliceNetwork: {Built.lanes.Sum(l => l.nodes.Count)} lane nodes, {Built.lights.Count} signals, " +
                  $"{Built.footways.Count} footway nodes, {Built.walkers.Count} pedestrians built in " +
                  $"{(Time.realtimeSinceStartup - t) * 1000f:0} ms");
    }

    /// <summary>Builds everything; log/check (tests only) also run the structural checks.</summary>
    public Result Build(StringBuilder log, Action<bool, string> check, bool withPeople)
    {
        Clear();
        Physics.SyncTransforms();
        var data = SliceRoadData.Parse(roadsJson ? roadsJson.text : "{}");
        var r = new Result();
        (r.lanes, r.spawnNodes) = SliceLanes.Build(data, Root("Lane graph"), log, check);
        r.lights = SliceLanes.PlaceSignals(r.lanes, data.SignalPoints(), Root("Traffic signals"), signalMaterials, log, check);
        if (spawner) { spawner.spawnNodes = r.spawnNodes; spawner.area = data; }
        if (withPeople)
        {
            r.footways = SliceFootways.Build(data, Root("Footways"), log, check);
            r.walkers = SliceFootways.PlacePeople(people, r.footways, Root("Pedestrians"), pedestrianCount, pedestrianSeed, log, check);
        }
        Built = r;
        return r;
    }

    /// <summary>Removes everything Build() made (the editor saves the scene without it).</summary>
    public void Clear()
    {
        foreach (var n in Roots)
        {
            var t = transform.Find(n);
            if (!t) continue;
            if (Application.isPlaying) Destroy(t.gameObject); else DestroyImmediate(t.gameObject);
        }
        if (spawner) spawner.spawnNodes = new List<LaneNode>();
        Built = null;
    }

    Transform Root(string n)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        return go.transform;
    }
}

// ====================================================================== road data
[Serializable]
public class SliceRoadData
{
    [Serializable] public class Road { public string id, name, highway; public bool oneway, sunk; public int lanes; public float[] xy; }
    [Serializable] public class Parking { public string id, name; public float area, cx, cy, axisX, axisY; public float[] xy; }
    /// <summary>A sunk road of the 7th Avenue cut: centreline, depth per point, half width.</summary>
    [Serializable] public class Cut { public string id; public float hw; public float[] xy, d; [NonSerialized] public Rect bounds; }

    public Road[] roads = Array.Empty<Road>();
    public Parking[] parking = Array.Empty<Parking>();
    public float[] signals = Array.Empty<float>();
    public Cut[] cuts = Array.Empty<Cut>();
    public float[] cutCrossings = Array.Empty<float>();
    public string[] cutCrossingUpper = Array.Empty<string>();
    public float cutEdge = 1f, cutSlope = 6f;
    [Serializable] public class Landmark { public string prefab; public float x, y; }
    /// <summary>Covered 500 m cells as row, col pairs; (0, 0) has its south-west corner at (-1000, -1000).</summary>
    public int[] cells = Array.Empty<int>();
    public Landmark[] landmarks = Array.Empty<Landmark>();
    [NonSerialized] HashSet<(int, int)> covered;
    public const float CellSize = 500f, CellOrigin = -1000f;

    public bool Inside(float x, float z)
    {
        if (covered == null)
        {
            covered = new HashSet<(int, int)>();
            for (int i = 0; i + 1 < cells.Length; i += 2) covered.Add((cells[i], cells[i + 1]));
        }
        return covered.Contains((Mathf.FloorToInt((z - CellOrigin) / CellSize), Mathf.FloorToInt((x - CellOrigin) / CellSize)));
    }

    /// <summary>Outside the map, or within margin metres of its edge.</summary>
    public bool NearEdge(Vector3 p, float margin) =>
        !Inside(p.x, p.z) || !Inside(p.x - margin, p.z) || !Inside(p.x + margin, p.z) || !Inside(p.x, p.z - margin) || !Inside(p.x, p.z + margin);

    public static SliceRoadData Parse(string json)
    {
        var d = JsonUtility.FromJson<SliceRoadData>(json) ?? new SliceRoadData();
        d.roads ??= Array.Empty<Road>();
        d.parking ??= Array.Empty<Parking>();
        d.signals ??= Array.Empty<float>();
        d.cuts ??= Array.Empty<Cut>();
        d.cutCrossings ??= Array.Empty<float>();
        float pad = 0f;
        foreach (var c in d.cuts)
        {
            if (c.xy == null || c.xy.Length < 4) continue;
            pad = c.hw + d.cutEdge + d.cutSlope;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i + 1 < c.xy.Length; i += 2)
            {
                minX = Mathf.Min(minX, c.xy[i]); maxX = Mathf.Max(maxX, c.xy[i]);
                minZ = Mathf.Min(minZ, c.xy[i + 1]); maxZ = Mathf.Max(maxZ, c.xy[i + 1]);
            }
            c.bounds = Rect.MinMaxRect(minX - pad, minZ - pad, maxX + pad, maxZ + pad);
        }
        return d;
    }

    /// <summary>
    /// How far the ground at (x, z) was lowered for the 7th Avenue cut (same rule as
    /// Tools/map/build_slice.py): a sunk carriageway's own depth on it and its verge, otherwise the
    /// deepest cut side tapering back to 0 over cutSlope metres.
    /// </summary>
    public float CutDepth(float x, float z)
    {
        float onDepth = -1f, onDist = float.MaxValue, best = 0f;
        foreach (var c in cuts)
        {
            if (c.xy == null || !c.bounds.Contains(new Vector2(x, z))) continue;
            for (int i = 0; i + 3 < c.xy.Length; i += 2)
            {
                float ax = c.xy[i], az = c.xy[i + 1], bx = c.xy[i + 2], bz = c.xy[i + 3];
                float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                float t = l2 > 1e-6f ? Mathf.Clamp01(((x - ax) * dx + (z - az) * dz) / l2) : 0f;
                float dist = Mathf.Sqrt((x - ax - t * dx) * (x - ax - t * dx) + (z - az - t * dz) * (z - az - t * dz));
                float depth = Mathf.Lerp(c.d[i / 2], c.d[i / 2 + 1], t);
                if (depth <= 0.05f) continue;
                if (dist <= c.hw + cutEdge && dist < onDist) { onDist = dist; onDepth = depth; }
                float w = dist <= c.hw + cutEdge ? 1f : Mathf.Max(0f, 1f - (dist - c.hw - cutEdge) / cutSlope);
                best = Mathf.Max(best, depth * w);
            }
        }
        return onDepth >= 0f ? onDepth : best;
    }

    /// <summary>Crossings where a drawn road passes over the cut (the Metro bus track, a busway,
    /// is not drawn as a road surface, so its crossings have no deck to measure).</summary>
    public List<Vector3> CrossingPoints() =>
        Enumerable.Range(0, cutCrossings.Length / 2)
            .Where(i => cutCrossingUpper == null || i >= cutCrossingUpper.Length || cutCrossingUpper[i] != "busway")
            .Select(i => new Vector3(cutCrossings[2 * i], 0, cutCrossings[2 * i + 1])).ToList();

    /// <summary>Polyline in Unity coordinates (X east, Z north).</summary>
    public static List<Vector3> Points(Road r) => r.xy == null ? new List<Vector3>()
        : Enumerable.Range(0, r.xy.Length / 2).Select(i => new Vector3(r.xy[2 * i], 0, r.xy[2 * i + 1])).ToList();

    public List<Vector3> SignalPoints() =>
        Enumerable.Range(0, signals.Length / 2).Select(i => new Vector3(signals[2 * i], 0, signals[2 * i + 1])).ToList();
}

// ====================================================================== shared geometry
public static class SliceGeo
{
    public static string Key(Vector3 p) => $"{Mathf.RoundToInt(p.x * 10)}_{Mathf.RoundToInt(p.z * 10)}";
    public static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    public static float Length(List<Vector3> p) { float s = 0; for (int i = 1; i < p.Count; i++) s += Vector3.Distance(p[i - 1], p[i]); return s; }

    public static bool OnRoad(Vector3 p)
    {
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 3f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.name.EndsWith("_Roads")) return true;
        return false;
    }

    /// <summary>
    /// Height of a road's own surface at (x, z). Where 7th Avenue runs in its cut under a bridge
    /// there are two road surfaces: a sunk road takes the lowest, every other road the top one.
    /// Falls back to the ground when no road surface is there.
    /// </summary>
    public static float RoadSurfaceY(float x, float z, bool sunk)
    {
        var ys = SurfacesY(x, z, n => n.EndsWith("_Roads"));
        if (ys.Count == 0) return SliceBenchmark.GroundY(x, z);
        return sunk ? ys[^1] : ys[0];
    }

    /// <summary>
    /// Height of the bridge deck at (x, z) over the cut. Two road strips that meet at a bend leave a
    /// thin open wedge between them; a ray through it lands on the road 6 m below. Taking the highest
    /// of five close points steps over such a gap.
    /// </summary>
    public static float DeckY(float x, float z)
    {
        const float r = 0.35f;
        float best = float.NaN;
        foreach (var (dx, dz) in new[] { (0f, 0f), (r, 0f), (-r, 0f), (0f, r), (0f, -r) })
        {
            float y = RoadSurfaceY(x + dx, z + dz, false);
            if (!float.IsNaN(y) && (float.IsNaN(best) || y > best + 0.25f)) best = y;
        }
        return best;
    }

    /// <summary>
    /// Heights of every surface whose collider name matches, top first. RaycastAll returns at most
    /// one hit per collider, and a bridge deck and the road under it share one chunk collider, so
    /// this casts again from just below each hit.
    /// </summary>
    public static List<float> SurfacesY(float x, float z, Func<string, bool> match)
    {
        var ys = new List<float>();
        float from = 2000f;
        for (int guard = 0; guard < 8; guard++)
        {
            float best = float.NaN;
            foreach (var hit in Physics.RaycastAll(new Vector3(x, from, z), Vector3.down, from + 2000f, ~0, QueryTriggerInteraction.Ignore))
                if (match(hit.collider.name) && (float.IsNaN(best) || hit.point.y > best)) best = hit.point.y;
            if (float.IsNaN(best)) break;
            ys.Add(best);
            from = best - 0.05f;
        }
        return ys;
    }

    public static List<Vector3> Trim(List<Vector3> pts, float start, float end, bool emptyIfTooShort)
    {
        List<Vector3> Cut(List<Vector3> p, float dist)
        {
            if (dist <= 0) return p;
            float walked = 0;
            for (int i = 1; i < p.Count; i++)
            {
                float seg = Vector3.Distance(p[i - 1], p[i]);
                if (walked + seg > dist)
                {
                    var q = new List<Vector3> { Vector3.Lerp(p[i - 1], p[i], (dist - walked) / seg) };
                    q.AddRange(p.Skip(i));
                    return q;
                }
                walked += seg;
            }
            return emptyIfTooShort ? new List<Vector3>() : p;
        }
        var a = Cut(pts, start);
        a.Reverse();
        a = Cut(a, end);
        a.Reverse();
        return a;
    }

    /// <summary>Offsets a polyline sideways; positive = to the right of travel.</summary>
    public static List<Vector3> Offset(List<Vector3> p, float right)
    {
        var res = new List<Vector3>();
        for (int i = 0; i < p.Count; i++)
        {
            Vector3 dPrev = i > 0 ? (p[i] - p[i - 1]) : (p[1] - p[0]);
            Vector3 dNext = i < p.Count - 1 ? (p[i + 1] - p[i]) : (p[i] - p[i - 1]);
            dPrev.y = dNext.y = 0;
            Vector3 nPrev = Vector3.Cross(Vector3.up, dPrev.normalized);
            Vector3 nNext = Vector3.Cross(Vector3.up, dNext.normalized);
            Vector3 n = (nPrev + nNext).normalized;
            if (n.sqrMagnitude < 1e-6f) n = nNext;
            float miter = 1f / Mathf.Max(0.5f, Vector3.Dot(n, nNext));
            res.Add(p[i] + n * right * miter);
        }
        return res;
    }
}

// ====================================================================== lanes + signals
public static class SliceLanes
{
    const float MaxSpacing = 30f;     // lane node spacing on straights, metres
    const float MinSpacing = 6f;      // OSM vertices closer than this are merged (not at junctions)
    const float JunctionTrim = 5f;    // lanes stop this far short of a junction centre

    // Classes the AI drives on: road mesh width (m, as measured on the Blosm meshes) and speed
    // limit (km/h). Service roads (car-park aisles, back lanes) are left to the player.
    public static readonly Dictionary<string, (float width, float kmh)> Classes = new()
    {
        ["trunk"] = (8f, 80f), ["trunk_link"] = (8f, 40f),
        ["primary"] = (8f, 70f), ["primary_link"] = (8f, 40f),
        ["secondary"] = (8f, 60f), ["secondary_link"] = (8f, 40f),
        ["tertiary"] = (6f, 50f), ["tertiary_link"] = (6f, 40f),
        ["unclassified"] = (6f, 40f), ["residential"] = (6f, 35f),
    };

    public class Edge
    {
        public List<Vector3> pts;
        public string startKey, endKey, highway, name;
        public bool oneway, sunk;
        public int lanesTag;
    }

    public class Lane
    {
        public Edge edge;
        public bool forward;      // along the edge's point order
        public int index;         // 0 = nearest the kerb on the left
        public readonly List<LaneNode> nodes = new();
        public string FromKey => forward ? edge.startKey : edge.endKey;
        public string ToKey => forward ? edge.endKey : edge.startKey;
    }

    static string Key(Vector3 p) => SliceGeo.Key(p);
    static Vector3 Flat(Vector3 v) => SliceGeo.Flat(v);
    static float Length(List<Vector3> p) => SliceGeo.Length(p);

    public static (List<Lane>, List<LaneNode>) Build(SliceRoadData data, Transform root, StringBuilder log, Action<bool, string> check)
    {
        var roads = data.roads.Where(r => r.highway != null && Classes.ContainsKey(r.highway)).ToList();

        // Vertices used by more than one road (or twice by one) are junctions.
        var uses = new Dictionary<string, int>();
        foreach (var r in roads)
            foreach (var p in SliceRoadData.Points(r))
                uses[Key(p)] = uses.TryGetValue(Key(p), out var c) ? c + 1 : 1;

        // Split roads into edges between junctions / ends.
        var edges = new List<Edge>();
        foreach (var r in roads)
        {
            var pts = SliceRoadData.Points(r);
            if (pts.Count < 2) continue;
            var cur = new List<Vector3> { pts[0] };
            for (int i = 1; i < pts.Count; i++)
            {
                cur.Add(pts[i]);
                bool split = i == pts.Count - 1 || uses[Key(pts[i])] > 1;
                if (!split) continue;
                if (cur.Count >= 2 && Length(cur) > 1f)
                    edges.Add(new Edge { pts = cur, startKey = Key(cur[0]), endKey = Key(cur[^1]), highway = r.highway,
                                         name = r.name, oneway = r.oneway, sunk = r.sunk, lanesTag = r.lanes });
                cur = new List<Vector3> { pts[i] };
            }
        }
        var degree = new Dictionary<string, int>();
        foreach (var e in edges)
            foreach (var k in new[] { e.startKey, e.endKey })
                degree[k] = degree.TryGetValue(k, out var d) ? d + 1 : 1;

        // Dead ends: a vertex with one edge, then back over every vertex whose edges all but one lead to
        // dead ends, so a cul-de-sac with side branches counts as a whole (Street 61 is one). Lanes heading into one need a U-turn a car cannot make on a
        // 6 m street, so traffic is not routed into them and no car spawns on them.
        // One-way carriageways that leave the map are joined to their opposite carriageway at the
        // edge (see below), so their map-edge ends are not dead ends.
        var onewayEdgeEnds = new HashSet<string>();
        foreach (var e in edges.Where(e => e.oneway))
        {
            if (data.NearEdge(e.pts[0], 15f)) onewayEdgeEnds.Add(e.startKey);
            if (data.NearEdge(e.pts[^1], 15f)) onewayEdgeEnds.Add(e.endKey);
        }
        var deadKeys = new HashSet<string>(degree.Where(kv => kv.Value == 1 && !onewayEdgeEnds.Contains(kv.Key)).Select(kv => kv.Key));
        for (bool grew = true; grew;)
        {
            grew = false;
            var live = new Dictionary<string, int>();                 // edges that lead somewhere, per vertex
            foreach (var e in edges)
            {
                if (!deadKeys.Contains(e.endKey)) live[e.startKey] = live.TryGetValue(e.startKey, out var x) ? x + 1 : 1;
                if (!deadKeys.Contains(e.startKey)) live[e.endKey] = live.TryGetValue(e.endKey, out var y) ? y + 1 : 1;
            }
            foreach (var kv in degree)
                if (kv.Value > 1 && !onewayEdgeEnds.Contains(kv.Key) && (!live.TryGetValue(kv.Key, out var n) || n <= 1) && deadKeys.Add(kv.Key)) grew = true;
        }
        bool SpurEdge(Edge e) => deadKeys.Contains(e.startKey) || deadKeys.Contains(e.endKey);

        var lanes = new List<Lane>();
        var spawn = new List<LaneNode>();
        int nodeCount = 0, noGround = 0;
        foreach (var e in edges)
        {
            var (width, kmh) = Classes[e.highway];
            var pts = Resample(e.pts);
            float trimStart = degree[e.startKey] >= 3 ? JunctionTrim : 0f;
            float trimEnd = degree[e.endKey] >= 3 ? JunctionTrim : 0f;
            if (Length(pts) < trimStart + trimEnd + 4f) trimStart = trimEnd = 0f;
            pts = SliceGeo.Trim(pts, trimStart, trimEnd, false);

            // Left-hand traffic: every lane lies left of its direction of travel.
            var specs = new List<(bool fwd, int idx, float offset)>();
            if (e.oneway)
            {
                int n = Mathf.Clamp(e.lanesTag > 0 ? e.lanesTag : (width >= 8f ? 2 : 1), 1, 3);
                for (int i = 0; i < n; i++) specs.Add((true, i, -width / 2f + width / n * (i + 0.5f)));
            }
            else
            {
                int per = e.lanesTag >= 4 ? 2 : 1;
                for (int i = 0; i < per; i++)
                {
                    float off = -width / 2f + width / 2f / per * (i + 0.5f);   // left half, kerb lane first
                    specs.Add((true, i, off));
                    specs.Add((false, i, off));
                }
            }
            foreach (var (fwd, idx, offset) in specs)
            {
                var line = fwd ? pts : Enumerable.Reverse(pts).ToList();
                var lane = new Lane { edge = e, forward = fwd, index = idx };
                // offset < 0 is left of the direction of travel; Offset() takes metres to the right
                var offPts = SliceGeo.Offset(line, offset);
                LaneNode prev = null;
                for (int i = 0; i < offPts.Count; i++)
                {
                    var p = offPts[i];
                    // Sunk roads (7th Avenue in its cut) run under bridges: take their own, lower surface.
                    // Others step over the gaps between strips, which matters wherever the ground drops beside them.
                    float y = !e.sunk && data.CutDepth(p.x, p.z) > 0f ? SliceGeo.DeckY(p.x, p.z) : SliceGeo.RoadSurfaceY(p.x, p.z, e.sunk);
                    if (float.IsNaN(y)) { noGround++; y = prev ? prev.transform.position.y : 0f; }
                    var go = new GameObject($"{e.highway} {(string.IsNullOrEmpty(e.name) ? "-" : e.name)} L{lanes.Count}.{i}");
                    go.transform.SetParent(root, false);
                    go.transform.position = new Vector3(p.x, y + 0.05f, p.z);
                    var node = go.AddComponent<LaneNode>();
                    node.speedLimitKmh = kmh;
                    if (prev) prev.next.Add(node);
                    lane.nodes.Add(node);
                    prev = node;
                    nodeCount++;
                }
                lanes.Add(lane);
                if (Length(offPts) >= 30f && !SpurEdge(e))
                    for (int i = 1; i < lane.nodes.Count - 1; i++) spawn.Add(lane.nodes[i]);
            }
        }

        // Two levels at the 7th Avenue bridges: every lane node within 10 m of a crossing must sit on
        // its own level - sunk roads on the cut floor, all others on the deck - and both must carry lanes.
        if (check != null)
        {
            int nearNodes = 0, onLow = 0, onTop = 0, midAir = 0;
            var allNodes = lanes.SelectMany(l => l.nodes.Select(n => (n, l.edge.sunk))).ToList();
            foreach (var c in data.CrossingPoints())
            {
                foreach (var (n, sunk) in allNodes)
                {
                    var p = n.transform.position;
                    if ((Flat(p) - Flat(c)).sqrMagnitude > 100f) continue;
                    nearNodes++;
                    float want = sunk ? SliceGeo.RoadSurfaceY(p.x, p.z, true) : SliceGeo.DeckY(p.x, p.z);
                    if (!(Mathf.Abs(p.y - want) < 0.6f)) midAir++;
                    else if (sunk) onLow++;
                    else onTop++;
                }
            }
            check(data.cutCrossings.Length == 0 || (onLow > 0 && onTop > 0 && midAir == 0),
                  $"lanes at the 7th Avenue bridges: {onLow} nodes on the cut floor, {onTop} on the bridges, {midAir} on the wrong level (of {nearNodes})");
        }

        // Junctions: each lane ending at a junction continues into every lane leaving it, except
        // straight back down its own road (allowed only at a dead end, as a U-turn).
        var outgoing = lanes.GroupBy(l => l.FromKey).ToDictionary(g => g.Key, g => g.ToList());
        int links = 0, deadEnds = 0, uTurns = 0, avoidedSpurs = 0;
        foreach (var lane in lanes)
        {
            var last = lane.nodes[^1];
            if (!outgoing.TryGetValue(lane.ToKey, out var outs)) { deadEnds++; continue; }
            var candidates = outs.Where(o => o.edge != lane.edge).ToList();
            var through = candidates.Where(o => !deadKeys.Contains(o.ToKey)).ToList();
            if (through.Count > 0) { avoidedSpurs += candidates.Count - through.Count; candidates = through; }
            if (candidates.Count == 0) { candidates = outs.Where(o => o.edge == lane.edge && o.forward != lane.forward).ToList(); uTurns += candidates.Count > 0 ? 1 : 0; }
            foreach (var group in candidates.GroupBy(o => (o.edge, o.forward)))
            {
                var target = group.OrderBy(o => Mathf.Abs(o.index - lane.index)).First();
                // no hairpins except as the only way out
                Vector3 inDir = Dir(lane.nodes, true), outDir = Dir(target.nodes, false);
                if (candidates.Count > 1 && Vector3.Angle(inDir, outDir) > 150f) continue;
                last.next.Add(target.nodes[0]);
                links++;
            }
            if (last.next.Count == 0) deadEnds++;
        }
        // Map edge: dual carriageways are one-way ways, so at the slice boundary the outbound side
        // just ends and the inbound side just starts. Join each outbound end to the nearest inbound
        // start in the opposite direction (cars turn round just past the edge, hidden by the haze).
        bool AtEdge(Vector3 p) => data.NearEdge(p, 15f);
        var hasIncoming = new HashSet<LaneNode>(lanes.SelectMany(l => l.nodes).SelectMany(n => n.next));
        var sources = lanes.Where(l => !hasIncoming.Contains(l.nodes[0]) && AtEdge(l.nodes[0].transform.position)).ToList();
        int edgeTurns = 0;
        foreach (var lane in lanes)
        {
            var last = lane.nodes[^1];
            if (last.next.Count > 0 || !AtEdge(last.transform.position)) continue;
            Vector3 inDir = Dir(lane.nodes, true);
            var pick = sources
                .Where(s => s.edge != lane.edge && Vector3.Angle(inDir, Dir(s.nodes, false)) > 120f)
                .Select(s => (s, d: Vector3.Distance(Flat(s.nodes[0].transform.position), Flat(last.transform.position))))
                .Where(x => x.d < 60f).OrderBy(x => x.d).Select(x => x.s).FirstOrDefault();
            if (pick == null) continue;
            last.next.Add(pick.nodes[0]);
            edgeTurns++;
            deadEnds--;
        }
        log?.AppendLine($"INFO  {roads.Count} OSM roads -> {edges.Count} edges, {lanes.Count} lanes, {nodeCount} lane nodes, " +
                        $"{links} junction links, {avoidedSpurs} turns into dead ends left out, {uTurns} dead-end U-turns (fallback only), " +
                        $"{edgeTurns} carriageway turn-rounds at the map edge, {deadEnds} lane ends with no way on");
        // Main roads for buses: trunk, primary and secondary lanes, minus every node from which the only way
        // on leaves them, repeated until each remaining node leads on to another (or off the map).
        foreach (var lane in lanes)
            if (lane.edge.highway.StartsWith("trunk") || lane.edge.highway.StartsWith("primary") || lane.edge.highway.StartsWith("secondary"))
                foreach (var n in lane.nodes) n.mainRoad = true;
        for (bool cut = true; cut;)
        {
            cut = false;
            foreach (var lane in lanes)
                foreach (var n in lane.nodes)
                    if (n.mainRoad && !AtEdge(n.transform.position) && !n.next.Any(m => m.mainRoad)) { n.mainRoad = false; cut = true; }
        }
        if (check == null) return (lanes, spawn);
        int mainNodes = lanes.Sum(l => l.nodes.Count(n => n.mainRoad)), mainSpawns = spawn.Count(n => n.mainRoad);
        check(mainNodes > 500 && mainSpawns > 100, $"main-road network for buses: {mainNodes} nodes, {mainSpawns} places to start");

        // ---------------- structural checks (tests only) ----------------
        check(nodeCount > 500, $"lane graph built ({nodeCount} nodes)");

        // Left-hand traffic: on two-way roads every lane must lie left of the centreline, seen in
        // its own direction of travel (Cross(travel, centre->lane).y < 0 means left).
        int twoWay = 0, leftSide = 0;
        foreach (var lane in lanes.Where(l => !l.edge.oneway && l.nodes.Count >= 2))
        {
            twoWay++;
            Vector3 a = lane.nodes[0].transform.position, b = lane.nodes[1].transform.position;
            Vector3 mid = (a + b) * 0.5f, travel = b - a;
            Vector3 centre = lane.edge.pts.OrderBy(q => (Flat(q) - Flat(mid)).sqrMagnitude).First();
            if (Vector3.Cross(Flat(travel), Flat(mid) - Flat(centre)).y < 0f) leftSide++;
        }
        check(twoWay > 0 && leftSide >= twoWay * 0.98f, $"traffic keeps left: {leftSide}/{twoWay} two-way lanes left of the centreline");
        check(noGround == 0, $"every lane node has ground under it ({noGround} without)");

        // A node that took the wrong level at a bridge makes its lane segment dive or climb.
        int steep = 0; float worstGrade = 0f; string steepAt = "";
        foreach (var lane in lanes)
            for (int i = 1; i < lane.nodes.Count; i++)
            {
                Vector3 a = lane.nodes[i - 1].transform.position, b = lane.nodes[i].transform.position;
                float run = (Flat(b) - Flat(a)).magnitude;
                if (run < 1f) continue;
                float grade = Mathf.Abs(b.y - a.y) / run;
                if (grade > worstGrade) { worstGrade = grade; steepAt = $"{lane.edge.name} at {b.x:0},{b.z:0}"; }
                if (grade > 0.15f && ++steep <= 8)
                    log?.AppendLine($"INFO    steep: {grade * 100f:0} % on {lane.edge.highway} {lane.edge.name}{(lane.edge.sunk ? " (sunk)" : "")}, {a.x:0},{a.z:0} y {a.y:0.0} -> {b.x:0},{b.z:0} y {b.y:0.0}");
            }
        check(steep == 0, $"no lane segment steeper than 15 % ({steep} are; worst {worstGrade * 100f:0} % on {steepAt})");

        // Lane nodes must sit on the road mesh itself (not just on the ground next to it).
        var offByRoad = new Dictionary<string, int>();
        int offRoadNodes = 0;
        foreach (var lane in lanes)
            foreach (var n in lane.nodes)
                if (!SliceGeo.OnRoad(n.transform.position))
                {
                    offRoadNodes++;
                    string k = $"{lane.edge.highway} {(string.IsNullOrEmpty(lane.edge.name) ? "(unnamed)" : lane.edge.name)}";
                    offByRoad[k] = offByRoad.TryGetValue(k, out var c) ? c + 1 : 1;
                }
        // Nothing solid across a driving lane: sweep a car-sized box (0.4 - 1.8 m above the road)
        // along every lane segment. Found the elevated Metro station that Blosm had built from the
        // ground across 7th Avenue; this catches any such case without waiting for a car to hit it.
        int blocked = 0;
        var blockedAt = new List<string>();
        foreach (var lane in lanes)
            for (int i = 1; i < lane.nodes.Count; i++)
            {
                Vector3 a = lane.nodes[i - 1].transform.position, b = lane.nodes[i].transform.position;
                Vector3 seg = b - a;
                if (seg.sqrMagnitude < 0.01f) continue;
                var centre = (a + b) * 0.5f + Vector3.up * 1.1f;
                var extents = new Vector3(0.8f, 0.7f, seg.magnitude * 0.5f);
                var hits = Physics.OverlapBox(centre, extents, Quaternion.LookRotation(seg));
                // bridge slabs and parapets count too: neither may stand across a lane
                var solid = hits.FirstOrDefault(h => h.name.EndsWith("_Buildings") || h.name.EndsWith("_Bridges"));
                if (solid)
                {
                    blocked++;
                    if (blockedAt.Count < 12) blockedAt.Add($"{lane.edge.highway} {lane.edge.name} at {centre.x:0},{centre.z:0} y {centre.y - 1.1f:0.0} by {solid.name}");
                }
            }
        check(blocked == 0, $"no building or bridge part stands across a driving lane ({blocked} blocked lane segments)" +
                            (blockedAt.Count > 0 ? $": {string.Join("; ", blockedAt)}" : ""));

        float onPct = 100f * (nodeCount - offRoadNodes) / nodeCount;
        check(onPct >= 97f, $"lane nodes on the road surface: {onPct:0.0} % (need >= 97 %)");
        foreach (var kv in offByRoad.OrderByDescending(k => k.Value).Take(6))
            log?.AppendLine($"INFO    lane nodes off the road mesh on {kv.Key}: {kv.Value}");

        // Connectivity over the through network (dead-end spurs are left out on purpose): share of
        // lane nodes in the largest strongly connected component.
        var all = lanes.Where(l => !SpurEdge(l.edge)).SelectMany(l => l.nodes).ToList();
        int spurNodes = lanes.Where(l => SpurEdge(l.edge)).Sum(l => l.nodes.Count);
        var sizes = StronglyConnectedSizes(all);
        float share = sizes.Count > 0 ? sizes[0] / (float)all.Count : 0f;
        log?.AppendLine($"INFO  through network {all.Count} nodes (+{spurNodes} on dead-end spurs, not used by traffic); " +
                        $"circulating networks: {string.Join(", ", sizes.Take(6))} nodes");
        check(share > 0.8f, $"network connected: {share * 100:0} % of through-network lane nodes in one circulating network (need > 80 %)");
        check(spawn.Count > 50, $"spawn nodes available ({spawn.Count})");
        return (lanes, spawn);
    }

    /// <summary>
    /// Traffic lights where OSM has highway=traffic_signals. Signal nodes within 45 m form one
    /// junction. Lanes arriving from outside (start more than 40 m out, end within 35 m) get a
    /// stop line at their last node; approaches are split by axis into two phases that alternate
    /// (one axis green while the other is red). Short lanes inside a dual-carriageway junction get
    /// no light, so nobody stops in the middle of the junction.
    /// </summary>
    public static List<TrafficLight> PlaceSignals(List<Lane> lanes, List<Vector3> pts, Transform root, Material[] mats,
                                                  StringBuilder log, Action<bool, string> check)
    {
        var clusters = new List<List<Vector3>>();
        foreach (var p in pts)
        {
            var c = clusters.FirstOrDefault(cl => cl.Any(q => (Flat(q) - Flat(p)).magnitude < 45f));
            if (c != null) c.Add(p); else clusters.Add(new List<Vector3> { p });
        }

        var lights = new List<TrafficLight>();
        int junctions = 0, stopLines = 0;
        for (int ci = 0; ci < clusters.Count; ci++)
        {
            Vector3 centre = clusters[ci].Aggregate(Vector3.zero, (s, v) => s + v) / clusters[ci].Count;
            var incoming = lanes.Where(l => l.nodes.Count >= 2 && l.nodes[^1].next.Count > 0
                && (Flat(l.nodes[^1].transform.position) - Flat(centre)).magnitude < 35f
                && (Flat(l.nodes[0].transform.position) - Flat(centre)).magnitude > 40f).ToList();
            if (incoming.Count < 2) continue;
            junctions++;
            float Axis(Lane l) { var d = Dir(l.nodes, true); return Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 180f); }
            float a0 = Axis(incoming[0]);
            float baseOffset = ci * 7.3f;                 // junctions do not all switch together
            var poleFor = new Dictionary<(Edge, bool), TrafficLight>();
            foreach (var lane in incoming.OrderBy(l => l.index))
            {
                bool phaseA = Mathf.Abs(Mathf.DeltaAngle(Axis(lane) * 2f, a0 * 2f)) / 2f < 45f;
                if (!poleFor.TryGetValue((lane.edge, lane.forward), out var light))
                {
                    var stop = lane.nodes[^1].transform.position;
                    Vector3 dir = Dir(lane.nodes, true);
                    Vector3 left = Vector3.Cross(dir, Vector3.up);      // kerb side in left-hand traffic
                    light = MakePole(root, stop + left * 3.5f, dir, mats);
                    light.offset = baseOffset + (phaseA ? 0f : light.greenSeconds + light.amberSeconds);
                    light.name = $"Signal J{ci} {(phaseA ? "A" : "B")} {lane.edge.name}";
                    poleFor[(lane.edge, lane.forward)] = light;
                    lights.Add(light);
                }
                lane.nodes[^1].signal = light;
                stopLines++;
            }
        }
        log?.AppendLine($"INFO  {pts.Count} OSM signal nodes -> {clusters.Count} junction groups, {junctions} signalled junctions, " +
                        $"{lights.Count} signal poles, {stopLines} stop lines");
        check?.Invoke(clusters.Count > 0 && junctions == clusters.Count,
                      $"every OSM signal group inside the slice got traffic lights ({junctions}/{clusters.Count})");
        return lights;
    }

    /// <summary>Pole with a three-lamp head facing the approaching traffic.</summary>
    static TrafficLight MakePole(Transform parent, Vector3 at, Vector3 travel, Material[] mats)
    {
        var pole = new GameObject("Signal");
        pole.transform.SetParent(parent, false);
        pole.transform.position = at;
        pole.transform.rotation = Quaternion.LookRotation(-travel);      // lamps face the drivers
        GameObject Part(PrimitiveType t, string n, Vector3 local, Vector3 scale, Material m)
        {
            var g = GameObject.CreatePrimitive(t);
            g.name = n;
            Object.DestroyImmediate(g.GetComponent<Collider>());          // cars must not snag on it
            g.transform.SetParent(pole.transform, false);
            g.transform.localPosition = local;
            g.transform.localScale = scale;
            if (m) g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }
        Material M(int i) => mats != null && i < mats.Length ? mats[i] : null;
        Part(PrimitiveType.Cylinder, "Post", new Vector3(0, 1.6f, 0), new Vector3(0.14f, 1.6f, 0.14f), M(0));
        Part(PrimitiveType.Cube, "Head", new Vector3(0, 3.55f, 0), new Vector3(0.36f, 1.05f, 0.3f), M(0));
        var light = pole.AddComponent<TrafficLight>();
        light.redLamp = Part(PrimitiveType.Sphere, "LampRed", new Vector3(0, 3.88f, 0.16f), Vector3.one * 0.22f, M(1)).GetComponent<Renderer>();
        light.amberLamp = Part(PrimitiveType.Sphere, "LampAmber", new Vector3(0, 3.55f, 0.16f), Vector3.one * 0.22f, M(2)).GetComponent<Renderer>();
        light.greenLamp = Part(PrimitiveType.Sphere, "LampGreen", new Vector3(0, 3.22f, 0.16f), Vector3.one * 0.22f, M(3)).GetComponent<Renderer>();
        // For the cameras only: a trigger, so that cars do not snag on it (see CameraBlock).
        CameraBlock.Add(pole.transform, new Vector3(0f, 2f, 0f), 4.1f, 0.16f);
        return light;
    }

    /// <summary>Sizes of the strongly connected components, largest first (Kosaraju, iterative).</summary>
    public static List<int> StronglyConnectedSizes(List<LaneNode> nodes)
    {
        var index = new Dictionary<LaneNode, int>();
        for (int i = 0; i < nodes.Count; i++) index[nodes[i]] = i;
        var fwd = nodes.Select(n => n.next.Where(m => m && index.ContainsKey(m)).Select(m => index[m]).ToList()).ToList();
        var rev = Enumerable.Range(0, nodes.Count).Select(_ => new List<int>()).ToList();
        for (int i = 0; i < fwd.Count; i++) foreach (int j in fwd[i]) rev[j].Add(i);

        var order = new List<int>(nodes.Count);
        var seen = new bool[nodes.Count];
        for (int s = 0; s < nodes.Count; s++)
        {
            if (seen[s]) continue;
            var stack = new Stack<(int v, int k)>();
            stack.Push((s, 0));
            seen[s] = true;
            while (stack.Count > 0)
            {
                var (v, k) = stack.Pop();
                if (k < fwd[v].Count)
                {
                    stack.Push((v, k + 1));
                    int w = fwd[v][k];
                    if (!seen[w]) { seen[w] = true; stack.Push((w, 0)); }
                }
                else order.Add(v);
            }
        }
        var comp = new bool[nodes.Count];
        var sizes = new List<int>();
        for (int o = order.Count - 1; o >= 0; o--)
        {
            int s = order[o];
            if (comp[s]) continue;
            int size = 0;
            var stack = new Stack<int>();
            stack.Push(s);
            comp[s] = true;
            while (stack.Count > 0)
            {
                int v = stack.Pop();
                size++;
                foreach (int w in rev[v])
                    if (!comp[w]) { comp[w] = true; stack.Push(w); }
            }
            sizes.Add(size);
        }
        sizes.Sort((a, b) => b.CompareTo(a));
        return sizes;
    }

    public static Vector3 Dir(List<LaneNode> nodes, bool atEnd)
    {
        if (nodes.Count < 2) return Vector3.forward;
        Vector3 d = atEnd ? nodes[^1].transform.position - nodes[^2].transform.position
                          : nodes[1].transform.position - nodes[0].transform.position;
        d.y = 0;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    static List<Vector3> Resample(List<Vector3> pts)
    {
        var kept = new List<Vector3> { pts[0] };
        for (int i = 1; i < pts.Count - 1; i++)
            if (Vector3.Distance(kept[^1], pts[i]) >= MinSpacing) kept.Add(pts[i]);
        if (kept.Count > 1 && Vector3.Distance(kept[^1], pts[^1]) < MinSpacing) kept.RemoveAt(kept.Count - 1);
        kept.Add(pts[^1]);
        var outPts = new List<Vector3> { kept[0] };
        for (int i = 1; i < kept.Count; i++)
        {
            float d = Vector3.Distance(kept[i - 1], kept[i]);
            int n = Mathf.CeilToInt(d / MaxSpacing);
            for (int k = 1; k <= n; k++) outPts.Add(Vector3.Lerp(kept[i - 1], kept[i], k / (float)n));
        }
        return outPts;
    }
}

// ====================================================================== footways + people
public static class SliceFootways
{
    // 20 m between footway nodes: walking is straight between them anyway. Footways run 1.8 m
    // beyond the tarmac edge (Islamabad has wide verges; at 1.3 m corner-cutting cars came close).
    const float Spacing = 20f, Kerb = 1.8f;

    static readonly Dictionary<string, float> Widths = new()
    {
        ["primary"] = 8f, ["primary_link"] = 8f, ["secondary"] = 8f, ["secondary_link"] = 8f,
        ["tertiary"] = 6f, ["tertiary_link"] = 6f, ["unclassified"] = 6f, ["residential"] = 6f, ["living_street"] = 6f,
    };

    public static List<WalkNode> Build(SliceRoadData data, Transform root, StringBuilder log, Action<bool, string> check)
    {
        var roads = data.roads.Where(r => r.highway != null && Widths.ContainsKey(r.highway)).ToList();
        var uses = new Dictionary<string, int>();
        foreach (var r in roads)
            foreach (var p in SliceRoadData.Points(r))
                uses[SliceGeo.Key(p)] = uses.TryGetValue(SliceGeo.Key(p), out var c) ? c + 1 : 1;

        var all = new List<WalkNode>();
        var ends = new Dictionary<string, List<WalkNode>>();       // junction key -> footway ends there
        int skippedInside = 0, blockedLinks = 0, cutSkipped = 0, cutLinks = 0;
        foreach (var r in roads)
        {
            float off = Widths[r.highway] / 2f + Kerb;
            var pts = SliceRoadData.Points(r);
            if (pts.Count < 2) continue;
            var pieces = new List<List<Vector3>>();
            var cur = new List<Vector3> { pts[0] };
            for (int i = 1; i < pts.Count; i++)
            {
                cur.Add(pts[i]);
                if (i == pts.Count - 1 || uses[SliceGeo.Key(pts[i])] > 1) { pieces.Add(cur); cur = new List<Vector3> { pts[i] }; }
            }
            foreach (var piece in pieces)
            {
                if (SliceGeo.Length(piece) < 6f) continue;
                string ka = SliceGeo.Key(piece[0]), kb = SliceGeo.Key(piece[^1]);
                float trim = off + 1.5f;                            // stop short of the corner
                var line = SliceGeo.Trim(Resample(piece), uses[ka] > 1 ? trim : 0f, uses[kb] > 1 ? trim : 0f, true);
                if (line.Count < 2) continue;
                foreach (float side in new[] { -off, off })
                {
                    var sidePts = SliceGeo.Offset(line, side);
                    WalkNode prev = null, first = null;
                    foreach (var p in sidePts)
                    {
                        float y = SliceBenchmark.GroundY(p.x, p.z);
                        bool inside = !float.IsNaN(y) && Physics.OverlapSphere(new Vector3(p.x, y + 1f, p.z), 0.4f).Any(h => h.name.EndsWith("_Buildings"));
                        // A footway point on any road surface (e.g. beside a slip road) would put
                        // people in the carriageway: drop it (only crossings may run over tarmac).
                        bool onTarmac = !float.IsNaN(y) && SliceGeo.OnRoad(new Vector3(p.x, y, p.z));
                        // No footway down in the 7th Avenue cut or on its sides (nor along the bridges over it).
                        bool inCut = data.CutDepth(p.x, p.z) > 0.3f;
                        if (inCut) cutSkipped++;
                        if (float.IsNaN(y) || inside || onTarmac || inCut) { skippedInside++; prev = null; continue; }
                        var go = new GameObject("Footway");
                        go.transform.SetParent(root, false);
                        go.transform.position = new Vector3(p.x, y, p.z);
                        var n = go.AddComponent<WalkNode>();
                        if (prev && !ThroughBuilding(prev.transform.position, n.transform.position)) Link(prev, n, false);
                        else if (prev) { blockedLinks++; if (!first) first = n; }
                        first ??= n;
                        prev = n;
                        all.Add(n);
                    }
                    if (first) Add(ends, ka, first);
                    if (prev) Add(ends, kb, prev);
                }
            }
        }

        // Junctions: join each footway end to its nearest ends around the same junction. A link
        // that runs over tarmac is a crossing (pedestrians wait for a gap before using it).
        int corners = 0, crossings = 0;
        foreach (var kv in ends)
        {
            var e = kv.Value.Distinct().ToList();
            foreach (var a in e)
                foreach (var b in e.Where(b => b != a).OrderBy(b => (b.transform.position - a.transform.position).sqrMagnitude).Take(3))
                {
                    if (a.links.Contains(b) || (b.transform.position - a.transform.position).magnitude > 25f) continue;
                    if (ThroughBuilding(a.transform.position, b.transform.position)) { blockedLinks++; continue; }
                    if (OverCut(data, a.transform.position, b.transform.position)) { cutLinks++; continue; }
                    bool cross = OverRoad(a.transform.position, b.transform.position);
                    Link(a, b, cross);
                    if (cross) crossings++; else corners++;
                }
        }
        log?.AppendLine($"INFO  footways: {all.Count} nodes along {roads.Count} roads, {corners} corner links, {crossings} crossings, " +
                        $"{skippedInside} points dropped (inside a building, on another road's tarmac, or off the map), " +
                        $"{blockedLinks} links not made because they would pass through a building; " +
                        $"{cutSkipped} points and {cutLinks} links left out of the 7th Avenue cut");
        check?.Invoke(all.Count > 1000, $"footway graph built ({all.Count} nodes)");
        check?.Invoke(crossings > 20, $"crossings at junctions ({crossings})");
        return all;
    }

    static void Add(Dictionary<string, List<WalkNode>> d, string k, WalkNode n)
    {
        if (!d.TryGetValue(k, out var l)) d[k] = l = new List<WalkNode>();
        l.Add(n);
    }

    public static void Link(WalkNode a, WalkNode b, bool crossing)
    {
        a.links.Add(b); a.crossing.Add(crossing);
        b.links.Add(a); b.crossing.Add(crossing);
    }

    /// <summary>True if walking straight from a to b (at chest height) would pass through a building.</summary>
    static bool ThroughBuilding(Vector3 a, Vector3 b)
    {
        Vector3 p = a + Vector3.up * 1.2f, q = b + Vector3.up * 1.2f;
        // a person's width, not just the middle line: a wall alongside may not be brushed either
        foreach (var c in Physics.OverlapCapsule(p, q, 0.35f, ~0, QueryTriggerInteraction.Ignore))
            if (c.name.EndsWith("_Buildings")) return true;
        foreach (var hit in Physics.RaycastAll(p, q - p, (q - p).magnitude, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.name.EndsWith("_Buildings")) return true;
        foreach (var hit in Physics.RaycastAll(q, p - q, (q - p).magnitude, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.name.EndsWith("_Buildings")) return true;   // also catch walls facing the other way
        return false;
    }

    static bool OverCut(SliceRoadData data, Vector3 a, Vector3 b)
    {
        for (int k = 0; k <= 6; k++)
        {
            var p = Vector3.Lerp(a, b, k / 6f);
            if (data.CutDepth(p.x, p.z) > 0.3f) return true;
        }
        return false;
    }

    static bool OverRoad(Vector3 a, Vector3 b)
    {
        for (int k = 1; k < 6; k++)
            if (SliceGeo.OnRoad(Vector3.Lerp(a, b, k / 6f))) return true;
        return false;
    }

    static List<Vector3> Resample(List<Vector3> pts)
    {
        var res = new List<Vector3> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(pts[i - 1], pts[i]) / Spacing));
            for (int k = 1; k <= n; k++) res.Add(Vector3.Lerp(pts[i - 1], pts[i], k / (float)n));
        }
        return res;
    }

    /// <summary>Yaw so the model faces +Z: the foot box sits in front of the shin's pivot.</summary>
    public static float ModelYaw(GameObject instance)
    {
        var shin = instance.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name.StartsWith("Shin_L"));
        var r = shin ? shin.GetComponent<Renderer>() : null;
        if (!r) return 0f;
        return r.bounds.center.z - shin.position.z >= 0f ? 0f : 180f;
    }

    public static List<PedestrianWalker> PlacePeople(GameObject[] models, List<WalkNode> nodes, Transform root, int count, int seed,
                                                     StringBuilder log, Action<bool, string> check)
    {
        var walkers = new List<PedestrianWalker>();
        var usable = nodes.Where(n => n.links.Count > 0).ToList();
        var models2 = (models ?? Array.Empty<GameObject>()).Where(m => m).ToList();
        if (models2.Count == 0 || usable.Count == 0)
        {
            check?.Invoke(false, "pedestrians placed (no people models or no footways)");
            return walkers;
        }
        var rng = new System.Random(seed);
        var used = new List<Vector3>();
        var yaw = new Dictionary<GameObject, float>();
        for (int tries = 0; walkers.Count < count && tries < count * 30; tries++)
        {
            var node = usable[rng.Next(usable.Count)];
            Vector3 p = node.transform.position;
            if (used.Any(u => (u - p).sqrMagnitude < 15f * 15f)) continue;
            var model = models2[rng.Next(models2.Count)];
            // The imported root carries the FBX axis conversion (90 deg about X, x100 scale) that
            // Unity does not bake into an empty, so it keeps its own transform and the walker
            // turns a wrapper (turning the model root itself laid everyone on their back).
            var go = new GameObject("Pedestrian " + model.name);
            go.transform.SetParent(root, false);
            go.transform.position = p;
            var visual = Object.Instantiate(model, go.transform);
            visual.name = model.name;
            visual.transform.localPosition = Vector3.zero;
            if (!yaw.ContainsKey(model)) yaw[model] = ModelYaw(go);
            var body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var cap = go.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0, 0.85f, 0);
            cap.height = 1.7f;
            cap.radius = 0.25f;
            var w = go.AddComponent<PedestrianWalker>();
            w.target = node.links[rng.Next(node.links.Count)];
            w.speed = 1.1f + (float)rng.NextDouble() * 0.4f;
            w.legSwing = model.name.StartsWith("Woman") ? 13f : model.name.StartsWith("School") ? 28f : 24f;
            w.modelYaw = yaw[model];
            w.seed = rng.Next(1, int.MaxValue);
            walkers.Add(w);
            used.Add(p);
        }
        log?.AppendLine($"INFO  placed {walkers.Count} pedestrians; model yaw: {string.Join(", ", yaw.Select(kv => $"{kv.Key.name} {kv.Value:0}"))}");
        check?.Invoke(walkers.Count == count, $"pedestrians placed ({walkers.Count}/{count})");
        return walkers;
    }
}

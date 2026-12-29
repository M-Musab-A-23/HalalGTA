using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Gives the map's buildings their detail when the chunk models are imported:
///  1. Every building in a chunk's "_Buildings" mesh is found (connected triangles), and each wall
///     (coplanar faces of one building) is measured. The vertices get uv2 = (metres along the wall,
///     metres above the building's base) and uv3 = (building height, seed, kind, wall length), which the
///     Margalla/Facade shader turns into windows, doors, shopfronts and colour.
///  2. A separate, collider-free "_BuildingDetail" mesh per 125 m block adds what gives a roofline and a
///     facade depth: parapets, stair rooms (mumty), water tanks, wall air-conditioner units and concrete
///     sunshades (chajja) over the windows. A LODGroup drops it in the distance.
/// The colliders the importer makes from the building mesh are unchanged (same triangles).
/// </summary>
public class BuildingDetailPostprocessor : AssetPostprocessor
{
    public const string ChunkFolder = "Assets/Art/Map/IslamabadSlice";
    public const string MaterialFolder = "Assets/Materials/Map";
    // Bumping this re-imports the chunks (the processed data is part of the import result).
    public override uint GetVersion() => 6;

    public const float FloorH = 3.2f, TowerFloorH = 3.6f;
    /// <summary>Doubled building shells left out since the editor started (tests report it).</summary>
    public static int DuplicatesRemoved;
    public const int House = 0, Apartments = 1, Tower = 2, Plain = 3;

    void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.StartsWith(ChunkFolder + "/Chunk_")) return;
        var detailMats = DetailMaterials();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.name.EndsWith("_Buildings") || !mf.sharedMesh) continue;
            // The chunk meshes are in Blender space (Z up, 100 m units) under a turned, scaled node:
            // measure everything in the model's world space (metres, Y up).
            var toWorld = mf.transform.localToWorldMatrix;
            var buildings = Process(mf.sharedMesh, toWorld);
            if (buildings == null || detailMats == null) continue;
            foreach (var (cellKey, mesh) in DetailMeshes(buildings, mf.name))
            {
                mesh.name = $"{mf.name.Replace("_Buildings", "")}_BuildingDetail_{cellKey}";
                context.AddObjectToAsset(mesh.name, mesh);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(mf.transform, false);
                // detail is built in world space: give it an identity transform in the model's space
                var ls = mf.transform.lossyScale;
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                go.transform.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = detailMats;
                r.shadowCastingMode = ShadowCastingMode.On;
                var lod = go.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.12f, new Renderer[] { r }) });   // ~215 m (x the quality LOD bias)
                lod.size = 30f;           // judged like a building, not like the whole block
            }
        }
    }

    static Material[] DetailMaterials()
    {
        var names = new[] { "Map facade", "Map tank black", "Map tank white", "Map tank blue", "Map AC unit", "Map dark metal" };
        var mats = names.Select(n => AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{n}.mat")).ToArray();
        return mats.All(m => m) ? mats : null;   // made by IslamabadSliceBuilder.MakeMaterials; the next import has them
    }

    // ------------------------------------------------------------------ buildings and walls
    public class Building
    {
        public int id;
        public float minY, maxY, roofArea, seed;
        public int kind;
        public Vector3 centre;
        public readonly List<(Vector3 a, Vector3 b, Vector3 inward)> outline = new();
        public readonly List<Vector3> roofPoints = new();
        public readonly List<Wall> walls = new();
        public float Height => maxY - minY;
    }

    public class Wall
    {
        public Vector3 normal, tangent, origin;   // origin: the wall's start at the building's base
        public float length;
    }

    static long Key(Vector3 p) => ((long)Mathf.RoundToInt(p.x * 50f) * 73856093L) ^ ((long)Mathf.RoundToInt(p.y * 50f) * 19349663L) ^ ((long)Mathf.RoundToInt(p.z * 50f) * 83492791L);

    static int Find(int[] parent, int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }

    /// <summary>Rewrites the mesh with per-wall vertices and the facade data; returns its buildings.</summary>
    public static List<Building> Process(Mesh mesh, Matrix4x4 toWorld)
    {
        var vLocal = mesh.vertices;
        var nrm = mesh.normals;
        var v = vLocal.Select(p => toWorld.MultiplyPoint3x4(p)).ToArray();   // world metres, Y up
        var uv0 = mesh.uv;
        if (v.Length == 0) return null;
        int subCount = mesh.subMeshCount;
        var subTris = new List<int[]>();
        for (int s = 0; s < subCount; s++) subTris.Add(mesh.GetTriangles(s));

        // weld by position, then connected triangles = one building
        var weld = new int[v.Length];
        var byKey = new Dictionary<long, int>();
        int wc = 0;
        for (int i = 0; i < v.Length; i++)
        {
            long k = Key(v[i]);
            if (!byKey.TryGetValue(k, out int w)) { w = wc++; byKey[k] = w; }
            weld[i] = w;
        }
        var parent = Enumerable.Range(0, wc).ToArray();
        foreach (var t in subTris)
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Find(parent, weld[t[i]]), b = Find(parent, weld[t[i + 1]]), c = Find(parent, weld[t[i + 2]]);
                parent[b] = a; parent[Find(parent, c)] = a;
            }
        var islandOf = new Dictionary<int, Building>();
        Building B(int vertex)
        {
            int r = Find(parent, weld[vertex]);
            if (!islandOf.TryGetValue(r, out var b)) { b = new Building { id = islandOf.Count, minY = float.MaxValue, maxY = float.MinValue }; islandOf[r] = b; }
            return b;
        }
        var sum = new Dictionary<Building, (Vector3 s, int n)>();
        for (int i = 0; i < v.Length; i++)
        {
            var b = B(i);
            b.minY = Mathf.Min(b.minY, v[i].y); b.maxY = Mathf.Max(b.maxY, v[i].y);
            sum.TryGetValue(b, out var acc); sum[b] = (acc.s + v[i], acc.n + 1);
        }
        foreach (var kv in sum) kv.Key.centre = kv.Value.s / kv.Value.n;

        // walls: coplanar vertical faces of one building; roof: the upward faces
        var wallOfTri = new Dictionary<(int s, int i), int>();
        var wallKey = new Dictionary<(int b, int dir, int off), int>();
        var walls = new List<(Building b, Vector3 n, List<int> verts)>();
        var edgeUse = new Dictionary<Building, Dictionary<(int, int), (int a, int b, Vector3 c)>>();
        for (int s = 0; s < subCount; s++)
        {
            var t = subTris[s];
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 p0 = v[t[i]], p1 = v[t[i + 1]], p2 = v[t[i + 2]];
                var fn = Vector3.Cross(p1 - p0, p2 - p0);
                float area = fn.magnitude * 0.5f;
                if (area < 1e-5f) continue;
                fn.Normalize();
                var b = B(t[i]);
                if (Mathf.Abs(fn.y) < 0.5f)
                {
                    var h = new Vector3(fn.x, 0, fn.z).normalized;
                    int dir = Mathf.RoundToInt(Mathf.Atan2(h.z, h.x) * Mathf.Rad2Deg / 2f);
                    int off = Mathf.RoundToInt(Vector3.Dot(h, p0) / 0.25f);
                    if (!wallKey.TryGetValue((b.id, dir, off), out int w))
                    {
                        w = walls.Count; wallKey[(b.id, dir, off)] = w;
                        walls.Add((b, h, new List<int>()));
                    }
                    walls[w].verts.Add(t[i]); walls[w].verts.Add(t[i + 1]); walls[w].verts.Add(t[i + 2]);
                    wallOfTri[(s, i)] = w;
                }
                else if (fn.y > 0.8f)
                {
                    b.roofArea += area;
                    if ((p0.y + p1.y + p2.y) / 3f > b.maxY - 0.6f)
                    {
                        b.roofPoints.Add((p0 + p1 + p2) / 3f);
                        if (!edgeUse.TryGetValue(b, out var eu)) edgeUse[b] = eu = new();
                        var c = (p0 + p1 + p2) / 3f;
                        for (int e = 0; e < 3; e++)
                        {
                            int va = t[i + e], vb = t[i + (e + 1) % 3];
                            int wa = weld[va], wb = weld[vb];
                            var k = wa < wb ? (wa, wb) : (wb, wa);
                            if (eu.ContainsKey(k)) eu[k] = (-1, -1, c); else eu[k] = (va, vb, c);
                        }
                    }
                }
            }
        }
        foreach (var (b, eu) in edgeUse)
            foreach (var e in eu.Values)
            {
                if (e.a < 0) continue;
                Vector3 a = v[e.a], bb = v[e.b];
                var along = bb - a; along.y = 0;
                if (along.sqrMagnitude < 0.04f) continue;
                var inward = Vector3.Cross(Vector3.up, along.normalized);
                if (Vector3.Dot(inward, e.c - a) < 0) inward = -inward;
                b.outline.Add((a, bb, inward));
            }

        // OSM often maps a building twice (the whole and a part with the same outline): two identical shells
        // fight for the same pixels (speckle). Keep one of each; near-copies get the same look (seed below).
        var bboxOf = new Dictionary<Building, (Vector3 lo, Vector3 hi)>();
        for (int i = 0; i < v.Length; i++)
        {
            var b = B(i);
            bboxOf.TryGetValue(b, out var bb);
            if (bb.lo == Vector3.zero && bb.hi == Vector3.zero) bb = (v[i], v[i]);
            bboxOf[b] = (Vector3.Min(bb.lo, v[i]), Vector3.Max(bb.hi, v[i]));
        }
        var seen = new Dictionary<(int, int, int, int, int, int), Building>();
        var duplicate = new HashSet<Building>();
        foreach (var (b, bb) in bboxOf)
        {
            var key = (Mathf.RoundToInt(bb.lo.x * 3f), Mathf.RoundToInt(bb.lo.y * 3f), Mathf.RoundToInt(bb.lo.z * 3f),
                       Mathf.RoundToInt(bb.hi.x * 3f), Mathf.RoundToInt(bb.hi.y * 3f), Mathf.RoundToInt(bb.hi.z * 3f));
            if (seen.ContainsKey(key)) duplicate.Add(b); else seen[key] = b;
        }
        DuplicatesRemoved += duplicate.Count;

        // the neighbourhood masjids have models of their own: their plain blocks are left out
        foreach (var b in bboxOf.Keys)
            if (MasjidBuilder.Replaces((bboxOf[b].lo + bboxOf[b].hi) * 0.5f, b.centre)) duplicate.Add(b);

        var buildings = islandOf.Values.Where(b => !duplicate.Contains(b)).ToList();
        foreach (var b in buildings)
        {
            // stable per building, from its position rounded to 3 m (so a near-copy looks the same)
            float cx = Mathf.Round(b.centre.x / 3f) * 3f, cz = Mathf.Round(b.centre.z / 3f) * 3f;
            b.seed = Mathf.Repeat(Mathf.Sin(cx * 12.9898f + cz * 78.233f) * 43758.5453f, 1f);
            float h = b.Height;
            b.kind = h >= 24f ? Tower : (h >= 9.5f || b.roofArea >= 500f) ? Apartments : House;
        }

        // per-wall extents
        var wallInfo = new Wall[walls.Count];
        for (int w = 0; w < walls.Count; w++)
        {
            var (b, n, verts) = walls[w];
            var tan = new Vector3(-n.z, 0, n.x);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (int i in verts) { float d = Vector3.Dot(tan, v[i]); lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d); }
            var origin = v[verts[0]];
            origin += tan * (lo - Vector3.Dot(tan, origin));
            origin.y = b.minY;
            wallInfo[w] = new Wall { normal = n, tangent = tan, origin = origin, length = hi - lo };
            b.walls.Add(wallInfo[w]);
        }

        // rebuild: one vertex per (original vertex, wall); roofs keep their own
        var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu0 = new List<Vector2>();
        var nu1 = new List<Vector2>(); var nu2 = new List<Vector4>();
        var remap = new Dictionary<(int, int), int>();
        var newTris = new List<int[]>();
        bool hasUv = uv0 != null && uv0.Length == v.Length;
        for (int s = 0; s < subCount; s++)
        {
            var t = subTris[s];
            var kept = new List<int>(t.Length);
            for (int i = 0; i < t.Length; i += 3)
            {
                if (duplicate.Contains(B(t[i]))) continue;          // the second copy of a doubled building
                int w = wallOfTri.TryGetValue((s, i), out int ww) ? ww : -1;
                for (int k = 0; k < 3; k++)
                {
                    int src = t[i + k];
                    if (!remap.TryGetValue((src, w), out int dst))
                    {
                        dst = nv.Count; remap[(src, w)] = dst;
                        var b = B(src);
                        nv.Add(vLocal[src]); nn.Add(nrm != null && nrm.Length == v.Length ? nrm[src] : Vector3.up);
                        nu0.Add(hasUv ? uv0[src] : Vector2.zero);
                        if (w >= 0)
                        {
                            var wi = wallInfo[w];
                            nu1.Add(new Vector2(Vector3.Dot(wi.tangent, v[src] - wi.origin), v[src].y - b.minY));
                            nu2.Add(new Vector4(b.Height, b.seed, b.kind, wi.length));
                        }
                        else
                        {
                            nu1.Add(new Vector2(0, v[src].y - b.minY));
                            nu2.Add(new Vector4(b.Height, b.seed, b.kind, 0));
                        }
                    }
                    kept.Add(dst);
                }
            }
            newTris.Add(kept.ToArray());
        }
        mesh.Clear();
        mesh.indexFormat = nv.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(nv); mesh.SetNormals(nn); mesh.SetUVs(0, nu0); mesh.SetUVs(1, nu1); mesh.SetUVs(2, nu2);
        mesh.subMeshCount = subCount;
        for (int s = 0; s < subCount; s++) mesh.SetTriangles(newTris[s], s);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return buildings;
    }

    // ------------------------------------------------------------------ detail geometry
    class Geo
    {
        public readonly List<Vector3> v = new(), n = new();
        public readonly List<Vector2> u1 = new();
        public readonly List<Vector4> u2 = new();
        public readonly List<int>[] tris = { new(), new(), new(), new(), new(), new() };

        /// <summary>A quad a-b-c-d (counter-clockwise seen from the front) on material m.</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int m, Building bl, Wall frame, int kind)
        {
            var fn = Vector3.Cross(b - a, d - a).normalized;
            int i = v.Count;
            foreach (var p in new[] { a, b, c, d })
            {
                v.Add(p); n.Add(fn);
                float along = frame != null ? Vector3.Dot(frame.tangent, p - frame.origin) : 0f;
                u1.Add(new Vector2(along, p.y - bl.minY));
                u2.Add(new Vector4(bl.Height, bl.seed, kind, frame != null ? frame.length : 0f));
            }
            // front side = the side Cross(b - a, d - a) points to (Unity: clockwise seen from there)
            tris[m].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        /// <summary>Box from base centre c, size (x along right, y up, z along fwd); bottom left out unless asked.</summary>
        public void Box(Vector3 c, Vector3 right, Vector3 fwd, Vector3 size, int m, Building bl, int kind, bool bottom = false, bool back = true)
        {
            right.Normalize(); fwd.Normalize();
            Vector3 up = Vector3.up;
            if (Vector3.Dot(Vector3.Cross(right, up), fwd) < 0f) right = -right;   // keep the faces outward
            Vector3 hx = right * size.x * 0.5f, hz = fwd * size.z * 0.5f, hy = up * size.y;
            Vector3 P(float x, float y, float z) => c + hx * x + hy * y + hz * z;
            var wf = new Wall { tangent = right, origin = c - hx, length = size.x };
            var ws = new Wall { tangent = fwd, origin = c - hz, length = size.z };
            Quad(P(-1, 0, 1), P(1, 0, 1), P(1, 1, 1), P(-1, 1, 1), m, bl, wf, kind);           // front (+fwd)
            if (back) Quad(P(1, 0, -1), P(-1, 0, -1), P(-1, 1, -1), P(1, 1, -1), m, bl, wf, kind);
            Quad(P(1, 0, 1), P(1, 0, -1), P(1, 1, -1), P(1, 1, 1), m, bl, ws, kind);           // right
            Quad(P(-1, 0, -1), P(-1, 0, 1), P(-1, 1, 1), P(-1, 1, -1), m, bl, ws, kind);       // left
            Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), m, bl, null, kind);       // top
            if (bottom) Quad(P(-1, 0, -1), P(1, 0, -1), P(1, 0, 1), P(-1, 0, 1), m, bl, null, kind);
        }

        public void Cylinder(Vector3 c, float r, float h, int m, Building bl, int seg = 14)
        {
            for (int k = 0; k < seg; k++)
            {
                float a0 = Mathf.PI * 2f * k / seg, a1 = Mathf.PI * 2f * (k + 1) / seg;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * r;
                var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * r;
                // ribbed tank: slight bulge in the middle third
                Quad(c + d1, c + d0, c + d0 * 1.03f + Vector3.up * h * 0.5f, c + d1 * 1.03f + Vector3.up * h * 0.5f, m, bl, null, Plain);
                Quad(c + d1 * 1.03f + Vector3.up * h * 0.5f, c + d0 * 1.03f + Vector3.up * h * 0.5f, c + d0 + Vector3.up * h, c + d1 + Vector3.up * h, m, bl, null, Plain);
                // domed lid
                int i = v.Count;
                var top = c + Vector3.up * (h + r * 0.25f);
                foreach (var p in new[] { c + d0 + Vector3.up * h, c + d1 + Vector3.up * h, top })
                { v.Add(p); n.Add((p - (c + Vector3.up * (h - r))).normalized); u1.Add(Vector2.zero); u2.Add(Vector4.zero); }
                tris[m].AddRange(new[] { i, i + 2, i + 1 });
            }
        }
    }

    static bool InsideRoof(Building b, Vector3 p, float clear)
    {
        // inside the outline (ray crossing in xz) and at least `clear` from every edge
        int cross = 0;
        foreach (var (a, c, _) in b.outline)
        {
            if ((a.z > p.z) != (c.z > p.z))
            {
                float x = a.x + (p.z - a.z) / (c.z - a.z) * (c.x - a.x);
                if (x > p.x) cross++;
            }
            var ab = new Vector2(c.x - a.x, c.z - a.z);
            var ap = new Vector2(p.x - a.x, p.z - a.z);
            float t = Mathf.Clamp01(Vector2.Dot(ap, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            if ((ap - ab * t).magnitude < clear) return false;
        }
        return (cross & 1) == 1;
    }

    static IEnumerable<(string, Mesh)> DetailMeshes(List<Building> buildings, string chunkName)
    {
        var cells = new Dictionary<(int, int), Geo>();
        foreach (var b in buildings)
        {
            if (b.Height < 2.5f || b.outline.Count < 3) continue;
            var key = (Mathf.FloorToInt(b.centre.x / 125f), Mathf.FloorToInt(b.centre.z / 125f));
            if (!cells.TryGetValue(key, out var g)) cells[key] = g = new Geo();
            AddBuilding(g, b);
        }
        foreach (var (k, g) in cells)
        {
            if (g.v.Count == 0) continue;
            var m = new Mesh { indexFormat = g.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(g.v); m.SetNormals(g.n); m.SetUVs(1, g.u1); m.SetUVs(2, g.u2);
            m.subMeshCount = g.tris.Length;
            for (int s = 0; s < g.tris.Length; s++) m.SetTriangles(g.tris[s], s);
            m.RecalculateBounds();
            yield return ($"{k.Item1}_{k.Item2}", m);
        }
    }

    static void AddBuilding(Geo g, Building b)
    {
        var rnd = new System.Random(Mathf.FloorToInt(b.seed * 1e6f));
        float R() => (float)rnd.NextDouble();
        float top = b.maxY;
        bool house = b.kind == House, tower = b.kind == Tower;

        // parapet along the roof edge (the facade shader draws it as plain wall with a coping)
        float ph = house ? 0.95f : 1.1f, pt = 0.16f;
        foreach (var (a, c, inw) in b.outline)
        {
            var along = c - a; along.y = 0;
            var tan = along.normalized;
            var wf = new Wall { tangent = tan, origin = new Vector3(a.x, b.minY, a.z), length = along.magnitude };
            Vector3 up = Vector3.up * ph, a2 = a + inw * pt, c2 = c + inw * pt;
            g.Quad(a, c, c + up, a + up, 0, b, wf, Plain);                  // outer face, flush with the wall
            g.Quad(c2, a2, a2 + up, c2 + up, 0, b, wf, Plain);              // inner face
            g.Quad(a + up, c + up, c2 + up, a2 + up, 0, b, null, Plain);    // coping
        }
        if (b.roofArea < 30f) return;

        // stair room (mumty) and water tanks
        var spots = b.roofPoints.OrderBy(p => (p - b.centre).sqrMagnitude).ToList();
        spots.Insert(0, new Vector3(b.centre.x, top, b.centre.z));
        Vector3 Spot(float clear)
        {
            foreach (var p in spots.Take(40))
                for (int t = 0; t < 4; t++)
                {
                    var q = new Vector3(p.x + (t == 0 ? 0 : (R() - 0.5f) * 6f), top, p.z + (t == 0 ? 0 : (R() - 0.5f) * 6f));
                    if (InsideRoof(b, q, clear)) return q;
                }
            return new Vector3(float.NaN, 0, 0);
        }
        var wall0 = b.walls.Count > 0 ? b.walls.OrderByDescending(w => w.length).First() : null;
        Vector3 right = wall0 != null ? wall0.tangent : Vector3.right;
        Vector3 fwd = Vector3.Cross(right, Vector3.up);
        float tankBase = top;
        Vector3 tankAt = Spot(1.2f);
        if (!tower && b.roofArea > 60f)
        {
            var s = Spot(2.0f);
            if (!float.IsNaN(s.x))
            {
                float sh = 2.6f;
                g.Box(s, right, fwd, new Vector3(2.8f, sh, 3.0f), 0, b, Plain);
                // door on the stair room
                g.Quad(s + fwd * 1.51f - right * 0.45f, s + fwd * 1.51f + right * 0.45f,
                       s + fwd * 1.51f + right * 0.45f + Vector3.up * 2.0f, s + fwd * 1.51f - right * 0.45f + Vector3.up * 2.0f, 5, b, null, Plain);
                tankAt = s + Vector3.up * sh; tankBase = top + sh;
            }
        }
        int tanks = tower ? 0 : house ? 1 + (R() < 0.35f ? 1 : 0) : Mathf.Clamp(Mathf.RoundToInt(b.roofArea / 220f), 2, 6);
        for (int i = 0; i < tanks; i++)
        {
            Vector3 at = i == 0 && !float.IsNaN(tankAt.x) ? tankAt : Spot(1.0f);
            if (float.IsNaN(at.x)) break;
            if (i > 0) at.y = top;
            if (i == 0 && tankBase > top) at += right * (R() - 0.5f) * 1.0f;
            float c = R();
            int mat = c < 0.55f ? 1 : c < 0.8f ? 2 : 3;
            float r = house ? 0.55f + R() * 0.15f : 0.7f + R() * 0.2f;
            g.Cylinder(at, r, house ? 1.15f : 1.45f, mat, b);
        }
        // roof plant on bigger buildings
        if (!house)
            for (int i = 0; i < Mathf.Clamp(Mathf.RoundToInt(b.roofArea / 150f), 1, 8); i++)
            {
                var at = Spot(1.0f);
                if (float.IsNaN(at.x)) break;
                g.Box(at, right, fwd, new Vector3(1.0f, 0.75f, 0.8f), 4, b, Plain);
            }

        if (tower) return;
        // walls: sunshades over each row of windows, AC units under some windows
        float floorH = FloorH;
        foreach (var w in b.walls)
        {
            if (w.length < 3.2f) continue;
            int floors = Mathf.FloorToInt((b.Height + 0.4f) / floorH);
            float bayT = house ? 3.4f : 3.0f;
            int n = Mathf.Max(1, Mathf.FloorToInt(w.length / bayT));
            float bay = w.length / n;
            float y1 = house ? 0.80f : 0.82f;
            float depth = house ? 0.55f : 0.45f;
            var outN = w.normal;
            for (int f = 0; f < Mathf.Min(floors, 9); f++)
            {
                if ((f + 1) * floorH > b.Height + 0.4f) break;
                bool ground = f == 0;
                if (!(ground && !house))   // shops have a signboard instead
                {
                    float y = b.minY + f * floorH + y1 * floorH + 0.03f;
                    var c = w.origin + w.tangent * (w.length * 0.5f) + Vector3.up * (y - b.minY) + outN * (depth * 0.5f);
                    g.Box(c, w.tangent, outN, new Vector3(w.length - 0.3f, 0.09f, depth), 0, b, Plain, bottom: true, back: false);
                }
                for (int k = 0; k < n; k++)
                {
                    if (ground || R() > (house ? 0.10f : 0.16f)) continue;
                    float x = (k + 0.5f) * bay + (R() < 0.5f ? -0.2f : 0.2f) * bay;
                    var at = w.origin + w.tangent * x + Vector3.up * (f * floorH + 0.18f) + outN * 0.17f;
                    g.Box(at, w.tangent, outN, new Vector3(0.82f, 0.56f, 0.30f), 4, b, Plain, bottom: true, back: false);
                    // fan grille on the front
                    var fc = at + outN * 0.152f + Vector3.up * 0.28f + w.tangent * 0.12f;
                    float s = 0.2f;
                    g.Quad(fc + w.tangent * s - Vector3.up * s, fc - w.tangent * s - Vector3.up * s,
                           fc - w.tangent * s + Vector3.up * s, fc + w.tangent * s + Vector3.up * s, 5, b, null, Plain);
                }
            }
        }
    }
}

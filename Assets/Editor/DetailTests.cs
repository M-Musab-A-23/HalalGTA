using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Phase 9 tests: building facades and roof detail, street detail (paint, trees, lamps), people and
/// vehicle detail (LODs, joints, drivers, paint), and the map (atlas, GPS route). Reports in
/// Verification/Detail. Batch: -executeMethod DetailTests.RunAll
/// </summary>
public static class DetailTests
{
    internal const string Folder = "Verification/Detail";
    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }
    static void Info(string what) => log.AppendLine("INFO  " + what);

    static bool Report(string title, string file, Action body)
    {
        log = new StringBuilder();
        ok = true;
        try { body(); }
        catch (Exception e) { Check(false, "stopped by an error: " + e); }
        Directory.CreateDirectory(Folder);
        log.Insert(0, $"{title} - {(ok ? "PASS" : "FAIL")}  ({DateTime.Now:yyyy-MM-dd HH:mm})\n");
        File.WriteAllText($"{Folder}/{file}", log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    public static void RunAll()
    {
        bool all = BuildingTests() & StreetTests() & PeopleVehicleTests() & MapTests();
        if (Application.isBatchMode) EditorApplication.Exit(all ? 0 : 2);
    }

    static List<GameObject> Chunks() => AssetDatabase.FindAssets("t:Model", new[] { IslamabadSliceBuilder.ChunkFolder })
        .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx")).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToList();

    // ------------------------------------------------------------------ buildings
    internal static bool BuildingTests() => Report("Building detail test", "BuildingTest.txt", () =>
    {
        Check(Shader.Find("Margalla/Facade") && Shader.Find("Margalla/Facade").isSupported, "facade shader compiles and is supported");
        Check(Shader.Find("Margalla/Ground") && Shader.Find("Margalla/Ground").isSupported, "ground shader compiles and is supported");
        var facade = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Map/Map facade.mat");
        Check(facade && facade.shader.name == "Margalla/Facade", "map facade material uses the facade shader");
        int meshes = 0, verts = 0, missing = 0, detailObjs = 0, detailTris = 0, withColliders = 0, nullMats = 0;
        int houses = 0, flats = 0, towers = 0, badHeight = 0;
        var seeds = new HashSet<int>();
        float longest = 0;
        foreach (var chunk in Chunks())
        {
            foreach (var mf in chunk.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name.EndsWith("_Buildings")))
            {
                var m = mf.sharedMesh;
                meshes++;
                var u1 = new List<Vector2>(); var u2 = new List<Vector4>();
                m.GetUVs(1, u1); m.GetUVs(2, u2);
                verts += m.vertexCount;
                if (u1.Count != m.vertexCount || u2.Count != m.vertexCount) { missing += m.vertexCount; continue; }
                foreach (var i in u2)
                {
                    if (i.x < 2f || i.x > 200f) badHeight++;
                    seeds.Add(Mathf.RoundToInt(i.y * 1e5f));
                    longest = Mathf.Max(longest, i.w);
                    if (i.z < 0.5f) houses++; else if (i.z < 1.5f) flats++; else towers++;
                }
                Check(m.normals.Length == m.vertexCount && mf.GetComponent<MeshCollider>() != null || chunk.GetComponentsInChildren<MeshCollider>(true).Any(c => c.sharedMesh == m),
                      $"{mf.name}: keeps its collider and normals");
            }
            foreach (var r in chunk.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name.Contains("_BuildingDetail_")))
            {
                detailObjs++;
                detailTris += r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
                if (r.GetComponent<Collider>()) withColliders++;
                if (r.sharedMaterials.Any(x => !x)) nullMats++;
            }
        }
        Info($"{meshes} building meshes, {verts} vertices; facade data kinds (per vertex): houses {houses}, apartments/offices {flats}, towers {towers}; {seeds.Count} different buildings");
        Check(meshes >= 30 && missing == 0, $"every building vertex carries the facade data ({missing} of {verts} missing)");
        Check(badHeight < verts * 0.01f, $"building heights are sensible, 2-200 m ({badHeight} vertices outside)");
        Check(seeds.Count > 1000, $"buildings each get their own look ({seeds.Count} seeds)");
        Check(longest > 10f && longest < 600f, $"wall lengths measured (longest {longest:0} m)");
        Info($"{detailObjs} roof/facade detail blocks, {detailTris} triangles");
        Check(detailObjs >= 30 && detailTris > 50000, "parapets, stair rooms, tanks, AC units and sunshades were added");
        Check(withColliders == 0, $"the added detail has no colliders ({withColliders})");
        Check(nullMats == 0, $"every detail part has its materials ({nullMats} missing)");
    });

    // ------------------------------------------------------------------ street detail
    internal static bool StreetTests() => Report("Street detail test", "StreetTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, true);
        Physics.SyncTransforms();
        var sd = Object.FindFirstObjectByType<StreetDetail>();
        Check(sd, "street detail is in the scene");
        if (!sd) return;
        Check(sd.kinds.Length >= 5 && sd.kinds.All(k => k.lod0 && k.lod1 && k.materials.All(m => m) && k.materials1.All(m => m)),
              $"tree kinds with both detail levels and materials ({string.Join(", ", sd.kinds.Select(k => $"{k.name} {(k.lod0 ? k.lod0.triangles.Length / 3 : 0)}/{(k.lod1 ? k.lod1.triangles.Length / 3 : 0)} tris"))})");
        Check(sd.kinds.All(k => k.materials.All(m => m.enableInstancing)), "tree materials are instanced");
        sd.Build();
        Physics.SyncTransforms();
        Info($"{sd.TreeCount} trees, {sd.LampCount} lamps, {sd.PaintQuads} paint quads, built in {sd.BuildMs:0} ms (paint {sd.PhaseMs[0]:0}, trees {sd.PhaseMs[1]:0}, lamps {sd.PhaseMs[2]:0} ms)");
        Check(sd.TreeCount > 3000, $"trees placed ({sd.TreeCount})");
        Check(sd.LampCount > 300, $"street lamps placed ({sd.LampCount}; places left out: {string.Join(", ", sd.LampRejects.Select(kv => kv.Key + " " + kv.Value))})");
        Check(sd.PaintQuads > 10000, $"road paint ({sd.PaintQuads} quads)");
        Check(sd.BuildMs < 15000, $"street detail work at load: {sd.BuildMs:0} ms (the game spreads it over frames, 6 ms each, behind the title menu; allow 15 s)");

        // nothing in a driving lane or on a footway, nothing floating or buried, nothing in a building
        var laneNodes = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n).Select(n => n.transform.position).ToList();
        var grid = new Dictionary<(int, int), List<Vector3>>();
        foreach (var p in laneNodes) { var k = (Mathf.FloorToInt(p.x / 20f), Mathf.FloorToInt(p.z / 20f)); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new(); l.Add(p); }
        float NearestLane(Vector3 p)
        {
            float best = 99f; var (x, z) = (Mathf.FloorToInt(p.x / 20f), Mathf.FloorToInt(p.z / 20f));
            for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
                    if (grid.TryGetValue((x + i, z + j), out var l)) foreach (var q in l) best = Mathf.Min(best, new Vector2(q.x - p.x, q.z - p.z).magnitude);
            return best;
        }
        int onRoad = 0, nearLane = 0, floating = 0, inBuilding = 0, checkedTrees = 0;
        foreach (var p in sd.treePositions.Where((_, i) => i % 3 == 0))
        {
            checkedTrees++;
            if (SliceGeo.OnRoad(p)) onRoad++;
            if (NearestLane(p) < 3.5f) nearLane++;
            float g = SliceBenchmark.GroundY(p.x, p.z);
            if (!float.IsNaN(g) && Mathf.Abs(p.y - g) > 1.2f) floating++;
            if (Physics.RaycastAll(p + Vector3.up * 60f, Vector3.down, 59f).Any(h => h.collider.name.EndsWith("_Buildings") || h.collider.name.EndsWith("_Bridges"))) inBuilding++;
        }
        Check(onRoad == 0, $"no tree on a road ({onRoad} of {checkedTrees} checked)");
        Check(nearLane == 0, $"no tree within 3.5 m of a driving lane ({nearLane})");
        Check(floating <= checkedTrees / 200, $"trees stand on the ground ({floating} more than 1.2 m off it)");
        Check(inBuilding == 0, $"no tree inside or under a building or bridge ({inBuilding})");
        int lampOnRoad = sd.lampPositions.Count(p => SliceGeo.OnRoad(p - Vector3.up * 8.85f));
        Info($"lamp heads over a carriageway (arms reach out over the kerb, poles do not): {lampOnRoad} of {sd.lampPositions.Count}");
        var poles = Object.FindObjectsByType<CapsuleCollider>(FindObjectsSortMode.None).Where(c => c.name == "Lamp post").ToList();
        int poleOnRoad = poles.Count(c => SliceGeo.OnRoad(c.transform.position));
        Check(poleOnRoad == 0, $"no lamp post stands on a road ({poleOnRoad} of {poles.Count})");
        // footways stay walkable
        int blocked = 0, links = 0;
        foreach (var a in net.Built.footways.Where(n => n))
            foreach (var b in a.links.Where(b => b && a.GetInstanceID() < b.GetInstanceID()))
            {
                links++;
                Vector3 pa = a.transform.position + Vector3.up, pb = b.transform.position + Vector3.up;
                if (Physics.Linecast(pa, pb, out var hit) && (hit.collider.name == "Trunk" || hit.collider.name == "Lamp post")) blocked++;
            }
        Check(blocked == 0, $"no tree trunk or lamp post across a footway ({blocked} of {links} links)");
        var paint = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.name.StartsWith("Road paint ")).ToList();
        Check(paint.Count > 10 && paint.All(r => r.sharedMaterials.All(m => m)), $"road paint meshes in the scene ({paint.Count})");
        sd.Clear();
        net.Clear();
    });

    // ------------------------------------------------------------------ people and vehicles
    internal static bool PeopleVehicleTests() => Report("People and vehicle detail test", "PeopleVehicleTest.txt", () =>
    {
        var people = AssetDatabase.FindAssets("t:Model", new[] { "Assets/Art/People" }).Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.EndsWith(".fbx")).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToList();
        Check(people.Count >= 6, $"{people.Count} people models");
        foreach (var p in people)
        {
            var g = p.GetComponent<LODGroup>();
            var lods = g ? g.GetLODs() : Array.Empty<LOD>();
            int t0 = lods.Length > 0 ? lods[0].renderers.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3) : 0;
            int t1 = lods.Length > 1 ? lods[1].renderers.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3) : 0;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
            var rig = new PersonRig(inst.transform);
            Check(lods.Length == 2 && t0 >= 5000 && t1 < t0 / 2 && rig.Complete,
                  $"{p.name}: {t0} triangles close up, {t1} far away, all joints present");
            Object.DestroyImmediate(inst);
        }
        // vehicle paint and drivers
        var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" }).Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToList();
        var paints = prefabs.SelectMany(p => p.GetComponentsInChildren<Renderer>(true)).SelectMany(r => r.sharedMaterials)
            .Where(m => m && m.name.StartsWith("Paint")).Distinct().ToList();
        Check(paints.Count >= 8 && paints.All(m => m.GetFloat("_Glossiness") >= 0.8f), $"car paint is glossy ({paints.Count} paints)");
        var chrome = prefabs.SelectMany(p => p.GetComponentsInChildren<Renderer>(true)).SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m && m.name == "Chrome");
        Check(chrome && chrome.GetFloat("_Metallic") > 0.9f, "chrome is mirror metal");
        foreach (var lg in prefabs.Select(p => p.GetComponentInChildren<LODGroup>()).Where(g => g))
        {
            var l = lg.GetLODs();
            Check(l.Length == 3 && l[0].screenRelativeTransitionHeight <= 0.2f, $"{lg.transform.root.name}: full-detail body kept to a smaller screen size ({l[0].screenRelativeTransitionHeight:0.00})");
        }
        SeatedDriver.Models = people.ToArray();
        int seated = 0, cars = 0;
        foreach (var p in prefabs)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(p);
            var access = go.GetComponent<VehicleAccess>();
            bool rider = access && access.HasRider;
            if (rider || !go.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Wheel_FL")) { Object.DestroyImmediate(go); continue; }
            cars++;
            var sd = go.AddComponent<SeatedDriver>();
            sd.MakeForTest(false);
            var driver = go.transform.Find("Driver");
            var body = go.GetComponentsInChildren<Renderer>().Where(r => r.name.Contains("_Body_LOD0")).Select(r => r.bounds).FirstOrDefault();
            var head = driver ? driver.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Head" || t.name.StartsWith("Head.")) : null;
            var hips = driver ? driver.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Hips" || t.name.StartsWith("Hips.")) : null;
            bool inside = head && hips && body.size.sqrMagnitude > 0 && body.Contains(hips.position)
                          && head.position.y < body.max.y && head.position.y > hips.position.y + 0.3f
                          && go.transform.InverseTransformPoint(hips.position).x > 0f;    // right-hand drive
            if (inside) seated++;
            else Info($"{p.name}: driver hips {(hips ? go.transform.InverseTransformPoint(hips.position).ToString("F2") : "-")} head {(head ? go.transform.InverseTransformPoint(head.position).ToString("F2") : "-")} body {body}");
            Object.DestroyImmediate(go);
        }
        Check(cars >= 6 && seated == cars, $"a driver sits at the wheel (right-hand side, head under the roof) in {seated} of {cars} cars");
    });

    // ------------------------------------------------------------------ map
    internal static bool MapTests() => Report("Map and minimap test", "MapTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var hud = Object.FindFirstObjectByType<MapHud>();
        Check(hud && hud.atlas && hud.player && hud.network, "minimap is in the scene with its map picture, player and roads");
        if (!hud || !hud.atlas) return;
        Check(Mathf.Abs(hud.atlas.width - hud.area.z) < 2 && Mathf.Abs(hud.atlas.height - hud.area.w) < 2,
              $"map picture is 1 m per pixel: {hud.atlas.width} x {hud.atlas.height} for {hud.area.z} x {hud.area.w} m");
        // Shader.Find always works in the editor; only a reference in the saved scene brings the shader into a build
        Check(hud.radarShader && hud.radarShader.name == "Hidden/Margalla/Radar" && hud.radarShader.isSupported, "the minimap shader is referenced from the saved scene");
        Check(DetailBuilder.AlwaysIncluded(Shader.Find("Hidden/Margalla/Radar")), "the minimap shader is in Always Included Shaders");
        // without its picture the map stays shut and says so; with it, it opens and closes
        var picture = hud.atlas;
        hud.MakeMaterials();
        Check(hud.Available, "the map can be drawn");
        hud.atlas = null;
        hud.SetFull(true);
        Check(!hud.IsFull && hud.Message == "The map is not available", $"no map picture: the full map stays shut, \"{hud.Message}\"");
        hud.atlas = picture;
        hud.SetFull(true);
        Check(hud.IsFull, "with its picture the full map opens");
        hud.SetFull(false);
        Check(!hud.IsFull, "and closes");
        // the picture agrees with the world: sample road points (readable copy)
        var path = AssetDatabase.GetAssetPath(hud.atlas);
        var png = new Texture2D(2, 2);
        png.LoadImage(File.ReadAllBytes(path));
        var net = hud.network;
        var data = SliceRoadData.Parse(net.roadsJson.text);
        int roads = 0, light = 0;
        foreach (var r in data.roads.Where(r => r.highway is "primary" or "secondary").Take(40))
        {
            var pts = SliceRoadData.Points(r);
            var mid = pts[pts.Count / 2];
            int x = Mathf.FloorToInt(mid.x - hud.area.x), y = Mathf.FloorToInt(mid.z - hud.area.y);
            if (x < 0 || y < 0 || x >= png.width || y >= png.height) continue;
            roads++;
            var c = png.GetPixel(x, y);
            if (c.grayscale > 0.5f) light++;
        }
        Check(roads >= 10 && light >= roads * 0.9f, $"main roads show light on the map picture ({light} of {roads} samples)");
        Object.DestroyImmediate(png);
        // GPS: the way to the first delivery pickup runs along the lanes
        net.Build(null, null, false);
        Physics.SyncTransforms();
        var jb = Object.FindFirstObjectByType<JobBoard>();
        var nodes = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n).ToList();
        var start = hud.player.transform.position;
        Vector3 goal = start + new Vector3(600f, 0f, 400f);
        var goals = nodes.Where(n => (n.transform.position - goal).sqrMagnitude < 60f * 60f).ToList();
        var starts = nodes.Where(n => (n.transform.position - start).sqrMagnitude < 60f * 60f).ToList();
        var route = LaneRoute.Find(starts, goals, out float len);
        float straight = Vector3.Distance(start, goal);
        Check(route != null && len >= straight * 0.8f && len < straight * 4f, $"a route along the lanes to a point 720 m away: {len:0} m");
        Info($"job board present: {(jb ? "yes" : "no")}");
        net.Clear();
    });
}

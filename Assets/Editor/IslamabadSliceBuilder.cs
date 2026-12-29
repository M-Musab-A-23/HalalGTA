using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Builds the Islamabad slice scene (F-7 / F-6 / Blue Area, with arms to Faisal Masjid and the Pakistan Monument, from OpenStreetMap) from the
/// chunk FBX files made by Tools/map/build_slice.py, checks it, and builds a benchmark player.
/// Batch mode:
///   Unity -batchmode -quit -projectPath . -executeMethod IslamabadSliceBuilder.BuildSceneAndTest
///   Unity -batchmode -quit -projectPath . -executeMethod IslamabadSliceBuilder.BuildBenchmarkPlayer
/// </summary>
public static class IslamabadSliceBuilder
{
    public const string ChunkFolder = "Assets/Art/Map/IslamabadSlice";
    public const string MaterialFolder = "Assets/Materials/Map";
    public const string ScenePath = "Assets/Scenes/IslamabadSlice.unity";
    const string ReportPath = "Verification/Map/SliceBuildTest.txt";
    const string PlayerCar = "Mehrbaan800";
    const string PlayerPath = "Builds/IslamabadSlice/MargallaSlice.exe";
    // Map material name -> colour, smoothness. Islamabad palette: off-white plaster, terracotta and
    // grey roofs, dusty earth, watered lawns.
    static readonly (string name, Color color, float gloss)[] MapMaterials =
    {
        // Open ground in F-6/F-7 is mostly lawns, verges and green belts: dry olive green, not sand.
        ("Map ground",  new Color(0.40f, 0.43f, 0.29f), 0.08f),
        ("Map grass",   new Color(0.27f, 0.44f, 0.19f), 0.10f),
        ("Map water",   new Color(0.18f, 0.32f, 0.40f), 0.85f),
        ("Map paving",  new Color(0.66f, 0.63f, 0.57f), 0.12f),
        ("Map asphalt", new Color(0.16f, 0.16f, 0.17f), 0.18f),
        ("Map facade",  new Color(0.86f, 0.82f, 0.74f), 0.12f),
        ("Map roof",    new Color(0.55f, 0.50f, 0.46f), 0.10f),
        ("Map concrete", new Color(0.62f, 0.61f, 0.58f), 0.15f),   // bridge slabs and parapets
    };

    [MenuItem("Margalla Drive/Map/Build Islamabad Slice")]
    public static void BuildSceneAndTest()
    {
        var mats = MakeMaterials();
        var fbx = ConfigureImporters(mats);
        var report = new StringBuilder();
        bool ok = BuildScene(fbx, report);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        report.Insert(0, $"Islamabad slice build test - {(ok ? "PASS" : "FAIL")}\n");
        File.WriteAllText(ReportPath, report.ToString());
        Debug.Log(report.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    /// <summary>
    /// End-to-end checks for the map phase: rebuild + test the slice scene, then run the existing
    /// vehicle drive test on the saved test track (scene is opened, not rebuilt or re-saved).
    /// </summary>
    public static void RunPhase3Tests()
    {
        bool ok = Phase3Tests();
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    /// <summary>Phase 3 checks without exiting; true when the slice and the drive test pass.</summary>
    internal static bool Phase3Tests()
    {
        var mats = MakeMaterials();
        var fbx = ConfigureImporters(mats);
        var report = new StringBuilder();
        bool ok = BuildScene(fbx, report);
        report.Insert(0, $"Islamabad slice build test - {(ok ? "PASS" : "FAIL")}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report.ToString());

        const string track = "Assets/Scenes/VehicleTestTrack.unity";
        bool driveOk = false;
        if (File.Exists(track))
        {
            EditorSceneManager.OpenScene(track, OpenSceneMode.Single);
            VehicleTestTrackBuilder.DriveTestOpenScene();
            string drive = File.Exists("Verification/Unity/VehicleDriveTest.txt") ? File.ReadAllText("Verification/Unity/VehicleDriveTest.txt") : "";
            driveOk = drive.Length > 0 && !drive.Contains("FAIL");
        }
        Debug.Log(report.ToString());
        return ok && driveOk;
    }

    // ------------------------------------------------------------------ materials
    static Dictionary<string, Material> MakeMaterials()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets/Materials", "Map");
        var result = new Dictionary<string, Material>();
        foreach (var (name, color, gloss) in MapMaterials)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.color = color;
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Glossiness", gloss);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            result[name] = m;
        }
        AssetDatabase.SaveAssets();
        DetailBuilder.SurfaceMaterials();        // facades, roofs and ground on the procedural shaders (Phase 9)
        foreach (var name in result.Keys.ToList()) result[name] = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{name}.mat");
        return result;
    }

    // ------------------------------------------------------------------ importers
    static List<string> ConfigureImporters(Dictionary<string, Material> mats)
    {
        var paths = AssetDatabase.FindAssets("t:Model", new[] { ChunkFolder })
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx")).OrderBy(p => p).ToList();
        foreach (string path in paths)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            bool changed = false;
            void Set<T>(T current, T wanted, Action<T> apply) { if (!EqualityComparer<T>.Default.Equals(current, wanted)) { apply(wanted); changed = true; } }
            Set(imp.bakeAxisConversion, true, v => imp.bakeAxisConversion = v);
            Set(imp.addCollider, true, v => imp.addCollider = v);
            Set(imp.isReadable, false, v => imp.isReadable = v);
            Set(imp.importCameras, false, v => imp.importCameras = v);
            Set(imp.importLights, false, v => imp.importLights = v);
            Set(imp.importAnimation, false, v => imp.importAnimation = v);
            Set(imp.animationType, ModelImporterAnimationType.None, v => imp.animationType = v);
            Set(imp.importBlendShapes, false, v => imp.importBlendShapes = v);
            Set(imp.generateSecondaryUV, false, v => imp.generateSecondaryUV = v);
            Set(imp.importNormals, ModelImporterNormals.Import, v => imp.importNormals = v);
            Set(imp.materialImportMode, ModelImporterMaterialImportMode.ImportStandard, v => imp.materialImportMode = v);
            foreach (var kv in mats)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key);
                if (!imp.GetExternalObjectMap().TryGetValue(id, out var cur) || cur != kv.Value)
                {
                    imp.AddRemap(id, kv.Value);
                    changed = true;
                }
            }
            if (changed) imp.SaveAndReimport();
        }
        return paths;
    }

    // ------------------------------------------------------------------ scene
    static bool BuildScene(List<string> fbxPaths, StringBuilder log)
    {
        bool ok = true;
        void Check(bool cond, string what) { log.AppendLine($"{(cond ? "PASS" : "FAIL")}  {what}"); ok &= cond; }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Light and atmosphere: clear late-afternoon Islamabad, haze towards the Margallas.
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.9f, 0.76f);
        sun.intensity = 1.2f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.8f;
        sun.transform.rotation = Quaternion.Euler(38f, -40f, 0f);
        RenderSettings.sun = sun;
        string skyPath = $"{MaterialFolder}/Islamabad sky.mat";
        var sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
        if (sky == null) { sky = new Material(Shader.Find("Skybox/Procedural")); AssetDatabase.CreateAsset(sky, skyPath); }
        sky.SetColor("_SkyTint", new Color(0.58f, 0.69f, 0.78f));
        sky.SetColor("_GroundColor", new Color(0.62f, 0.58f, 0.5f));
        sky.SetFloat("_AtmosphereThickness", 0.9f);
        sky.SetFloat("_Exposure", 1.1f);
        RenderSettings.skybox = sky;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.6f, 0.68f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.5f, 0.5f, 0.46f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.19f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.72f, 0.76f, 0.78f);
        // Light haze, fully opaque just past the camera's 1200 m far plane so nothing pops at the clip.
        RenderSettings.fogStartDistance = 400f;
        RenderSettings.fogEndDistance = 1250f;

        // Chunks.
        var root = new GameObject("Islamabad slice (F-7 / F-6 / Blue Area)");
        var chunks = new Dictionary<string, GameObject>();
        foreach (string path in fbxPaths)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
            go.name = model.name;
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject,
                    StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic |
                    StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Flat ground layers do not need to cast shadows; saves the MX350 a shadow pass.
                bool flat = !r.name.EndsWith("_Buildings") && !r.name.EndsWith("_Bridges") && !r.name.Contains("_BuildingDetail_");
                r.shadowCastingMode = flat ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            }
            chunks[go.name] = go;
        }
        var roadData = SliceRoadData.Parse(File.Exists(Path.Combine(ChunkFolder, "slice_roads.json"))
            ? File.ReadAllText(Path.Combine(ChunkFolder, "slice_roads.json")) : "{}");
        int cellCount = roadData.cells.Length / 2;
        Check(cellCount >= 16 && chunks.Count == cellCount, $"{cellCount} chunk models in the scene (found {chunks.Count})");

        // Orientation: Blender x = east, y = north must become Unity +X east, +Z north (no mirroring).
        Bounds B(string n) => chunks.TryGetValue(n, out var g)
            ? g.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; })
            : new Bounds();
        var sw = B("Chunk_0_0"); var se = B("Chunk_0_3"); var nw = B("Chunk_3_0");
        Check(sw.center.x < -500 && sw.center.z < -500, $"Chunk_0_0 is south-west (centre {sw.center:F0})");
        Check(se.center.x > 500 && se.center.z < -500, $"Chunk_0_3 is south-east (centre {se.center:F0})");
        Check(nw.center.x < -500 && nw.center.z > 500, $"Chunk_3_0 is north-west (centre {nw.center:F0})");
        var all = chunks.Values.SelectMany(g => g.GetComponentsInChildren<Renderer>()).Select(r => r.bounds)
            .Aggregate((a, b) => { a.Encapsulate(b); return a; });
        int Rows(int i) => roadData.cells.Where((_, k) => k % 2 == i).Distinct().Count();
        float wantX = Rows(1) * SliceRoadData.CellSize, wantZ = Rows(0) * SliceRoadData.CellSize;
        Check(Mathf.Abs(all.size.x - wantX) < 90 && Mathf.Abs(all.size.z - wantZ) < 90,
              $"map spans ~{wantX / 1000f:0.0} x {wantZ / 1000f:0.0} km, {cellCount * 0.25f:0.0} km2 covered (size {all.size:F0})");
        int tris = chunks.Values.SelectMany(g => g.GetComponentsInChildren<MeshFilter>()).Sum(f => f.sharedMesh ? f.sharedMesh.triangles.Length / 3 : 0);
        log.AppendLine($"INFO  triangles {tris}, height range {all.min.y:F1} .. {all.max.y:F1} m");
        int colliders = chunks.Values.Sum(g => g.GetComponentsInChildren<MeshCollider>().Length);
        Check(colliders >= cellCount * 3, $"mesh colliders present ({colliders})");
        int badMats = chunks.Values.SelectMany(g => g.GetComponentsInChildren<Renderer>()).SelectMany(r => r.sharedMaterials)
            .Count(m => m == null || !AssetDatabase.GetAssetPath(m).StartsWith(MaterialFolder));
        Check(badMats == 0, $"every chunk material remapped to {MaterialFolder} ({badMats} not)");

        // Ground coverage: a 50 m grid of rays must all find drivable ground (no holes between chunks).
        // Floating check on the same grid: the top drivable surface (road, path, green) must be
        // within 1 m of the ground layer, i.e. nothing hovers (Blosm once left green areas 40 m up).
        Physics.SyncTransforms();
        int holes = 0, probes = 0, floating = 0, overCut = 0; float worstFloat = 0; Vector2 worstAt = default;
        for (int c = 0; c < cellCount; c++)
            for (int k = 0; k < 400; k++)
            {
                float x = SliceRoadData.CellOrigin + roadData.cells[2 * c + 1] * SliceRoadData.CellSize + 5 + k % 20 * 25;
                float z = SliceRoadData.CellOrigin + roadData.cells[2 * c] * SliceRoadData.CellSize + 5 + k / 20 * 25;
                probes++;
                float top = SliceBenchmark.GroundY(x, z), ground = GroundLayerY(x, z);
                if (float.IsNaN(top) || float.IsNaN(ground)) { holes++; continue; }
                // Bridges over the 7th Avenue cut stand above the lowered ground on purpose.
                if (roadData.CutDepth(x, z) > 0.3f) { overCut++; continue; }
                float lift = top - ground;
                if (lift > 1f) floating++;
                if (lift > worstFloat) { worstFloat = lift; worstAt = new Vector2(x, z); }
            }
        Check(holes == 0, $"ground under every point of a 25 m grid ({probes - holes}/{probes})");
        Check(floating == 0, $"nothing floats: top surface within 1 m of the ground at all {probes - overCut} points " +
                             $"outside the 7th Avenue cut (worst {worstFloat:0.00} m at {worstAt.x:0},{worstAt.y:0}; {floating} over)");

        // Grade separation: at every OSM crossing of a bridge over 7th Avenue the bridge deck must be
        // at least 5 m above the road surface underneath (headroom for cars and the Metro bus).
        var crossPts = roadData.CrossingPoints();
        int lowHead = 0; float minHead = float.MaxValue; Vector3 minAt = default;
        foreach (var c in crossPts)
        {
            float topRoad = SliceGeo.RoadSurfaceY(c.x, c.z, false), lowRoad = SliceGeo.RoadSurfaceY(c.x, c.z, true);
            float head = topRoad - lowRoad;
            if (head < minHead) { minHead = head; minAt = c; }
            if (head < 5f) { lowHead++; if (lowHead <= 8) log.AppendLine($"INFO    low headroom at {c.x:0},{c.z:0}: deck {topRoad:0.0}, road below {lowRoad:0.0}"); }
        }
        // Bridge structure: every crossing has a slab/parapet nearby, and the clear height under the
        // slab (cast up from the road below to the first thing hit) is at least 4.8 m.
        int noBridge = 0, lowClear = 0, openAbove = 0; float minClear = float.MaxValue;
        foreach (var c in crossPts)
        {
            float lowRoad = SliceGeo.RoadSurfaceY(c.x, c.z, true);
            if (!Physics.OverlapSphere(new Vector3(c.x, lowRoad + 6f, c.z), 25f).Any(h => h.name.EndsWith("_Bridges"))) noBridge++;
            float clear = Physics.Raycast(new Vector3(c.x, lowRoad + 0.2f, c.z), Vector3.up, out var up, 50f, ~0, QueryTriggerInteraction.Ignore)
                ? up.distance + 0.2f : 50f;
            // Mesh colliders are one-sided like the rendering: a slab facing the wrong way is not hit here.
            if (!up.collider || !up.collider.name.EndsWith("_Bridges")) openAbove++;
            minClear = Mathf.Min(minClear, clear);
            if (clear < 4.8f) lowClear++;
        }
        Check(crossPts.Count > 0 && noBridge == 0 && lowClear == 0 && openAbove == 0,
              $"bridge slabs and parapets at all {crossPts.Count} crossings ({noBridge} without); clear height under them " +
              $"at least 4.8 m (least {minClear:0.0} m; {lowClear} too low); slab underside seen from below at all of them ({openAbove} not)");
        Check(crossPts.Count > 0 && lowHead == 0,
              $"7th Avenue passes under its {crossPts.Count} OSM bridge crossings with >= 5 m headroom " +
              $"(least {minHead:0.0} m at {minAt.x:0},{minAt.z:0}; {lowHead} too low)");

        // Road gradients: sample every drivable OSM road at 10 m steps. Real avenues here stay
        // under ~8 %; anything steep means the terrain is bumpy (e.g. canopy left in the DEM).
        int steps = 0, steep = 0; float worst = 0; string worstRoad = "";
        foreach (var r in LoadRoads())
        {
            var pts = Points(r);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                int n = Mathf.Max(1, Mathf.FloorToInt(Vector3.Distance(a, b) / 10f));
                float prev = float.NaN;
                for (int k = 0; k <= n; k++)
                {
                    Vector3 p = Vector3.Lerp(a, b, k / (float)n);
                    float y = SliceGeo.RoadSurfaceY(p.x, p.z, r.sunk);     // its own level under/over a bridge
                    if (!float.IsNaN(prev) && !float.IsNaN(y))
                    {
                        float g = Mathf.Abs(y - prev) / (Vector3.Distance(a, b) / n);
                        steps++;
                        if (g > 0.12f) steep++;
                        if (g > worst) { worst = g; worstRoad = string.IsNullOrEmpty(r.name) ? r.highway + " " + r.id : r.name; }
                    }
                    prev = y;
                }
            }
        }
        // At most 1 % of steps over 12 %, and no single step over 30 % anywhere (a cliff would
        // wreck a car, however rare it is).
        Check(steps > 0 && steep <= steps / 100 && worst <= 0.30f,
              $"road gradients: {steep}/{steps} 10 m steps steeper than 12 %, worst {worst * 100:0} % (limit 30 %) on {worstRoad}");

        // Nothing grows through the tarmac in the cut: ground and grass stay below the sunk roads.
        int tarmac = 0, pokes = 0; float worstPoke = 0f; Vector3 pokeAt = default;
        foreach (var r in LoadRoads().Where(r => r.sunk))
        {
            var pts = Points(r);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 dir = SliceGeo.Flat(pts[i + 1] - pts[i]);
                Vector3 side = Vector3.Cross(Vector3.up, dir.normalized);
                int n = Mathf.Max(1, Mathf.CeilToInt(dir.magnitude / 2f));
                for (int k = 0; k <= n; k++)
                    for (float lat = -2.5f; lat <= 2.5f; lat += 1.25f)
                    {
                        Vector3 p = Vector3.Lerp(pts[i], pts[i + 1], k / (float)n) + side * lat;
                        if (roadData.CutDepth(p.x, p.z) < 0.3f) continue;
                        var road = SliceGeo.SurfacesY(p.x, p.z, s => s.EndsWith("_Roads"));
                        var soil = SliceGeo.SurfacesY(p.x, p.z, s => s.EndsWith("_Ground") || s.EndsWith("_Green"));
                        if (road.Count == 0 || soil.Count == 0) continue;
                        tarmac++;
                        float poke = soil[0] - road[^1];
                        if (poke > 0f && ++pokes <= 6) log.AppendLine($"INFO    {poke:0.00} m above the tarmac at {p.x:0.0},{p.z:0.0} on '{r.name}' ({r.highway}): roads {string.Join(" / ", road.Select(y => y.ToString("0.00")))}, soil {soil[0]:0.00}, cut {roadData.CutDepth(p.x, p.z):0.00}");
                        if (poke > worstPoke) { worstPoke = poke; pokeAt = p; }
                    }
            }
        }
        Check(tarmac > 1000 && pokes == 0,
              $"no ground or grass above the sunk carriageways: {pokes} of {tarmac} points (worst {worstPoke:0.00} m at {pokeAt.x:0},{pokeAt.z:0})");

        // Landmarks, unrotated (the models are built in map orientation). Their meshes are renamed
        // "..._Buildings" so every rule for buildings (lanes, footways, parking) applies to them too.
        foreach (var lm in roadData.landmarks)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Landmarks/{lm.prefab}.prefab");
            float level = GroundLayerY(lm.x, lm.y);
            Check(prefab && !float.IsNaN(level), $"landmark {lm.prefab}: prefab and ground found");
            if (!prefab || float.IsNaN(level)) continue;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            go.transform.position = new Vector3(lm.x, level, lm.y);
            var ownColliders = go.GetComponentsInChildren<MeshCollider>();
            foreach (var mc in ownColliders) mc.name = $"{lm.prefab}_Buildings";
            Physics.SyncTransforms();
            // Seated on its pad: around the edge the ground is neither above the platform nor below the foundations.
            var lb = ownColliders[0].bounds;
            float high = float.MinValue, low = float.MaxValue; int roadUnder = 0, seats = 0, blocks = 0;
            for (float x = lb.min.x; x <= lb.max.x; x += 4f)
                for (float z = lb.min.z; z <= lb.max.z; z += 4f)
                {
                    if (!Physics.Raycast(new Vector3(x, level + 200f, z), Vector3.down, out var hit, 195f + 8f) || !ownColliders.Contains(hit.collider)) continue;
                    seats++;
                    if (SliceGeo.SurfacesY(x, z, n => n.StartsWith("Chunk_") && n.EndsWith("_Buildings")).Count > 0) blocks++;
                    float g = GroundLayerY(x, z) - level;
                    high = Mathf.Max(high, g); low = Mathf.Min(low, g);
                    foreach (var r in SliceGeo.SurfacesY(x, z, n => n.EndsWith("_Roads"))) if (r > hit.point.y) roadUnder++;
                }
            Check(seats > 100 && high < 0.4f && low > -7.5f, $"landmark {lm.prefab} sits on its pad: ground {low:0.0} .. {high:0.0} m from its base over {seats} points");
            Check(blocks == 0, $"landmark {lm.prefab}: no mapped or generated building stands in it ({blocks} points)");
            Check(roadUnder == 0, $"landmark {lm.prefab}: no road above its platform ({roadUnder})");
        }

        ok &= MasjidBuilder.Ensure(log);

        // Vehicles on Jinnah Avenue (Blue Area), in the direction of the one-way carriageway.
        var (spawn, heading, roadName) = FindSpawn(log);
        var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" })
            .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)))
            .OrderBy(p => p.name == PlayerCar ? 0 : 1).ToArray();
        // All of them, the player's own small hatchback first, stand in the real car park (OSM
        // amenity=parking) nearest Jinnah Avenue, side by side and nose-in, so they never block traffic.
        var cars = new List<CarController>();
        var carsRoot = new GameObject("Vehicles");
        var lot = LoadParking().Where(p => p.area >= 300f)
            .OrderBy(p => (new Vector3(p.cx, 0, p.cy) - spawn).sqrMagnitude).FirstOrDefault();
        int parkedOk = 0, slot = 0;
        for (int i = 0; i < prefabs.Length; i++)
        {
            Vector3 p; Vector3 face;
            if (lot == null) { p = spawn - heading * (i * 9f); face = heading; }
            else
            {
                Vector3 axis = new Vector3(lot.axisX, 0, lot.axisY).normalized;
                p = new Vector3(lot.cx, 0, lot.cy) + axis * ((slot++ - 3) * 3.0f);
                face = Vector3.Cross(Vector3.up, axis);            // nose-in, across the lot's long side
                var size = prefabs[i].GetComponent<BoxCollider>().size;
                if (size.z > 8f)                                   // a bus gets a car park to itself, lengthways
                {
                    slot--;
                    foreach (var l in LoadParking().Where(l => l != lot && l.id != lot.id && l.area >= 500f)
                                 .OrderBy(l => (new Vector3(l.cx, 0, l.cy) - spawn).sqrMagnitude))
                    {
                        p = new Vector3(l.cx, 0, l.cy);
                        face = new Vector3(l.axisX, 0, l.axisY).normalized;
                        float gy = SliceBenchmark.GroundY(p.x, p.z);
                        if (!float.IsNaN(gy) && !Physics.OverlapBox(new Vector3(p.x, gy + 1.8f, p.z), new Vector3(2f, 1.4f, size.z * 0.5f + 1f),
                                Quaternion.LookRotation(face)).Any(h => h.name.EndsWith("_Buildings"))) break;
                    }
                }
            }
            float y = SliceBenchmark.GroundY(p.x, p.z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i], carsRoot.transform);
            go.transform.SetPositionAndRotation(new Vector3(p.x, (float.IsNaN(y) ? 0 : y) + 0.4f, p.z), Quaternion.LookRotation(face));
            var cc = go.GetComponent<CarController>();
            if (cc) cars.Add(cc);
            if (lot != null && !float.IsNaN(y) && !InsideBuilding(p, y)) parkedOk++;
        }
        Check(cars.Count == prefabs.Length && cars.Count >= 6,
              $"all {prefabs.Length} vehicles placed in car park '{lot?.name}' near {roadName} ({cars.Count}), the player's {cars[0].displayName} first");
        Check(lot != null && parkedOk == prefabs.Length,
              $"parked cars are on open ground, not inside buildings ({parkedOk}/{prefabs.Length})");

        var cam = new GameObject("Main Camera");
        cam.tag = "MainCamera";
        var camera = cam.AddComponent<Camera>();
        camera.fieldOfView = 58f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 1200f;
        cam.AddComponent<AudioListener>();
        var follow = cam.AddComponent<CarCameraFollow>();
        var switcher = new GameObject("VehicleSwitcher").AddComponent<VehicleSwitcher>();
        switcher.cars = cars.ToArray();
        switcher.cameraFollow = follow;
        if (cars.Count > 0)
        {
            follow.target = cars[0].transform;
            var t = cars[0].transform;
            cam.transform.position = t.position - t.forward * 7f + Vector3.up * 2.6f;
            cam.transform.LookAt(t.position + Vector3.up);
        }
        new GameObject("Benchmark (only with -margalla-bench)").AddComponent<SliceBenchmark>();
        new GameObject("Map credit").AddComponent<MapCredit>();

        // Settle test: every car must come to rest on the road, upright, not fall through.
        ok &= SettleTest(cars, log);

        // The player starts on foot beside their own Mehrbaan 800.
        Physics.SyncTransforms();
        var driver = PlayerBuilder.AddToScene(cars.ToArray(), cam, switcher);
        float walk = Flat(driver.transform.position - cars[0].transform.position).magnitude;
        var owned = cars.Where(c => VehicleAccess.Allowed(c, out _)).Select(c => c.displayName).ToList();
        Check(walk < 3f && owned.Count == 1 && owned[0] == "Kohsar Mehrbaan 800",
              $"the player starts on foot {walk:0.0} m from their own car; vehicles they may use: {string.Join(", ", owned)}");

        Directory.CreateDirectory("Verification/Map");
        Render(camera, "Verification/Map/Unity_JinnahAvenue.png");
        var over = new GameObject("tmp overview").AddComponent<Camera>();
        over.farClipPlane = 4000f;
        over.transform.position = new Vector3(-900f, 420f, -1250f);
        over.transform.LookAt(new Vector3(100f, 0f, 150f));
        Render(over, "Verification/Map/Unity_Overview.png");
        // College Road bridges over 7th Avenue: from a driver's height in the underpass, and from above.
        over.nearClipPlane = 0.2f;
        float under = SliceGeo.RoadSurfaceY(22f, 728f, true);
        over.transform.position = new Vector3(22f, under + 1.6f, 728f);
        over.transform.LookAt(new Vector3(-2f, under + 3f, 764f));
        Render(over, "Verification/Map/Unity_BridgeUnder.png");
        over.transform.position = new Vector3(62f, under + 32f, 712f);
        over.transform.LookAt(new Vector3(0f, under + 4f, 762f));
        Render(over, "Verification/Map/Unity_BridgeOver.png");
        foreach (var lm in roadData.landmarks)
        {
            float s = lm.prefab == "FaisalMasjid" ? 1f : 0.42f, y0 = GroundLayerY(lm.x, lm.y);
            over.transform.position = new Vector3(lm.x + 330f * s, y0 + 70f * s, lm.y - 230f * s);
            over.transform.LookAt(new Vector3(lm.x + 20f * s, y0 + 22f * s, lm.y));
            Render(over, $"Verification/Map/Unity_{lm.prefab}.png");
        }
        Object.DestroyImmediate(over.gameObject);

        SliceTrafficBuilder.Ensure();                   // traffic and pedestrians, built when the scene loads
        JobBuilder.Ensure();                            // the delivery jobs, placed when the scene loads
        HalalBuilder.Ensure();                          // clock, prayers, giving, missions, menus
        DetailBuilder.Ensure(log);                      // street detail, minimap and map (Phase 9)
        EditorSceneManager.SaveScene(scene, ScenePath);
        log.AppendLine($"INFO  saved {ScenePath}");
        PutFirstInBuildList();
        var listed = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToList();
        Check(listed.Count > 0 && listed[0] == ScenePath, $"a normal build opens the map first (scenes: {string.Join(", ", listed.Select(Path.GetFileNameWithoutExtension))})");
        Check(Object.FindFirstObjectByType<SliceNetwork>() && Object.FindFirstObjectByType<TrafficSpawner>(), "traffic and pedestrians are in the scene");
        Check(Object.FindFirstObjectByType<MapCredit>() && MapCredit.Text.Contains("OpenStreetMap"), $"map credit in the scene: \"{MapCredit.Text}\"");
        var jobs = Object.FindFirstObjectByType<JobBoard>();
        Check(jobs && jobs.player && jobs.beaconMaterial && jobs.routes.Count >= 2, $"delivery jobs in the scene ({(jobs ? jobs.routes.Count : 0)} routes)");
        var prayers = Object.FindFirstObjectByType<Prayers>();
        Check(Object.FindFirstObjectByType<GameClock>() && prayers && prayers.player && prayers.masjids.Count >= 10, $"game clock and prayer reminders in the scene ({(prayers ? prayers.masjids.Count : 0)} masjids)");
        return ok;
    }

    [Serializable] internal class RoadFile { public RoadJson[] roads; public ParkingJson[] parking; public float[] signals; }

    /// <summary>OSM traffic signal positions (Unity X, Z).</summary>
    internal static List<Vector3> LoadSignals()
    {
        string path = Path.Combine(ChunkFolder, "slice_roads.json");
        if (!File.Exists(path)) return new List<Vector3>();
        var s = JsonUtility.FromJson<RoadFile>(File.ReadAllText(path)).signals ?? Array.Empty<float>();
        return Enumerable.Range(0, s.Length / 2).Select(i => new Vector3(s[2 * i], 0, s[2 * i + 1])).ToList();
    }
    [Serializable] internal class ParkingJson { public string id, name; public float area, cx, cy, axisX, axisY; public float[] xy; }

    internal static ParkingJson[] LoadParking()
    {
        string path = Path.Combine(ChunkFolder, "slice_roads.json");
        if (!File.Exists(path)) return Array.Empty<ParkingJson>();
        return JsonUtility.FromJson<RoadFile>(File.ReadAllText(path)).parking ?? Array.Empty<ParkingJson>();
    }
    [Serializable] internal class RoadJson { public string id, name, highway; public bool oneway, sunk; public int lanes; public float[] xy; }

    static bool InsideBuilding(Vector3 p, float groundY)
    {
        var hits = Physics.OverlapBox(new Vector3(p.x, groundY + 1f, p.z), new Vector3(1.2f, 0.8f, 2.5f));
        return hits.Any(h => h.name.EndsWith("_Buildings"));
    }

    /// <summary>Height of the bare ground layer only (Chunk_*_Ground colliders).</summary>
    internal static float GroundLayerY(float x, float z)
    {
        float best = float.NaN;
        foreach (var hit in Physics.RaycastAll(new Vector3(x, 2000f, z), Vector3.down, 4000f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider.name.EndsWith("_Ground") && (float.IsNaN(best) || hit.point.y > best)) best = hit.point.y;
        return best;
    }

    internal static RoadJson[] LoadRoads()
    {
        string path = Path.Combine(ChunkFolder, "slice_roads.json");
        if (!File.Exists(path)) return Array.Empty<RoadJson>();
        return JsonUtility.FromJson<RoadFile>(File.ReadAllText(path)).roads ?? Array.Empty<RoadJson>();
    }

    internal static List<Vector3> Points(RoadJson r) => r.xy == null ? new List<Vector3>()
        : Enumerable.Range(0, r.xy.Length / 2).Select(i => new Vector3(r.xy[2 * i], 0, r.xy[2 * i + 1])).ToList();

    /// <summary>Spawn on the one-way Jinnah Avenue carriageway nearest Blue Area.</summary>
    static (Vector3 pos, Vector3 dir, string name) FindSpawn(StringBuilder log)
    {
        var fallback = (new Vector3(0, 0, 0), Vector3.forward, "slice centre (fallback)");
        var roads = LoadRoads();
        if (roads.Length == 0) { log.AppendLine("WARN  slice_roads.json missing, spawning at centre"); return fallback; }
        Vector3 target = new(-60f, 0f, -640f);   // Blue Area, from the OSM "Blue Area" polygon
        float best = float.MaxValue; (Vector3, Vector3, string) pick = fallback;
        foreach (var r in roads)
        {
            string name = r.name ?? "";
            if (!name.StartsWith("Jinnah Avenue") || !r.oneway || r.xy == null) continue;
            var pts = Points(r);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                if ((b - a).magnitude < 60f) continue;            // need a straight run for six cars
                Vector3 mid = (a + b) * 0.5f;
                float d = (mid - target).sqrMagnitude;
                if (d < best) { best = d; pick = (Vector3.Lerp(a, b, 0.75f), (b - a).normalized, name); }
            }
        }
        log.AppendLine($"INFO  spawn on {pick.Item3} at {pick.Item1:F0}, heading {Quaternion.LookRotation(pick.Item2).eulerAngles.y:F0} deg");
        return pick;
    }

    static bool SettleTest(List<CarController> cars, StringBuilder log)
    {
        bool ok = true;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        Physics.SyncTransforms();
        var start = cars.Select(c => (c.transform.position, c.transform.rotation)).ToList();
        foreach (var c in cars) c.Prepare();
        for (int i = 0; i < 200; i++)
        {
            foreach (var c in cars) { c.throttle = 0; c.brake = 1; c.steer = 0; c.Step(); }
            Physics.Simulate(0.02f);
        }
        for (int k = 0; k < cars.Count; k++)
        {
            var c = cars[k];
            float ground = SliceBenchmark.GroundY(c.transform.position.x, c.transform.position.z);
            float above = c.transform.position.y - ground;
            float up = Vector3.Dot(c.transform.up, Vector3.up);
            float moved = Vector3.Distance(Flat(c.transform.position), Flat(start[k].position));
            bool pass = !float.IsNaN(ground) && above > -0.3f && above < 1.0f && up > 0.95f && moved < 1.5f;
            log.AppendLine($"{(pass ? "PASS" : "FAIL")}  {c.displayName} settles on the road: {above:0.00} m above surface, upright {up:0.000}, slid {moved:0.00} m");
            ok &= pass;
            c.transform.SetPositionAndRotation(start[k].position, start[k].rotation);
            c.Body.linearVelocity = Vector3.zero;
            c.Body.angularVelocity = Vector3.zero;
            c.throttle = c.brake = c.steer = 0;
        }
        Physics.simulationMode = previous;
        return ok;
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

    static void Render(Camera camera, string path)
    {
        var rt = new RenderTexture(1600, 900, 24);
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }

    /// <summary>Makes the map the first scene of the build list, so a normal build opens it. Other scenes stay listed.</summary>
    internal static void PutFirstInBuildList()
    {
        var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        if (EditorBuildSettings.scenes.Length > 0 && EditorBuildSettings.scenes[0].path == ScenePath && EditorBuildSettings.scenes[0].enabled) return;
        EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();
    }

    /// <summary>Normal Windows build from the project's own build list: Builds/MargallaDrive/MargallaDrive.exe.</summary>
    [MenuItem("Margalla Drive/Build Game")]
    public static void BuildGame()
    {
        const string exe = "Builds/MargallaDrive/MargallaDrive.exe";
        // Rebuilding the scene leaves out the traffic and pedestrians, which their own step adds: never build without them.
        var map = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!Object.FindFirstObjectByType<SliceNetwork>()) { SliceTrafficBuilder.Ensure(); EditorSceneManager.SaveScene(map); }
        if (!Object.FindFirstObjectByType<JobBoard>()) { JobBuilder.Ensure(); EditorSceneManager.SaveScene(map); }
        if (!Object.FindFirstObjectByType<GameClock>()) { HalalBuilder.Ensure(); EditorSceneManager.SaveScene(map); }
        if (!Object.FindFirstObjectByType<StreetDetail>() || !Object.FindFirstObjectByType<MapHud>()) { DetailBuilder.Ensure(); EditorSceneManager.SaveScene(map); }
        Directory.CreateDirectory(Path.GetDirectoryName(exe));
        BuildReport report = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes.Where(s => s.enabled).ToArray(), exe,
                                                       BuildTarget.StandaloneWindows64, BuildOptions.StrictMode);
        bool ok = report.summary.result == BuildResult.Succeeded;
        Directory.CreateDirectory("Verification");
        File.WriteAllText("Verification/GameBuild.txt", $"{report.summary.result}  {report.summary.totalSize / 1048576f:0.0} MB  " +
            $"{report.summary.totalTime.TotalSeconds:0} s  errors {report.summary.totalErrors}  first scene {EditorBuildSettings.scenes.First(s => s.enabled).path}\n");
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    // ------------------------------------------------------------------ benchmark player
    [MenuItem("Margalla Drive/Map/Build Slice Benchmark Player")]
    public static void BuildBenchmarkPlayer()
    {
        if (!File.Exists(ScenePath)) BuildSceneAndTest();
        Directory.CreateDirectory(Path.GetDirectoryName(PlayerPath));
        // Scene list is given here, so EditorBuildSettings and PlayerSettings stay untouched.
        BuildReport report = BuildPipeline.BuildPlayer(new[] { ScenePath }, PlayerPath, BuildTarget.StandaloneWindows64, BuildOptions.StrictMode);
        bool ok = report.summary.result == BuildResult.Succeeded;
        Directory.CreateDirectory("Verification/Map");
        File.WriteAllText("Verification/Map/SliceBenchmarkBuild.txt",
            $"{report.summary.result}  {report.summary.totalSize / 1048576f:0.0} MB  {report.summary.totalTime.TotalSeconds:0} s  errors {report.summary.totalErrors}\n");
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }
}

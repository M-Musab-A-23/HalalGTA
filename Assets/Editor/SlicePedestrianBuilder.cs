using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Pedestrians for the Islamabad slice. The footway graph and the 40 walking people are built by
/// the scene's SliceNetwork (Assets/Scripts/Map/SliceNetwork.cs) when the scene loads; this test
/// builds them with all checks, runs a forced kerb test and a 120 s simulation together with the
/// AI traffic, then clears them again before the scene is saved.
/// Batch: Unity -batchmode -quit -projectPath . -executeMethod SlicePedestrianBuilder.BuildAndTest
/// </summary>
public static class SlicePedestrianBuilder
{
    const string PeopleFolder = "Assets/Art/People";
    const string ReportPath = "Verification/Map/PedestrianSliceTest.txt";

    [MenuItem("Margalla Drive/Map/Build Slice Pedestrians")]
    public static void BuildAndTest()
    {
        bool ok = PedestrianTests();
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    internal static bool PedestrianTests()
    {
        var scene = EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        var net = SliceTrafficBuilder.Ensure();
        Physics.SyncTransforms();
        var log = new StringBuilder();
        bool ok = true;
        void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

        Check(net.people.Length >= 4, $"people models found ({net.people.Length}: {string.Join(", ", net.people.Select(m => m.name))})");
        var built = net.Build(log, Check, true);
        if (net.people.Length > 0) ok &= CrossingGapTest(net.people[0], log);
        ok &= Simulate(built.walkers, log);

        net.Clear();                     // the game builds them again when the scene loads
        EditorSceneManager.SaveScene(scene);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        log.Insert(0, $"Islamabad slice pedestrian test - {(ok ? "PASS" : "FAIL")}\n");
        File.WriteAllText(ReportPath, log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    /// <summary>Diagnostics: transforms and bounds of each imported person (Verification/Map/PeopleImport.txt).</summary>
    public static void DumpModels()
    {
        var sb = new StringBuilder();
        foreach (var m in ConfigurePeople())
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(m);
            sb.AppendLine(m.name);
            foreach (var t in go.GetComponentsInChildren<Transform>())
            {
                var r = t.GetComponent<Renderer>();
                sb.AppendLine($"  {t.name,-14} localPos {t.localPosition:F2} localRot {t.localEulerAngles:F0} worldPos {t.position:F2}" +
                              (r ? $" bounds {r.bounds.center:F2} size {r.bounds.size:F2}" : ""));
            }
            Object.DestroyImmediate(go);
        }
        File.WriteAllText("Verification/Map/PeopleImport.txt", sb.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    /// <summary>People FBX importers: axis conversion baked, no animation/colliders/cameras/lights.</summary>
    internal static List<GameObject> ConfigurePeople()
    {
        var list = new List<GameObject>();
        foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { PeopleFolder }).Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx")).OrderBy(p => p))
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            if (!imp.bakeAxisConversion || imp.importAnimation || imp.addCollider || imp.importCameras || imp.importLights)
            {
                imp.bakeAxisConversion = true;
                imp.importAnimation = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.addCollider = false;
                imp.importCameras = false;
                imp.importLights = false;
                imp.SaveAndReimport();
            }
            list.Add(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        }
        return list;
    }

    static void Link(WalkNode a, WalkNode b, bool crossing) => SliceFootways.Link(a, b, crossing);
    static bool OnRoad(Vector3 p) => SliceGeo.OnRoad(p);

    /// <summary>
    /// Forced case for the kerb decision (the open-world run rarely makes anyone wait): a person at
    /// the start of a crossing must wait while a moving car is beside it, and go once it has gone.
    /// Built far below the map so nothing else interferes.
    /// </summary>
    static bool CrossingGapTest(GameObject model, StringBuilder log)
    {
        var tmp = new GameObject("tmp crossing test");
        Vector3 o = new(0f, -500f, 0f);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "tmp_Ground";
        floor.transform.SetParent(tmp.transform);
        floor.transform.position = o + Vector3.down * 0.5f;
        floor.transform.localScale = new Vector3(60f, 1f, 60f);
        WalkNode Node(Vector3 p) { var g = new GameObject("n"); g.transform.SetParent(tmp.transform); g.transform.position = p; return g.AddComponent<WalkNode>(); }
        var a = Node(o);
        var b = Node(o + new Vector3(0f, 0f, 10f));
        Link(a, b, true);
        var person = new GameObject("tmp person");
        person.transform.SetParent(tmp.transform);
        person.transform.position = o;
        PrefabUtility.InstantiatePrefab(model, person.transform);
        person.AddComponent<Rigidbody>();
        var w = person.AddComponent<PedestrianWalker>();
        w.target = a;
        w.seed = 7;
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        car.name = "tmp car";
        car.transform.SetParent(tmp.transform);
        car.transform.position = o + new Vector3(8f, 0.8f, 5f);
        var rb = car.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = new Vector3(-10f, 0f, 0f);          // 36 km/h towards the crossing
        Physics.SyncTransforms();
        w.Init();
        w.Step(0.02f);
        bool waitedForCar = w.Waiting && (person.transform.position - o).magnitude < 0.1f;
        Object.DestroyImmediate(car);
        Physics.SyncTransforms();
        for (int i = 0; i < 25; i++) w.Step(0.02f);
        bool wentAfter = !w.Waiting && w.OnCrossing && (person.transform.position - o).magnitude > 0.3f;
        Object.DestroyImmediate(tmp);
        bool ok = waitedForCar && wentAfter;
        log.AppendLine($"{(ok ? "PASS" : "FAIL")}  kerb decision: waits while a car is moving beside the crossing ({waitedForCar}), " +
                       $"crosses once it has gone ({wentAfter})");
        return ok;
    }

    // ------------------------------------------------------------------ simulation
    static bool Simulate(List<PedestrianWalker> walkers, StringBuilder log)
    {
        bool ok = true;
        void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

        var spawner = Object.FindFirstObjectByType<TrafficSpawner>();
        var lights = Object.FindObjectsByType<TrafficLight>(FindObjectsSortMode.None);
        var start = walkers.Select(w => (w.transform.position, w.transform.rotation, w.target)).ToList();
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        var agents = new List<TrafficAgent>();
        if (spawner) { spawner.spawned.Clear(); spawner.Spawn(); agents = spawner.spawned.ToList(); }
        var cars = agents.Select(a => a.GetComponent<CarController>()).ToList();
        foreach (var c in Object.FindObjectsByType<CarController>(FindObjectsSortMode.None)) c.Prepare();
        foreach (var w in walkers) w.Init();

        const float dt = 0.02f, seconds = 120f;
        int steps = Mathf.RoundToInt(seconds / dt);
        int samples = 0, onRoadOffCrossing = 0, insideBuilding = 0, hits = 0, waitingSamples = 0, crossingsUsed = 0;
        var watch = walkers.Select(w => (w.transform.position, 0f)).ToArray();
        int stuck = 0;
        var hitNotes = new List<string>();
        var wasOnCrossing = new bool[walkers.Count];
        for (int s = 0; s < steps; s++)
        {
            foreach (var l in lights) l.Tick(s * dt);
            for (int i = 0; i < agents.Count; i++) { agents[i].Drive(); cars[i].Step(); }
            if (spawner) spawner.Recycle(dt);
            foreach (var w in walkers) w.Step(dt);
            Physics.Simulate(dt);
            if (s % 50 != 49) continue;                          // once per simulated second
            for (int i = 0; i < walkers.Count; i++)
            {
                var w = walkers[i];
                var p = w.transform.position;
                samples++;
                if (w.Waiting) waitingSamples++;
                if (w.OnCrossing && !wasOnCrossing[i]) crossingsUsed++;
                wasOnCrossing[i] = w.OnCrossing;
                if (!w.OnCrossing && !w.Waiting && OnRoad(p)) onRoadOffCrossing++;
                var wall = Physics.OverlapSphere(p + Vector3.up, 0.2f).FirstOrDefault(h => h.name.EndsWith("_Buildings"));
                if (wall && ++insideBuilding <= 3)
                    hitNotes.Add($"in {wall.name} at {p.x:0.0},{p.z:0.0} y {p.y:0.0}, {(w.OnCrossing ? "on a crossing" : "on the footway")}, going to {(w.target ? w.target.transform.position.ToString("F0") : "-")}");
                foreach (var c in cars)
                    // near the centre (cars), or right beside any part of the body (a bus is 10 m long)
                    if (c && c.SpeedKmh > 8f && ((c.transform.position - p).magnitude < 2.0f ||
                        (c.GetComponent<BoxCollider>().ClosestPoint(p + Vector3.up) - (p + Vector3.up)).magnitude < 0.5f))
                    {
                        hits++;
                        var local = c.transform.InverseTransformPoint(p);
                        if (hitNotes.Count < 8)
                            hitNotes.Add($"{p.x:0},{p.z:0}: car {c.displayName} {c.SpeedKmh:0} km/h, person {(w.OnCrossing ? "on a crossing" : w.Waiting ? "waiting" : "on the footway")}" +
                                         $"{(SliceGeo.OnRoad(p) ? " (on tarmac)" : "")}, {(c.transform.position - p).magnitude:0.0} m away, " +
                                         $"{(local.z >= 0 ? "ahead of" : "behind")} the car's centre, {Mathf.Abs(local.x):0.0} m to the side, " +
                                         $"car target '{(c.GetComponent<TrafficAgent>() && c.GetComponent<TrafficAgent>().target ? c.GetComponent<TrafficAgent>().target.name : "-")}'");
                    }
                // stuck: not waiting, yet within 2 m of the same spot for 30 s
                var (anchor, t) = watch[i];
                if (w.Waiting || (p - anchor).magnitude > 2f) { anchor = p; t = 0f; } else t += 1f;
                if (t >= 30f) { stuck++; t = 0f; }
                watch[i] = (anchor, t);
            }
        }
        float avg = walkers.Average(w => w.Walked) / seconds;
        float offPct = 100f * onRoadOffCrossing / Mathf.Max(1, samples);
        log.AppendLine($"INFO  {seconds:0} s with {walkers.Count} pedestrians and {agents.Count} AI cars: walking average {avg:0.00} m/s, " +
                       $"{crossingsUsed} crossings made, {100f * waitingSamples / Mathf.Max(1, samples):0} % of the time waiting at a kerb");
        Check(avg > 0.6f, $"pedestrians keep walking: average {avg:0.00} m/s (need > 0.6)");
        Check(crossingsUsed > 0, $"pedestrians do cross roads ({crossingsUsed} crossings)");
        Check(offPct < 5f, $"pedestrians stay off the carriageway except when crossing: {offPct:0.0} % of samples (need < 5 %)");
        Check(insideBuilding == 0, $"no pedestrian inside a building ({insideBuilding} samples)");
        Check(hits == 0, $"no car passes within 2 m of a pedestrian above 8 km/h ({hits})");
        foreach (var n in hitNotes) log.AppendLine($"INFO    near miss: {n}");
        Check(stuck <= walkers.Count / 10, $"few pedestrians stuck: {stuck} (allow {walkers.Count / 10})");
        // The visible body stays with its collider (a wrong axis once threw it 2 m ahead at every step).
        float adrift = 0f;
        foreach (var w in walkers)
        {
            for (int k = 0; k < 40; k++)
            {
                w.Step(dt);
                var hipsAt = w.GetComponentsInChildren<Transform>().First(t => t.name.StartsWith("Hips")).position - w.transform.position;
                hipsAt.y = 0f;
                adrift = Mathf.Max(adrift, hipsAt.magnitude);
            }
        }
        Check(adrift < 0.1f, $"every body stays with its walker (at most {adrift * 100f:0} cm apart)");
        // Standing up: the top of every person must be at least 1.2 m above their feet.
        int lying = walkers.Count(w =>
        {
            var rs = w.GetComponentsInChildren<Renderer>();
            return rs.Length == 0 || rs.Max(r => r.bounds.max.y) - w.transform.position.y < 1.2f;
        });
        Check(lying == 0, $"every pedestrian is upright ({lying} not)");
        if (cars.Count > 0)
        {
            float carKmh = cars.Average(c => c ? c.SpeedKmh : 0f);
            log.AppendLine($"INFO  cars at the end: average {carKmh:0} km/h");
        }

        // Close-up render of people walking, for a look at the animation and facing.
        var cam = new GameObject("tmp ped cam").AddComponent<Camera>();
        var subject = walkers.OrderBy(w => w.Waiting ? 1 : 0).First();
        var f = subject.transform.forward;
        cam.transform.position = subject.transform.position + f * 4.5f + Vector3.Cross(Vector3.up, f) * 2.2f + Vector3.up * 1.6f;
        cam.transform.LookAt(subject.transform.position + Vector3.up * 0.9f);
        cam.fieldOfView = 45f;
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        File.WriteAllBytes("Verification/Map/Unity_Pedestrians.png", tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(cam.gameObject);

        foreach (var a in agents) if (a) Object.DestroyImmediate(a.gameObject);
        if (spawner) spawner.spawned.Clear();
        for (int i = 0; i < walkers.Count; i++)
        {
            walkers[i].transform.SetPositionAndRotation(start[i].position, start[i].rotation);
            walkers[i].target = start[i].target;
        }
        Physics.simulationMode = previous;
        return ok;
    }
}

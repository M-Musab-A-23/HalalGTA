using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// AI traffic for the Islamabad slice. Sets up the scene's "Traffic" object (TrafficSpawner +
/// SliceNetwork, which builds the lane graph, signals, footways and pedestrians from OSM when the
/// scene loads), then builds the network here with all structural checks, runs a 180 s physics
/// simulation and checks that the traffic flows: no flips, nobody falling through the world, cars
/// stay on the road, no collisions, signals obeyed, few stuck cars. The built network is cleared
/// again before the scene is saved, so the scene file stays small.
/// Batch: Unity -batchmode -quit -projectPath . -executeMethod SliceTrafficBuilder.BuildAndTest
/// </summary>
public static class SliceTrafficBuilder
{
    const string ReportPath = "Verification/Map/TrafficSliceTest.txt";
    const string RoadsJsonPath = IslamabadSliceBuilder.ChunkFolder + "/slice_roads.json";

    [MenuItem("Margalla Drive/Map/Build Slice Traffic")]
    public static void BuildAndTest()
    {
        bool ok = TrafficTests();
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    /// <summary>
    /// Every end-to-end check in dependency order: slice scene + vehicle drive test (phase 3),
    /// slice traffic (phase 4), pedestrians, then the signalled traffic loop on the test track.
    /// Writes Verification/AllTests.txt. Batch: -executeMethod SliceTrafficBuilder.RunAllTests
    /// </summary>
    [MenuItem("Margalla Drive/Run All Tests")]
    public static void RunAllTests()
    {
        var summary = new StringBuilder();
        bool p3 = IslamabadSliceBuilder.Phase3Tests();
        summary.AppendLine($"{(p3 ? "PASS" : "FAIL")}  phase 3: slice scene + vehicle drive test  (Verification/Map/SliceBuildTest.txt, Verification/Unity/VehicleDriveTest.txt)");
        bool p4 = TrafficTests();
        summary.AppendLine($"{(p4 ? "PASS" : "FAIL")}  phase 4: slice traffic  ({ReportPath})");
        bool corners = SliceCornerTest.CornerTests();
        summary.AppendLine($"{(corners ? "PASS" : "FAIL")}  tight corners: Gali 102, Gali 103, Street 61  (Verification/Map/CornerTest.txt)");
        bool peds = SlicePedestrianBuilder.PedestrianTests();
        summary.AppendLine($"{(peds ? "PASS" : "FAIL")}  phase 4b: pedestrians with traffic  (Verification/Map/PedestrianSliceTest.txt)");
        bool Player(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  player: {what}  (Verification/Player/{file})");
            return pass;
        }
        bool onFoot = Player("walking and running", "MoveTest.txt", PlayerTests.MoveTests);
        onFoot &= Player("camera", "CameraTest.txt", PlayerTests.CameraTests);
        onFoot &= Player("in and out of vehicles", "VehicleTest.txt", PlayerTests.VehicleTests);
        onFoot &= Player("whose vehicle", "PermissionTest.txt", PlayerTests.PermissionTests);
        onFoot &= Player("among traffic and people", "StreetTest.txt", PlayerTests.StreetTests);
        bool Jobs(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  delivery: {what}  ({JobTests.Folder}/{file})");
            return pass;
        }
        bool jobs = Jobs("pickup and drop-off places", "PlaceTest.txt", JobTests.PlaceTests);
        jobs &= Jobs("offer, delivery, lateness, timing out", "LoopTest.txt", JobTests.LoopTests);
        jobs &= Jobs("trust: deliveries, people and cars hit, knocks, red lights", "TrustTest.txt", JobTests.TrustTests);
        jobs &= Jobs("earnings: fare, wallet, summary", "EarningsTest.txt", JobTests.EarningsTests);
        jobs &= Jobs("saving: round trip, missing, corrupt, test path", "SaveTest.txt", JobTests.SaveTests);
        jobs &= Jobs("every route driven among traffic within the time allowed", "DriveTest.txt", JobTests.DriveTests);
        bool Halal(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  halal: {what}  ({HalalTests.Folder}/{file})");
            return pass;
        }
        bool halal = Halal("prayer times, reminders, praying, game clock", "PrayerTest.txt", HalalTests.PrayerTests);
        halal &= Halal("zakat and sadaqah, save with clock and record", "GivingTest.txt", HalalTests.GivingTests);
        halal &= Halal("missions: ambulance, rescue, community work, step by step", "MissionTest.txt", HalalTests.MissionTests);
        halal &= Halal("both ambulance runs driven gently among traffic in time", "AmbulanceDriveTest.txt", HalalTests.AmbulanceDriveTests);
        halal &= Halal("the test driver waits at a red light and goes on green", "SignalHoldTest.txt", HalalTests.SignalHoldTests);
        halal &= Halal("title and pause menus, settings and their file, new game", "MenuTest.txt", HalalTests.MenuTests);
        halal &= Halal("keys: names, changing them, clashes, kept in the settings", "KeyTest.txt", HalalTests.KeyTests);
        halal &= Halal("screen text: every page and text size, messages, hints, lamps, beacons", "ScreenTest.txt", HalalTests.ScreenTests);
        halal &= Halal("the figure in prayer: standing, bowing, prostrating, sitting", "PrayerFigureTest.txt", HalalTests.PrayerFigureTests);
        bool Detail(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  detail: {what}  ({DetailTests.Folder}/{file})");
            return pass;
        }
        bool detail = Detail("buildings: windows, colours, roofs, tanks, sunshades", "BuildingTest.txt", DetailTests.BuildingTests);
        detail &= Detail("streets: paint, trees, lamps clear of roads and footways", "StreetTest.txt", DetailTests.StreetTests);
        detail &= Detail("people and vehicles: detail levels, joints, paint, drivers", "PeopleVehicleTest.txt", DetailTests.PeopleVehicleTests);
        detail &= Detail("map: picture, minimap, route along the lanes", "MapTest.txt", DetailTests.MapTests);
        bool Living(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  living city: {what}  ({LivingCityTests.Folder}/{file})");
            return pass;
        }
        detail &= Living("day and night: the sun with the prayer times, night lighting", "DayNightTest.txt", LivingCityTests.DayNightTests);
        detail &= Living("siren: traffic ahead keeps left and slows", "SirenTest.txt", LivingCityTests.SirenTests);
        detail &= Living("traffic gives way to the player before turning across them", "GiveWayTest.txt", LivingCityTests.GiveWayTests);
        bool Vehicle(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  vehicles: {what}  ({VehicleLookTests.Folder}/{file})");
            return pass;
        }
        detail &= Vehicle("indicators: left, right, hazard and off on every model", "IndicatorTest.txt", VehicleLookTests.IndicatorTests);
        detail &= Vehicle("number plates: one of its own for every vehicle", "PlateTest.txt", VehicleLookTests.PlateTests);
        detail &= Vehicle("the ambulance: markings, roof lights, stretcher", "AmbulanceLookTest.txt", VehicleLookTests.AmbulanceTests);
        detail &= Vehicle("headlights light the road at night", "HeadlightTest.txt", VehicleLookTests.HeadlightTests);
        detail &= Vehicle("cameras never look through the poles of traffic lights", "PoleTest.txt", VehicleLookTests.PoleTests);
        bool World(string what, string file, System.Func<bool> test)
        {
            bool pass = test();
            summary.AppendLine($"{(pass ? "PASS" : "FAIL")}  world: {what}  ({WorldTests.Folder}/{file})");
            return pass;
        }
        detail &= World("ten neighbourhood masjids: footprints, gates, worshippers", "MasjidTest.txt", WorldTests.MasjidTests);
        detail &= World("the Margalla Hills by day, at dusk and at night", "HillTest.txt", WorldTests.HillTests);
        detail &= World("shop signs with names that can be read", "SignTest.txt", WorldTests.SignTests);
        detail &= World("sounds: engine, tyres, city, volumes", "SoundTest.txt", WorldTests.SoundTests);
        detail &= World("busy streets near the player, parked cars", "StreetLifeTest.txt", WorldTests.StreetLifeTests);
        TrafficTestBuilder.Build();
        string loop = File.Exists("Verification/Unity/TrafficLoopTest.txt") ? File.ReadAllText("Verification/Unity/TrafficLoopTest.txt") : "";
        bool loopOk = loop.Length > 0 && !loop.Contains("FAIL");
        summary.AppendLine($"{(loopOk ? "PASS" : "FAIL")}  traffic loop with signals  (Verification/Unity/TrafficLoopTest.txt)");
        bool ok = p3 && p4 && corners && peds && onFoot && jobs && halal && detail && loopOk;
        summary.Insert(0, $"All tests - {(ok ? "PASS" : "FAIL")}  ({System.DateTime.Now:yyyy-MM-dd HH:mm})\n");
        File.WriteAllText("Verification/AllTests.txt", summary.ToString());
        Debug.Log(summary.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    /// <summary>
    /// The scene's "Traffic" object: TrafficSpawner (car mix, recycling) and SliceNetwork (data,
    /// signal materials, people models). Created if missing, settings refreshed every time.
    /// Old saved graph objects from before the network was built at load time are removed.
    /// </summary>
    internal static SliceNetwork Ensure()
    {
        foreach (var n in new[] { "Lane graph", "Traffic signals", "Footways", "Pedestrians" })
        {
            var old = GameObject.Find(n);
            if (old && !old.transform.parent) Object.DestroyImmediate(old);
        }
        // (Unity's "fake null" defeats ??, so test components explicitly.)
        var traffic = GameObject.Find("Traffic");
        if (!traffic) traffic = new GameObject("Traffic");
        var spawner = traffic.GetComponent<TrafficSpawner>();
        if (!spawner) spawner = traffic.AddComponent<TrafficSpawner>();
        // Spawner: common small cars most often, as on Islamabad roads.
        var weights = new Dictionary<string, float>
            { ["Mehrbaan800"] = 3f, ["Sitara660"] = 3f, ["Shaheen16"] = 2.5f, ["Rawal18"] = 1.5f, ["Kohistan"] = 1.5f, ["Pothohar"] = 1f, ["Dhoke"] = 1.5f, ["Sawari"] = 1.5f, ["Shahbaz70"] = 3f, ["MargallaMetro"] = 1f };
        spawner.models.Clear();
        foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" }))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
            spawner.models.Add(new TrafficSpawner.Entry { prefab = prefab, weight = weights.TryGetValue(prefab.name, out var w) ? w : 1f,
                                                          mainRoadsOnly = prefab.name == "MargallaMetro" });
        }
        spawner.count = 40;
        spawner.minSpacing = 25f;
        spawner.seed = 1947;
        spawner.recycle = true;
        spawner.stuckSeconds = 12f;
        spawner.boundsHalfSize = 0f;     // the covered area comes from the road data
        var player = Object.FindObjectsByType<CarController>(FindObjectsSortMode.None)
            .FirstOrDefault(c => !c.GetComponent<TrafficAgent>());
        var follow = Object.FindFirstObjectByType<CarCameraFollow>();
        var onFoot = Object.FindFirstObjectByType<PlayerCharacter>();
        spawner.avoid = onFoot ? onFoot.transform : follow && follow.target ? follow.target : player ? player.transform : null;
        spawner.avoidRadius = 60f;

        var net = traffic.GetComponent<SliceNetwork>();
        if (!net) net = traffic.AddComponent<SliceNetwork>();
        net.roadsJson = AssetDatabase.LoadAssetAtPath<TextAsset>(RoadsJsonPath);
        net.signalMaterials = SignalMaterials();
        net.people = SlicePedestrianBuilder.ConfigurePeople().ToArray();
        net.pedestrianCount = 60;
        net.spawner = spawner;
        net.buildOnAwake = true;
        StreetLifeBuilder.Ensure(net);
        return net;
    }

    static bool TrafficTests()
    {
        var scene = EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        var net = Ensure();
        Physics.SyncTransforms();

        var log = new StringBuilder();
        bool ok = true;
        void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }
        Check(net.roadsJson, $"road data found ({RoadsJsonPath})");

        var built = net.Build(log, Check, false);
        ok &= Simulate(net.spawner, built.lights, log);
        foreach (var prefab in net.spawner.models.Where(m => m.prefab).Select(m => m.prefab).Take(1)
                     .Concat(net.spawner.models.Where(m => m.prefab && m.mainRoadsOnly).Select(m => m.prefab)))
            ok &= ForcedSignalTest(prefab, built, log);

        net.Clear();                     // the game builds it again when the scene loads
        EditorSceneManager.SaveScene(scene);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        log.Insert(0, $"Islamabad slice traffic test - {(ok ? "PASS" : "FAIL")}\n");
        File.WriteAllText(ReportPath, log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    static Material[] SignalMaterials()
    {
        Material Mat(string name, Color c)
        {
            string path = $"{IslamabadSliceBuilder.MaterialFolder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.color = c;
            EditorUtility.SetDirty(m);
            return m;
        }
        var mats = new[]
        {
            Mat("Signal pole", new Color(0.18f, 0.19f, 0.2f)),
            Mat("Signal lamp red", new Color(0.35f, 0.02f, 0.02f)),
            Mat("Signal lamp amber", new Color(0.35f, 0.19f, 0f)),
            Mat("Signal lamp green", new Color(0.02f, 0.3f, 0.06f)),
        };
        AssetDatabase.SaveAssets();
        return mats;
    }

    static Vector3 Flat(Vector3 v) => SliceGeo.Flat(v);

    // ------------------------------------------------------------------ simulation test
    static bool Simulate(TrafficSpawner spawner, List<TrafficLight> lights, StringBuilder log)
    {
        bool ok = true;
        void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        spawner.spawned.Clear();
        spawner.Spawn();
        var agents = spawner.spawned.ToList();
        var cars = agents.Select(a => a.GetComponent<CarController>()).ToList();
        foreach (var c in cars) c.Prepare();
        foreach (var c in Object.FindObjectsByType<CarController>(FindObjectsSortMode.None)) if (!cars.Contains(c)) c.Prepare();
        Check(agents.Count == spawner.count, $"spawned {agents.Count}/{spawner.count} AI cars");
        var mix = agents.GroupBy(a => a.GetComponent<CarController>().displayName).OrderByDescending(g => g.Count());
        log.AppendLine($"INFO  traffic mix: {string.Join(", ", mix.Select(g => $"{g.Key} x{g.Count()}"))} " +
                       $"(models available: {string.Join(", ", spawner.models.Select(m => $"{(m.prefab ? m.prefab.name : "null")}={m.weight}"))})");
        Check(spawner.models.All(m => !m.prefab || agents.Any(a => a.name.StartsWith(m.prefab.name))),
              "every vehicle model appears in the traffic");

        // 3 minutes: rarer problems (a car stuck about once a minute) do not show in a short run.
        const float dt = 0.02f, seconds = 180f;
        var stuckWatch = new Dictionary<int, (Vector3 anchor, float t)>();
        var stuckNotes = new List<string>();
        var stillSince = agents.Select(a => (a.transform.position, 0f)).ToArray();
        int longStops = 0;
        var lastPos = agents.Select(a => a.transform.position).ToList();
        var dist = new float[agents.Count];
        int samples = 0, busSamples = 0, busOffMain = 0, offRoad = 0, flips = 0, fellThrough = 0, overlaps = 0;
        var offRoadCells = new Dictionary<string, int>();
        int offLaneFar = 0, offLaneNear = 0;
        float lateralSum = 0f;
        var preds = new Dictionary<LaneNode, List<LaneNode>>();
        foreach (var n in Object.FindObjectsByType<LaneNode>(FindObjectsSortMode.None))
            foreach (var m in n.next)
                if (m) { if (!preds.TryGetValue(m, out var l)) preds[m] = l = new List<LaneNode>(); l.Add(n); }
        var overlapPairs = new HashSet<(int, int)>();
        int steps = Mathf.RoundToInt(seconds / dt);
        var trail = agents.Select(_ => new Queue<string>()).ToArray();       // last 4 s, printed if a car rolls
        var lastTarget = agents.Select(a => a.target).ToArray();
        int redRuns = 0, redWaits = 0;
        for (int s = 0; s < steps; s++)
        {
            float simTime = s * dt;
            foreach (var l in lights) l.Tick(simTime);
            for (int i = 0; i < agents.Count; i++)
            {
                agents[i].Drive();
                cars[i].Step();
                // Passing a stop line: the target moved on from a signalled node. On red above walking
                // pace is a violation (same rule as the signalled loop test).
                var old = lastTarget[i];
                if (old && agents[i].target != old && old.signal && old.signal.Current == TrafficLight.Phase.Red
                    && cars[i].SpeedKmh > 8f && (agents[i].transform.position - old.transform.position).magnitude < 15f)
                    redRuns++;
                if (agents[i].target && agents[i].target.MustStop && cars[i].SpeedKmh < 1f) redWaits++;
                lastTarget[i] = agents[i].target;

                // Mirror the spawner's stuck rule to record WHY a car got stuck, just before it is recycled.
                var at = agents[i].transform.position;
                var (anchor, st) = stuckWatch.TryGetValue(i, out var w) ? w : (at, 0f);
                if (agents[i].DesiredSpeedKmh <= 5f || (at - anchor).sqrMagnitude > 25f) { anchor = at; st = 0f; } else st += dt;
                if (st >= spawner.stuckSeconds - dt && st < spawner.stuckSeconds && stuckNotes.Count < 12)
                {
                    var tr = agents[i].transform;
                    string ahead = Physics.SphereCast(tr.position + Vector3.up + tr.forward * 1.5f, 0.7f, tr.forward, out var hit, 25f)
                        ? $"{hit.collider.name} at {hit.distance:0.0} m{(hit.rigidbody ? " (vehicle)" : "")}" : "nothing";
                    Vector3 toT = agents[i].target ? agents[i].target.transform.position - at : Vector3.zero;
                    stuckNotes.Add($"{cars[i].displayName} {at.x:0},{at.z:0} y {at.y:0.0} (ground {IslamabadSliceBuilder.GroundLayerY(at.x, at.z):0.0}) on '{(agents[i].target ? agents[i].target.name : "-")}' " +
                                   $"{cars[i].SpeedKmh:0.0} km/h (wants {agents[i].DesiredSpeedKmh:0}), target {toT.magnitude:0} m away " +
                                   $"at {Vector3.SignedAngle(tr.forward, Flat(toT), Vector3.up):0} deg, upright {Vector3.Dot(tr.up, Vector3.up):0.00}, ahead: {ahead}");
                }
                stuckWatch[i] = (anchor, st);
            }
            spawner.Recycle(dt);
            Physics.Simulate(dt);

            for (int i = 0; i < agents.Count; i++)
            {
                var p = agents[i].transform.position;
                float d = Vector3.Distance(p, lastPos[i]);
                if (d < 20f) dist[i] += d;              // ignore recycling jumps
                lastPos[i] = p;
            }
            if (s % 25 == 0)
                for (int i = 0; i < agents.Count; i++)
                {
                    var q = agents[i].transform;
                    trail[i].Enqueue($"({q.position.x:0.0},{q.position.z:0.0} y{q.position.y:0.0} {cars[i].SpeedKmh:0}km/h st{cars[i].steer:0.0} up{q.up.y:0.00})");
                    if (trail[i].Count > 8) trail[i].Dequeue();
                }
            if (s % 50 != 49) continue;                  // checks once per simulated second
            for (int i = 0; i < agents.Count; i++)
            {
                var t = agents[i].transform;
                if (Vector3.Dot(t.up, Vector3.up) < 0.5f && ++flips <= 5)
                    stuckNotes.Add($"ROLLED {cars[i].displayName} at {t.position.x:0},{t.position.z:0} y {t.position.y:0.0}, {cars[i].SpeedKmh:0} km/h, target '{(agents[i].target ? agents[i].target.name : "-")}'; {string.Join(" ", trail[i])}");
                float ground = IslamabadSliceBuilder.GroundLayerY(t.position.x, t.position.z);
                if (!float.IsNaN(ground) && t.position.y < ground - 1f) fellThrough++;
                samples++;
                // Standing for a minute in one place, whatever the reason (the stuck rule skips cars that want to wait).
                var (stood, stoodFor) = stillSince[i];
                stillSince[i] = (t.position - stood).sqrMagnitude > 25f ? (t.position, 0f) : (stood, stoodFor + 1f);
                if (stillSince[i].Item2 == 60f)
                {
                    longStops++;
                    string near = string.Join("; ", Physics.OverlapSphere(t.position, 9f).Where(h => h.attachedRigidbody && h.attachedRigidbody != cars[i].Body)
                        .Select(h => h.attachedRigidbody).Distinct().Select(b => $"{b.name} at {t.InverseTransformPoint(b.position).ToString("F1")}{(b.isKinematic ? " kinematic" : "")}"));
                    stuckNotes.Add($"STANDING 60 s: {cars[i].displayName} at {t.position.x:0.0},{t.position.z:0.0} heading {t.eulerAngles.y:0}, wants {agents[i].DesiredSpeedKmh:0} km/h, backing {agents[i].BackingOut}, must stop {agents[i].target && agents[i].target.MustStop}, " +
                                   $"target '{(agents[i].target ? agents[i].target.name : "-")}' {(agents[i].target ? (agents[i].target.transform.position - t.position).magnitude : 0f):0} m; near: {near}");
                }
                if (agents[i].mainRoadsOnly) { busSamples++; if (agents[i].target && !agents[i].target.mainRoad) busOffMain++; }
                if (!SliceGeo.OnRoad(t.position))
                {
                    offRoad++;
                    var tgt = agents[i].target;
                    string road = tgt ? tgt.name : "no target";
                    string cell = $"{Mathf.Round(t.position.x / 50) * 50},{Mathf.Round(t.position.z / 50) * 50} [{road}]";
                    offRoadCells[cell] = offRoadCells.TryGetValue(cell, out var c) ? c + 1 : 1;
                    // How far is the car from the lane it follows? Far = steering problem, near = lane problem.
                    if (tgt && preds.TryGetValue(tgt, out var ps))
                    {
                        float lat = ps.Min(pn => DistToSegment(Flat(t.position), Flat(pn.transform.position), Flat(tgt.transform.position)));
                        if (lat > 3f) offLaneFar++; else offLaneNear++;
                        lateralSum += lat;
                    }
                }
                for (int j = i + 1; j < agents.Count; j++)
                    if ((agents[j].transform.position - t.position).sqrMagnitude < 2.5f * 2.5f && overlapPairs.Add((i, j))) overlaps++;
            }
        }
        float avgKmh = dist.Average() / seconds * 3.6f;
        float offPct = samples > 0 ? 100f * offRoad / samples : 100f;
        log.AppendLine($"INFO  {seconds:0} s simulated with {agents.Count} AI cars: fleet average {avgKmh:0.0} km/h, " +
                       $"slowest car {dist.Min() / seconds * 3.6f:0.0} km/h; recycled: {spawner.LeftMapCount} drove out of the map, " +
                       $"{spawner.StuckCount} stuck, {spawner.DeadEndCount} ran out of lane");
        Check(flips == 0, $"no car rolls over ({flips} samples upside down)");
        Check(fellThrough == 0, $"no car falls through the ground ({fellThrough})");
        Check(avgKmh > 15f, $"traffic flows: fleet average {avgKmh:0.0} km/h (need > 15)");
        Check(offPct < 5f, $"cars stay on the road: {offPct:0.0} % of samples off the road surface (need < 5 %)");
        if (offRoad > 0)
            log.AppendLine($"INFO    of those, {offLaneFar} were more than 3 m from their lane (steering) and {offLaneNear} within 3 m " +
                           $"(lane at the road edge); mean distance from lane {lateralSum / Mathf.Max(1, offLaneFar + offLaneNear):0.0} m");
        foreach (var kv in offRoadCells.OrderByDescending(k => k.Value).Take(6))
            log.AppendLine($"INFO    off-road hotspot {kv.Key}: {kv.Value} samples");
        if (spawner.models.Any(m => m.mainRoadsOnly))
            Check(busSamples > 0 && busOffMain == 0, $"buses keep to main roads: {busOffMain} of {busSamples} samples off them");
        Check(overlaps <= 2, $"cars do not drive into each other: {overlaps} pairs closer than 2.5 m (allow 2)");
        // Whether a car meets a red light in the open run is chance; stopping is proven by the forced test.
        if (lights.Count > 0)
            Check(redRuns == 0, $"signals obeyed: {redRuns} stop lines passed on red above 8 km/h " +
                                $"({redWaits / 50f:0} car-seconds spent waiting at red in this run)");
        int allow = Mathf.CeilToInt(agents.Count / 8f * seconds / 60f);
        Check(spawner.StuckCount + spawner.DeadEndCount <= allow,
              $"few cars get stuck or run out of lane: {spawner.StuckCount} stuck + {spawner.DeadEndCount} out of lane in {seconds:0} s (allow {allow})");
        Check(longStops == 0, $"no car stands in one place for a minute ({longStops})");
        foreach (var n in stuckNotes) log.AppendLine($"INFO    stuck: {n}");

        foreach (var a in agents) if (a) Object.DestroyImmediate(a.gameObject);
        spawner.spawned.Clear();
        Physics.simulationMode = previous;
        return ok;
    }

    /// <summary>
    /// Forced case for the signals (in the open run whether a car meets a red light is chance):
    /// one car 40 m before a signalled stop line with the light held red must come to rest before
    /// the line; once the light turns green it must drive on past it.
    /// </summary>
    static bool ForcedSignalTest(GameObject prefab, SliceNetwork.Result built, StringBuilder log)
    {
        var lane = built.lanes.FirstOrDefault(l => l.nodes.Count >= 3 && l.nodes[^1].signal && SliceGeo.Length(l.nodes.Select(n => n.transform.position).ToList()) >= 45f);
        if (lane == null || !prefab)
        {
            log.AppendLine("FAIL  forced signal test: no signalled lane of 45 m or no car model");
            return false;
        }
        var stop = lane.nodes[^1];
        var light = stop.signal;
        // start node about 40 m before the stop line
        int si = lane.nodes.Count - 1;
        float back = 0f;
        while (si > 0 && back < 40f) { back += Vector3.Distance(lane.nodes[si].transform.position, lane.nodes[si - 1].transform.position); si--; }
        var start = lane.nodes[si];
        Vector3 dir = SliceGeo.Flat(start.next[0].transform.position - start.transform.position).normalized;
        var go = Object.Instantiate(prefab, start.transform.position + Vector3.up * 0.3f, Quaternion.LookRotation(dir));
        var agent = go.GetComponent<TrafficAgent>();
        if (!agent) agent = go.AddComponent<TrafficAgent>();
        agent.seed = 5;
        agent.target = start.next[0];
        var car = go.GetComponent<CarController>();
        car.Prepare();

        float FindTime(TrafficLight.Phase want, float holdFor)
        {
            for (float t = 0f; t < light.Cycle * 2f; t += 0.25f)
                if (light.PhaseAt(t) == want && light.PhaseAt(t + holdFor) == want) return t;
            return -1f;
        }
        float tRed = FindTime(TrafficLight.Phase.Red, 15f), tGreen = FindTime(TrafficLight.Phase.Green, 10f);
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        const float dt = 0.02f;
        for (float t = 0f; t < 15f; t += dt) { light.Tick(tRed + t); agent.Drive(); car.Step(); Physics.Simulate(dt); }
        Vector3 laneDir = LaneNodeDir(lane);
        float beyond = Vector3.Dot(SliceGeo.Flat(go.transform.position - stop.transform.position), laneDir);
        bool stoppedBefore = tRed >= 0f && car.SpeedKmh < 1f && agent.target == stop && beyond < 0f;
        float distToLine = -beyond;
        var box = go.GetComponent<BoxCollider>();
        float noseOver = beyond + box.center.z + box.size.z * 0.5f;
        stoppedBefore &= noseOver < 1f;                      // the nose may not stand out into the junction
        string model = car.displayName;
        for (float t = 0f; t < 10f; t += dt) { light.Tick(tGreen + t); agent.Drive(); car.Step(); Physics.Simulate(dt); }
        bool wentOnGreen = tGreen >= 0f && agent.target != stop;
        Physics.simulationMode = previous;
        Object.DestroyImmediate(go);
        bool ok = stoppedBefore && wentOnGreen;
        log.AppendLine($"{(ok ? "PASS" : "FAIL")}  forced signal test, {model} on '{lane.edge.name}': stops at red before the line ({stoppedBefore}, " +
                       $"centre {distToLine:0.0} m short of it, nose {noseOver:0.0} m past it), drives on at green ({wentOnGreen})");
        return ok;
    }

    static Vector3 LaneNodeDir(SliceLanes.Lane lane) => SliceLanes.Dir(lane.nodes, true);

    static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }
}

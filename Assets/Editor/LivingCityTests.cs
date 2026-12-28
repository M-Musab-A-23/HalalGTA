using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Phase 10 tests: day and night from the game clock (the sun where it really is over Islamabad, in step
/// with the prayer times; night lighting), and traffic giving way to the ambulance's siren.
/// Reports in Verification/Living. Batch: -executeMethod LivingCityTests.RunAll
/// </summary>
public static class LivingCityTests
{
    internal const string Folder = "Verification/Living";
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

    /// <summary>Batch: only the delivery place test (-executeMethod LivingCityTests.RunJobPlaces).</summary>
    public static void RunJobPlaces()
    {
        bool pass = JobTests.PlaceTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    public static void RunAll()
    {
        bool all = DayNightTests() & GiveWayTests() & SirenTests();
        if (Application.isBatchMode) EditorApplication.Exit(all ? 0 : 2);
    }

    // ------------------------------------------------------------------ day and night
    internal static bool DayNightTests() => Report("Day and night test", "DayNightTest.txt", () =>
    {
        foreach (var date in new[] { new DateTime(2026, 12, 25), new DateTime(2027, 3, 21), new DateTime(2027, 6, 21), new DateTime(2027, 9, 23) })
        {
            var t = PrayerTimes.For(date);
            float rise = DayNight.SunAt(date.AddHours(t.sunrise)).elevation;
            float set = DayNight.SunAt(date.AddHours(t.maghrib)).elevation;
            var (noon, noonAz) = DayNight.SunAt(date.AddHours(t.dhuhr));
            float fajr = DayNight.SunAt(date.AddHours(t.fajr)).elevation;
            // declination by the usual approximation, for the expected noon height
            double decl = 23.44 * Math.Sin(2 * Math.PI / 365.0 * (284 + date.DayOfYear));
            double expectNoon = 90 - PrayerTimes.Latitude + decl;
            Check(Mathf.Abs(rise + 0.83f) < 1.2f && Mathf.Abs(set + 0.83f) < 1.2f,
                  $"{date:d MMM}: the sun is on the horizon at sunrise ({rise:0.0} deg) and at Maghrib ({set:0.0} deg), as the prayer times say");
            Check(Math.Abs(noon - expectNoon) < 1.5 && Mathf.Abs(noonAz - 180f) < 3f,
                  $"{date:d MMM}: at Dhuhr the sun is due south ({noonAz:0} deg) and highest ({noon:0.0} deg, expected {expectNoon:0.0})");
            Check(Mathf.Abs(fajr + 18f) < 1.5f, $"{date:d MMM}: Fajr at first light, the sun 18 deg below the horizon ({fajr:0.0} deg)");
        }

        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, false);
        Physics.SyncTransforms();
        var sd = Object.FindFirstObjectByType<StreetDetail>();
        sd.Build();
        var dn = Object.FindFirstObjectByType<DayNight>();
        Check(dn && dn.sun, "day and night is in the scene and drives the sun");
        if (!dn) return;
        var cam = Camera.main;
        Check(cam, "a main camera");
        // stand by a street lamp
        var lamp = sd.lampPositions[sd.lampPositions.Count / 2];
        cam.transform.position = lamp + Vector3.down * 7f + Vector3.forward * 3f;
        float dayLight = 0f, nightLight = 0f;
        foreach (var (hour, night) in new[] { (12.5f, false), (22f, true), (6f, true), (15.0f, false) })
        {
            dn.fixedHour = hour;
            dn.ApplyNow();
            float global = Shader.GetGlobalFloat("_Night");
            float amb = RenderSettings.ambientSkyColor.grayscale;
            if (hour == 12.5f) dayLight = dn.sun.intensity;
            if (hour == 22f) nightLight = dn.sun.intensity;
            Check(night ? dn.Night > 0.9f && Mathf.Abs(global - dn.Night) < 1e-3f : dn.Night < 0.1f,
                  $"{hour:00.0} h: sun {dn.SunElevation:0} deg, night {dn.Night:0.00} (windows and signs lit {global:0.00}), ambient {amb:0.00}, {dn.LampLightsOn} lamp lights on");
            if (night) Check(dn.LampLightsOn > 0, $"{hour:00.0} h: the street lamps near the camera give light");
            else Check(dn.LampLightsOn == 0, $"{hour:00.0} h: no lamp lights by day");
        }
        Check(dayLight > 0.9f && nightLight < 0.35f, $"daylight {dayLight:0.00}, moonlight {nightLight:0.00}");
        var glass = sd.lampHead;
        Check(glass && glass.name.Contains("lit") && !AssetDatabase.Contains(glass), "the lamp glass that lights up is a copy, not the material asset");
        dn.fixedHour = -1f;
        Shader.SetGlobalFloat("_Night", 0f);
        sd.Clear();
        net.Clear();
    });

    // ------------------------------------------------------------------ giving way to the player beside
    /// <summary>
    /// A car in the right-hand lane turns left across the lane the player drives in. With the player
    /// alongside it must let them by first; with nobody there it turns without waiting.
    /// </summary>
    internal static bool GiveWayTests() => Report("Turning across the player test", "GiveWayTest.txt", () =>
    {
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            foreach (var (start, name) in new[] { (float.NaN, "nobody beside"), (6f, "the player a little ahead"), (0f, "the player alongside"), (-6f, "the player just behind"), (-12f, "the player coming up") })
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.transform.localScale = new Vector3(400f, 1f, 400f);
                ground.transform.position = Vector3.down * 0.5f;
                LaneNode Node(float x, float z) { var n = new GameObject("Node").AddComponent<LaneNode>(); n.transform.position = new Vector3(x, 0f, z); n.speedLimitKmh = 40f; return n; }
                var nodes = new[] { Node(4f, 20f), Node(4f, 40f), Node(-8f, 50f), Node(-40f, 60f), Node(-80f, 60f) };
                for (int i = 0; i + 1 < nodes.Length; i++) nodes[i].next.Add(nodes[i + 1]);
                CarController Car(string model, Vector3 at, float kmh)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Vehicles/{model}.prefab"));
                    go.transform.position = at + Vector3.up * 0.1f;
                    var c = go.GetComponent<CarController>();
                    c.Prepare();
                    Physics.SyncTransforms();
                    c.Body.linearVelocity = Vector3.forward * kmh / 3.6f;
                    return c;
                }
                var car = Car("Rawal18", new Vector3(4f, 0f, 0f), 36f);
                var agent = car.gameObject.AddComponent<TrafficAgent>();
                agent.seed = 1;
                agent.target = nodes[0];
                agent.Init();
                CarController van = null;
                if (!float.IsNaN(start))
                {
                    van = Car("Dhoke", new Vector3(0f, 0f, start), 25f);
                    PlayerDriver.DrivenForTest(van);
                }
                float nearest = float.MaxValue, turned = -1f;
                for (int i = 0; i < 1500 && turned < 0f; i++)
                {
                    agent.Drive(); car.Step();
                    if (van) { van.steer = Mathf.Clamp(-van.transform.position.x * 0.05f - van.transform.forward.x, -1f, 1f); van.throttle = van.SpeedKmh < 25f ? 0.5f : 0f; van.brake = 0f; van.Step(); }
                    Physics.Simulate(0.02f);
                    if (van && Physics.ComputePenetration(car.GetComponent<BoxCollider>(), car.transform.position, car.transform.rotation, van.GetComponent<BoxCollider>(), van.transform.position, van.transform.rotation, out _, out _)) nearest = 0f;
                    if (van) nearest = Mathf.Min(nearest, Vector3.Distance(car.GetComponent<BoxCollider>().ClosestPoint(van.transform.position + Vector3.up), van.GetComponent<BoxCollider>().ClosestPoint(car.transform.position + Vector3.up)));
                    if (car.transform.position.x < -30f) turned = i * 0.02f;
                }
                Check(turned > 0f && (!van || nearest > 0.3f), $"{name}: the car makes its turn in {turned:0.0} s{(van ? $", never closer than {nearest:0.0} m" : "")}");
                if (!van) Check(turned < 12f, "without waiting for anyone");
                PlayerDriver.DrivenForTest(null);
            }
        }
        finally
        {
            PlayerDriver.DrivenForTest(null);
            Physics.simulationMode = previous;
        }
    });

    // ------------------------------------------------------------------ siren
    internal static bool SirenTests() => Report("Siren and giving way test", "SirenTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, false);
        Physics.SyncTransforms();
        var mb = Object.FindFirstObjectByType<MissionBoard>();
        Check(mb && mb.ambulance, "the volunteer ambulance is in the scene");
        var spawner = net.spawner;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            spawner.spawned.Clear();
            spawner.Spawn();
            foreach (var a in spawner.spawned) a.GetComponent<CarController>().Prepare();
            // a car on a straight stretch, and the ambulance 20 m behind it in the same lane
            var agent = spawner.spawned.Where(a => a && !a.mainRoadsOnly && a.target && a.target.next.Count > 0).OrderBy(a => a.GetInstanceID()).First();
            for (int i = 0; i < 100; i++) { agent.Drive(); agent.GetComponent<CarController>().Step(); Physics.Simulate(0.02f); }
            var amb = mb.ambulance;
            amb.Body.isKinematic = true;                       // placed by the test, 20 m behind the car
            void Follow()
            {
                amb.transform.SetPositionAndRotation(agent.transform.position - agent.transform.forward * 20f + Vector3.up * 0.3f, agent.transform.rotation);
                Physics.SyncTransforms();
            }
            // how far left of its lane the car runs: from the line through its current target node
            float Left()
            {
                var n = agent.target;
                if (!n || n.next.Count == 0 || !n.next[0]) return 0f;
                Vector3 d = n.next[0].transform.position - n.transform.position; d.y = 0f;
                Vector3 back = n.transform.position - d.normalized * 30f;
                Vector3 lane = (n.transform.position - back).normalized;
                Vector3 leftDir = Vector3.Cross(lane, Vector3.up);
                Vector3 r = agent.transform.position - n.transform.position; r.y = 0f;
                return Vector3.Dot(r, leftDir);
            }
            void Tick() { agent.Drive(); agent.GetComponent<CarController>().Step(); Follow(); Physics.Simulate(0.02f); }
            Follow();
            for (int i = 0; i < 25; i++) Tick();
            float before = agent.DesiredSpeedKmh, leftBefore = Left();
            {
                Vector3 rel = agent.transform.position - amb.transform.position; rel.y = 0f;
                Info($"at the start: {rel.magnitude:0.0} m apart, ahead by {Vector3.Dot(rel, amb.transform.forward):0.0} m, {before:0} km/h, {leftBefore:0.0} m left of its lane line");
            }
            Siren.SoundForTest(amb.transform);
            bool yielded = true;
            float slowest = float.MaxValue;
            for (int i = 0; i < 150; i++)
            {
                Tick();
                yielded &= agent.Yielding;
                slowest = Mathf.Min(slowest, agent.DesiredSpeedKmh);
            }
            float leftAfter = Left();
            Check(yielded && slowest <= 12.01f && agent.GetComponent<CarController>().SpeedKmh < 16f,
                  $"the car ahead gives way all the while: wants {slowest:0} km/h (was {before:0}), doing {agent.GetComponent<CarController>().SpeedKmh:0} km/h");
            Check(leftAfter - leftBefore > 0.4f, $"and keeps to the left: {leftAfter - leftBefore:0.0} m nearer the kerb than before");
            Siren.SoundForTest(null);
            for (int i = 0; i < 20; i++) { agent.Drive(); agent.GetComponent<CarController>().Step(); Physics.Simulate(0.02f); }
            Check(!agent.Yielding, "siren off: it carries on as before");
            amb.Body.isKinematic = false;
            // a car going the other way does not stop
            amb.transform.rotation = Quaternion.LookRotation(-agent.transform.forward);
            Siren.SoundForTest(amb.transform);
            agent.Drive();
            Check(!agent.Yielding, "a car facing the ambulance does not pull over for it");
            Siren.SoundForTest(null);
        }
        finally
        {
            Physics.simulationMode = previous;
            foreach (var a in spawner.spawned.ToList()) if (a) Object.DestroyImmediate(a.gameObject);
            spawner.spawned.Clear();
            Siren.SoundForTest(null);
            net.Clear();
        }
    });
}

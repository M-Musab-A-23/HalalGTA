using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests of what the vehicles look like: indicators, number plates, the ambulance, headlights at night, and the
/// cameras beside the poles of traffic lights.
/// Reports in Verification/Vehicles. Batch: -executeMethod VehicleLookTests.RunAll
/// </summary>
public static class VehicleLookTests
{
    internal const string Folder = "Verification/Vehicles";
    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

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
        bool all = IndicatorTests() & PlateTests() & AmbulanceTests() & HeadlightTests() & PoleTests();
        if (Application.isBatchMode) EditorApplication.Exit(all ? 0 : 2);
    }

    internal static GameObject[] Prefabs() => AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" })
        .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).OrderBy(p => p.name).ToArray();

    static Bounds BoundsOf(GameObject go)
    {
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>A flat picture of the vehicle from in front (dir forward) or behind.</summary>
    static Color[] Picture(Camera cam, RenderTexture rt, Texture2D read, Bounds b, Vector3 dir)
    {
        cam.transform.SetPositionAndRotation(b.center + dir * (b.extents.z + 5f), Quaternion.LookRotation(-dir));
        cam.orthographicSize = Mathf.Max(b.extents.y, b.extents.x) * 1.05f;
        cam.Render();
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        return read.GetPixels();
    }

    /// <summary>
    /// The indicators as seen: every model is drawn from in front and behind with the indicators off, left,
    /// right and hazard, and the pixels that light up must be on the right side of the car.
    /// </summary>
    internal static bool IndicatorTests() => Report("Indicator lamps test", "IndicatorTest.txt", () =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const int size = 512;
        var rt = new RenderTexture(size, size, 24);
        var read = new Texture2D(size, size, TextureFormat.RGB24, false);
        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.targetTexture = rt;
        cam.farClipPlane = 60f;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.25f, 0.25f, 0.25f);
        var prefabs = Prefabs();
        Check(prefabs.Length == 10, $"{prefabs.Length} vehicle models");
        foreach (var p in prefabs)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(p);
            var lights = go.GetComponent<VehicleLights>();
            lights.Init();
            var b = BoundsOf(go);
            void Set(VehicleLights.Indicator what, float time)
            {
                lights.indicator = what;
                lights.Refresh(time);
                foreach (var l in go.GetComponentsInChildren<Light>()) l.enabled = false;        // the lamp glass itself, not the glow round it
            }
            string seen = "";
            bool good = true;
            foreach (var (dir, from) in new[] { (Vector3.forward, "front"), (Vector3.back, "rear") })
            {
                Set(VehicleLights.Indicator.Off, 0f);
                var off = Picture(cam, rt, read, b, dir);
                (int left, int right) Lit()
                {
                    var now = Picture(cam, rt, read, b, dir);
                    int l = 0, r = 0;
                    for (int i = 0; i < now.Length; i++)
                    {
                        if (now[i].r - off[i].r < 0.15f) continue;
                        // seen from the front, the car's left is on the right of the picture
                        bool rightHalf = i % size >= size / 2;
                        if (rightHalf == (dir == Vector3.forward)) l++; else r++;
                    }
                    return (l, r);
                }
                Set(VehicleLights.Indicator.Left, 0f); var left = Lit();
                bool leftFlags = lights.LeftLit && !lights.RightLit;
                Set(VehicleLights.Indicator.Right, 0f); var right = Lit();
                bool rightFlags = !lights.LeftLit && lights.RightLit;
                Set(VehicleLights.Indicator.Hazard, 0f); var both = Lit();
                File.WriteAllBytes($"{Folder}/indicator_{p.name}_{from}.png", read.EncodeToPNG());
                Set(VehicleLights.Indicator.Hazard, 0.5f / lights.blinkHz + 0.01f); var dark = Lit();
                good &= left.left > 3 && left.right == 0 && right.right > 3 && right.left == 0 && both.left > 3 && both.right > 3 && dark == (0, 0) && leftFlags && rightFlags;
                seen += $"  {from}: Left {left.left}/{left.right}, Right {right.left}/{right.right}, Hazard {both.left}/{both.right}, between flashes {dark.left}/{dark.right}";
            }
            Check(good, $"{p.name} (lit pixels left/right){seen}");
            Object.DestroyImmediate(go);
        }
        cam.targetTexture = null;
        rt.Release();
        Object.DestroyImmediate(read);
    });

    static Camera Eye(int w, int h, out RenderTexture rt)
    {
        var cam = new GameObject("Test camera").AddComponent<Camera>();
        rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 1200f;
        return cam;
    }

    static Color[] Shoot(Camera cam, RenderTexture rt, string file)
    {
        cam.Render();
        var read = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        if (file != null) File.WriteAllBytes($"{Folder}/{file}", read.EncodeToPNG());
        var px = read.GetPixels();
        Object.DestroyImmediate(read);
        return px;
    }

    // ================================================================== number plates
    internal static bool PlateTests() => Report("Number plates test", "PlateTest.txt", () =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        VehiclePlate.ForgetAll();
        var prefabs = Prefabs();
        var cam = Eye(1600, 900, out var rt);
        var made = new System.Collections.Generic.List<VehiclePlate>();
        for (int i = 0; i < prefabs.Length; i++)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i]);
            go.transform.SetPositionAndRotation(new Vector3(i % 5 * 3.6f, 0f, i / 5 * 14f), Quaternion.identity);
            var plate = go.GetComponent<VehiclePlate>();
            if (!plate) { Check(false, $"{prefabs[i].name} has no number plate"); continue; }
            plate.Make();
            made.Add(plate);
            var anchors = go.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("PlateAnchor_")).ToList();
            bool bike = prefabs[i].name == "Shahbaz70";
            var text = go.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "Plate numbers");
            var b = BoundsOf(go);
            bool placed = anchors.All(a => (a.name.Contains("_F_") ? go.transform.InverseTransformPoint(a.position).z > b.extents.z * 0.7f : go.transform.InverseTransformPoint(a.position).z < -b.extents.z * 0.7f));
            int letters = text ? text.GetComponent<MeshFilter>().sharedMesh.vertexCount / 4 : 0;
            Check(anchors.Count == (bike ? 1 : 2) && placed && letters == anchors.Count * 7 && text.sharedMaterials.Length == 1, $"{prefabs[i].name}: {plate.Number}, on {anchors.Count} plate{(anchors.Count == 1 ? "" : "s")} ({letters} letters)");
        }
        Check(made.Select(p => p.letters).Distinct().Count() == 1 && made[0].letters, "all plates share one material");
        // forty cars of traffic, several of each model
        var numbers = new System.Collections.Generic.HashSet<string>(made.Select(p => p.Number));
        int before = numbers.Count;
        for (int i = 0; i < 400; i++) numbers.Add(VehiclePlate.Next(i % 2 == 0 ? "Kohsar Mehrbaan 800" : "Mehran Motors Dhoke", 7 + i % 40));
        Check(before == prefabs.Length && numbers.Count == before + 400, $"{numbers.Count} vehicles, {numbers.Count} different numbers, even with the same seeds");
        Check(numbers.All(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^MG[A-Z] 0\d{3}$")), $"made-up numbers only ({string.Join(", ", numbers.Take(4))}...)");
        VehiclePlate.ForgetAll();
        string first = VehiclePlate.Next("Kohsar Mehrbaan 800", 99);
        VehiclePlate.ForgetAll();
        Check(first == VehiclePlate.Next("Kohsar Mehrbaan 800", 99), $"the same vehicle has the same number in the next game ({first})");
        VehiclePlate.ForgetAll();
        cam.transform.position = new Vector3(7.2f, 2.6f, -9.5f);
        cam.transform.LookAt(new Vector3(7.2f, 0.4f, 0f));
        cam.fieldOfView = 62f;
        Shoot(cam, rt, "plates_rear.png");
        cam.transform.position = new Vector3(7.2f, 2.6f, 23.5f);
        cam.transform.LookAt(new Vector3(7.2f, 0.4f, 14f));
        Shoot(cam, rt, "plates_front.png");
        cam.targetTexture = null;
    });

    // ================================================================== the ambulance
    internal static bool AmbulanceTests() => Report("Ambulance look test", "AmbulanceLookTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        var mb = Object.FindFirstObjectByType<MissionBoard>();
        var van = mb ? mb.ambulance : null;
        Check(van, "the volunteer ambulance is in the scene");
        if (!van) return;
        var bar = van.GetComponentInChildren<LightBar>(true);
        Check(bar && bar.red && bar.blue, "it has the roof lights");
        var parts = van.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("AmbulanceParts"));
        Check(parts && parts.sharedMaterials.Any(m => m && m.name == "Ambulance red") && parts.sharedMaterials.All(m => m && AssetDatabase.Contains(m) && AssetDatabase.GetAssetPath(m).EndsWith(".mat")),
              $"stripes, lettering and stretcher: {(parts ? string.Join(", ", parts.sharedMaterials.Select(m => m ? m.name : "none")) : "none")}");
        if (!bar || !parts) return;
        Bounds body = van.GetComponent<BoxCollider>().bounds, kit = parts.bounds;
        Check(Mathf.Abs(kit.center.x - body.center.x) < 0.25f && Mathf.Abs(kit.center.z - body.center.z) < 0.25f && bar.red.bounds.min.y > body.max.y - 0.12f, "the parts sit on the van, the lights on its roof");
        Check(van.GetComponentsInChildren<Renderer>(true).All(r => r.sharedMaterials.All(m => !m || !m.name.StartsWith("Bench fabric"))), "the benches make room for the stretcher");
        int red = 0, blue = 0, both = 0, turns = 0;
        bool was = false;
        for (float t = 0f; t < 8f; t += 0.01f)
        {
            bar.Show(true, t);
            if (bar.RedLit) red++;
            if (bar.BlueLit) blue++;
            if (bar.RedLit && bar.BlueLit) both++;
            if (bar.RedLit && !was) turns++;
            was = bar.RedLit;
        }
        Check(red > 100 && Mathf.Abs(red - blue) < 15 && both == 0 && turns / 8f < 3f, $"with the siren on, red and blue flash in turn ({turns / 8f:0.0} red flashes a second, never 3 or more)");
        // pictures: beside it with the lights on, and in front
        var cam = Eye(1280, 720, out var rt);
        Transform v = van.transform;
        foreach (var o in Object.FindFirstObjectByType<VehicleSwitcher>().cars) o.gameObject.SetActive(false);
        van.GetComponent<VehiclePlate>().Make();
        bar.Show(true, 0.05f / bar.speed);
        void From(Vector3 local, string file) { cam.transform.position = v.TransformPoint(local); cam.transform.LookAt(v.position + Vector3.up * 0.95f); Shoot(cam, rt, file); }
        From(new Vector3(-4.2f, 1.8f, 3.2f), "ambulance_front_left.png");
        From(new Vector3(4.2f, 1.8f, -3.4f), "ambulance_rear_right.png");
        From(new Vector3(0f, 1.6f, 5.2f), "ambulance_front.png");
        bar.Show(false, 0f);
        Check(!bar.RedLit && !bar.BlueLit && van.GetComponentsInChildren<Light>(true).Where(l => l.name == "Glow").All(l => !l.enabled), "siren off: dark");
        cam.targetTexture = null;
    });

    // ================================================================== headlights at night
    internal static bool HeadlightTests() => Report("Headlights at night test", "HeadlightTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, false);
        Physics.SyncTransforms();
        var sd = Object.FindFirstObjectByType<StreetDetail>();
        sd.Build();
        var dn = Object.FindFirstObjectByType<DayNight>();
        var main = Camera.main;
        var switcher = Object.FindFirstObjectByType<VehicleSwitcher>();
        var car = switcher.cars[0];
        try
        {
            // a straight stretch between street lamps, and one with no lamp near
            var spots = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n && n.next.Count > 0 && n.next[0] && n.next[0].next.Count > 0 && n.next[0].next[0])
                .Where(n => Vector3.Angle(n.next[0].transform.position - n.transform.position, n.next[0].next[0].transform.position - n.transform.position) < 3f && Vector3.Distance(n.transform.position, n.next[0].next[0].transform.position) > 45f).ToList();
            float Lamp(LaneNode n) => sd.lampPositions.Min(p => (p - n.transform.position).sqrMagnitude);
            var lit = spots.OrderBy(Lamp).First();
            var dark = spots.OrderByDescending(Lamp).First();
            foreach (var (node, where) in new[] { (lit, "among street lamps"), (dark, "away from street lamps") })
            {
                Vector3 dir = node.next[0].transform.position - node.transform.position;
                car.transform.SetPositionAndRotation(node.transform.position + Vector3.up * 0.3f, Quaternion.LookRotation(dir));
                Physics.SyncTransforms();
                car.playerControlled = true;
                var lights = car.GetComponent<VehicleLights>();
                lights.Init();
                main.transform.SetPositionAndRotation(car.transform.position - car.transform.forward * 6.5f + Vector3.up * 2.4f, Quaternion.LookRotation(car.transform.forward * 12f - Vector3.up * 1.4f));
                dn.fixedHour = 22f;
                dn.ApplyNow();
                var cam = Eye(1280, 720, out var rt);
                cam.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
                cam.allowHDR = main.allowHDR; cam.fieldOfView = main.fieldOfView; cam.clearFlags = main.clearFlags;
                // brightness of the road 10 to 25 m ahead of the car, in the middle of its lane
                float Road(Color[] px)
                {
                    float sum = 0f; int n = 0;
                    for (float m = 10f; m <= 25f; m += 0.5f)
                        for (float side = -1f; side <= 1f; side += 0.25f)
                        {
                            Vector3 p = car.transform.position + car.transform.forward * m + car.transform.right * side;
                            float y = SliceBenchmark.GroundY(p.x, p.z);
                            if (!float.IsNaN(y)) p.y = y;
                            Vector3 s = cam.WorldToScreenPoint(p);
                            int x = (int)s.x, yy = (int)s.y;
                            if (s.z <= 0f || x < 0 || yy < 0 || x >= 1280 || yy >= 720) continue;
                            sum += px[yy * 1280 + x].grayscale; n++;
                        }
                    return n > 0 ? sum / n : 0f;
                }
                string tag = where.StartsWith("among") ? "lamps" : "dark";
                lights.headlights = false; lights.Refresh(0f);
                float off = Road(Shoot(cam, rt, $"night_{tag}_off.png"));
                lights.headlights = true; lights.Refresh(0f);
                var beams = car.GetComponentsInChildren<Light>().Where(l => l.name.StartsWith("HeadBeam")).ToArray();
                float on = Road(Shoot(cam, rt, $"night_{tag}_on.png"));
                foreach (var b in beams) { b.renderMode = LightRenderMode.Auto; b.intensity = 2.2f; b.range = 45f; b.spotAngle = 62f; b.transform.localRotation = Quaternion.Euler(6f, 0f, 0f); }
                float old = Road(Shoot(cam, rt, $"night_{tag}_before.png"));
                foreach (var b in beams) { b.intensity = lights.beamIntensity; b.range = lights.headlightRange; b.spotAngle = lights.beamAngle; b.transform.localRotation = Quaternion.Euler(lights.beamDown, 0f, 0f); b.renderMode = LightRenderMode.ForcePixel; }
                lights.Refresh(0f);
                Check(beams.Length == 2 && beams.All(b => b.enabled && b.renderMode == LightRenderMode.ForcePixel), "the player's two beams are drawn per pixel");
                Check(on > off * 1.6f && on > off + 0.06f && on >= old, $"{where}, 22:00: the road 10-25 m ahead {off:0.000} without, {on:0.000} with headlights (as they were: {old:0.000})");
                car.playerControlled = false;
                lights.headlights = false; lights.Refresh(0f);
                cam.targetTexture = null;
                Object.DestroyImmediate(cam.gameObject);
            }

            // Cars of the traffic on Jinnah Avenue, and a house across it that their beams do not reach: it must stay
            // as dark as it is. (Vertex lighting knows no cone: whole houses and trees lit up.)
            {
                Vector3 there = new Vector3(-165f, 0f, -600f);
                var node = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n && n.next.Count > 0 && n.next[0]).OrderBy(n => SliceGeo.Flat(n.transform.position - there).sqrMagnitude).First();
                Vector3 dir = SliceGeo.Flat(node.next[0].transform.position - node.transform.position).normalized, right = Vector3.Cross(Vector3.up, dir);
                var row = switcher.cars.Take(3).Select(c => c.GetComponent<VehicleLights>()).ToArray();
                for (int i = 0; i < row.Length; i++)
                {
                    row[i].transform.SetPositionAndRotation(node.transform.position - dir * (12f + i * 10f) + Vector3.up * 0.3f, Quaternion.LookRotation(dir));
                    row[i].GetComponent<CarController>().playerControlled = false;
                    row[i].Init();
                    row[i].traffic = row[i].headlights = true;
                }
                Physics.SyncTransforms();
                var beams = row.SelectMany(l => l.GetComponentsInChildren<Light>()).Where(l => l.name.StartsWith("HeadBeam")).ToArray();
                var cam = Eye(960, 540, out var rt);
                cam.transform.SetPositionAndRotation(node.transform.position + right * 3f + Vector3.up * 2.5f, Quaternion.LookRotation(dir + right * 0.3f));
                cam.fieldOfView = main.fieldOfView;
                main.transform.SetPositionAndRotation(node.transform.position + Vector3.up * 2f, Quaternion.LookRotation(dir));
                dn.fixedHour = 22f;
                dn.ApplyNow();
                float Far(string name) { var px = Shoot(cam, rt, name); float sum = 0f; for (int y = 240; y < 340; y++) for (int x = 400; x < 800; x++) sum += px[y * 960 + x].grayscale; return sum / 40000f; }
                foreach (var l in row) { l.shines = false; l.Refresh(0f); }
                Check(beams.Length == 6 && beams.All(b => !b.enabled), "cars of the traffic that are not among the nearest only show lit lamps");
                float without = Far("night_far_off.png");
                foreach (var l in row) { l.shines = true; l.Refresh(0f); }
                Check(beams.All(b => b.enabled && b.renderMode == LightRenderMode.ForcePixel), "the nearest light the road, per pixel too");
                float with = Far("night_far_on.png");
                foreach (var b in beams) b.renderMode = LightRenderMode.Auto;
                float loose = Far("night_far_before.png");
                foreach (var b in beams) b.renderMode = LightRenderMode.ForcePixel;
                Check(Mathf.Abs(with - without) < 0.0005f && loose > without + 0.002f,
                      $"houses across the avenue stay as dark as they were: {without:0.0000}, {with:0.0000} with the headlights (as they were: {loose:0.0000})");
                foreach (var l in row) { l.traffic = l.shines = l.headlights = false; l.Refresh(0f); }

                // which cars those are: the nearest two within 45 m, chosen anew each time
                var agents = row.Select(l => l.gameObject.AddComponent<TrafficAgent>()).ToList();
                cam.transform.position = row[2].transform.position;
                dn.PickBeams(agents, cam);
                bool back = !row[0].shines && row[1].shines && row[2].shines;
                cam.transform.position = row[0].transform.position;
                dn.PickBeams(agents, cam);
                bool front = row[0].shines && row[1].shines && !row[2].shines;
                cam.transform.position += dir * 200f;
                dn.PickBeams(agents, cam);
                Check(back && front && row.All(l => !l.shines), "the two cars nearest the camera light the road, and none from afar");
                foreach (var a in agents) Object.DestroyImmediate(a);
                foreach (var l in row) l.traffic = false;
                cam.targetTexture = null;
                Object.DestroyImmediate(cam.gameObject);
            }
        }
        finally
        {
            dn.fixedHour = -1f;
            Shader.SetGlobalFloat("_Night", 0f);
            sd.Clear();
            net.Clear();
        }
    });

    // ================================================================== poles and the cameras
    /// <summary>The cameras turned all the way round beside every traffic light: a pole is never between the camera and what it follows, nor inside the camera.</summary>
    internal static bool PoleTests() => Report("Cameras beside poles test", "PoleTest.txt", () =>
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, false);
        Physics.SyncTransforms();
        var driver = Object.FindFirstObjectByType<PlayerDriver>();
        var p = driver.GetComponent<PlayerCharacter>();
        p.Init();
        var car = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0];
        var chase = driver.carCamera;
        var foot = driver.footCamera;
        try
        {
            var poles = net.Built.lights.Select(l => l.transform).ToList();
            Check(poles.Count > 10 && poles.All(t => t.GetComponentInChildren<CameraBlock>()), $"{poles.Count} traffic lights, each with something for the cameras to stop at");
            Check(poles.All(t => t.GetComponentsInChildren<Collider>().All(c => c.isTrigger)), "cars still do not snag on them");
            // does the straight line from a to b pass the post (7 cm thick)?
            static float Gap(Vector3 a, Vector3 b, Transform pole)
            {
                float best = 99f;
                for (int i = 0; i <= 60; i++)
                {
                    Vector3 q = Vector3.Lerp(a, b, i / 60f);
                    if (q.y < pole.position.y || q.y > pole.position.y + 3.2f) continue;
                    best = Mathf.Min(best, SliceGeo.Flat(q - pole.position).magnitude);
                }
                return best;
            }
            int frames = 0, bad = 0, met = 0, jumps = 0;
            float lastBack = 0f;
            chase.target = car.transform;
            foreach (var pole in poles.Take(40))
                for (int a = 0; a < 120; a++)
                {
                    // the car stands 3 m from the pole and turns, so that the pole passes behind it
                    car.transform.SetPositionAndRotation(pole.position + pole.right * 3f + Vector3.up * 0.1f, Quaternion.Euler(0f, a * 3f, 0f));
                    Physics.SyncTransforms();
                    if (a == 0) { chase.transform.position = car.transform.position + Vector3.up * 2f; for (int k = 0; k < 100; k++) chase.Step(0.05f); lastBack = -1f; }
                    chase.Step(0.03f);
                    frames++;
                    Vector3 roof = car.transform.position + Vector3.up * 1.5f, eye = chase.transform.position;
                    if (Gap(roof, eye, pole) < 0.08f) bad++;
                    float back = (eye - roof).magnitude;
                    if (Gap(roof, car.transform.position - car.transform.forward * 6.5f + Vector3.up * 2.2f, pole) < 0.08f) met++;
                    if (lastBack >= 0f && back - lastBack > 0.4f) jumps++;
                    lastBack = back;
                }
            Check(bad == 0 && met > 12, $"in a car: {bad} of {frames} views through a pole (a camera that ignored poles: {met})");
            Check(jumps == 0, $"and the camera moves back out smoothly ({jumps} jumps)");
            chase.target = null;
            frames = bad = met = 0;
            foreach (var pole in poles.Take(40))
                for (int a = 0; a < 120; a++)
                {
                    p.Teleport(pole.position + pole.right * 1.5f, Quaternion.identity);
                    foot.yaw = a * 3f; foot.pitch = 12f;
                    foot.Step(0.03f);
                    frames++;
                    Vector3 eye = foot.transform.position;
                    if (Gap(foot.Pivot, eye, pole) < 0.08f) bad++;
                    if (Gap(foot.Pivot, foot.Pivot - Quaternion.Euler(12f, a * 3f, 0f) * Vector3.forward * foot.distance, pole) < 0.08f) met++;
                }
            Check(bad == 0 && met > 12, $"on foot: {bad} of {frames} views through a pole (a camera that ignored poles: {met})");
        }
        finally { chase.target = null; net.Clear(); }
    });
}

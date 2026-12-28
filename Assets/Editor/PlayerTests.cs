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
/// Tests for the player on foot: movement on slopes, kerbs and bridge decks, and the camera.
/// Batch: Unity -batchmode -quit -projectPath . -executeMethod PlayerTests.RunMove (or RunCamera)
/// </summary>
public static partial class PlayerTests
{
    const string Folder = "Verification/Player";
    const float Dt = 1f / 60f;

    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

    [MenuItem("Margalla Drive/Player/Test Movement")] public static void RunMove() => Exit(MoveTests());
    [MenuItem("Margalla Drive/Player/Test Camera")] public static void RunCamera() => Exit(CameraTests());
    static void Exit(bool pass) { if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2); }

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

    static SliceRoadData OpenMap()
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        foreach (var old in Object.FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
        Physics.SyncTransforms();
        return SliceRoadData.Parse(File.ReadAllText(IslamabadSliceBuilder.ChunkFolder + "/slice_roads.json"));
    }

    static Vector3 Flat(Vector3 v) => SliceGeo.Flat(v);

    // ================================================================== 6.1 movement
    /// <summary>What one walk or run showed.</summary>
    class Walk
    {
        public int steps, off, wrongGait;
        public float worstGap, sunk, top, seconds, distance;
        public bool arrived;
        public Vector3 worstAt;
        public override string ToString() => $"{distance:0} m in {seconds:0} s, top speed {top:0.0} m/s, feet at most {worstGap * 100f:0} cm above and {sunk * 100f:0} cm below the surface";
    }

    /// <summary>Gap between the feet and the surface under them (positive: in the air).</summary>
    static float FeetGap(PlayerCharacter p)
    {
        Vector3 feet = p.transform.position + Vector3.down * p.GetComponent<CharacterController>().skinWidth;
        float best = float.MaxValue;
        // the widest support counts: on a kerb edge the foot rests on the kerb, not under its middle
        foreach (var o in new[] { Vector3.zero, Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
            foreach (var h in Physics.RaycastAll(feet + o * 0.24f + Vector3.up * 0.6f, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(p.transform)) best = Mathf.Min(best, h.distance - 0.6f);
        return best;
    }

    /// <summary>Follows the points at a walk or run; measures how the feet follow the ground.</summary>
    static Walk Follow(PlayerCharacter p, IList<Vector3> pts, bool run, float limit = 120f, float dt = Dt)
    {
        var w = new Walk();
        Vector3 d0 = Flat(pts[1] - pts[0]);
        p.Teleport(pts[0], Quaternion.LookRotation(d0.sqrMagnitude > 0.01f ? d0 : Vector3.forward));
        for (int i = 0; i < 30; i++) { p.wish = Vector3.zero; p.Step(dt); }       // settle
        p.run = run;
        int next = 1;
        for (; w.seconds < limit && next < pts.Count; w.seconds += dt)
        {
            Vector3 to = Flat(pts[next] - p.transform.position);
            if (to.magnitude < 0.4f) { next++; continue; }
            p.wish = to.normalized;
            p.Step(dt);
            w.steps++;
            w.distance += p.Speed * dt;
            w.top = Mathf.Max(w.top, p.Speed);
            float gap = FeetGap(p);
            if (gap > w.worstGap) { w.worstGap = gap; w.worstAt = p.transform.position; }
            w.sunk = Mathf.Max(w.sunk, -gap);
            if (gap > 0.2f || !p.Grounded && gap > 0.08f) w.off++;
        }
        w.arrived = next >= pts.Count;
        p.wish = Vector3.zero;
        p.run = false;
        return w;
    }

    internal static bool MoveTests() => Report("Player movement test", "MoveTest.txt", () =>
    {
        var data = OpenMap();
        Vector3 at = Ground(new Vector3(-60f, 0f, -640f));
        var p = PlayerBuilder.Make(at, Quaternion.identity);
        p.Init();
        var rig = new PersonRig(p.model);
        Check(rig.Complete, "all ten joints of the model found");

        // idle
        p.Teleport(at, Quaternion.identity);
        for (int i = 0; i < 30; i++) p.Step(Dt);
        Vector3 stood = p.transform.position;
        for (int i = 0; i < 600; i++) p.Step(Dt);
        Check((p.transform.position - stood).magnitude < 0.02f && p.Grounded && p.CurrentGait == PlayerCharacter.Gait.Idle,
              $"idle: stands still for 10 s (moved {(p.transform.position - stood).magnitude * 100f:0.0} cm), grounded {p.Grounded}, gait {p.CurrentGait}");
        Picture(p, "idle");

        // walk and run, speeds and gaits, in a direction with 20 m of open ground
        float Room(int deg) => Physics.SphereCast(at + Vector3.up, 0.4f, Quaternion.Euler(0f, deg, 0f) * Vector3.forward, out var h, 40f) ? h.distance : 40f;
        Physics.SphereCast(at + Vector3.up, 0.4f, Vector3.forward, out var north, 40f);
        int open = Enumerable.Range(0, 36).Select(k => k * 10).OrderByDescending(Room).First();
        Vector3 ahead = Quaternion.Euler(0f, open, 0f) * Vector3.forward;
        log.AppendLine($"INFO  test place {at:F1}: due north {(north.collider ? $"{north.collider.name} at {north.distance:0.0} m" : "open")}; running at {open} degrees, {Room(open):0} m free");
        foreach (bool run in new[] { false, true })
        {
            p.Teleport(at, Quaternion.identity);
            for (int i = 0; i < 10; i++) { p.wish = Vector3.zero; p.Step(Dt); }
            p.run = run;
            var seen = PlayerCharacter.Gait.Idle;
            for (int i = 0; i < 90; i++) { p.wish = ahead; p.Step(Dt); if (i == 80) { seen = p.CurrentGait; } }
            float want = run ? p.runSpeed : p.walkSpeed;
            Check(Mathf.Abs(p.Speed - want) < 0.4f && seen == (run ? PlayerCharacter.Gait.Run : PlayerCharacter.Gait.Walk),
                  $"{(run ? "run" : "walk")}: {p.Speed:0.0} m/s (want {want:0.0}), gait {seen}, faces the way it goes ({Vector3.Angle(p.transform.forward, ahead):0} deg off)");
            Picture(p, run ? "run" : "walk");
            for (int i = 0; i < 40; i++) { p.wish = Vector3.zero; p.Step(Dt); }
            Check(p.CurrentGait == PlayerCharacter.Gait.Idle && p.Speed < 0.05f, $"stops after the {(run ? "run" : "walk")}");
        }

        // a made course: ramps, kerbs, a low wall, a high wall
        var course = new GameObject("tmp course");
        Vector3 o = new(0f, -400f, 0f);
        Transform Box(Vector3 pos, Vector3 size, Quaternion rot)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = "tmp_Ground";
            g.transform.SetParent(course.transform);
            g.transform.SetPositionAndRotation(o + pos, rot);
            g.transform.localScale = size;
            return g.transform;
        }
        Box(new Vector3(0f, -0.5f, 0f), new Vector3(400f, 1f, 200f), Quaternion.identity);
        float x = -100f;
        foreach (float deg in new[] { 5f, 15f, 25f, 35f })
        {
            float len = 12f, rise = len * Mathf.Sin(deg * Mathf.Deg2Rad), reach = len * Mathf.Cos(deg * Mathf.Deg2Rad);
            var up = Quaternion.Euler(-deg, 0f, 0f);
            Box(new Vector3(x, rise * 0.5f, reach * 0.5f) - up * Vector3.up * 0.1f, new Vector3(4f, 0.2f, len), up);
            Box(new Vector3(x, rise - 0.1f, reach + 2f), new Vector3(4f, 0.2f, 4.04f), Quaternion.identity);
            Physics.SyncTransforms();
            foreach (bool run in new[] { false, true })
            {
                var low = o + new Vector3(x, 0f, -5f); var high = o + new Vector3(x, rise, reach + 2f);
                var there = Follow(p, new[] { low, high }, run);
                var back = Follow(p, new[] { high, low }, run);
                Check(there.arrived && back.arrived && there.off + back.off == 0,
                      $"{deg:0} degree ramp, {(run ? "running" : "walking")}: up {there}; down {back}; off the ground in {there.off + back.off} steps");
            }
            x += 10f;
        }
        foreach (float h in new[] { 0.12f, 0.2f, 0.3f })
        {
            Box(new Vector3(x, h * 0.5f, 5f), new Vector3(4f, h, 4f), Quaternion.identity);
            Physics.SyncTransforms();
            foreach (bool run in new[] { false, true })
            {
                var w = Follow(p, new[] { o + new Vector3(x, 0f, 0f), o + new Vector3(x, h, 5f), o + new Vector3(x, 0f, 10f) }, run);
                Check(w.arrived && w.worstGap < h + 0.05f, $"kerb of {h * 100f:0} cm, {(run ? "running" : "walking")}: up and down it, {w}");
            }
            x += 10f;
        }
        foreach (float h in new[] { 0.7f, 3f })
        {
            Box(new Vector3(x, h * 0.5f, 5f), new Vector3(6f, h, 0.3f), Quaternion.identity);
            Physics.SyncTransforms();
            var w = Follow(p, new[] { o + new Vector3(x, 0f, 0f), o + new Vector3(x, 0f, 10f) }, true, 4f);
            float z = p.transform.position.z - o.z;
            Check(!w.arrived && z < 4.9f - PlayerBuilder.Radius, $"wall of {h:0.0} m stops a run ({4.85f - z - PlayerBuilder.Radius:0.00} m from it)");
            x += 10f;
        }
        Object.DestroyImmediate(course);
        Physics.SyncTransforms();

        // slow and fast computers: the same 25 degree ramp, kerb and wall at 15 to 240 frames a second
        foreach (float fps in new[] { 15f, 30f, 144f, 240f })
        {
            var ground = new GameObject("tmp rates");
            GameObject Slab(Vector3 pos, Vector3 size, Quaternion rot)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = "tmp_Ground";
                g.transform.SetParent(ground.transform);
                g.transform.SetPositionAndRotation(o + pos, rot);
                g.transform.localScale = size;
                return g;
            }
            Slab(new Vector3(0f, -0.5f, 0f), new Vector3(200f, 1f, 200f), Quaternion.identity);
            var tilt = Quaternion.Euler(-25f, 0f, 0f);
            float up = 12f * Mathf.Sin(25f * Mathf.Deg2Rad), over = 12f * Mathf.Cos(25f * Mathf.Deg2Rad);
            Slab(new Vector3(0f, up * 0.5f, over * 0.5f) - tilt * Vector3.up * 0.1f, new Vector3(4f, 0.2f, 12f), tilt);
            Slab(new Vector3(0f, up - 0.1f, over + 2f), new Vector3(4f, 0.2f, 4.04f), Quaternion.identity);
            Slab(new Vector3(10f, 0.1f, 5f), new Vector3(4f, 0.2f, 4f), Quaternion.identity);
            Slab(new Vector3(20f, 1.5f, 5f), new Vector3(6f, 3f, 0.3f), Quaternion.identity);
            Physics.SyncTransforms();
            Vector3 ledge = o + new Vector3(0f, up, over + 2f), foot0 = o + new Vector3(0f, 0f, -5f);
            var w1 = Follow(p, new[] { foot0, ledge, foot0 }, true, 30f, 1f / fps);
            var w2 = Follow(p, new[] { o + new Vector3(10f, 0f, 0f), o + new Vector3(10f, 0.2f, 5f), o + new Vector3(10f, 0f, 10f) }, true, 15f, 1f / fps);
            var w3 = Follow(p, new[] { o + new Vector3(20f, 0f, -4f), o + new Vector3(20f, 0f, 12f) }, true, 5f, 1f / fps);
            Check(w1.arrived && w1.off == 0 && w2.arrived && !w3.arrived && p.transform.position.z - o.z < 4.9f - PlayerBuilder.Radius,
                  $"{fps:0} frames a second: runs the ramp ({w1.top:0.0} m/s, off the ground in {w1.off} steps), the kerb {w2.arrived}, stopped by the wall {!w3.arrived}");
            Object.DestroyImmediate(ground);
            Physics.SyncTransforms();
        }

        // the real map: steepest streets
        var roads = data.roads.Where(r => !r.sunk && r.highway != null && SliceLanes.Classes.ContainsKey(r.highway) && !r.highway.StartsWith("trunk")).ToList();
        var steep = new List<(float grade, Vector3 a, Vector3 b, string name)>();
        foreach (var r in roads)
        {
            var pts = SliceRoadData.Points(r);
            for (int i = 1; i < pts.Count; i++)
            {
                if ((pts[i] - pts[i - 1]).magnitude < 25f || data.CutDepth(pts[i].x, pts[i].z) > 0f || data.CutDepth(pts[i - 1].x, pts[i - 1].z) > 0f) continue;
                Vector3 a = Ground(pts[i - 1]), b = Ground(pts[i]);
                steep.Add((Mathf.Abs(b.y - a.y) / Flat(b - a).magnitude, a, b, string.IsNullOrEmpty(r.name) ? r.highway : r.name));
            }
        }
        int slopeOff = 0, slopeSteps = 0, slopeRuns = 0, slopeArrived = 0; float slopeGap = 0f;
        var top = steep.Where(s => !float.IsNaN(s.grade)).OrderByDescending(s => s.grade).Take(8).ToList();
        foreach (var s in top)
            foreach (bool run in new[] { false, true })
                foreach (var way in new[] { new[] { s.a, s.b }, new[] { s.b, s.a } })
                {
                    var w = Follow(p, way, run);
                    slopeRuns++; if (w.arrived) slopeArrived++; else log.AppendLine($"INFO    did not arrive on {s.name} from {way[0]:F0} to {way[1]:F0}, stopped at {p.transform.position:F0}");
                    slopeOff += w.off; slopeSteps += w.steps; slopeGap = Mathf.Max(slopeGap, w.worstGap);
                }
        Check(slopeRuns > 0 && slopeArrived == slopeRuns && slopeOff == 0,
              $"steepest streets ({top[0].grade * 100f:0} % on {top[0].name}, then {string.Join(", ", top.Skip(1).Select(t => $"{t.grade * 100f:0} %"))}): " +
              $"{slopeArrived}/{slopeRuns} walked and run both ways, off the ground in {slopeOff} of {slopeSteps} steps, feet at most {slopeGap * 100f:0} cm up");

        // every bridge over the cutting: run across the deck and along the road beneath
        int decks = 0, decksOk = 0, under = 0, underOk = 0, deckOff = 0; float deckGap = 0f;
        foreach (var c in data.CrossingPoints())
        {
            foreach (bool sunk in new[] { false, true })
            {
                var line = Through(data, c, sunk, 30f);
                if (line == null) continue;
                var pts = line.Select(q => new Vector3(q.x, sunk ? SliceGeo.RoadSurfaceY(q.x, q.z, true) : SliceGeo.DeckY(q.x, q.z), q.z)).ToList();
                if (pts.Any(q => float.IsNaN(q.y))) continue;
                float lowest = float.MaxValue, highest = float.MinValue;
                var w = Follow(p, pts, true);
                // on the right level at the end, and never a drop to the road below on the way
                float endWant = pts[^1].y, end = p.transform.position.y;
                bool good = w.arrived && w.off == 0 && Mathf.Abs(end - endWant) < 0.5f;
                lowest = Mathf.Min(lowest, end); highest = Mathf.Max(highest, end);
                if (sunk) { under++; if (good) underOk++; } else { decks++; if (good) decksOk++; deckGap = Mathf.Max(deckGap, w.worstGap); }
                deckOff += w.off;
                if (!good) log.AppendLine($"INFO    {(sunk ? "under" : "on")} the bridge at {c.x:0},{c.z:0}: arrived {w.arrived}, off the ground {w.off} steps, worst {w.worstGap:0.00} m at {w.worstAt:F1}, ended {end:0.0} (want {endWant:0.0}) at {p.transform.position:F0}");
            }
        }
        Check(decks > 0 && decksOk == decks, $"bridge decks: {decksOk}/{decks} run across, always on the deck (feet at most {deckGap * 100f:0} cm up, {deckOff} steps off the ground)");
        Check(under > 0 && underOk == under, $"road under the bridges: {underOk}/{under} run through");

        // houses: running at a wall never gets inside
        int walls = 0, through = 0;
        foreach (var s in steep.Where((_, i) => i % Mathf.Max(1, steep.Count / 60) == 0))
        {
            Vector3 mid = Ground((s.a + s.b) * 0.5f), side = Vector3.Cross(Vector3.up, Flat(s.b - s.a).normalized);
            foreach (var dir in new[] { side, -side })
            {
                if (!Physics.Raycast(mid + Vector3.up, dir, out var hit, 25f, ~0, QueryTriggerInteraction.Ignore) || !hit.collider.name.EndsWith("_Buildings")) continue;
                walls++;
                Follow(p, new[] { mid, mid + dir * (hit.distance + 6f) }, true, 7f);
                Vector3 chest = p.transform.position + Vector3.up;
                bool past = Vector3.Dot(chest - hit.point, dir) > 0.1f && Physics.Linecast(mid + Vector3.up, chest, out var h2, ~0, QueryTriggerInteraction.Ignore)
                            && h2.collider.name.EndsWith("_Buildings") && Physics.OverlapSphere(chest, 0.2f).Any(k => k.name.EndsWith("_Buildings"));
                if (past) { through++; log.AppendLine($"INFO    inside a wall at {p.transform.position:F1}"); }
            }
        }
        Check(walls > 20 && through == 0, $"houses are solid: ran at {walls} walls, got into {through}");

        // off the map edge: put back
        p.Teleport(at, Quaternion.identity);
        for (int i = 0; i < 200; i++) p.Step(Dt);
        var c0 = p.GetComponent<CharacterController>();
        c0.enabled = false; p.transform.position += Vector3.down * 20f; c0.enabled = true;
        for (int i = 0; i < 300; i++) p.Step(Dt);
        Check((p.transform.position - at).magnitude < 3f, $"falling off the world puts the player back ({(p.transform.position - at).magnitude:0.0} m from where they stood)");
    });

    static Vector3 Ground(Vector3 v) { float y = SliceBenchmark.GroundY(v.x, v.z); return new Vector3(v.x, y, v.z); }

    /// <summary>Points every 4 m along the upper or lower road through a bridge crossing, reach metres each way.</summary>
    static List<Vector3> Through(SliceRoadData data, Vector3 c, bool sunk, float reach)
    {
        SliceRoadData.Road best = null; int bi = 0; float bd = 6f; Vector3 dir = default, on = default;
        foreach (var r in data.roads.Where(r => r.sunk == sunk && r.highway != null && SliceLanes.Classes.ContainsKey(r.highway)))
        {
            var pts = SliceRoadData.Points(r);
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 ab = pts[i] - pts[i - 1];
                float t = Mathf.Clamp01(Vector3.Dot(Flat(c) - pts[i - 1], ab) / Mathf.Max(0.01f, ab.sqrMagnitude));
                float d = (pts[i - 1] + ab * t - Flat(c)).magnitude;
                if (d < bd) { bd = d; best = r; bi = i; dir = ab.normalized; on = pts[i - 1] + ab * t; }
            }
        }
        if (best == null) return null;
        // follow the road's own line both ways
        var line = SliceRoadData.Points(best);
        List<Vector3> Walk(int from, int step, Vector3 start)
        {
            var res = new List<Vector3>(); float left = reach; Vector3 at = start;
            for (int i = from; i >= 0 && i < line.Count && left > 0f; i += step)
            {
                float seg = (line[i] - at).magnitude;
                for (float s = 4f; s < Mathf.Min(seg, left); s += 4f) res.Add(at + (line[i] - at) * (s / seg));
                if (seg <= left) res.Add(line[i]);
                left -= seg; at = line[i];
            }
            return res;
        }
        var fwd = Walk(bi, 1, on); var back = Walk(bi - 1, -1, on);
        back.Reverse();
        back.Add(on);
        back.AddRange(fwd);
        for (int i = back.Count - 1; i > 0; i--) if ((back[i] - back[i - 1]).magnitude < 0.5f) back.RemoveAt(i);
        return back.Count >= 3 ? back : null;
    }

    static void Picture(PlayerCharacter p, string name)
    {
        var cam = new GameObject("tmp cam").AddComponent<Camera>();
        Vector3 f = p.transform.forward;
        cam.transform.position = p.transform.position + Vector3.Cross(Vector3.up, f) * 3.2f + f * 1.2f + Vector3.up * 1.3f;
        cam.transform.LookAt(p.transform.position + Vector3.up * 0.9f);
        cam.fieldOfView = 42f;
        Vector3 seen = cam.WorldToViewportPoint(p.transform.position + Vector3.up * 0.9f);
        Bounds b = p.model.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((m, n) => { m.Encapsulate(n); return m; });
        float aside = Flat(b.center - p.transform.position).magnitude;
        Check(aside < 0.35f, $"{name}: the figure stands where the player is ({aside * 100f:0} cm between their middles; picture position {seen.x:0.00}, {seen.y:0.00}; model {b.center:F2}, player {p.transform.position:F2}, figure local {p.model.localPosition:F2})");
        Shoot(cam, $"{Folder}/{name}.png", 800, 800);
        Object.DestroyImmediate(cam.gameObject);
    }

    static void Shoot(Camera cam, string path, int w, int h)
    {
        Directory.CreateDirectory(Folder);
        var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }

    // ================================================================== 6.2 camera
    internal static bool CameraTests() => Report("On-foot camera test", "CameraTest.txt", () =>
    {
        var data = OpenMap();
        var p = PlayerBuilder.Make(Ground(new Vector3(-60f, 0f, -640f)), Quaternion.identity);
        p.Init();
        var main = Camera.main;
        var follow = main.GetComponent<CarCameraFollow>();
        if (follow) follow.enabled = false;
        var foot = main.GetComponent<FootCamera>();
        if (!foot) foot = main.gameObject.AddComponent<FootCamera>();
        foot.target = p;
        main.aspect = 16f / 9f;

        // open ground: full distance, player in the middle of the picture
        foot.Snap();
        for (int i = 0; i < 120; i++) foot.Step(Dt);
        Vector3 onScreen = main.WorldToViewportPoint(p.transform.position + Vector3.up);
        Check(foot.Current > foot.distance - 0.05f && onScreen.z > 0f && onScreen.x > 0.3f && onScreen.x < 0.7f && onScreen.y > 0.1f && onScreen.y < 0.9f,
              $"open ground: camera {foot.Current:0.0} m behind the player, who is at ({onScreen.x:0.00}, {onScreen.y:0.00}) of the picture");
        Shoot(main, $"{Folder}/camera_open.png", 1280, 720);

        // narrow galis: the tightest places between two walls along residential streets
        var narrow = new List<(float width, Vector3 at, Vector3 wall, string name)>();
        foreach (var r in data.roads.Where(r => r.highway == "residential" || r.highway == "service" || r.highway == "footway" || r.highway == "living_street"))
        {
            var pts = SliceRoadData.Points(r);
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 seg = pts[i] - pts[i - 1];
                if (seg.magnitude < 6f) continue;
                Vector3 side = Vector3.Cross(Vector3.up, seg.normalized);
                for (float s = 3f; s < seg.magnitude; s += 12f)
                {
                    Vector3 m = Ground(pts[i - 1] + seg.normalized * s);
                    if (float.IsNaN(m.y)) continue;
                    if (!Wall(m, side, out float right) || !Wall(m, -side, out float left)) continue;
                    // stand almost against the nearer wall
                    float near = Mathf.Min(left, right);
                    Vector3 stand = Ground(m + (right < left ? side : -side) * (near - PlayerBuilder.Radius - 0.05f));
                    if (float.IsNaN(stand.y) || Mathf.Abs(stand.y - m.y) > 1f) continue;
                    narrow.Add((left + right, stand, right < left ? side : -side, string.IsNullOrEmpty(r.name) ? r.highway : r.name));
                }
            }
        }
        var galis = narrow.OrderBy(n => n.width).Take(40).Concat(narrow.Where(n => n.name.StartsWith("Gali")).OrderBy(n => n.width).Take(40)).ToList();
        Check(galis.Count >= 40, $"{galis.Count} narrow places found (narrowest {galis.Min(g => g.width):0.0} m between the walls, {galis.Count(g => g.name.StartsWith("Gali"))} in named galis)");
        int frames = 0, bad = 0, hidden = 0;
        foreach (var g in galis) Sweep(p, foot, main, g.at, g.name, ref frames, ref bad, ref hidden);
        Check(bad == 0, $"galis: {frames} views turning right round while standing against the wall, {bad} clip a wall or look through one ({hidden} so close that the figure is hidden)");
        // The check itself must notice a camera that ignores walls.
        int blind = 0, blindFrames = 0;
        foreach (var g in galis.Take(20))
        {
            p.Teleport(g.at, Quaternion.identity);
            foot.Snap();
            for (int a = 0; a < 36; a++)
            {
                foot.yaw = a * 10f;
                foot.Step(Dt);
                main.transform.position = foot.Pivot + main.transform.rotation * Vector3.back * foot.distance;
                blindFrames++;
                if (Clips(p, foot, main, out _)) blind++;
            }
        }
        Check(blind > blindFrames / 10, $"control: with wall avoidance off the same check finds {blind} clipped views of {blindFrames}");
        var pick = galis[0];
        p.Teleport(pick.at, Quaternion.LookRotation(pick.wall));
        foot.Snap();
        foot.yaw = p.transform.eulerAngles.y + 100f;
        for (int i = 0; i < 60; i++) foot.Step(Dt);
        Shoot(main, $"{Folder}/camera_gali.png", 1280, 720);

        // walking along a gali with the camera turning
        int walkFrames = 0, walkBad = 0;
        foreach (var g in galis.Take(12))
        {
            p.Teleport(g.at, Quaternion.LookRotation(Vector3.Cross(g.wall, Vector3.up)));
            foot.Snap();
            for (int i = 0; i < 360; i++)
            {
                p.wish = Quaternion.Euler(0f, 40f * Mathf.Sin(i * 0.02f), 0f) * Vector3.Cross(g.wall, Vector3.up);
                p.run = i > 180;
                p.Step(Dt);
                foot.yaw += 1.5f;
                foot.pitch = 15f + 35f * Mathf.Sin(i * 0.05f);
                foot.Step(Dt);
                walkFrames++;
                if (Clips(p, foot, main, out string why) && ++walkBad <= 5) log.AppendLine($"INFO    walking in {g.name}: {why}");
            }
        }
        p.wish = Vector3.zero;
        Check(walkBad == 0, $"walking and running through galis: {walkBad} of {walkFrames} frames clip");

        // under and on the 7th Avenue bridges
        foreach (bool sunk in new[] { true, false })
        {
            int places = 0; frames = bad = hidden = 0;
            foreach (var c in data.CrossingPoints())
            {
                float y = sunk ? SliceGeo.RoadSurfaceY(c.x, c.z, true) : SliceGeo.DeckY(c.x, c.z);
                if (float.IsNaN(y)) continue;
                places++;
                Sweep(p, foot, main, new Vector3(c.x, y, c.z), sunk ? "underpass" : "bridge", ref frames, ref bad, ref hidden);
            }
            Check(places > 0 && bad == 0, $"{(sunk ? "under" : "on")} the bridges: {places} places, {frames} views, {bad} clip the deck, a wall or the ground");
        }
        float low = SliceGeo.RoadSurfaceY(22f, 728f, true);
        p.Teleport(new Vector3(10f, low, 745f), Quaternion.LookRotation(new Vector3(-24f, 0f, 36f)));
        for (int i = 0; i < 30; i++) p.Step(Dt);
        foot.Snap();
        for (int i = 0; i < 60; i++) foot.Step(Dt);
        Shoot(main, $"{Folder}/camera_underpass.png", 1280, 720);
    });

    static bool Wall(Vector3 at, Vector3 dir, out float d)
    {
        d = 0f;
        if (!Physics.Raycast(at + Vector3.up * 1.2f, dir, out var hit, 14f, ~0, QueryTriggerInteraction.Ignore) || !hit.collider.name.EndsWith("_Buildings")) return false;
        d = hit.distance;
        return d > 0.4f;
    }

    static void Sweep(PlayerCharacter p, FootCamera foot, Camera cam, Vector3 at, string name, ref int frames, ref int bad, ref int hidden)
    {
        p.Teleport(at, Quaternion.identity);
        for (int i = 0; i < 20; i++) { p.wish = Vector3.zero; p.Step(Dt); }
        foot.Snap();
        foreach (float pitch in new[] { -35f, -10f, 12f, 40f, 65f })
        {
            foot.pitch = pitch;
            for (int a = 0; a < 72; a++)
            {
                foot.yaw = a * 5f;
                foot.Step(Dt * 4f);
                frames++;
                if (foot.Current <= 0.7f) hidden++;
                if (Clips(p, foot, cam, out string why) && ++bad <= 8)
                    log.AppendLine($"INFO    {name} at {p.transform.position:F1}, yaw {foot.yaw:0}, pitch {pitch:0}: {why}");
            }
        }
    }

    /// <summary>True when the camera sees through something: a surface between it and the player, or one cutting its near plane.</summary>
    static bool Clips(PlayerCharacter p, FootCamera foot, Camera cam, out string why)
    {
        why = null;
        bool Solid(Collider c) => !c.transform.IsChildOf(p.transform) && !(c.attachedRigidbody && c.attachedRigidbody.isKinematic);
        Vector3 at = cam.transform.position, line = at - foot.Pivot;
        if (line.magnitude > 0.01f)
            foreach (var h in Physics.RaycastAll(foot.Pivot, line.normalized, line.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (Solid(h.collider)) { why = $"{h.collider.name} stands between the player and the camera ({foot.Current:0.00} m)"; return true; }
        float n = cam.nearClipPlane, hh = n * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), hw = hh * cam.aspect;
        foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
        {
            Vector3 corner = cam.transform.TransformPoint(new Vector3(sx * hw, sy * hh, n));
            foreach (var h in Physics.RaycastAll(at, (corner - at).normalized, (corner - at).magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (Solid(h.collider)) { why = $"{h.collider.name} cuts the near plane ({foot.Current:0.00} m)"; return true; }
        }
        return false;
    }
}
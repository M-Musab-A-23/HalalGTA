using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// Frame-rate check for the Islamabad slice. Does nothing unless the player is started with
///     -margalla-bench "output folder"
/// Then it takes over the main camera, flies fixed routes at driving height (2 m above the ground,
/// found by raycast) through the busiest chunks, holds two wide overview shots (worst case:
/// everything in view), writes MapBenchmark.txt to the folder and quits.
/// Exit code 0 = ran to the end, 3 = ground not found / setup failure.
/// </summary>
public class SliceBenchmark : MonoBehaviour
{
    public float halfSize = 1000f;   // slice is 2 x 2 km around the origin
    public float driveSpeed = 16.7f; // m/s, ~60 km/h
    public float warmupSeconds = 3f;

    struct Segment
    {
        public string name;
        public List<float> frameMs;
    }

    string outDir;
    readonly List<Segment> results = new();
    readonly StringBuilder slowLog = new();

    void Awake()
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-margalla-bench");
        if (i < 0) { enabled = false; return; }
        outDir = i + 1 < args.Length ? args[i + 1] : ".";
        Directory.CreateDirectory(outDir);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        // Stop the chase camera and the player input fighting the benchmark camera.
        foreach (var f in FindObjectsByType<CarCameraFollow>(FindObjectsSortMode.None)) f.enabled = false;
        foreach (var f in FindObjectsByType<FootCamera>(FindObjectsSortMode.None)) f.enabled = false;
        foreach (var d in FindObjectsByType<PlayerDriver>(FindObjectsSortMode.None)) d.enabled = false;
        foreach (var p in FindObjectsByType<PlayerCharacter>(FindObjectsSortMode.None)) p.acceptInput = false;
        StartCoroutine(Run());
    }

    /// <summary>Highest drivable surface (ground, road, path, green) at x,z; rooftops are ignored.</summary>
    public static float GroundY(float x, float z)
    {
        float best = float.NaN;
        foreach (var hit in Physics.RaycastAll(new Vector3(x, 2000f, z), Vector3.down, 4000f, ~0, QueryTriggerInteraction.Ignore))
        {
            string n = hit.collider.name;
            bool surface = n.EndsWith("_Ground") || n.EndsWith("_Roads") || n.EndsWith("_Paths") || n.EndsWith("_Green");
            if (surface && (float.IsNaN(best) || hit.point.y > best)) best = hit.point.y;
        }
        return best;
    }

    IEnumerator Run()
    {
        // The road network is built by SliceNetwork in its Awake; wait one frame so it exists.
        yield return null;
        // Street detail (paint, trees, lamps) builds a few milliseconds per frame after loading: wait for it.
        float waitFrom = Time.realtimeSinceStartup;
        while (StreetDetail.Instance && !StreetDetail.Instance.Ready && Time.realtimeSinceStartup - waitFrom < 60f) yield return null;
        var cam = Camera.main;
        if (cam == null) { Finish("no main camera", 3); yield break; }
        float h = halfSize * 0.85f;

        // Drive routes. With a lane graph in the scene the camera follows real roads (about 1.5 km
        // from three different starts); otherwise straight lines across the densest chunks.
        var starts = new (string name, Vector2 a, Vector2 b)[]
        {
            ("SW->NE (F-7 to F-6, across Jinnah Ave)", new Vector2(-h, -h), new Vector2(h, h)),
            ("NW->SE (F-7 houses to G-6)",              new Vector2(-h, h), new Vector2(h, -h)),
            ("west->east through the middle",           new Vector2(-h, 0), new Vector2(h, 0)),
            ("Faisal-Masjid approach",                  new Vector2(-2350, 850), new Vector2(-1200, 100)),
            ("Monument approach",                       new Vector2(150, -2700), new Vector2(300, -1100)),
        };
        var lanes = FindObjectsByType<LaneNode>(FindObjectsSortMode.None);
        var routes = new List<(string name, List<Vector3> pts)>();
        foreach (var (name, a, b) in starts)
        {
            var road = lanes.Length > 0 ? LaneRoute(lanes, new Vector3(a.x, 0, a.y), routes.Count < 3 ? 1500f : 900f, routes.Count + 1) : null;
            if (road != null) routes.Add(($"Drive along roads from the {(name.Contains("->") ? name.Split(' ')[0].Split('-')[0] : name.Split(' ')[0])} start", road));
            else routes.Add(($"Drive straight {name}", new List<Vector3> { new(a.x, float.NaN, a.y), new(b.x, float.NaN, b.y) }));
        }

        // Warm up (shader compile, first-frame hitches) - not measured.
        cam.transform.position = new Vector3(0, GroundY(0, 0) + 2f, 0);
        float t0 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t0 < warmupSeconds) yield return null;
        agentsAtStart = FindObjectsByType<TrafficAgent>(FindObjectsSortMode.None).ToDictionary(t => t, t => t.transform.position);

        foreach (var (name, pts) in routes)
        {
            var seg = new Segment { name = name, frameMs = new List<float>() };
            float length = 0;
            for (int i = 1; i < pts.Count; i++) length += Vector3.Distance(Flat(pts[i - 1]), Flat(pts[i]));
            float travelled = 0, lastY = float.NaN;
            Vector3 look = Vector3.forward;
            bool shot = false;
            while (travelled < length)
            {
                yield return null;
                seg.frameMs.Add(Time.unscaledDeltaTime * 1000f);
                if (Time.unscaledDeltaTime > 0.033f && slowLog.Length < 3000)
                    slowLog.Append($" {seg.name.Split(' ')[^2]}@{travelled:0}m/{Time.realtimeSinceStartup:0}s:{Time.unscaledDeltaTime * 1000f:0}");
                travelled += driveSpeed * Time.unscaledDeltaTime;
                var (p, dir) = Along(pts, Mathf.Min(travelled, length));
                float y = float.IsNaN(p.y) ? GroundY(p.x, p.z) : p.y;
                if (float.IsNaN(y)) y = float.IsNaN(lastY) ? 0f : lastY;
                lastY = float.IsNaN(lastY) ? y : Mathf.Lerp(lastY, y, 0.3f);
                look = Vector3.Slerp(look, dir, 0.08f);          // smooth the view through bends
                cam.transform.SetPositionAndRotation(new Vector3(p.x, lastY + 2f, p.z), Quaternion.LookRotation(look + Vector3.down * 0.03f));
                if (!shot && travelled > length * 0.5f) { Shot(results.Count); shot = true; }
            }
            results.Add(seg);
        }

        // Night: the second route again after dark (lit windows and signs, street lamps, headlights).
        if (DayNight.Current && routes.Count > 1)
        {
            DayNight.Current.fixedHour = 21.5f;
            float nightFrom = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - nightFrom < 2f) yield return null;
            var (rname, pts) = routes[1];
            var seg = new Segment { name = "Night: " + rname, frameMs = new List<float>() };
            float length = 0;
            for (int i = 1; i < pts.Count; i++) length += Vector3.Distance(Flat(pts[i - 1]), Flat(pts[i]));
            length = Mathf.Min(length, 900f);
            float travelled = 0, lastY = float.NaN;
            Vector3 look = Vector3.forward;
            bool shot = false;
            while (travelled < length)
            {
                yield return null;
                seg.frameMs.Add(Time.unscaledDeltaTime * 1000f);
                if (Time.unscaledDeltaTime > 0.033f && slowLog.Length < 3000)
                    slowLog.Append($" {seg.name.Split(' ')[^2]}@{travelled:0}m/{Time.realtimeSinceStartup:0}s:{Time.unscaledDeltaTime * 1000f:0}");
                travelled += driveSpeed * Time.unscaledDeltaTime;
                var (p, dir) = Along(pts, Mathf.Min(travelled, length));
                float y = float.IsNaN(p.y) ? GroundY(p.x, p.z) : p.y;
                if (float.IsNaN(y)) y = float.IsNaN(lastY) ? 0f : lastY;
                lastY = float.IsNaN(lastY) ? y : Mathf.Lerp(lastY, y, 0.3f);
                look = Vector3.Slerp(look, dir, 0.08f);
                cam.transform.SetPositionAndRotation(new Vector3(p.x, lastY + 2f, p.z), Quaternion.LookRotation(look + Vector3.down * 0.03f));
                if (!shot && travelled > length * 0.5f) { Shot(results.Count); shot = true; }
            }
            results.Add(seg);
            DayNight.Current.fixedHour = -1f;
        }

        // Worst case: high corner views with the whole slice in the frustum.
        foreach (var (name, pos) in new[] { ("Overview from SW corner, 120 m up", new Vector3(-h, 120, -h)),
                                            ("Overview from NE corner, 120 m up", new Vector3(h, 120, h)) })
        {
            var seg = new Segment { name = name, frameMs = new List<float>() };
            float gy = GroundY(pos.x, pos.z);
            cam.transform.position = new Vector3(pos.x, (float.IsNaN(gy) ? 0 : gy) + pos.y, pos.z);
            cam.transform.LookAt(new Vector3(0, cam.transform.position.y - 160f, 0));
            float s = Time.realtimeSinceStartup;
            bool shot = false;
            while (Time.realtimeSinceStartup - s < 8f)
            {
                yield return null;
                seg.frameMs.Add(Time.unscaledDeltaTime * 1000f);
                cam.transform.RotateAround(new Vector3(0, cam.transform.position.y, 0), Vector3.up, 6f * Time.unscaledDeltaTime);
                if (!shot && Time.realtimeSinceStartup - s > 4f) { Shot(results.Count); shot = true; }
            }
            results.Add(seg);
        }
        Finish(null, 0);
    }

    Dictionary<TrafficAgent, Vector3> agentsAtStart = new();

    // Longest time each AI car stood within 5 m of one spot, whatever the reason.
    readonly Dictionary<TrafficAgent, (Vector3 at, float since)> stood = new();
    readonly HashSet<TrafficAgent> longStops = new();
    void FixedUpdate()
    {
        foreach (var a in agentsAtStart.Keys)
        {
            if (!a) continue;
            Vector3 p = a.transform.position;
            if (!stood.TryGetValue(a, out var s) || (p - s.at).sqrMagnitude > 25f) stood[a] = (p, Time.time);
            else if (Time.time - s.since > 60f && longStops.Add(a))
                Debug.Log($"Standing for a minute: {a.name} at {p:F1}, wants {a.DesiredSpeedKmh:0} km/h, target {(a.target ? a.target.name : "-")}");
        }
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    /// <summary>Follows the lane graph from the node nearest `from` for about `length` metres.</summary>
    static List<Vector3> LaneRoute(LaneNode[] lanes, Vector3 from, float length, int seed)
    {
        var start = lanes.Where(n => n.next.Count > 0).OrderBy(n => (Flat(n.transform.position) - Flat(from)).sqrMagnitude).FirstOrDefault();
        if (!start) return null;
        var rng = new System.Random(seed);
        var pts = new List<Vector3> { start.transform.position };
        float total = 0;
        var node = start;
        for (int guard = 0; guard < 5000 && total < length; guard++)
        {
            var next = node.PickNext(rng);
            if (!next) break;
            total += Vector3.Distance(Flat(node.transform.position), Flat(next.transform.position));
            pts.Add(next.transform.position);
            node = next;
        }
        return total > length * 0.5f ? pts : null;
    }

    /// <summary>Point and direction at distance d along a polyline.</summary>
    static (Vector3 p, Vector3 dir) Along(List<Vector3> pts, float d)
    {
        for (int i = 1; i < pts.Count; i++)
        {
            Vector3 a = pts[i - 1], b = pts[i];
            float seg = Vector3.Distance(Flat(a), Flat(b));
            if (d <= seg || i == pts.Count - 1)
            {
                float t = seg > 0 ? Mathf.Clamp01(d / seg) : 0f;
                Vector3 dir = Flat(b - a);
                return (Vector3.Lerp(a, b, t), dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward);
            }
            d -= seg;
        }
        return (pts[^1], Vector3.forward);
    }

    /// <summary>Screenshot of what the measured frames show (one per segment), to check the numbers
    /// against the picture. Taken at the end of the frame; one hitch frame per segment is accepted.</summary>
    void Shot(int index) => ScreenCapture.CaptureScreenshot(Path.Combine(outDir, $"segment_{index + 1}.png"));

    static string Stats(List<float> ms)
    {
        if (ms.Count == 0) return "no frames";
        var sorted = ms.OrderBy(x => x).ToList();
        float avg = ms.Average();
        float p99 = sorted[Mathf.Clamp(Mathf.CeilToInt(sorted.Count * 0.99f) - 1, 0, sorted.Count - 1)];
        int over33 = ms.Count(x => x > 33.4f);
        return $"avg {1000f / avg:0.0} fps ({avg:0.0} ms) | 1% low {1000f / p99:0.0} fps ({p99:0.0} ms) | " +
               $"worst {sorted[^1]:0.0} ms | frames {ms.Count} | frames over 33 ms: {over33} ({100f * over33 / ms.Count:0.0}%)";
    }

    void Finish(string error, int code)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Islamabad slice frame-rate check");
        sb.AppendLine($"Date: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceType})");
        sb.AppendLine($"CPU: {SystemInfo.processorType} x{SystemInfo.processorCount}, RAM {SystemInfo.systemMemorySize} MB");
        sb.AppendLine($"Resolution: {Screen.width}x{Screen.height}, quality '{QualitySettings.names[QualitySettings.GetQualityLevel()]}', " +
                      $"shadows {QualitySettings.shadows} / {QualitySettings.shadowDistance} m, AA {QualitySettings.antiAliasing}x, vsync off");
        var all = results.SelectMany(r => r.frameMs).ToList();
        if (error != null) sb.AppendLine("ERROR: " + error);
        foreach (var r in results) sb.AppendLine($"{r.name}: {Stats(r.frameMs)}");
        sb.AppendLine($"ALL: {Stats(all)}");
        if (all.Count > 0)
        {
            float avgFps = 1000f / all.Average();
            string verdict = avgFps >= 45 ? "GOOD (>= 45 fps avg)" : avgFps >= 30 ? "OK (30-45 fps avg)" : "TOO SLOW (< 30 fps avg)";
            sb.AppendLine("VERDICT: " + verdict);
        }
        if (slowLog.Length > 0) sb.AppendLine("Slow frames (route@metres/seconds since start:ms):" + slowLog);
        sb.AppendLine($"Memory: total allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576} MB");

        // Evidence that AI traffic really ran in the built player during the measurement.
        var agents = FindObjectsByType<TrafficAgent>(FindObjectsSortMode.None);
        if (agents.Length > 0)
        {
            int moved = agentsAtStart.Count(kv => kv.Key && (kv.Key.transform.position - kv.Value).magnitude > 100f);
            float avg = agents.Average(a => a.GetComponent<CarController>() ? a.GetComponent<CarController>().SpeedKmh : 0f);
            var spawner = FindFirstObjectByType<TrafficSpawner>();
            sb.AppendLine($"Traffic: {agents.Length} AI cars, {moved}/{agentsAtStart.Count} moved more than 100 m during the run, " +
                          $"average speed now {avg:0} km/h, {longStops.Count} stood in one place for a minute" +
                          (spawner ? $"; recycled {spawner.LeftMapCount} left map, {spawner.StuckCount} stuck, {spawner.DeadEndCount} out of lane" : ""));
        }
        else sb.AppendLine("Traffic: none in this scene");
        var walkers = FindObjectsByType<PedestrianWalker>(FindObjectsSortMode.None);
        if (walkers.Length > 0)
            sb.AppendLine($"Pedestrians: {walkers.Length}, {walkers.Count(w => w.Walked > 50f)} walked more than 50 m, " +
                          $"average {walkers.Average(w => w.Walked) / Mathf.Max(1f, Time.realtimeSinceStartup):0.00} m/s over the run");
        File.WriteAllText(Path.Combine(outDir, "MapBenchmark.txt"), sb.ToString());
        Debug.Log(sb.ToString());
        Application.Quit(code);
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Plays the delivery job in the editor's play mode, in the real frame loop with traffic and people:
/// walks to the player's car, drives to the pickup, takes the parcel (what J does), drives the route and
/// delivers from the car; then the next route, delivered on foot; then the first route again. Watches
/// trust, the parcel, the fare, the save file and the console. Open the map scene, press play, then call
/// Begin(); the report is Verification/Jobs/PlayTest.txt, with screenshots beside it. The save goes to
/// Verification/Jobs/play_save.json, never to the game's own save.
/// </summary>
public static class JobPlayTest
{
    const string Folder = "Verification/Jobs", ReportPath = Folder + "/PlayTest.txt";
    enum Part { ToCar, ToPickup, Take, Route, OutOfCar, WalkIn, Done }

    static PlayerCharacter p; static PlayerDriver d; static FootCamera foot; static CarController own; static JobBoard board;
    static TrafficSpawner spawner; static RouteFollower follow;
    // The driver is steered every physics step (FixedStepHook), while Drive() keeps being called: an
    // editor stall then cannot leave stale throttle on the car (it once ran red lights that way).
    static FixedStepHook hook;
    static int driveFrame = -10;
    static void OnFixed(float dt) { if (follow != null && Time.frameCount - driveFrame <= 2) follow.Drive(dt); }
    static Part part; static float partSince, began, limit; static int frames, errors, rescues, shots, wantDeliveries;
    static float worstFrame, driven, walked, stuckFor; static Vector3 last, stuckAt;
    static readonly List<string> notes = new();
    static readonly List<(int route, bool inCar, JobBoard.Summary s, int incidents)> results = new();
    static int legAtTake, delivered0;
    public static bool Running { get; private set; }

    static string SavePath => Path.GetFullPath(Folder + "/play_save.json");

    public static string Begin(float seconds = 900f, int deliveries = 3)
    {
        if (!Application.isPlaying) return "not in play mode";
        board = Object.FindFirstObjectByType<JobBoard>();
        if (!board || board.Legs == null || board.Legs.Count == 0) return "no job board with routes in the scene";
        var menu = GameMenu.Current;
        if (menu) menu.Close();                             // past the title menu, as a player pressing Continue
        d = board.player; p = d.GetComponent<PlayerCharacter>(); foot = d.footCamera;
        own = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0];
        spawner = Object.FindFirstObjectByType<TrafficSpawner>();
        Directory.CreateDirectory(Folder);
        foreach (var f in Directory.GetFiles(Folder, "play_*.png")) File.Delete(f);
        if (File.Exists(SavePath)) File.Delete(SavePath);
        SaveStore.PathOverride = SavePath;
        board.saving = true;
        board.LoadSave();                                   // fresh: Rs 0, trust 50, route 1
        frames = errors = rescues = shots = 0; worstFrame = driven = walked = 0f;
        notes.Clear(); results.Clear();
        wantDeliveries = deliveries;
        p.acceptInput = false; foot.acceptInput = false;
        began = Time.time; limit = seconds; last = p.transform.position; stuckAt = last; stuckFor = 0f;
        Running = true;
        Application.logMessageReceived += Log;
        EditorApplication.update += Tick;
        FixedStepHook.Step -= OnFixed;
        FixedStepHook.Step += OnFixed;
        driveFrame = -10;
        hook = new GameObject("Test driver step") { hideFlags = HideFlags.DontSave }.AddComponent<FixedStepHook>();
        Go(Part.ToCar);
        Note($"start: {board.Status()}; save file {SavePath} ({board.SaveNote})");
        return $"started: {board.Legs.Count} routes, saving to {SavePath}";
    }

    static void Log(string text, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        errors++;
        Note($"{type}: {text} {stack.Split('\n').FirstOrDefault()}");
    }

    static void Note(string s) { if (notes.Count < 60) notes.Add($"{Time.time - began:0} s: {s}"); }
    static bool shotHere;
    static void Go(Part next) { shotHere = false; part = next; partSince = Time.time; stuckFor = 0f; stuckAt = p.transform.position; }
    static float In => Time.time - partSince;
    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    static void Shot(string name)
    {
        shots++;
        ScreenCapture.CaptureScreenshot($"{Folder}/play_{shots}_{name}.png");
    }

    static int lastFrame = -1;
    static void Tick()
    {
        if (!Application.isPlaying) { Stop("play mode ended"); return; }
        if (Time.frameCount == lastFrame || EditorApplication.isPaused) return;
        lastFrame = Time.frameCount;
        frames++;
        if (frames > 5) worstFrame = Mathf.Max(worstFrame, Time.deltaTime);
        float moved = Flat(p.transform.position - last).magnitude;
        if (d.Vehicle) { if (moved < 5f) driven += moved; } else if (moved < 2f) walked += moved;
        last = p.transform.position;
        Act();
        if (part == Part.Done) Stop(null);
        else if (Time.time - began > limit) Stop("ran out of time");
    }

    static void Act()
    {
        Vector3 at = p.transform.position;
        switch (part)
        {
            case Part.ToCar:
            {
                Vector3 to = Flat(own.transform.position - at);
                if (d.Nearest() == own && In > 0.5f)
                {
                    p.wish = Vector3.zero;
                    if (d.TryEnter())
                    {
                        if (results.Count == 0) { OntoLane(); Shot("start"); }       // only out of the car park
                        StartDrive(board.Job.pickup.lanes);
                        Go(Part.ToPickup);
                    }
                    else Note("could not get in: " + d.Message);
                    break;
                }
                p.run = false;
                p.wish = Detour(at, to.normalized);
                if (In > 60f) { Note("did not reach the car; put beside it"); if (ExitSpot.Find(own, out var f)) p.Teleport(f, Quaternion.identity); Go(Part.ToCar); }
                break;
            }
            case Part.ToPickup:
                if (Drive() && own.SpeedKmh < 1f)
                {
                    Go(Part.Take);
                }
                break;
            case Part.Take:
                own.throttle = 0f; own.brake = 1f;
                if (In < 0.6f) break;
                if (!shotHere) { shotHere = true; Shot("at_pickup"); }               // the offer line with the fare
                if (In < 1.5f) break;
                legAtTake = board.LegIndex; delivered0 = board.Delivered;
                if (board.TryAccept())                                              // what the J key does
                {
                    Note($"route {legAtTake + 1}: parcel taken at {board.Job.pickup.name}, {Flat(own.transform.position - board.Job.pickup.point).magnitude:0.0} m from the beacon; {board.Job.allowance:0} s allowed");
                    follow = new RouteFollower(own, board.Job.path);
                    Go(Part.Route);
                }
                else if (In > 4f) { Note($"could not take the parcel: {board.Message}; {board.Objective()}"); StartDrive(board.Job.pickup.lanes); Go(Part.ToPickup); }
                break;
            case Part.Route:
            {
                bool onFoot = results.Count % 3 == 1;                   // the second delivery is made on foot
                if (In > 20f && !shotHere) { shotHere = true; Shot("carrying"); }
                if (board.Delivered > delivered0) { Delivered(true); break; }
                if (board.Now != JobBoard.State.Carrying) { Note($"the job ended without delivery: {board.Message}"); results.Add((legAtTake + 1, true, board.Last, board.Incidents)); Next(); break; }
                bool there = Drive();
                if (onFoot && follow.Left < 12f) { driveFrame = -10; own.throttle = 0f; own.brake = 1f; if (own.SpeedKmh < 1f) Go(Part.OutOfCar); }
                else if (there) { own.throttle = 0f; own.brake = 1f; if (In > 1f && own.SpeedKmh < 0.5f && board.Delivered == delivered0 && (stuckFor += Time.deltaTime) > 3f) Note($"stopped at the end of the route but not delivered, {Flat(own.transform.position - board.Job.dropoff.point).magnitude:0.0} m from the beacon"); }
                break;
            }
            case Part.OutOfCar:
                own.brake = 1f;
                if (board.Delivered > delivered0) { Delivered(true); break; }
                if (d.TryExit()) { Go(Part.WalkIn); break; }
                if (In > 3f) { Note("no safe place to get out here; drives on to the end"); follow = new RouteFollower(own, board.Job.path); Go(Part.Route); partSince -= 1000f; }
                break;
            case Part.WalkIn:
            {
                if (board.Delivered > delivered0) { Delivered(false); break; }
                Vector3 to = Flat(board.Job.dropoff.point - at);
                p.run = to.magnitude > 8f;
                p.wish = Detour(at, to.normalized);
                if (In > 60f) { Note($"could not walk to the drop-off, {to.magnitude:0} m left"); Go(Part.ToCar); }
                break;
            }
        }
        if (p.OnFoot) { foot.yaw = Mathf.MoveTowardsAngle(foot.yaw, Quaternion.LookRotation(p.transform.forward).eulerAngles.y, 90f * Time.deltaTime); foot.pitch = 14f; }
    }

    static void Delivered(bool inCar)
    {
        var s = board.Last;
        results.Add((legAtTake + 1, inCar && d.Vehicle, s, board.Incidents));
        Note($"route {legAtTake + 1} delivered {(d.Vehicle ? "from the car" : "on foot")}: {string.Join(" | ", s.Lines())}");
        Shot("summary");
        Next();
    }

    static void Next()
    {
        if (results.Count >= wantDeliveries) { Go(Part.Done); return; }
        if (d.Vehicle) { StartDrive(board.Job.pickup.lanes); Go(Part.ToPickup); }
        else Go(Part.ToCar);
    }

    /// <summary>Follows the current path; true at its end. Gets going again if stuck for long.</summary>
    static bool Drive()
    {
        driveFrame = Time.frameCount;          // steered in OnFixed, every physics step
        if (!hook) hook = new GameObject("Test driver step") { hideFlags = HideFlags.DontSave }.AddComponent<FixedStepHook>();   // a scene load removes it
        Vector3 at = own.transform.position;
        if ((at - stuckAt).sqrMagnitude > 16f || follow.Queued || follow.HeldBySignal || follow.Arrived) { stuckAt = at; stuckFor = 0f; }
        else if ((stuckFor += Time.deltaTime) > 25f)
        {
            rescues++; stuckFor = 0f;
            Note($"no progress for 25 s at {at:F0}; set back on its lane");
            var path = follow.Path;
            int i = Mathf.Min(follow.Index + 1, path.Count - 2);
            Place(path[i].transform.position, path[i + 1].transform.position - path[i].transform.position);
            follow = new RouteFollower(own, path.Skip(i).ToList());
        }
        return follow.Arrived;
    }

    static void StartDrive(List<LaneNode> to)
    {
        var from = LaneRoute.Near(spawner.spawnNodes.Concat(FindLanes()), own.transform.position, 12f).Where(n => Vector3.Dot(Flat(n.next[0].transform.position - n.transform.position), Flat(own.transform.forward)) > 0f).Take(3).ToList();
        var path = from.Count > 0 ? LaneRoute.Find(from, to, out _) : null;
        if (path == null) { Note($"no lane path from {own.transform.position:F0}; set on the nearest lane"); OntoLane(); path = LaneRoute.Find(new[] { lane }, to, out _); }
        follow = new RouteFollower(own, path);
    }

    static LaneNode[] lanes;
    static IEnumerable<LaneNode> FindLanes() => lanes ??= Object.FindObjectsByType<LaneNode>(FindObjectsSortMode.None).Where(n => n.next.Count > 0).ToArray();
    static LaneNode lane;

    /// <summary>
    /// Sets the car on the nearest free lane, pointing along it. Driving out of the car park by hand is
    /// covered by playing with real keys; this run is about the delivery among traffic.
    /// </summary>
    static void OntoLane()
    {
        lane = FindLanes().OrderBy(n => (n.transform.position - own.transform.position).sqrMagnitude)
            .FirstOrDefault(n => !Physics.CheckSphere(n.transform.position + Vector3.up * 1.6f, 1.3f, ~0, QueryTriggerInteraction.Ignore)
                                 && spawner.spawned.All(a => !a || (a.transform.position - n.transform.position).sqrMagnitude > 200f));
        Place(lane.transform.position, lane.next[0].transform.position - lane.transform.position);
        Note($"car set on the lane at {lane.transform.position:F0}, {Flat(lane.transform.position - p.transform.position).magnitude:0} m from the car park");
    }

    static void Place(Vector3 at, Vector3 dir)
    {
        own.transform.SetPositionAndRotation(at + Vector3.up * 0.3f, Quaternion.LookRotation(Flat(dir)));
        own.Body.position = own.transform.position; own.Body.rotation = own.transform.rotation;
        own.Body.linearVelocity = own.Body.angularVelocity = Vector3.zero;
    }

    /// <summary>Straight on, or along whatever stands in the way.</summary>
    static Vector3 Detour(Vector3 at, Vector3 dir)
    {
        if ((at - stuckAt).sqrMagnitude > 1f) { stuckAt = at; stuckFor = 0f; }
        else if ((stuckFor += Time.deltaTime) > 2f) { stuckFor = 0f; dir = Quaternion.Euler(0f, 90f, 0f) * dir; }
        for (int k = 0; k < 9; k++)
        {
            float turn = (k + 1) / 2 * 22.5f * (k % 2 == 0 ? 1f : -1f);
            Vector3 way = Quaternion.Euler(0f, turn, 0f) * dir;
            if (!Physics.SphereCast(at + Vector3.up * 0.9f, 0.3f, way, out var h, 1.3f, ~0, QueryTriggerInteraction.Ignore) || ExitSpot.IsGround(h.collider)) return way;
        }
        return Quaternion.Euler(0f, 120f, 0f) * dir;
    }

    static void Stop(string why)
    {
        EditorApplication.update -= Tick;
        FixedStepHook.Step -= OnFixed;
        if (hook) UnityEngine.Object.Destroy(hook.gameObject);
        Application.logMessageReceived -= Log;
        Running = false;
        if (Application.isPlaying) { own.throttle = 0f; own.brake = 1f; p.wish = Vector3.zero; p.acceptInput = true; foot.acceptInput = true; }
        float t = Mathf.Max(1f, (Application.isPlaying ? Time.time : began + limit) - began);
        var saved = File.Exists(SavePath) ? SaveStore.Load(SavePath, out _) : null;
        int onTime = results.Count(r => r.s != null && r.s.delivered && r.s.onTime);
        bool inCar = results.Any(r => r.s != null && r.s.delivered && r.inCar), onFoot = results.Any(r => r.s != null && r.s.delivered && !r.inCar);
        bool savedOk = saved != null && board && saved.wallet == board.Wallet && saved.jobsDone == board.JobsDone && saved.trust == board.TrustScore;
        int incidents = results.Sum(r => r.incidents);
        bool ok = why == null && errors == 0 && onTime == wantDeliveries && inCar && onFoot && savedOk && incidents == 0 && rescues == 0;
        var sb = new StringBuilder();
        sb.AppendLine($"Live delivery play test - {(ok ? "PASS" : "FAIL")}  ({System.DateTime.Now:yyyy-MM-dd HH:mm}){(why == null ? "" : "  " + why)}");
        sb.AppendLine($"INFO  {t:0} s, {frames} frames ({frames / t:0} fps in the editor, longest frame {worstFrame * 1000f:0} ms); driven {driven / 1000f:0.0} km, on foot {walked:0} m; errors {errors}; set back on the lane {rescues} times");
        foreach (var (route, car, s, inc) in results)
            sb.AppendLine($"{(s != null && s.delivered && s.onTime && inc == 0 ? "PASS" : "FAIL")}  route {route}, {(car ? "from the car" : "on foot")}: {(s == null ? "no result" : string.Join(" | ", s.Lines()))}; incidents {inc}");
        sb.AppendLine($"{(onTime == wantDeliveries ? "PASS" : "FAIL")}  {onTime} of {wantDeliveries} deliveries on time; delivered from the car {inCar}, on foot {onFoot}");
        sb.AppendLine($"{(savedOk ? "PASS" : "FAIL")}  save file after the run: {(saved == null ? "missing" : $"{Fare.Rs(saved.wallet)}, trust {saved.trust}, {saved.jobsDone} jobs, next route {saved.nextRoute + 1}")}; on screen: {(board ? board.Status() : "-")}");
        sb.AppendLine($"{(errors == 0 ? "PASS" : "FAIL")}  console errors: {errors}");
        if (board) foreach (var i in board.ImpactLog) sb.AppendLine("INFO    impact " + i);
        foreach (var n in notes) sb.AppendLine("INFO    " + n);
        File.WriteAllText(ReportPath, sb.ToString());
        Debug.Log(sb.ToString());
        // The test save path stays set until play mode ends, and saving is switched off, so quitting writes nothing more.
        if (board) board.saving = false;
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Plays the real game in the editor's play mode (true frame order, physics and frame times, unlike
/// the stepped tests): walks and runs along footways, crosses roads, gets into the player's car, drives
/// along the lanes, gets out, and starts again, while watching for anything wrong. Open the map scene,
/// press play, then call Begin(seconds); the report is Verification/Player/PlayTest.txt.
/// </summary>
public static class PlayerPlayTest
{
    const string ReportPath = "Verification/Player/PlayTest.txt";
    enum Part { Walk, ToCar, Drive, Stop, Out }

    static PlayerCharacter p; static PlayerDriver d; static FootCamera foot; static Camera cam; static CarController own;
    static TrafficSpawner spawner; static WalkNode[] ways; static LaneNode[] lanes;
    static WalkNode node, before; static LaneNode lane;
    static Part part; static float partSince, began, length; static System.Random rng;
    static int walks, drives, ins, outs, hits, clips, air, frames, errors, refused, clipDrive;
    static int rescues; static float dodge; static Vector3 dodgeWay, stuckAt; static float stuckFor;
    static float walked, driven, worstFrame, still, unstuck; static Vector3 last, anchor;
    static readonly List<string> notes = new();
    static readonly HashSet<TrafficAgent> touching = new();
    public static bool Running { get; private set; }

    public static string Begin(float seconds, int seed = 7)
    {
        if (!Application.isPlaying) return "not in play mode";
        var menu = GameMenu.Current;
        if (menu) menu.Close();                             // past the title menu, as a player pressing Continue
        p = PlayerCharacter.Current; d = Object.FindFirstObjectByType<PlayerDriver>(); foot = d.footCamera; cam = Camera.main;
        spawner = Object.FindFirstObjectByType<TrafficSpawner>();
        own = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0];
        ways = Object.FindObjectsByType<WalkNode>(FindObjectsSortMode.None); lanes = Object.FindObjectsByType<LaneNode>(FindObjectsSortMode.None);
        rng = new System.Random(seed);
        walks = drives = ins = outs = hits = clips = air = frames = errors = refused = clipDrive = rescues = 0;
        dodge = stuckFor = 0f;
        walked = driven = worstFrame = still = unstuck = 0f;
        notes.Clear(); touching.Clear();
        p.acceptInput = false; foot.acceptInput = false;
        began = Time.time; length = seconds; last = anchor = p.transform.position;
        Running = true;
        Application.logMessageReceived += Log;
        EditorApplication.update += Tick;
        Go(Part.ToCar);
        return $"started, {ways.Length} footway nodes, {lanes.Length} lane nodes";
    }

    static void Log(string text, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        errors++;
        Note($"{type}: {text} {stack.Split('\n').FirstOrDefault()}");
    }

    static void Note(string s) { if (notes.Count < 40) notes.Add($"{Time.time - began:0} s: {s}"); }
    static void Go(Part next) { part = next; partSince = Time.time; still = 0f; anchor = p.transform.position; }
    static float In => Time.time - partSince;
    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    static int lastFrame = -1;
    static void Tick()
    {
        if (!Application.isPlaying) { Stop("play mode ended"); return; }
        if (Time.frameCount == lastFrame || EditorApplication.isPaused) return;
        lastFrame = Time.frameCount;
        frames++;
        float dt = Time.deltaTime;
        if (frames > 5) worstFrame = Mathf.Max(worstFrame, dt);
        Watch(dt);
        Act();
        last = p.transform.position;
        if (Time.time - began > length) Stop(null);
    }

    static void Act()
    {
        Vector3 at = p.transform.position;
        switch (part)
        {
            case Part.ToCar:
            {
                // beside the driver's door, round the car if it is in the way
                Vector3 to = Flat(own.transform.position - at);
                if (d.Nearest() == own && In > 0.5f) { p.wish = Vector3.zero; if (d.TryEnter()) { ins++; OntoLane(); Go(Part.Drive); drives++; } else Note("could not get in: " + d.Message); break; }
                p.run = to.magnitude > 6f;
                p.wish = Detour(at, to.normalized);
                if (In > 90f) { Note($"did not reach the car, {to.magnitude:0} m left; put beside it"); if (ExitSpot.Find(own, out var f)) p.Teleport(f, Quaternion.identity); Go(Part.ToCar); }
                break;
            }
            case Part.Drive:
            {
                Vector3 to = Flat(lane.transform.position - own.transform.position);
                if (to.magnitude < 4.5f) { lane = lane.PickNext(rng) ?? Nearest(own.transform.position); to = Flat(lane.transform.position - own.transform.position); }
                Vector3 local = own.transform.InverseTransformDirection(to.normalized);
                float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                bool queue = Physics.SphereCast(own.transform.position + Vector3.up + own.transform.forward * 2.2f, 0.9f, own.transform.forward, out var hit, 4f + own.SpeedKmh * 0.25f) && hit.rigidbody;
                float want = queue ? 0f : Mathf.Abs(angle) > 40f ? 12f : 38f;
                // no line of sight or no progress: back off and try again, like anybody would
                still = own.SpeedKmh < 2f && !queue ? still + Time.deltaTime : 0f;
                if (still > 1.5f) { unstuck = 2.2f; still = 0f; }
                if ((own.transform.position - stuckAt).sqrMagnitude > 25f || queue) { stuckAt = own.transform.position; stuckFor = 0f; }
                else if ((stuckFor += Time.deltaTime) > 9f) { rescues++; stuckFor = 0f; OntoLane(); }
                if ((unstuck -= Time.deltaTime) > 0f) { own.throttle = -0.7f; own.steer = -Mathf.Sign(angle); own.brake = 0f; }
                else { own.steer = Mathf.Clamp(angle / own.maxSteerAngle, -1f, 1f); own.throttle = own.SpeedKmh < want ? 0.7f : 0f; own.brake = own.SpeedKmh > want + 8f ? 0.6f : 0f; }
                if (In > 45f) Go(Part.Stop);
                break;
            }
            case Part.Stop:
                own.throttle = 0f; own.brake = 1f; own.steer = 0f;
                if (own.SpeedKmh > 12f && In < 0.1f && d.TryExit()) Note("could get out while moving");
                if (own.SpeedKmh < 1f && In > 1f) Go(Part.Out);
                break;
            case Part.Out:
                own.brake = 1f;
                if (d.TryExit())
                {
                    outs++;
                    Vector3 chest = p.transform.position + Vector3.up;
                    if (Physics.OverlapCapsule(chest - Vector3.up * 0.5f, chest + Vector3.up * 0.4f, 0.25f, ~0, QueryTriggerInteraction.Ignore).Any(c => !(c is CharacterController) && !ExitSpot.IsGround(c))) Note($"got out into something at {p.transform.position:F1}");
                    node = ways.OrderBy(w => (w.transform.position - p.transform.position).sqrMagnitude).Take(60)
                        .OrderBy(w => Physics.Linecast(p.transform.position + Vector3.up, w.transform.position + Vector3.up) ? 1 : 0).First();
                    before = null; walks++;
                    Go(Part.Walk);
                }
                else if (In > 5f) { refused++; Note($"no safe place to get out at {own.transform.position:F0}; drives on"); Go(Part.Drive); partSince -= 35f; }
                break;
            case Part.Walk:
            {
                Vector3 to = Flat(node.transform.position - at);
                if (to.magnitude < 0.7f)
                {
                    var options = node.links.Where(n => n && n != before).ToList();
                    var next = options.Count > 0 ? options[rng.Next(options.Count)] : before;
                    before = node; node = next ? next : node;
                }
                p.run = Mathf.Repeat(In, 20f) > 12f;
                p.wish = Detour(at, to.normalized);
                if (In > 40f) Go(Part.ToCar);
                break;
            }
        }
        if (p.OnFoot) { foot.yaw += Mathf.Sin(Time.time * 0.7f) * 90f * Time.deltaTime; foot.pitch = 12f + 28f * Mathf.Sin(Time.time * 0.43f); }
    }

    /// <summary>Straight on, or along whatever stands in the way.</summary>
    static Vector3 Detour(Vector3 at, Vector3 dir)
    {
        // no headway for 2 s: go somewhere else for a moment, like anybody caught in a corner
        if ((at - stuckAt).sqrMagnitude > 1f) { stuckAt = at; stuckFor = 0f; }
        else if ((stuckFor += Time.deltaTime) > 2f) { stuckFor = 0f; dodge = 2.5f; dodgeWay = Quaternion.Euler(0f, rng.Next(360), 0f) * Vector3.forward; }
        if ((dodge -= Time.deltaTime) > 0f) dir = dodgeWay;
        for (int k = 0; k < 9; k++)
        {
            float turn = (k + 1) / 2 * 22.5f * (k % 2 == 0 ? 1f : -1f);
            Vector3 way = Quaternion.Euler(0f, turn, 0f) * dir;
            if (!Physics.SphereCast(at + Vector3.up * 0.9f, 0.3f, way, out var h, 1.3f, ~0, QueryTriggerInteraction.Ignore) || ExitSpot.IsGround(h.collider)) return way;
        }
        return Quaternion.Euler(0f, 120f, 0f) * dir;
    }

    /// <summary>
    /// Sets the car on the nearest through lane, pointing along it. Getting out of the car park by hand is
    /// covered by playing with real keys; this run is about long drives among traffic.
    /// </summary>
    static void OntoLane()
    {
        lane = spawner.spawnNodes.Where(n => n && n.next.Count > 0).OrderBy(n => (n.transform.position - own.transform.position).sqrMagnitude)
            .FirstOrDefault(n => !Physics.CheckSphere(n.transform.position + Vector3.up * 1.6f, 1.3f) && spawner.spawned.All(a => (a.transform.position - n.transform.position).sqrMagnitude > 200f)) ?? lane;
        var to = lane.next[0];
        Vector3 dir = Flat(to.transform.position - lane.transform.position);
        own.transform.SetPositionAndRotation(lane.transform.position + Vector3.up * 0.3f, Quaternion.LookRotation(dir));
        own.Body.position = own.transform.position; own.Body.rotation = own.transform.rotation;
        own.Body.linearVelocity = own.Body.angularVelocity = Vector3.zero;
        lane = to; stuckAt = own.transform.position; stuckFor = 0f; unstuck = 0f;
    }

    static LaneNode Nearest(Vector3 at)
    {
        LaneNode best = null; float bd = float.MaxValue;
        foreach (var l in lanes)
        {
            if (!l || l.next.Count == 0) continue;
            Vector3 to = l.transform.position - at;
            float s = to.sqrMagnitude * (Physics.Linecast(at + Vector3.up * 1.2f, l.transform.position + Vector3.up * 1.2f, out var h) && !h.rigidbody ? 25f : 1f);
            if (s < bd) { bd = s; best = l; }
        }
        return best;
    }

    static void Watch(float dt)
    {
        Vector3 at = p.transform.position;
        float moved = Flat(at - last).magnitude;
        if (d.Vehicle)
        {
            if (moved < 5f) driven += moved;
            if ((at - own.transform.position).magnitude > 3f) Note("the player is not with the car");
            Vector3 eye = own.transform.position + Vector3.up * 1.6f;
            if (Physics.Linecast(eye, cam.transform.position, out var c) && !c.rigidbody) clipDrive++;
        }
        else
        {
            if (moved < 2f) walked += moved;
            float ground = SliceBenchmark.GroundY(at.x, at.z);
            if (!p.Grounded && In > 0.5f) air++;
            // through a wall?
            Vector3 line = cam.transform.position - foot.Pivot;
            foreach (var h in Physics.RaycastAll(foot.Pivot, line.normalized, line.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (!(h.collider is CharacterController) && !h.rigidbody) { clips++; if (clips < 4) Note($"camera behind {h.collider.name} at {at:F1}"); break; }
            // traffic
            foreach (var a in spawner.spawned)
            {
                if (!a || (a.transform.position - at).sqrMagnitude > 100f) continue;
                var car = a.GetComponent<CarController>();
                Vector3 chest = at + Vector3.up * 0.9f;
                bool touch = Vector3.Distance(a.GetComponent<BoxCollider>().ClosestPoint(chest), chest) < 0.33f && car.SpeedKmh > 3f;
                if (touch && touching.Add(a)) { hits++; Note($"touched by {car.displayName} at {car.SpeedKmh:0} km/h, {at:F0}, player at {p.Speed:0.0} m/s"); }
                else if (!touch) touching.Remove(a);
            }
            if (at.y < ground - 3f && !float.IsNaN(ground) && !Physics.Raycast(at + Vector3.up, Vector3.down, 3f)) Note($"below the ground at {at:F1}");
        }
        if ((at - anchor).sqrMagnitude > 9f) { anchor = at; standing = 0f; } else standing += dt;
        if (standing > 25f) { standing = 0f; Note($"no progress for 25 s in part {part} at {at:F1}, vehicle {(d.Vehicle ? "yes" : "no")}, wish {p.wish:F1}"); if (part == Part.Walk) Go(Part.ToCar); else if (part == Part.Drive) lane = lanes[rng.Next(lanes.Length)]; }
    }
    static float standing;

    static void Stop(string why)
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= Log;
        Running = false;
        float t = Mathf.Max(1f, (Application.isPlaying ? Time.time : began + length) - began);
        bool ok = why == null && hits == 0 && clips == 0 && errors == 0 && ins >= 5 && outs >= 5 && clipDrive == 0 && driven > 1500f && walked > 300f && air < frames * 0.01f;
        var sb = new StringBuilder();
        sb.AppendLine($"Live play test - {(ok ? "PASS" : "FAIL")}  ({System.DateTime.Now:yyyy-MM-dd HH:mm}){(why == null ? "" : "  " + why)}");
        sb.AppendLine($"INFO  {t:0} s, {frames} frames ({frames / t:0} fps in the editor, longest frame {worstFrame * 1000f:0} ms); on foot {walked:0} m in {walks} walks, driven {driven / 1000f:0.0} km in {drives} drives");
        sb.AppendLine($"INFO  got in {ins} times, out {outs} times, {refused} refusals; touched by moving traffic {hits}; camera on foot behind a wall in {clips} frames; off the ground in {air} frames; errors {errors}");
        sb.AppendLine($"INFO  chase camera in the car behind a house wall in {clipDrive} frames (or any other); car set back on its lane {rescues} times; traffic recycled as stuck {(spawner ? spawner.StuckCount : 0)}");
        foreach (var n in notes) sb.AppendLine("INFO    " + n);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, sb.ToString());
        Debug.Log(sb.ToString());
    }
}
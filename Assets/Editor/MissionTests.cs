using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Missions: places, each mission from start to end, failing and cancelling, saving, and an ambulance run driven among traffic.</summary>
public static partial class HalalTests
{
    static MissionBoard Missions(SliceNetwork net, GameObject halal)
    {
        var mb = halal.GetComponent<MissionBoard>();
        mb.Hook();
        var setup = new System.Text.StringBuilder();
        bool placed = mb.Setup(net.Built.footways, net.Built.lanes.SelectMany(l => l.nodes), setup);
        log.Append(setup);
        Check(placed && mb.Missions.Count == mb.missions.Count, $"every mission placed on the map ({mb.Missions.Count(m => m.ok)} of {mb.missions.Count})");
        return mb;
    }

    /// <summary>Puts a car standing in the lane at the node, pointing along it.</summary>
    static void ParkAt(CarController car, LaneNode n)
    {
        Vector3 dir = n.next.Count > 0 ? Flat(n.next[0].transform.position - n.transform.position).normalized : Vector3.forward;
        car.transform.SetPositionAndRotation(n.transform.position + Vector3.up * 0.3f, Quaternion.LookRotation(dir));
        car.Body.position = car.transform.position;
        car.Body.rotation = car.transform.rotation;
        car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
    }

    static void Walk(PlayerDriver d, Vector3 at)
    {
        if (d.Vehicle) { var car = d.Vehicle; car.Body.linearVelocity = Vector3.zero; if (!d.TryExit()) Info($"could not get out of the {car.displayName} at {car.transform.position:F0}"); }
        d.GetComponent<PlayerCharacter>().Teleport(at, Quaternion.identity);
        Physics.SyncTransforms();
    }

    static void Drive(PlayerDriver d, CarController car, LaneNode n)
    {
        if (d.Vehicle != car) d.Take(car);
        ParkAt(car, n);
        d.Ride();
    }

    static void Run(MissionBoard mb, float seconds, bool hold = false, float dt = 0.1f) { for (float t = 0f; t < seconds; t += dt) mb.Tick(dt, hold); }

    internal static bool MissionTests() => Report("Missions test", "MissionTest.txt", () =>
    {
        var net = OpenMap(out var d, out var board, out var go);
        var mb = Missions(net, go);
        var amb = mb.ambulance;
        var own = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0];
        Vector3 start = d.transform.position;

        // ---- the ambulance in the car park
        float ground = SliceBenchmark.GroundY(amb.transform.position.x, amb.transform.position.z);
        var access = amb.GetComponent<VehicleAccess>();
        bool white = amb.GetComponentsInChildren<Renderer>().All(r => !r.sharedMaterials.Any(m => m && m.name.StartsWith("Paint ")))
                     && amb.GetComponentsInChildren<Renderer>().Any(r => r.sharedMaterials.Any(m => m && m.name == "Ambulance white"));
        var overlap = Physics.OverlapBox(amb.GetComponent<BoxCollider>().bounds.center, amb.GetComponent<BoxCollider>().bounds.extents * 0.9f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
            .Where(c => c.attachedRigidbody != amb.Body && !ExitSpot.IsGround(c)).Select(c => c.name).ToList();
        Check(amb && amb.displayName == "Volunteer ambulance" && white && access && access.right == VehicleAccess.Right.None && amb.GetComponent<ImpactWatch>(),
              $"the volunteer ambulance: a white {amb.name.Replace("Volunteer ambulance", "Dhoke van")}, shut until a mission lends it, its knocks reported");
        Check(!float.IsNaN(ground) && Mathf.Abs(amb.transform.position.y - ground) < 0.6f && overlap.Count == 0 && Flat(amb.transform.position - start).magnitude < 30f,
              $"parked in the car park {Flat(amb.transform.position - start).magnitude:0} m from where the player starts, on the ground ({amb.transform.position.y - ground:0.00} m), touching nothing ({string.Join(", ", overlap)})");
        Check(!VehicleAccess.Allowed(amb, out string shut), $"without a mission it stays shut: \"{shut}\"");

        // ---- places
        foreach (var m in mb.Missions)
            foreach (var s in m.steps.Where(s => s.stop != null))
            {
                Vector3 p = s.stop.point;
                float g = SliceBenchmark.GroundY(p.x, p.z);
                bool onGround = !float.IsNaN(g) && Mathf.Abs(g - p.y) < 0.3f;
                bool roof = Physics.RaycastAll(p + Vector3.up * 60f, Vector3.down, 59f, ~0, QueryTriggerInteraction.Ignore).Any(h => h.collider.name.EndsWith("_Buildings"));
                float off = Flat(p - new Vector3(s.spec.place.near.x, 0f, s.spec.place.near.y)).magnitude;
                string lanes = s.stop.lanes.Count > 0 ? $", nearest lane {Flat(s.stop.lanes[0].transform.position - p).magnitude:0.0} m" : "";
                Check(onGround && !roof && !SliceGeo.OnRoad(p) && off < 80f, $"{m.spec.title}: '{s.spec.place.name}' at {p:F0}, on open ground {onGround}, under a roof {roof}, {off:0} m from the given place{lanes}");
                if (s.spec.what == MissionBoard.Do.Collect)
                    Check(s.items.Count == s.spec.count && s.items.All(i => JobBoard.OpenGround(i, out _) && !SliceGeo.OnRoad(i)), $"{m.spec.title}: {s.items.Count} things to pick up, all on open ground off the road, within {s.spec.radius:0} m");
            }

        // ---- starting one: the delivery offer waits
        board.SetLeg(0);
        board.Tick(0f);
        Check(mb.Accept(0) && mb.Active.spec.title == "Patient on Gali 60" && board.Suspended && access.right == VehicleAccess.Right.Borrowed && VehicleAccess.Allowed(amb, out _),
              $"accepted: \"{mb.Message}\"; the ambulance is lent");
        Walk(d, board.Job.pickup.point);
        board.Tick(0f);
        Check(!board.TryAccept() && !board.ActiveBeacon && board.Now == JobBoard.State.Offered, "meanwhile no parcel can be taken and its beacon is hidden");
        Check(mb.Blocked(1) != null && mb.Blocked(1).StartsWith("Finish or cancel"), $"a second mission: \"{mb.Blocked(1)}\"");
        Check(mb.TargetPoint.HasValue && Flat(mb.TargetPoint.Value - amb.transform.position).magnitude < 0.1f && mb.Beacon.activeSelf && !mb.ClockRunning, $"the beacon is on the ambulance; no clock yet: \"{mb.Objective()}\"");

        // ---- ambulance 1, step by step
        var m0 = mb.Active;
        var patient = m0.steps[1].stop; var hospital = m0.steps[2].stop;
        Drive(d, amb, patient.lanes[0]);
        mb.Tick(0.1f, false);
        Check(mb.StepIndex == 1 && mb.ClockRunning && mb.Allowance > 120f && mb.PersonShown, $"in the ambulance: the clock starts, {JobBoard.Clock(mb.Allowance)} allowed; the patient waits at the kerb: \"{mb.Objective()}\"");
        Run(mb, 2f);
        Check(mb.StepIndex == 1 && !mb.Aboard, "not aboard after 2 s of the 4 s it takes");
        Run(mb, 2.2f);
        Check(mb.StepIndex == 2 && mb.Aboard && !mb.PersonShown, $"aboard after 4 s: \"{mb.Message}\"");
        Drive(d, amb, hospital.lanes[0]);
        int trust0 = board.TrustScore; long wallet0 = board.Wallet;
        Run(mb, 3.2f);
        Check(mb.Active == null && mb.ambulanceRuns == 1 && board.Wallet - wallet0 == 300 && board.TrustScore - trust0 == 3 && mb.Last.done && !board.Suspended,
              $"delivered to hospital: {string.Join(" | ", mb.Last.lines)}");
        Check(File.Exists(SaveStore.Path) && SaveStore.Load(SaveStore.Path, out _).ambulanceRuns == 1, "saved with the ambulance run counted");
        // the ambulance goes back
        Check(VehicleAccess.Allowed(amb, out _), "still the player's to drive while they sit in it");
        Walk(d, hospital.point);
        mb.ReturnAmbulance();
        Check(!VehicleAccess.Allowed(amb, out _), "shut again once the player is out");
        Check(!mb.AmbulanceAtPost, "it stays where it was left while the player is near it");
        Walk(d, patient.point);
        mb.ReturnAmbulance();
        Check(mb.AmbulanceAtPost, "back at its post in the car park once the player is well away");

        // ---- ambulance 2: a rough ride, and a knock
        Check(mb.Accept(1), "second ambulance run accepted");
        var m1 = mb.Active;
        Drive(d, amb, m1.steps[1].stop.lanes[0]);
        Run(mb, 4.4f);
        Check(mb.Aboard, "the patient is aboard");
        amb.Body.linearVelocity = amb.transform.forward * 6f;
        Run(mb, 0.5f);
        amb.Body.linearVelocity = Vector3.zero;
        Run(mb, 0.5f);
        float afterBrake = mb.Comfort;
        Check(afterBrake < 0.95f && afterBrake > 0.6f && mb.PeakAccel > 10f, $"a jolt to 22 km/h in half a second, and a stop as sharp, shake the patient: comfort {afterBrake * 100f:0} %, {mb.PeakAccel:0} m/s^2");
        mb.Knock(9f);
        Check(mb.Comfort < afterBrake - 0.05f, $"a heavy knock: comfort {mb.Comfort * 100f:0} % ({Trust.Damage(9f) * 100f:0} % lost)");
        mb.Knock(30f); mb.Knock(30f);
        Drive(d, amb, m1.steps[2].stop.lanes[0]);
        trust0 = board.TrustScore;
        Run(mb, 3.2f);
        Check(mb.Active == null && mb.ambulanceRuns == 2 && board.TrustScore - trust0 == 1 && mb.Last.lines.Any(l => l.Contains("a rough ride")),
              $"a rough ride halves the trust earned: {string.Join(" | ", mb.Last.lines)}");
        Walk(d, start + Vector3.right * 400f);
        mb.ReturnAmbulance();

        // ---- the rescue: on foot to them, help, then home by car
        Check(mb.Accept(2) && mb.ClockRunning && mb.Allowance > 200f, $"rescue accepted: the clock starts at once, {JobBoard.Clock(mb.Allowance)} allowed from where the player is");
        var r = mb.Active;
        Walk(d, r.steps[0].stop.point);
        mb.Tick(0.1f, false);
        Check(mb.StepIndex == 1 && mb.PersonShown && mb.HelpHint() != null, $"there on foot: \"{mb.HelpHint()}\"");
        Check(mb.Message == "Help them out of the broken-down car", $"said as a sentence: \"{mb.Message}\"");
        Run(mb, 4f, false);
        Check(mb.StepIndex == 1 && mb.Progress == 0f, "nothing happens without holding E");
        Run(mb, 1.5f, true);
        Check(mb.StepIndex == 1 && mb.Progress > 1f && mb.Objective().Contains("%"), $"holding E: \"{mb.Objective()}\"");
        Run(mb, 1.7f, true);
        Check(mb.StepIndex == 2 && mb.Aboard, $"helped after 3 s: \"{mb.Message}\"");
        Walk(d, r.steps[2].stop.point);
        Run(mb, 4f);
        Check(mb.StepIndex == 2, "on foot is not enough to take them home: it needs a vehicle");
        Drive(d, own, r.steps[2].stop.lanes[0]);
        trust0 = board.TrustScore;
        Run(mb, 3.2f);
        Check(mb.Active == null && mb.rescues == 1 && board.TrustScore - trust0 == 4, $"rescue done: {string.Join(" | ", mb.Last.lines)}");

        // ---- too late
        Check(mb.Accept(2), "rescue accepted again");
        float allowed = mb.Allowance;
        int failed0 = mb.failed; trust0 = board.TrustScore;
        Run(mb, allowed * 1.5f + 1f, false, 1f);
        Check(mb.Active == null && mb.failed == failed0 + 1 && board.TrustScore == trust0 && !mb.Last.done && !board.Suspended,
              $"after 1.5 times the {JobBoard.Clock(allowed)} allowed another crew takes over, no trust lost: {string.Join(" | ", mb.Last.lines)}");
        Check(!mb.Last.lines.Any(l => l.Contains("Nothing lost")), "a failed mission does not say that nothing was lost: it goes into the record");

        // ---- cancelling
        Check(mb.Accept(4) && board.Suspended, "food packs accepted");
        mb.Cancel();
        Check(mb.Active == null && !board.Suspended && mb.failed == failed0 + 1 && mb.Message.Contains("cancelled") && mb.Last.lines.Any(l => l.StartsWith("Nothing lost")),
              $"cancelled: \"{mb.Message}\", \"{mb.Last.lines[1]}\", and it does not count as failed ({mb.failed} failed)");

        // ---- the clean-up
        Check(mb.Accept(3), "clean-up accepted");
        var c = mb.Active.steps[0];
        Check(mb.ItemsShown == c.items.Count, $"{mb.ItemsShown} litter bags lie on the green");
        for (int i = 0; i < c.items.Count; i++)
        {
            var next = mb.TargetPoint.Value;
            Walk(d, next);
            Run(mb, 1.3f, true);
        }
        Check(mb.StepIndex == 1 && mb.ItemsShown == 0 && mb.Collected.Count == c.items.Count, $"all {c.items.Count} picked up, one by one, each where the beacon showed: \"{mb.Objective()}\"");
        Walk(d, mb.Active.steps[1].stop.point);
        trust0 = board.TrustScore;
        Run(mb, 1.2f);
        Check(mb.Active == null && mb.communityJobs == 1 && board.TrustScore - trust0 == 2, $"clean-up done: {string.Join(" | ", mb.Last.lines)}");

        // ---- food packs, by car
        Check(mb.Accept(4), "food packs accepted");
        var f = mb.Active;
        Drive(d, own, f.steps[1].stop.lanes[0]);
        Run(mb, 3f, true);
        Check(mb.StepIndex == 0, "the packs are loaded on foot, not from the car");
        Walk(d, f.steps[0].stop.point);
        Run(mb, 2.2f, true);
        Check(mb.StepIndex == 1, "loaded at the masjid");
        for (int k = 1; k <= 3; k++) { Drive(d, own, f.steps[k].stop.lanes[0]); Run(mb, 2.2f); }
        Check(mb.Active == null && mb.communityJobs == 2, $"three families reached by car: {string.Join(" | ", mb.Last.lines)}");

        // ---- saved, and loaded
        var saved = SaveStore.Load(SaveStore.Path, out _);
        Check(saved.ambulanceRuns == 2 && saved.rescues == 1 && saved.communityJobs == 2 && saved.missionsFailed == mb.failed, $"saved: {saved.ambulanceRuns} ambulance runs, {saved.rescues} rescues, {saved.communityJobs} community jobs, {saved.missionsFailed} not finished");
        Check(mb.Accept(3), "a mission under way when the game is loaded");
        mb.ambulanceRuns = 0;
        board.LoadSave();
        Check(mb.Active == null && mb.ambulanceRuns == 2 && !board.Suspended, "loading drops the mission under way and brings the record back");
        if (d.Vehicle) Walk(d, start);
        Close(net);
    });

    // ================================================================== an ambulance run among traffic
    /// <summary>
    /// The scripted driver at a red light: J1 on Marvi Road held red, the van comes up to it and must wait
    /// at its line for 40 s, then go on green, with no red light charged. (The live test once ran this red:
    /// the driver stopped looking at a signal once within 4 m of its node.)
    /// </summary>
    internal static bool SignalHoldTests() => Report("Test driver at a red light", "SignalHoldTest.txt", () =>
    {
        var net = OpenMap(out var d, out var board, out var go);
        var mb = Missions(net, go);
        var amb = mb.ambulance;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            var nodes = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n && n.next.Count > 0).ToList();
            var stop = nodes.Where(n => n.signal && n.signal.name.Contains("Marvi Road")).OrderBy(n => Flat(n.transform.position - new Vector3(-280f, 0f, -508f)).magnitude).First();
            Info($"stop line node {stop.transform.position:F0}, signal {stop.signal.name}");
            // a start about 80 m before it on the same lanes
            var back = net.Built.lanes.First(l => l.nodes.Contains(stop));
            int k = back.nodes.IndexOf(stop);
            var from = back.nodes[Mathf.Max(0, k - 3)];
            var goal = nodes.Where(n => Flat(n.transform.position - stop.transform.position).magnitude > 60f && Flat(n.transform.position - stop.transform.position).magnitude < 90f
                                        && Vector3.Dot(Flat(n.transform.position - stop.transform.position), Flat(stop.next[0].transform.position - stop.transform.position)) > 0f).ToList();
            var path = LaneRoute.Find(new[] { from }, goal, out float len);
            Check(path != null && path.Contains(stop), $"a path through the signal: {(path != null ? len.ToString("0") + " m" : "none")}");
            if (path == null) return;
            ParkAt(amb, from);
            d.Take(amb);
            amb.Prepare();
            var follow = new RouteFollower(amb, path) { gentle = true, cruiseKmh = 38f };
            stop.signal.greenSeconds = 0f; stop.signal.amberSeconds = 0f;           // red, held
            float clock = 0f, nearest = float.MaxValue;
            int events0 = board.TrustLog.Count;
            Vector3 dir = Flat(stop.next[0].transform.position - stop.transform.position).normalized;
            float Over() => Vector3.Dot(Flat(amb.transform.position - stop.transform.position), dir);
            void Tick()
            {
                foreach (var l in net.Built.lights) l.Tick(clock);
                follow.Drive(0.02f);
                amb.Step();
                Physics.Simulate(0.02f);
                d.Ride();
                board.Tick(0.02f);
                clock += 0.02f;
            }
            for (int i = 0; i < 2000; i++) { Tick(); nearest = Mathf.Min(nearest, -Over()); }   // 40 s at red
            Check(stop.signal.Current == TrafficLight.Phase.Red, "the signal stayed red");
            Check(Over() < 0f && amb.SpeedKmh < 1f, $"waits at the red light: {-Over():0.0} m before the stop line, {amb.SpeedKmh:0.0} km/h");
            Check(nearest > 0f, $"never over the line while red (closest {nearest:0.0} m before it)");
            stop.signal.greenSeconds = 14f; stop.signal.amberSeconds = 3f; stop.signal.offset = -clock;   // green now
            for (int i = 0; i < 1500 && !follow.Arrived; i++) Tick();
            float away = Flat(amb.transform.position - stop.transform.position).magnitude;
            Check(follow.Arrived && away > 20f, $"goes on green and drives on to the end of its path ({away:0} m from the stop line)");
            Info($"  driver: arrived {follow.Arrived}, node {follow.Index} of {path.Count}, held {follow.HeldBySignal}, queued {follow.Queued}, {amb.SpeedKmh:0} km/h, signal {stop.signal.Current}, path end {path[^1].transform.position:F0}, car {amb.transform.position:F0}");
            var events = board.TrustLog.Skip(events0).Select(e => e.what.ToString()).ToList();
            Check(events.Count == 0, $"no trust lost ({(events.Count == 0 ? "none" : string.Join(", ", events))})");
        }
        finally
        {
            Physics.simulationMode = previous;
            Close(net);
        }
    });

    internal static bool AmbulanceDriveTests() => Report("Ambulance drive test", "AmbulanceDriveTest.txt", () =>
    {
        var net = OpenMap(out var d, out var board, out var go);
        var mb = Missions(net, go);
        var amb = mb.ambulance;
        var built = net.Built;
        var spawner = net.spawner;
        spawner.avoid = d.transform;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            spawner.spawned.Clear();
            spawner.Spawn();
            foreach (var a in spawner.spawned) a.GetComponent<CarController>().Prepare();
            foreach (var w in built.walkers) w.Init();
            amb.Prepare();
            var hist = new List<Vector3>();
            var diag = new List<(float lon1, float lat1, float lon5, float lat5, float kmh)>();
            var where = new List<string>();
            float clock = 0f;
            RouteFollower follow = null;
            void Tick()
            {
                foreach (var l in built.lights) l.Tick(clock);
                foreach (var a in spawner.spawned.ToList()) { if (!a) continue; a.Drive(); a.GetComponent<CarController>().Step(); }
                spawner.Recycle(0.02f);
                foreach (var w in built.walkers) w.Step(0.02f);
                if (follow != null && !follow.Arrived) follow.Drive(0.02f); else { amb.throttle = 0f; amb.brake = 1f; }
                amb.GetComponent<ImpactWatch>().Remember();
                amb.Step();
                Physics.Simulate(0.02f);
                d.Ride();
                board.Tick(0.02f);
                mb.Tick(0.02f, false);
                clock += 0.02f;
                // diagnostics: what the patient feels, along and across the van, over 0.1 s and 0.5 s
                if (mb.Aboard)
                {
                    hist.Add(amb.Body.linearVelocity);
                    if (hist.Count > 26) hist.RemoveAt(0);
                    if (hist.Count >= 26)
                    {
                        Vector3 f = Flat(amb.transform.forward).normalized, s = Vector3.Cross(Vector3.up, f);
                        Vector3 a1 = (hist[25] - hist[20]) / 0.1f, a5 = (hist[25] - hist[0]) / 0.5f;
                        diag.Add((Mathf.Abs(Vector3.Dot(a1, f)), Mathf.Abs(Vector3.Dot(a1, s)), Mathf.Abs(Vector3.Dot(a5, f)), Mathf.Abs(Vector3.Dot(a5, s)), amb.SpeedKmh));
                        if (Mathf.Abs(Vector3.Dot(a5, s)) > 6f && where.Count < 8) where.Add($"{clock:0.0}s {amb.transform.position:F0} {amb.SpeedKmh:0} km/h lat {Vector3.Dot(a5, s):0.0} lon {Vector3.Dot(a5, f):0.0} up {amb.transform.up.y:0.00} steer {amb.steer:0.00} yawrate {amb.Body.angularVelocity.y:0.00} wheels {(amb.front.left.isGrounded ? 1 : 0) + (amb.front.right.isGrounded ? 1 : 0) + (amb.rear.left.isGrounded ? 1 : 0) + (amb.rear.right.isGrounded ? 1 : 0)}");
                    }
                }
                else hist.Clear();
            }
            string Pct(Func<(float lon1, float lat1, float lon5, float lat5, float kmh), float> f)
            {
                if (diag.Count == 0) return "-";
                var v = diag.Select(f).OrderBy(x => x).ToList();
                float P(float q) => v[Mathf.Clamp((int)(q * (v.Count - 1)), 0, v.Count - 1)];
                return $"p50 {P(0.5f):0.0} p90 {P(0.9f):0.0} p99 {P(0.99f):0.0} max {v[^1]:0.0}; over 3.5: {v.Count(x => x > 3.5f) * 0.02f:0} s";
            }
            var lanes = built.lanes.SelectMany(l => l.nodes).Where(n => n && n.next.Count > 0).ToList();
            foreach (int which in new[] { 1, 0 })
            {
                Check(mb.Accept(which), $"'{mb.missions[which].title}' accepted");
                var m = mb.Active;
                // out of the car park onto the nearest free lane (as the live delivery test does), then in
                var lane = LaneRoute.Near(lanes, amb.transform.position, 60f).FirstOrDefault(n => spawner.spawned.All(a => !a || Flat(a.transform.position - n.transform.position).magnitude > 15f));
                ParkAt(amb, lane);
                d.Take(amb);
                for (int i = 0; i < 25; i++) Tick();
                Check(mb.StepIndex == 1 && mb.ClockRunning, $"in the ambulance at {amb.transform.position:F0}: {JobBoard.Clock(mb.Allowance)} allowed for {m.steps[1].stop.name} and {m.steps[2].stop.name}");
                float t0 = clock, top = 0f, metres = 0f;
                Vector3 last = amb.transform.position;
                int incidents0 = board.TrustLog.Count;
                for (int k = 1; k <= 2 && mb.Active == m; k++)
                {
                    var path = LaneRoute.Find(LaneRoute.Near(lanes, amb.transform.position, 12f).Where(n => Vector3.Dot(Flat(n.next[0].transform.position - n.transform.position), Flat(amb.transform.forward)) > 0f).Take(3).ToList(), m.steps[k].stop.lanes, out float len);
                    if (path == null) { Check(false, $"no way along the lanes to {m.steps[k].stop.name}"); break; }
                    follow = new RouteFollower(amb, path) { gentle = true, cruiseKmh = 38f };
                    int step = mb.StepIndex;
                    float legStart = clock;
                    while (mb.Active == m && mb.StepIndex == step && clock - t0 < mb.Allowance * 1.6f)
                    {
                        Tick();
                        top = Mathf.Max(top, amb.SpeedKmh);
                        metres += Flat(amb.transform.position - last).magnitude; last = amb.transform.position;

                    }
                    Info($"  to {m.steps[k].stop.name}: {len:0} m by road in {JobBoard.Clock(clock - legStart)}; arrived {follow.Arrived}, {Flat(amb.transform.position - m.steps[k].stop.point).magnitude:0.0} m from the kerb point");
                }
                Info($"  felt over 0.1 s: along {Pct(x => x.lon1)}; across {Pct(x => x.lat1)}");
                Info($"  felt over 0.5 s: along {Pct(x => x.lon5)}; across {Pct(x => x.lat5)}");
                diag.Clear();
                foreach (var w in where) Info("    push " + w);
                where.Clear();
                var sum = mb.Last;
                bool done = mb.Active == null && sum != null && sum.done;
                var events = board.TrustLog.Skip(incidents0).Select(e => e.what.ToString()).ToList();
                Info($"{m.spec.title}: {metres:0} m driven in {JobBoard.Clock(clock - t0)} ({metres / Mathf.Max(1f, clock - t0) * 3.6f:0.0} km/h average, top {top:0}); strongest push felt {mb.PeakAccel:0.0} m/s^2; trust events: {string.Join(", ", events)}");
                foreach (var hit in board.ImpactLog) Info("    impact " + hit);
                board.ImpactLog.Clear();
                Check(done && sum.lines.Any(l => l.Contains("in time")) && sum.lines.Any(l => l.StartsWith("Patient comfort")) && mb.Comfort >= 0.7f && events.Count == 0,
                      $"{m.spec.title}: {(sum != null ? string.Join(" | ", sum.lines) : "not finished")}");
                if (mb.Active != null) mb.Cancel();
                follow = null;
                // back to the car park for the next one
                amb.Body.linearVelocity = Vector3.zero;
                d.TryExit();
                d.GetComponent<PlayerCharacter>().Teleport(d.transform.position + Vector3.right * 300f, Quaternion.identity);
                Physics.SyncTransforms();
                mb.ReturnAmbulance();
                Check(mb.AmbulanceAtPost && !VehicleAccess.Allowed(amb, out _), "the ambulance is back at its post and shut");
                d.GetComponent<PlayerCharacter>().Teleport(amb.transform.position + amb.transform.right * 2.5f, Quaternion.identity);
            }
        }
        finally
        {
            Physics.simulationMode = previous;
            foreach (var a in spawner.spawned.ToList()) if (a) Object.DestroyImmediate(a.gameObject);
            spawner.spawned.Clear();
            Close(net);
        }
    });
}

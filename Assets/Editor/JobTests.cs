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
/// Tests for the delivery job: where the pickup and drop-off points lie, the job from offer to delivery,
/// timing out, trust, the fare, saving, and a scripted drive of every route against its time allowance.
/// Reports in Verification/Jobs. Batch: -executeMethod JobTests.RunAll
/// </summary>
public static partial class JobTests
{
    internal const string Folder = "Verification/Jobs";
    const float Dt = 1f / 60f;

    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }
    static void Info(string what) => log.AppendLine("INFO  " + what);

    [MenuItem("Margalla Drive/Jobs/Run Job Tests")]
    public static void RunAll()
    {
        bool pass = PlaceTests() & LoopTests() & TrustTests() & EarningsTests() & SaveTests() & DriveTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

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

    /// <summary>The map with its lanes and footways built, the player on foot at the start, the job board set up.</summary>
    /// <summary>The save file the tests use; the game's own save is never touched.</summary>
    internal static string TestSave => Path.GetFullPath($"{Folder}/test_save.json");
    /// <summary>When the first job test began, and what the real save files looked like then.</summary>
    static DateTime firstRun;
    static Dictionary<string, string> realBefore;

    static Dictionary<string, string> RealSaves()
    {
        var d = new Dictionary<string, string>();
        foreach (var f in new[] { SaveStore.FileName, SaveStore.EditorFileName })
        {
            string full = Path.Combine(Application.persistentDataPath, f);
            d[full] = File.Exists(full) ? $"{new FileInfo(full).Length} bytes, written {File.GetLastWriteTime(full):yyyy-MM-dd HH:mm:ss}" : "absent";
        }
        return d;
    }

    static void UseTestSave()
    {
        if (realBefore == null) { firstRun = DateTime.Now; realBefore = RealSaves(); }
        Directory.CreateDirectory(Folder);
        SaveStore.PathOverride = TestSave;
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(TestSave), Path.GetFileName(TestSave) + "*")) File.Delete(f);      // with .tmp, .bak and .bad copies
    }

    static JobBoard OpenMap(out PlayerDriver driver, out SliceNetwork net, out CarController own)
    {
        UseTestSave();
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, true);
        Physics.SyncTransforms();
        driver = Object.FindFirstObjectByType<PlayerDriver>();
        driver.GetComponent<PlayerCharacter>().Init();
        var switcher = Object.FindFirstObjectByType<VehicleSwitcher>();
        foreach (var c in switcher.cars) { c.Prepare(); c.brake = 1f; }
        own = switcher.cars[0];
        var saved = Object.FindFirstObjectByType<JobBoard>();
        SavedScene = saved && saved.player && saved.routes.Count == JobBuilder.Routes().Count
                     && switcher.cars.All(c => !c.GetComponent<VehicleAccess>() || c.GetComponent<ImpactWatch>());
        var board = JobBuilder.Ensure();                 // as the builder makes it now (the scene is not saved)
        var setup = new StringBuilder();
        bool placed = board.Setup(net.Built.footways, net.Built.lanes.SelectMany(l => l.nodes), setup);
        log.Append(setup);
        Check(placed, $"every place snapped to a kerb and every route found along the lanes ({board.Legs.Count} of {board.routes.Count} routes)");
        return board;
    }

    /// <summary>The saved map scene already had the job board and the impact watches when it was opened.</summary>
    static bool SavedScene;

    static void Close(SliceNetwork net)
    {
        if (net) net.Clear();
    }

    static Vector3 Flat(Vector3 v) => SliceGeo.Flat(v);

    // ================================================================== places
    internal static bool PlaceTests() => Report("Delivery places test", "PlaceTest.txt", () =>
    {
        var board = OpenMap(out var driver, out var net, out var own);
        Check(SavedScene, "the saved map scene has the job board, its routes, and an impact watch on every vehicle the player may drive");
        var data = SliceRoadData.Parse(File.ReadAllText(IslamabadSliceBuilder.ChunkFolder + "/slice_roads.json"));
        Vector3 start = driver.transform.position;
        for (int i = 0; i < board.Legs.Count; i++)
        {
            var leg = board.Legs[i];
            foreach (var (stop, what) in new[] { (leg.pickup, "pickup"), (leg.dropoff, "drop-off") })
            {
                Vector3 p = stop.point;
                // standing ground under the point, checked from above (not the footway's own height)
                float ground = SliceBenchmark.GroundY(p.x, p.z);
                bool onGround = !float.IsNaN(ground) && Mathf.Abs(ground - p.y) < 0.3f;
                bool onTarmac = SliceGeo.OnRoad(p);
                bool roof = Physics.RaycastAll(p + Vector3.up * 60f, Vector3.down, 59f, ~0, QueryTriggerInteraction.Ignore).Any(h => h.collider.name.EndsWith("_Buildings"));
                bool inWall = Physics.OverlapCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.5f, 0.3f, ~0, QueryTriggerInteraction.Ignore)
                    .Any(c => !ExitSpot.IsGround(c) && !c.attachedRigidbody && !(c is CharacterController));
                var below = SliceGeo.SurfacesY(p.x, p.z, n => n.EndsWith("_Roads") || n.EndsWith("_Ground")).Where(y => y < p.y - 3f).ToList();
                float cut = data.CutDepth(p.x, p.z);
                Check(onGround && !onTarmac && !roof && !inWall && below.Count == 0 && cut < 0.3f,
                      $"route {i + 1} {what} '{stop.name}' at {p:F1}: on open ground {onGround} (ground {ground:F2}), on the carriageway {onTarmac}, under a roof {roof}, in a wall {inWall}, over another road {below.Count > 0}, in the 7th Avenue cut {cut >= 0.3f}");
                // reachable from the road: a lane within reach, open air between the lane and the kerb at knee and chest height
                var lane = stop.lanes.FirstOrDefault();
                float laneGap = lane ? Flat(lane.transform.position - p).magnitude : float.NaN;
                bool clear = lane && !LaneRoute.Blocked(lane.transform.position + Vector3.up * 0.5f, p + Vector3.up * 0.5f) && !LaneRoute.Blocked(lane.transform.position + Vector3.up * 1.2f, p + Vector3.up * 1.2f);
                Check(lane && laneGap <= board.StopLaneRadius && clear && stop.lanes.All(l => Flat(l.transform.position - p).magnitude <= board.StopLaneRadius),
                      $"route {i + 1} {what}: reachable from the road, nearest lane {laneGap:0.0} m away (stop lanes within {board.StopLaneRadius:0} m, delivery reach {board.reach:0} m), nothing in between {clear}; {stop.lanes.Count} lane points within reach");
            }
            Check(leg.length > 800f && leg.length < 4000f && leg.allowance >= leg.length / 8f,
                  $"route {i + 1}: {leg.pickup.name} -> {leg.dropoff.name}: {leg.length:0} m along the lanes ({Flat(leg.dropoff.point - leg.pickup.point).magnitude:0} m as the crow flies), {leg.path.Count} lane points, {JobBoard.Clock(leg.allowance)} allowed ({leg.length / leg.allowance * 3.6f:0.0} km/h needed on average)");
            var next = board.Legs[(i + 1) % board.Legs.Count];
            float link = Flat(next.pickup.point - leg.dropoff.point).magnitude;
            Check(link < 400f, $"route {i + 1} ends {link:0} m from where the next one starts, so the loop goes on");
        }
        float walk = Flat(board.Legs[0].pickup.point - start).magnitude;
        Check(walk < 300f, $"the first pickup is {walk:0} m from where the player starts");
        // the beacon stands on the target
        board.player = driver;
        board.Tick(0f);
        var beacon = board.ActiveBeacon;
        Check(beacon && Flat(beacon.transform.position - board.Legs[0].pickup.point).magnitude < 0.01f && beacon.GetComponent<Renderer>().sharedMaterial,
              $"the pickup beacon stands on the pickup point ({(beacon ? beacon.name : "none")})");
        Close(net);
    });

    // ================================================================== the job from offer to delivery
    /// <summary>Puts the player into their car, standing or moving at the given point.</summary>
    static void InCar(PlayerDriver d, CarController car, Vector3 at, float kmh)
    {
        if (d.Vehicle != car) d.Take(car);
        Vector3 fwd = Vector3.forward;
        car.transform.SetPositionAndRotation(at + Vector3.up * 0.3f, Quaternion.LookRotation(fwd));
        car.Body.position = car.transform.position;
        car.Body.rotation = car.transform.rotation;
        car.Body.linearVelocity = fwd * kmh / 3.6f;
        car.Body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
        d.Ride();
    }

    static void OnFoot(PlayerDriver d, Vector3 at)
    {
        var p = d.GetComponent<PlayerCharacter>();
        if (d.Vehicle)
        {
            var car = d.Vehicle;
            InCar(d, car, car.transform.position, 0f);
            if (!d.TryExit())
            {
                var fake = new GameObject("tmp").AddComponent<Rigidbody>();        // Take() leaves the old vehicle properly
                d.Take(fake.gameObject.AddComponent<CarController>());
                typeof(PlayerDriver).GetProperty("Vehicle").SetValue(d, null);
                Object.DestroyImmediate(fake.gameObject);
            }
        }
        p.SetOnFoot(true);
        p.Teleport(at, Quaternion.identity);
        Physics.SyncTransforms();
    }

    static void Run(JobBoard b, float seconds) { for (float t = 0f; t < seconds; t += 0.1f) b.Tick(0.1f); }

    internal static bool LoopTests() => Report("Delivery job test", "LoopTest.txt", () =>
    {
        var board = OpenMap(out var d, out var net, out var own);
        board.player = d;
        board.SetLeg(0);
        var leg = board.Job;
        board.Tick(Dt);
        Check(board.Now == JobBoard.State.Offered && board.Target == leg.pickup && board.ActiveBeacon && board.ActiveBeacon.name == "Pickup beacon",
              $"offered at the start: \"{board.Objective()}\"");
        // too far away to take it
        OnFoot(d, d.transform.position);
        board.Tick(Dt);
        Check(!board.AtPickup && !board.TryAccept(), $"cannot take the parcel {Flat(leg.pickup.point - d.transform.position).magnitude:0} m from the pickup");
        // on foot at the marker
        OnFoot(d, leg.pickup.point);
        board.Tick(Dt);
        string offer = board.Objective();
        Check(board.AtPickup && offer.StartsWith("J:"), $"on foot at the pickup the offer shows: \"{offer}\"");
        Check(board.TryAccept() && board.Now == JobBoard.State.Carrying && board.ActiveBeacon && board.ActiveBeacon.name == "Drop-off beacon",
              $"J takes the parcel: \"{board.Message}\"; the beacon moves to the drop-off");
        Check(!board.TryAccept(), "J again does nothing while carrying");
        board.Tick(10f);
        string obj = board.Objective();
        Check(obj.StartsWith("Deliver to " + leg.dropoff.name) && obj.Contains(JobBoard.Clock(leg.allowance - 10f) + " left"), $"objective while carrying: \"{obj}\"");
        // driving past the drop-off does not deliver; stopping beside it does
        InCar(d, own, leg.dropoff.lanes[0].transform.position, 25f);
        board.Tick(Dt);
        Check(board.Now == JobBoard.State.Carrying, $"driving past the drop-off at 25 km/h does not deliver ({Flat(d.transform.position - leg.dropoff.point).magnitude:0.0} m from it)");
        InCar(d, own, leg.dropoff.lanes[0].transform.position, 0f);
        int before = board.Delivered;
        board.Tick(Dt);
        Check(board.Delivered == before + 1 && board.Now == JobBoard.State.Offered && board.LegIndex == 1,
              $"stopped in the lane beside the drop-off ({Flat(d.transform.position - leg.dropoff.point).magnitude:0.0} m): delivered, \"{board.Message}\"; next route offered: {board.Job.pickup.name}");

        // the second route, delivered on foot, late
        var leg2 = board.Job;
        OnFoot(d, leg2.pickup.point);
        board.Tick(Dt);
        Check(board.TryAccept(), "second route taken on foot");
        Run(board, leg2.allowance + 20f);
        Check(board.Now == JobBoard.State.Carrying && board.Objective().Contains("late"), $"after the allowance the objective says late: \"{board.Objective()}\"");
        OnFoot(d, leg2.dropoff.point + Vector3.right * 2f);
        board.Tick(Dt);
        int third = 2 % board.Legs.Count;            // with two routes the loop is back at route 1
        Check(board.Delivered == before + 2 && board.Message.Contains("late") && board.LegIndex == third, $"delivered on foot, late: \"{board.Message}\"; route {third + 1} of {board.Legs.Count} is offered next");

        // timing out
        OnFoot(d, board.Job.pickup.point);
        board.Tick(Dt);
        board.TryAccept();
        int outs = board.TimedOut;
        Run(board, board.Job.allowance * 1.5f - 1f);
        bool stillOn = board.Now == JobBoard.State.Carrying;
        Run(board, 2f);
        Check(stillOn && board.TimedOut == outs + 1 && board.Now == JobBoard.State.Offered && board.LegIndex == third,
              $"half the allowance after it runs out ({JobBoard.Clock(board.Job.allowance * 1.5f)}) the job is cancelled: \"{board.Message}\"; the same route is offered again");
        Check(board.TryAccept(), "and can be taken again at once (the player is still at the pickup)");
        Close(net);
    });

    // ================================================================== trust
    /// <summary>One physics step of the player's car with the job board watching, as in the game.</summary>
    static void Step(PlayerDriver d, JobBoard b, CarController car, float dt = 0.02f)
    {
        car.GetComponent<ImpactWatch>().Remember();      // FixedUpdate does this in the game
        car.Step();
        Physics.Simulate(dt);
        d.Ride();
        b.Tick(dt);
    }

    /// <summary>Steers the car at a point at the given speed (a plain driver for the tests).</summary>
    internal static void Steer(CarController car, Vector3 to, float kmh)
    {
        Vector3 local = car.transform.InverseTransformDirection(Flat(to - car.transform.position).normalized);
        float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        car.steer = Mathf.Clamp(angle / car.maxSteerAngle, -1f, 1f);
        car.throttle = car.SpeedKmh < kmh ? 0.8f : 0f;
        car.brake = car.SpeedKmh > kmh + 6f ? 0.5f : 0f;
        car.handbrake = 0f;
    }

    static void Park(CarController car, Vector3 at, Vector3 forward)
    {
        car.transform.SetPositionAndRotation(at + Vector3.up * 0.3f, Quaternion.LookRotation(Flat(forward)));
        car.Body.position = car.transform.position;
        car.Body.rotation = car.transform.rotation;
        car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
        car.throttle = car.steer = car.handbrake = 0f;
        car.brake = 1f;
        Physics.SyncTransforms();
    }

    /// <summary>A straight run of lane nodes, about the given length, with no signal on it.</summary>
    static List<LaneNode> Straight(IEnumerable<LaneNode> nodes, float metres, Func<LaneNode, bool> ok = null)
    {
        foreach (var n in nodes)
        {
            if (!n || n.signal || ok != null && !ok(n)) continue;
            var run = new List<LaneNode> { n };
            Vector3 dir = Vector3.zero;
            float len = 0f;
            var cur = n;
            while (len < metres && cur.next.Count == 1 && cur.next[0] && !cur.next[0].signal)
            {
                var nx = cur.next[0];
                Vector3 seg = Flat(nx.transform.position - cur.transform.position);
                if (dir == Vector3.zero) dir = seg.normalized;
                if (Vector3.Angle(dir, seg) > 4f || Mathf.Abs(nx.transform.position.y - n.transform.position.y) > 3f) break;
                len += seg.magnitude; run.Add(nx); cur = nx;
            }
            if (len >= metres) return run;
        }
        return null;
    }

    internal static bool TrustTests() => Report("Trust test", "TrustTest.txt", () =>
    {
        // the rules
        Check(Trust.Apply(98, Trust.Event.OnTime) == 100 && Trust.Apply(3, Trust.Event.HitPerson) == 0 && Trust.Apply(50, Trust.Event.HitPerson) == 35,
              "trust stays within 0..100 (98 + on time = 100, 3 - hitting someone = 0, 50 - 15 = 35)");
        var ups = Enum.GetValues(typeof(Trust.Event)).Cast<Trust.Event>().Select(e => $"{e} {Trust.Change(e):+0;-0}");
        Check(Trust.Change(Trust.Event.OnTime) > 0 && Trust.Change(Trust.Event.Careful) > 0 && new[] { Trust.Event.Late, Trust.Event.Cancelled, Trust.Event.HitPerson, Trust.Event.HitCar, Trust.Event.RedLight }.All(e => Trust.Change(e) < 0)
              && Trust.Change(Trust.Event.HitPerson) < Trust.Change(Trust.Event.HitCar),
              $"rises for good work, falls for the rest, most for hitting someone: {string.Join(", ", ups)}");
        Check(Trust.Damage(3f) == 0f && Trust.Damage(Trust.KnockFree) == 0f && Trust.Damage(8f) > 0.2f && Trust.Damage(8f) < 0.3f && Trust.Damage(30f) == 1f,
              $"parcel damage by knock: 3 m/s {Trust.Damage(3f):P0}, 8 m/s {Trust.Damage(8f):P0}, 30 m/s {Trust.Damage(30f):P0}");

        var board = OpenMap(out var d, out var net, out var own);
        board.player = d;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            // deliveries: on time and careful, late, not at all
            board.TrustScore = 50;
            board.SetLeg(0);
            OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            board.Tick(30f);
            OnFoot(d, board.Job.dropoff.point); board.Tick(Dt);
            Check(board.TrustScore == 58, $"on time, careful, parcel 100 %: 50 -> {board.TrustScore} (+5 on time, +3 careful); \"{board.Message}\"");
            OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            board.Incident(Trust.Event.RedLight);
            board.Tick(30f);
            OnFoot(d, board.Job.dropoff.point); board.Tick(Dt);
            Check(board.TrustScore == 58 - 4 + 5, $"on time after a red light: no careful bonus, 58 -> {board.TrustScore} (-4, +5)");
            int t0 = board.TrustScore;
            OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            Run(board, board.Job.allowance + 5f);
            OnFoot(d, board.Job.dropoff.point); board.Tick(Dt);
            Check(board.TrustScore == t0 - 4, $"late: {t0} -> {board.TrustScore}");
            t0 = board.TrustScore;
            OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            Run(board, board.HardLimit + 1f);
            Check(board.TrustScore == t0 - 10 && board.Now == JobBoard.State.Offered, $"not delivered in time at all: {t0} -> {board.TrustScore}");

            // real knocks: the player's car on a straight, empty road
            var lanes = net.Built.lanes.SelectMany(l => l.nodes).ToList();
            var road = Straight(lanes.Where((n, i) => i % 5 == 0), 90f, n => n.speedLimitKmh >= 40f && SliceGeo.Flat(n.transform.position - board.Job.pickup.point).magnitude < 900f);
            Check(road != null, $"a straight 90 m of lane for the knock tests{(road != null ? $" from {road[0].transform.position:F0}" : "")}");
            if (road == null) return;
            Vector3 a = road[0].transform.position, z = road[^1].transform.position, dir = Flat(z - a).normalized;
            float Ground(Vector3 p) => SliceGeo.RoadSurfaceY(p.x, p.z, false);
            Vector3 On(float m) { Vector3 p = a + dir * m; p.y = Ground(p); return p; }
            var other = Object.FindFirstObjectByType<VehicleSwitcher>().cars.First(c => c != own && !c.twoWheeler && c.GetComponent<BoxCollider>().size.z < 6f);

            // drives at speed into what stands at 'm' metres; returns the trust change and the parcel left
            (int, float, float) Into(Action place, float kmh, float m, string what)
            {
                d.Take(own);
                Park(own, On(0f), dir);
                place();
                board.TrustScore = 50;
                board.SetLeg(0);
                OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
                d.Take(own);
                Park(own, On(0f), dir);
                own.brake = 0f;
                float top = 0f;
                for (int i = 0; i < 600 && Vector3.Dot(own.transform.position - a, dir) < m - 3f; i++) { Steer(own, On(m + 20f), kmh); Step(d, board, own); top = Mathf.Max(top, own.SpeedKmh); }
                for (int i = 0; i < 100; i++) { own.throttle = 0f; own.brake = 1f; Step(d, board, own); }
                int change = board.TrustScore - 50;
                foreach (var line in board.ImpactLog) Info("    impact " + line);
                board.ImpactLog.Clear();
                Info($"{what}: at {top:0} km/h, trust {change:+0;-0;0}, parcel {board.Parcel * 100f:0} %, incidents {board.Incidents}, message \"{board.Message}\"");
                return (change, board.Parcel, top);
            }

            var (dc, pc, vc) = Into(() => Park(other, On(45f), dir), 32f, 45f, $"into the parked {other.displayName}");
            Check(dc == Trust.Change(Trust.Event.HitCar) && pc < 0.95f && vc > 25f, $"hitting a parked {other.displayName} at {vc:0} km/h: trust {dc}, parcel {pc * 100f:0} %");
            Park(other, On(400f) + Vector3.up * 200f, dir);           // out of the way

            var walker = net.Built.walkers.First();
            walker.Init();
            Vector3 wherePerson = On(40f);
            var (dp, pp, vp) = Into(() => { walker.transform.position = wherePerson; walker.enabled = false; Physics.SyncTransforms(); }, 20f, 40f, "into a person standing in the lane");
            Check(dp == Trust.Change(Trust.Event.HitPerson), $"hitting someone on foot at {vp:0} km/h: trust {dp} (parcel {pp * 100f:0} %)");
            walker.transform.position = On(40f) + Vector3.up * 300f;
            Physics.SyncTransforms();

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "tmp wall";
            wall.transform.SetPositionAndRotation(On(50f) + Vector3.up * 1.5f, Quaternion.LookRotation(dir));
            wall.transform.localScale = new Vector3(12f, 3f, 0.6f);
            var (dw, pw, vw) = Into(() => Physics.SyncTransforms(), 32f, 50f, "into a wall");
            Check(dw == 0 && pw < 0.9f, $"into a wall at {vw:0} km/h: trust unchanged ({dw}), parcel {pw * 100f:0} %");
            Object.DestroyImmediate(wall);
            Physics.SyncTransforms();

            // run into from behind while standing: no fault of the player's
            d.Take(own);
            Park(own, On(60f), dir);
            Park(other, On(20f), dir);
            other.brake = 0f;
            board.TrustScore = 50;
            float otherTop = 0f;
            for (int i = 0; i < 500; i++)
            {
                Steer(other, On(90f), 25f);
                other.Step();
                own.throttle = 0f; own.brake = 1f;
                Step(d, board, own);
                otherTop = Mathf.Max(otherTop, other.SpeedKmh);
            }
            bool touched = Vector3.Dot(other.transform.position - own.transform.position, dir) > -4.5f || Vector3.Distance(own.transform.position, On(60f)) > 0.5f;
            Check(touched && board.TrustScore == 50, $"run into from behind at {otherTop:0} km/h while standing (pushed {Vector3.Distance(own.transform.position, On(60f) + Vector3.up * 0.3f):0.0} m): trust unchanged ({board.TrustScore - 50})");
            Park(other, On(400f) + Vector3.up * 200f, dir);

            var (dn, pn, vn) = Into(() => { }, 45f, 85f, "along the empty road");
            Check(dn == 0 && pn == 1f && board.Incidents == 0, $"just driving at {vn:0} km/h: no change ({dn}), parcel {pn * 100f:0} %");

            // red lights: through a signalled stop line on red, amber and green
            var before = new Dictionary<LaneNode, LaneNode>();
            foreach (var n in lanes) foreach (var m in n.next) if (m && !before.ContainsKey(m)) before[m] = n;
            LaneNode stopLine = null; Vector3 from = default;
            foreach (var n in board.Job.path.Concat(lanes).Where(n => n && n.signal && n.next.Count > 0))
            {
                // 40 m of straight lane up to it, and 25 m on
                var back = n; float len = 0f; bool straight = true;
                Vector3 d0 = Flat(n.next[0].transform.position - n.transform.position).normalized;
                while (len < 40f && before.TryGetValue(back, out var p))
                {
                    Vector3 seg = Flat(back.transform.position - p.transform.position);
                    if (Vector3.Angle(seg, d0) > 6f) { straight = false; break; }
                    len += seg.magnitude; back = p;
                }
                if (!straight || len < 40f) continue;
                stopLine = n; from = back.transform.position; break;
            }
            Check(stopLine, $"a signalled stop line with a straight approach{(stopLine ? $" at {stopLine.transform.position:F0}" : "")}");
            if (!stopLine) return;
            Vector3 way = Flat(stopLine.next[0].transform.position - stopLine.transform.position).normalized;
            int Through(TrafficLight.Phase phase)
            {
                var sig = stopLine.signal;
                float tAt = Enumerable.Range(0, 400).Select(k => k * 0.25f).First(tt => sig.PhaseAt(tt) == phase);
                sig.Tick(tAt);
                d.Take(own);
                Park(own, from, way);
                own.brake = 0f;
                board.TrustScore = 50;
                Vector3 beyond = stopLine.transform.position + way * 30f;
                for (int i = 0; i < 900 && Vector3.Dot(own.transform.position - stopLine.transform.position, way) < 20f; i++) { Steer(own, beyond, 35f); Step(d, board, own); sig.Tick(tAt); }
                for (int i = 0; i < 100; i++) { own.throttle = 0f; own.brake = 1f; Step(d, board, own); }
                Info($"through the stop line on {phase} at {own.transform.position:F0}: trust {board.TrustScore - 50:+0;-0;0}");
                return board.TrustScore - 50;
            }
            int red = Through(TrafficLight.Phase.Red), amber = Through(TrafficLight.Phase.Amber), green = Through(TrafficLight.Phase.Green);
            Check(red == Trust.Change(Trust.Event.RedLight) && amber == 0 && green == 0, $"through a signal on red: trust {red}; on amber {amber}; on green {green}");
        }
        finally
        {
            Physics.simulationMode = previous;
            Close(net);
        }
    });

    // ================================================================== earnings
    internal static bool EarningsTests() => Report("Earnings test", "EarningsTest.txt", () =>
    {
        const float len = 1338f, allow = 270f;
        var plain = Fare.Compute(len, allow, allow, 1f, 50, 0);
        Check(Fare.ForDistance(0f) == Fare.Base && Fare.ForDistance(1000f) == Fare.Base + Fare.PerKm && plain.total == plain.distance && plain.distance == 240,
              $"fare for the distance: Rs {Fare.Base} + Rs {Fare.PerKm} a km; 1338 m on the dot, trust 50: {plain}");
        var early = Fare.Compute(len, allow * 0.5f, allow, 1f, 50, 0);
        var earlyHit = Fare.Compute(len, allow * 0.5f, allow, 1f, 50, 1);
        Check(early.early == 36 && earlyHit.early == 0, $"in half the allowance: {early}; the same with an incident on the way: {earlyHit}");
        var late1 = Fare.Compute(len, allow * 1.25f, allow, 1f, 50, 0);
        var late2 = Fare.Compute(len, allow * 1.5f, allow, 1f, 50, 0);
        Check(late1.late == 60 && late2.late == 120, $"late by a quarter of the allowance: {late1}; by half: {late2}");
        var dented = Fare.Compute(len, allow, allow, 0.7f, 50, 0);
        Check(dented.care == 72, $"parcel at 70 %: {dented}");
        var high = Fare.Compute(len, allow, allow, 1f, 100, 0);
        var low = Fare.Compute(len, allow, allow, 1f, 20, 0);
        Check(high.tip == 24 && low.tip == 0, $"trust 100: {high}; trust 20: {low}");
        var worst = Fare.Compute(len, allow * 1.5f, allow, 0f, 0, 3);
        Check(worst.total == 0, $"never below nothing: very late with a broken parcel: {worst}");
        // sweeps: quicker never pays less, more damage never pays more, a longer route never pays less
        bool faster = true, care = true, longer = true;
        for (float t = 30f; t < allow * 1.5f; t += 5f) faster &= Fare.Compute(len, t, allow, 1f, 60, 0).total >= Fare.Compute(len, t + 5f, allow, 1f, 60, 0).total;
        for (float c = 1f; c > 0.05f; c -= 0.05f) care &= Fare.Compute(len, 200f, allow, c, 60, 0).total >= Fare.Compute(len, 200f, allow, c - 0.05f, 60, 0).total;
        for (float m = 200f; m < 5000f; m += 100f) longer &= Fare.ForDistance(m + 100f) >= Fare.ForDistance(m);
        Check(faster && care && longer, "quicker never pays less, more damage never pays more, a longer route never pays less (sweeps)");
        Check(Fare.Rs(1265) == "Rs 1,265" && Fare.Rs(0) == "Rs 0", $"money shown as {Fare.Rs(1265)}");

        // in the game: wallet, jobs, the summary
        var board = OpenMap(out var d, out var net, out _);
        board.player = d;
        board.Wallet = 500; board.TrustScore = 70; board.JobsDone = 4;
        board.SetLeg(0);
        OnFoot(d, board.Job.pickup.point); board.Tick(Dt);
        string offer = board.Objective();
        Check(offer.Contains(Fare.Rs(Fare.ForDistance(board.Job.length))), $"the offer names the fare: \"{offer}\"");
        board.TryAccept();
        var leg = board.Job;
        Run(board, 120f);
        OnFoot(d, leg.dropoff.point); board.Tick(Dt);
        var want = Fare.Compute(leg.length, board.Last.seconds, leg.allowance, 1f, 70, 0);
        var lines = board.Last.Lines();
        Check(board.Wallet == 500 + want.total && board.JobsDone == 5 && board.Last.delivered && board.Last.fare.total == want.total,
              $"delivered in {JobBoard.Clock(board.Last.seconds)}: wallet Rs 500 -> {Fare.Rs(board.Wallet)} ({want}), jobs 4 -> {board.JobsDone}");
        Check(board.SummaryShown && lines.Length == 4 && lines[2].StartsWith("Paid " + Fare.Rs(want.total)), "summary on screen: " + string.Join(" | ", lines));
        Check(board.Status().StartsWith(Fare.Rs(board.Wallet)) && board.Status().Contains("Trust " + board.TrustScore) && board.Status().Contains("Jobs 5"), $"top right: \"{board.Status()}\"");
        long w = board.Wallet;
        OnFoot(d, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
        Check(!board.SummaryShown, "the summary goes when the next parcel is taken");
        board.Tick(1f);
        Check(board.Status().Contains("Parcel 100 %"), $"while carrying: \"{board.Status()}\"");
        Run(board, board.HardLimit + 1f);
        Check(board.Wallet == w && board.JobsDone == 5 && !board.Last.delivered && board.SummaryShown, "not delivered: nothing paid: " + string.Join(" | ", board.Last.Lines()));
        Close(net);
    });

    // ================================================================== saving
    internal static bool SaveTests() => Report("Saving test", "SaveTest.txt", () =>
    {
        UseTestSave();
        int errors = 0;
        void Count(string text, string stack, LogType type) { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++; }
        Application.logMessageReceived += Count;
        try
        {
            string path = TestSave;
            Check(SaveStore.Path == path && !realBefore.ContainsKey(Path.GetFullPath(SaveStore.Path)),
                  $"the tests save to {path}, not to the game's save in {Application.persistentDataPath}");
            Check(SaveStore.FromArgs(new[] { "game.exe", "-margalla-save", "D:/x/s.json" }) == "D:/x/s.json" && SaveStore.FromArgs(new[] { "game.exe" }) == null && SaveStore.FromArgs(new[] { "game.exe", "-margalla-save" }) == null,
                  "-margalla-save \"file\" on the command line picks the file; without it the default");
            Check(!SaveStore.Allowed(new[] { "game.exe", "-margalla-bench", "out" }) && SaveStore.Allowed(new[] { "game.exe" }), "the benchmark neither loads nor saves");
            Check(SaveStore.DefaultPath.StartsWith(Application.persistentDataPath) && SaveStore.DefaultPath.EndsWith(SaveStore.EditorFileName),
                  $"the game's own save lives in persistentDataPath: {SaveStore.DefaultPath} (in the editor; a built game uses {SaveStore.FileName})");

            // missing
            var fresh = SaveStore.Load(path, out string note);
            Check(fresh.wallet == 0 && fresh.trust == Trust.Start && fresh.jobsDone == 0 && fresh.nextRoute == 0, $"no file: starting values (Rs 0, trust {Trust.Start}, 0 jobs), \"{note}\"");
            // round trip
            var a = new SaveData { wallet = 12345, trust = 77, jobsDone = 9, nextRoute = 1 };
            bool saved = SaveStore.Save(a, path, out string err);
            var b = SaveStore.Load(path, out note);
            Check(saved && b.wallet == 12345 && b.trust == 77 && b.jobsDone == 9 && b.nextRoute == 1 && !File.Exists(path + ".tmp"),
                  $"saved and read back: Rs {b.wallet}, trust {b.trust}, {b.jobsDone} jobs, route {b.nextRoute}; no temporary file left{(err == null ? "" : "; " + err)}");
            // replace an existing save
            saved = SaveStore.Save(new SaveData { wallet = 99, trust = 12, jobsDone = 10, nextRoute = 0 }, path, out err);
            b = SaveStore.Load(path, out note);
            Check(saved && b.wallet == 99 && b.trust == 12 && b.jobsDone == 10 && !File.Exists(path + ".tmp"), "a new save replaces the old one (temporary file, then replace)");
            Info("file: " + File.ReadAllText(path).Replace("\n", " ").Replace("  ", ""));
            // a write that cannot happen leaves the old save as it was
            Directory.CreateDirectory(path + ".tmp");
            saved = SaveStore.Save(new SaveData { wallet = 5 }, path, out err);
            Directory.Delete(path + ".tmp");
            b = SaveStore.Load(path, out note);
            Check(!saved && err != null && b.wallet == 99, $"when the new file cannot be written, the old save stays whole (Rs {b.wallet}): \"{err}\"");

            // corrupt files
            var bad = new (string what, string text)[]
            {
                ("random bytes", "\u0001\u00ff\u0013garbage\u0000"), ("cut off half way", "{\"version\": 1, \"wallet\": 4"), ("empty", ""), ("only spaces", "   \n"),
                ("the word null", "null"), ("a JSON list", "[1,2,3]"), ("a number", "42"), ("version 0", "{\"version\":0,\"wallet\":5000}"),
            };
            foreach (var (what, text) in bad)
            {
                File.WriteAllText(path, text);
                if (File.Exists(path + ".bad")) File.Delete(path + ".bad");
                int e0 = errors;
                SaveData d = null; Exception ex = null;
                try { d = SaveStore.Load(path, out note); } catch (Exception e) { ex = e; }
                Check(ex == null && d != null && d.wallet == 0 && d.trust == Trust.Start && d.jobsDone == 0 && errors == e0 && File.Exists(path + ".bad"),
                      $"corrupt file ({what}): starting values, no error, kept as .bad: \"{note}\"");
            }
            File.WriteAllText(path, "{\"version\":1,\"wallet\":-50,\"trust\":500,\"jobsDone\":-3,\"nextRoute\":-1}");
            b = SaveStore.Load(path, out note);
            Check(b.wallet == 0 && b.trust == 100 && b.jobsDone == 0 && b.nextRoute == 0, $"out-of-range values are brought within range: \"{note}\"");
            File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}' });
            b = SaveStore.Load(path, out note);
            Check(b.trust == Trust.Start, $"a file with only a byte order mark and {{}}: \"{note}\"");

            // what was found, the numbered copies, and the last good save
            void Clean() { foreach (var x in Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + "*")) File.Delete(x); }
            Clean();
            SaveStore.Load(path, out var status, out string badCopy, out note);
            Check(status == SaveStore.Status.Missing && badCopy == null && !SaveStore.CanRestore(path) && !SaveStore.Restore(path), $"no file, no backup: {status}, nothing to restore");
            File.WriteAllText(path, "first broken save");
            SaveStore.Load(path, out status, out badCopy, out _);
            string one = badCopy;
            File.WriteAllText(path, "");
            SaveStore.Load(path, out var emptyStatus, out badCopy, out _);
            string two = badCopy;
            SaveStore.Load(path, out _, out string again, out _);
            Check(status == SaveStore.Status.Unreadable && emptyStatus == SaveStore.Status.Unreadable && one == path + ".bad" && two == path + ".bad.2" && again == two && File.ReadAllText(one) == "first broken save",
                  $"a corrupt and an empty save are {status}; the first copy is never written over: {Path.GetFileName(one)}, {Path.GetFileName(two)}");
            Clean();
            SaveStore.Save(new SaveData { wallet = 100, jobsDone = 1 }, path, out _);
            Check(!File.Exists(SaveStore.BackupOf(path)), "the first save has nothing to back up");
            SaveStore.Save(new SaveData { wallet = 200, jobsDone = 2 }, path, out _);
            Check(SaveStore.CanRestore(path) && SaveStore.Load(SaveStore.BackupOf(path), out _).wallet == 100, "each save keeps the one before it as .bak");
            File.WriteAllText(path, "broken");
            SaveStore.Save(new SaveData { wallet = 0 }, path, out _);
            Check(SaveStore.Load(SaveStore.BackupOf(path), out _).wallet == 100, "an unreadable save never becomes the backup");
            File.WriteAllText(path, "broken");
            Check(SaveStore.Restore(path), "the backup is put back");
            b = SaveStore.Load(path, out status, out _, out _);
            Check(status == SaveStore.Status.Loaded && b.wallet == 100 && b.jobsDone == 1, $"and loads: Rs {b.wallet}, {b.jobsDone} job");
            File.WriteAllText(SaveStore.BackupOf(path), "broken too");
            Check(!SaveStore.CanRestore(path) && !SaveStore.Restore(path) && SaveStore.Load(path, out _).wallet == 100, "a backup that cannot be read is not offered and not used");
            Clean();

            // the game: load at start, save after a delivery and on quit, start again where it left off
            File.Delete(path);
            var board = OpenMap(out var d2, out var net, out _);
            board.player = d2;
            board.saving = true;
            board.LoadSave();
            Check(board.Wallet == 0 && board.TrustScore == 50 && board.JobsDone == 0 && board.LegIndex == 0, $"first start: {board.Status()}, route 1 offered, \"{board.SaveNote}\"");
            OnFoot(d2, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            Run(board, 100f);
            OnFoot(d2, board.Job.dropoff.point); board.Tick(Dt);
            var onDisk = SaveStore.Load(path, out _);
            Check(File.Exists(path) && onDisk.wallet == board.Wallet && board.Wallet > 0 && onDisk.trust == board.TrustScore && onDisk.jobsDone == 1 && onDisk.nextRoute == 1,
                  $"saved on delivery: Rs {onDisk.wallet}, trust {onDisk.trust}, {onDisk.jobsDone} job, next route {onDisk.nextRoute + 1}");
            long wallet = board.Wallet; int trust = board.TrustScore;
            OnFoot(d2, board.Job.pickup.point); board.Tick(Dt); board.TryAccept();
            board.Incident(Trust.Event.HitCar);
            board.SaveGame();                     // what quitting does
            board.Wallet = 1; board.TrustScore = 1; board.JobsDone = 0; board.SetLeg(0);
            board.LoadSave();                     // a new session
            Check(board.Wallet == wallet && board.TrustScore == trust - 5 && board.JobsDone == 1 && board.LegIndex == 1 && board.Now == JobBoard.State.Offered,
                  $"quit while carrying, start again: {board.Status()}, route 2 offered again (the unfinished parcel is not kept)");
            File.WriteAllText(path, "{ broken");
            int before = errors;
            board.LoadSave();
            Check(board.Wallet == 0 && board.TrustScore == 50 && errors == before, $"start with a corrupt save: fresh start, no error: \"{board.SaveNote}\"");
            board.saving = false;
            File.Delete(path);
            Check(!board.SaveGame() && !File.Exists(path), "with saving off (benchmark) nothing is written");
            Close(net);
            Check(errors == 0, $"errors logged during the saving tests: {errors}");
        }
        finally
        {
            Application.logMessageReceived -= Count;
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(TestSave), Path.GetFileName(TestSave) + ".*")) File.Delete(f);
        }
        var after = RealSaves();
        bool same = after.All(kv => realBefore[kv.Key] == kv.Value);
        Check(same, "the game's own save files are as they were before the first job test ran: " + string.Join("; ", after.Select(kv => $"{Path.GetFileName(kv.Key)} {kv.Value}")));
    });

    // ================================================================== driving the routes
    /// <summary>
    /// Both routes, one after the other as a player would take them, driven by a careful scripted driver
    /// in the player's own car among the AI traffic, signals and pedestrians, with real physics.
    /// </summary>
    internal static bool DriveTests() => Report("Delivery drive test", "DriveTest.txt", () =>
    {
        var board = OpenMap(out var d, out var net, out var own);
        board.player = d;
        board.saving = true;
        var built = net.Built;
        var spawner = net.spawner;
        spawner.avoid = d.transform;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        try
        {
            spawner.spawned.Clear();
            spawner.Spawn();
            var agents = spawner.spawned.ToList();
            foreach (var a in agents) a.GetComponent<CarController>().Prepare();
            foreach (var w in built.walkers) w.Init();
            float clock = 0f;
            void Tick(RouteFollower f)
            {
                foreach (var l in built.lights) l.Tick(clock);
                foreach (var a in spawner.spawned.ToList()) { if (!a) continue; a.Drive(); a.GetComponent<CarController>().Step(); }
                spawner.Recycle(0.02f);
                foreach (var w in built.walkers) w.Step(0.02f);
                if (f != null) f.Drive(0.02f); else { own.throttle = 0f; own.brake = 1f; }
                own.GetComponent<ImpactWatch>().Remember();
                own.Step();
                Physics.Simulate(0.02f);
                d.Ride();
                board.Tick(0.02f);
                clock += 0.02f;
            }
            board.TrustScore = 50; board.Wallet = 0; board.JobsDone = 0;
            board.SetLeg(0);
            Info($"{agents.Count} AI vehicles, {built.walkers.Count} pedestrians, {built.lights.Count} signals; the player's {own.displayName}, a careful scripted driver (at most {new RouteFollower(own, board.Job.path).cruiseKmh:0} km/h, stops at red and amber, queues)");
            for (int k = 0; k < board.Legs.Count; k++)
            {
                var leg = board.Job;
                // at the pickup: the car stands in the lane beside it
                Vector3 dir = Flat(leg.path[1].transform.position - leg.path[0].transform.position);
                if (d.Vehicle != own) d.Take(own);
                Park(own, leg.path[0].transform.position, dir);
                for (int i = 0; i < 50; i++) Tick(null);
                board.Tick(0f);
                bool took = board.TryAccept();
                Check(took, $"route {k + 1}: parcel taken from the car, standing {Flat(own.transform.position - leg.pickup.point).magnitude:0.0} m from {leg.pickup.name}");
                if (!took) break;
                var f = new RouteFollower(own, leg.path);
                int done = board.Delivered, trust0 = board.TrustScore, logged = board.TrustLog.Count;
                long wallet0 = board.Wallet;
                float queued = 0f, held = 0f, top = 0f, t0 = clock, metres = 0f;
                Vector3 last = own.transform.position;
                while (board.Delivered == done && board.Now == JobBoard.State.Carrying && clock - t0 < leg.allowance * 1.6f)
                {
                    Tick(f);
                    if (f.Queued) queued += 0.02f;
                    if (f.HeldBySignal && own.SpeedKmh < 2f) held += 0.02f;
                    top = Mathf.Max(top, own.SpeedKmh);
                    metres += Flat(own.transform.position - last).magnitude; last = own.transform.position;
                }
                var sum = board.Last;
                bool delivered = board.Delivered == done + 1;
                var events = board.TrustLog.Skip(logged).Select(e => $"{e.what} {e.change:+0;-0}").ToList();
                Info($"route {k + 1}: {metres:0} m driven in {JobBoard.Clock(clock - t0)} ({metres / Mathf.Max(1f, clock - t0) * 3.6f:0.0} km/h average, top {top:0}), {held:0} s at red or amber, {queued:0} s queued behind traffic or people, {f.Reversals} back-offs, {leg.path.Count(n => n.signal)} signalled stop lines on the way; trust events: {string.Join(", ", events)}");
                Check(delivered && sum.delivered && sum.seconds <= leg.allowance,
                      $"route {k + 1} ({leg.pickup.name} -> {leg.dropoff.name}, {leg.length:0} m): delivered in {JobBoard.Clock(sum?.seconds ?? 0f)} of {JobBoard.Clock(leg.allowance)} allowed ({(sum != null ? (leg.allowance - sum.seconds) / leg.allowance * 100f : 0f):0} % to spare)");
                if (!delivered) { Info($"arrived {f.Arrived}, {Flat(own.transform.position - leg.dropoff.point).magnitude:0.0} m from the drop-off point; stopped at {own.transform.position:F0}, {f.Left:0} m of the route left, lane point {f.Index} of {leg.path.Count}"); break; }
                Check(board.Incidents == 0 && sum.parcel >= 0.99f && board.TrustScore - trust0 == Trust.Change(Trust.Event.OnTime) + Trust.Change(Trust.Event.Careful),
                      $"route {k + 1}: careful: {board.Incidents} incidents, parcel {sum.parcel * 100f:0} %, trust {trust0} -> {board.TrustScore}");
                Check(board.Wallet - wallet0 == sum.fare.total && sum.fare.total >= sum.fare.distance, $"route {k + 1}: paid {sum.fare}; wallet {Fare.Rs(board.Wallet)}");
                if (k + 1 < board.Legs.Count) Check(board.LegIndex == (k + 1) % board.Legs.Count, $"route {k + 2} is offered next: {board.Job.pickup.name}");
            }
            Check(board.LegIndex == 0 && board.Delivered == board.Legs.Count, $"the loop is back at route 1 after {board.Delivered} deliveries, ready to go again");
            var saved = SaveStore.Load(SaveStore.Path, out _);
            Check(saved.wallet == board.Wallet && saved.jobsDone == board.JobsDone && saved.trust == board.TrustScore, $"saved after the last delivery: {Fare.Rs(saved.wallet)}, trust {saved.trust}, {saved.jobsDone} jobs");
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

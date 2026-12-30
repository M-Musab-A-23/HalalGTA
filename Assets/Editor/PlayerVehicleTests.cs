using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests for getting in and out of vehicles (all of them, in easy and awkward places) and for the
/// rule about whose vehicles the player may use. Where a safe exit is claimed, separate checks here
/// decide whether it really was one.
/// Batch: -executeMethod PlayerTests.RunVehicles (or RunPermission)
/// </summary>
public static partial class PlayerTests
{
    [MenuItem("Margalla Drive/Player/Test Vehicles")] public static void RunVehicles() => Exit(VehicleTests());
    [MenuItem("Margalla Drive/Player/Test Permission")] public static void RunPermission() => Exit(PermissionTests());

    static PlayerDriver OpenMapWithPlayer(out SliceRoadData data, out VehicleSwitcher switcher)
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
        Physics.SyncTransforms();
        data = SliceRoadData.Parse(System.IO.File.ReadAllText(IslamabadSliceBuilder.ChunkFolder + "/slice_roads.json"));
        var driver = Object.FindFirstObjectByType<PlayerDriver>();
        switcher = Object.FindFirstObjectByType<VehicleSwitcher>();
        driver.GetComponent<PlayerCharacter>().Init();
        foreach (var c in switcher.cars) { c.Prepare(); c.brake = 1f; }
        return driver;
    }

    static void Run(IEnumerable<CarController> cars, float seconds)
    {
        for (float t = 0f; t < seconds; t += 0.02f) { foreach (var c in cars) c.Step(); Physics.Simulate(0.02f); }
    }

    static void Place(CarController car, Vector3 at, Vector3 forward)
    {
        car.transform.SetPositionAndRotation(at + Vector3.up * 0.25f, Quaternion.LookRotation(Flat(forward)));
        car.Body.position = car.transform.position;
        car.Body.rotation = car.transform.rotation;
        car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
        car.throttle = car.steer = car.handbrake = 0f;
        car.brake = 1f;
        Physics.SyncTransforms();
    }

    static bool Mine(Collider c, CarController car, PlayerCharacter p) => c.transform.IsChildOf(car.transform) || c.transform.IsChildOf(p.transform);

    /// <summary>Independent look at where the player stands after getting out. Null when it is a good place.</summary>
    static string BadPlace(PlayerCharacter p, CarController car, float carGround)
    {
        Vector3 feet = p.transform.position;
        // standing in something?
        foreach (var c in Physics.OverlapCapsule(feet + Vector3.up * 0.42f, feet + Vector3.up * 1.45f, 0.26f, ~0, QueryTriggerInteraction.Ignore))
            if (!c.transform.IsChildOf(p.transform) && !ExitSpot.IsGround(c)) return $"stands in {c.name}";
        // inside a house: from high above, a roof comes before the ground, unless that is a bridge over the road
        foreach (var h in Physics.RaycastAll(feet + Vector3.up * 60f, Vector3.down, 59f, ~0, QueryTriggerInteraction.Ignore))
            if (h.collider.name.EndsWith("_Buildings")) return "is under a roof";
        // a wall between the vehicle and the player
        Vector3 chest = feet + Vector3.up * 1.1f, seat = car.GetComponent<BoxCollider>().ClosestPoint(chest);
        foreach (var (a, b) in new[] { (chest, seat), (seat, chest) })
            foreach (var h in Physics.RaycastAll(a, (b - a).normalized, (b - a).magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (!Mine(h.collider, car, p)) return $"{h.collider.name} lies between";
        if (Mathf.Abs(feet.y - carGround) > 0.75f) return $"{feet.y - carGround:0.0} m from the vehicle's level";
        if ((Flat(feet) - Flat(car.GetComponent<BoxCollider>().ClosestPoint(feet))).magnitude > 1.2f) return "far from the vehicle";
        return null;
    }

    /// <summary>Gets in, drives a little, stops, gets out; notes everything that is not right.</summary>
    static string Cycle(PlayerDriver driver, CarController car, float drive, out bool refused)
    {
        refused = false;
        var p = driver.GetComponent<PlayerCharacter>();
        // walk up to the vehicle: anywhere free beside it
        if (!ExitSpot.Find(car, out Vector3 beside)) { refused = true; return null; }
        p.SetOnFoot(true);
        p.Teleport(beside, Quaternion.identity);
        for (int i = 0; i < 20; i++) p.Step(Dt);
        if (!driver.TryEnter()) return $"could not get in ({driver.Message}; nearest {(driver.Nearest() ? driver.Nearest().name : "none")})";
        if (driver.Vehicle != car) { string other = driver.Vehicle.name; driver.TryExit(); return "got into another vehicle: " + other; }
        if (p.OnFoot || p.GetComponent<CharacterController>().enabled || p.model.gameObject.activeSelf || !car.playerControlled) return "still on foot after getting in";
        if (!driver.carCamera.enabled || driver.footCamera.enabled || driver.carCamera.target != car.transform) return "wrong camera in the vehicle";
        if (drive > 0f)
        {
            Vector3 from = car.transform.position;
            car.brake = 0f; car.throttle = 1f;
            Run(new[] { car }, drive);
            if (car.SpeedKmh > 5f)
            {
                if (driver.TryExit()) return "could get out while moving";
            }
            if ((car.transform.position - from).magnitude < 1f) return $"did not drive off ({(car.transform.position - from).magnitude:0.0} m)";
            car.throttle = 0f; car.brake = 1f;
            Run(new[] { car }, 6f);
        }
        driver.Ride();
        if ((p.transform.position - car.transform.position).magnitude > 0.1f) return "the player was left behind";
        float level = car.transform.position.y;
        if (!driver.TryExit()) { refused = true; return null; }
        if (!p.OnFoot || !p.GetComponent<CharacterController>().enabled || car.playerControlled || car.brake < 1f) return "not on foot after getting out";
        if (!p.model.gameObject.activeSelf) return $"figure not to be seen after getting out (camera {driver.footCamera.Current:0.0} m away)";
        if (!driver.footCamera.enabled || driver.carCamera.enabled) return "wrong camera on foot";
        string bad = BadPlace(p, car, level);
        if (bad != null) return $"bad place {p.transform.position:F1}: {bad}";
        Vector3 stood = p.transform.position;
        for (int i = 0; i < 120; i++) { p.wish = Vector3.zero; p.Step(Dt); }
        if ((p.transform.position - stood).magnitude > 0.4f) return $"moved {(p.transform.position - stood).magnitude:0.0} m by itself after getting out at {stood:F1}";
        return null;
    }

    internal static bool VehicleTests() => Report("Getting in and out test", "VehicleTest.txt", () =>
    {
        var driver = OpenMapWithPlayer(out var data, out var switcher);
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        var cars = switcher.cars;
        Check(cars.Length == 10, $"{cars.Length} vehicles in the scene");
        foreach (var c in cars) c.GetComponent<VehicleAccess>().right = VehicleAccess.Right.Owned;     // this test is about doors, not permission
        Run(cars, 2f);
        var home = cars.ToDictionary(c => c, c => (c.transform.position, c.transform.rotation));

        // riders sit on a vehicle only while someone drives it
        foreach (var c in cars)
        {
            var a = c.GetComponent<VehicleAccess>();
            bool built = a.HasRider;
            a.ShowRider(false);
            bool gone = !a.HasRider;
            a.ShowRider(true);
            bool back = a.HasRider == built;
            a.ShowRider(false);
            if (built) Check(gone && back, $"{c.displayName}: its rider is off when parked and on when driven");
        }

        foreach (var car in cars)
        {
            var others = cars.Where(c => c != car).ToList();
            foreach (var o in others) o.gameObject.SetActive(false);
            var counts = new List<string>(); bool good = true;
            void Set(string name, IEnumerable<(Vector3 at, Vector3 dir)> places, float drive, bool mustOpen)
            {
                int n = 0, bad = 0, shut = 0;
                foreach (var (at, dir) in places)
                {
                    Place(car, at, dir);
                    Run(new[] { car }, 1.2f);
                    if (Vector3.Dot(car.transform.up, Vector3.up) < 0.9f) continue;      // the vehicle itself does not fit there
                    n++;
                    string wrong = Cycle(driver, car, drive, out bool refused);
                    if (refused) { shut++; if (driver.Vehicle) driver.Take(car); }
                    if (wrong != null && ++bad <= 4) log.AppendLine($"INFO    {car.displayName}, {name} at {at:F0}: {wrong}");
                    // leave the vehicle whatever happened, for the next place
                    if (driver.Vehicle) ForceOut(driver);
                }
                good &= n > 0 && bad == 0 && (!mustOpen || shut == 0);
                counts.Add($"{name} {n - bad - shut}/{n}{(shut > 0 ? $" ({shut} no safe place, stayed in)" : "")}");
            }
            float half = car.GetComponent<BoxCollider>().size.x * 0.5f, longHalf = car.GetComponent<BoxCollider>().size.z * 0.5f;
            Set("open street", OpenStreet(data, 6), 2.5f, true);
            Set("against a wall", AgainstWall(data, 12, half, longHalf, false), 0f, true);
            Set("between two walls", AgainstWall(data, 8, half, longHalf, true), 0f, false);
            Set("under the bridges", data.CrossingPoints().Where((_, i) => i % 4 == 0).Select(c => Lane(data, c, true, 1.8f)).Where(v => v.HasValue).Select(v => v.Value), 0f, false);
            Set("on the bridges", data.CrossingPoints().Where((_, i) => i % 4 == 0).Select(c => Lane(data, c, false, 1.8f)).Where(v => v.HasValue).Select(v => v.Value), 0f, false);
            Set("beside the cutting", CutEdge(data, 10, half), 0f, false);
            Check(good, $"{car.displayName}: {string.Join(", ", counts)}");
            car.transform.SetPositionAndRotation(home[car].Item1, home[car].Item2);
            foreach (var o in others) o.gameObject.SetActive(true);
            Physics.SyncTransforms();
            driver.GetComponent<PlayerCharacter>().SetOnFoot(true);
        }

        // back in the car park, all of them side by side
        foreach (var c in cars) { c.transform.SetPositionAndRotation(home[c].Item1, home[c].Item2); c.Body.linearVelocity = Vector3.zero; c.brake = 1f; c.throttle = 0f; }
        Physics.SyncTransforms();
        Run(cars, 1f);
        int lot = 0;
        foreach (var c in cars)
        {
            foreach (var o in cars) o.GetComponent<VehicleAccess>().right = o == c ? VehicleAccess.Right.Owned : VehicleAccess.Right.None;
            string wrong = Cycle(driver, c, 0f, out bool refused);
            if (wrong == null && !refused) lot++; else log.AppendLine($"INFO    car park, {c.displayName}: {wrong ?? "no safe place"}");
            if (driver.Vehicle) ForceOut(driver);
        }
        Check(lot == cars.Length, $"car park, parked side by side: {lot}/{cars.Length} in and out of exactly the right one");

        Traffic(driver, cars[0], data);
        Trapped(driver, cars, data);
        ChaseCamera(driver, cars, data);
        Physics.simulationMode = previous;
    });

    static void ForceOut(PlayerDriver d)
    {
        var car = d.Vehicle;
        var fake = new GameObject("tmp").AddComponent<Rigidbody>();        // Take() leaves the old vehicle properly
        var stand = fake.gameObject.AddComponent<CarController>();
        d.Take(stand);
        typeof(PlayerDriver).GetProperty("Vehicle").SetValue(d, null);
        Object.DestroyImmediate(fake.gameObject);
        car.playerControlled = false;
        d.GetComponent<PlayerCharacter>().SetOnFoot(true);
        d.carCamera.enabled = false;
        d.footCamera.enabled = true;
    }

    // ------------------------------------------------------------------ places
    static IEnumerable<(Vector3, Vector3, SliceRoadData.Road)> Along(SliceRoadData data, float step, Func<SliceRoadData.Road, bool> which)
    {
        foreach (var r in data.roads.Where(r => r.highway != null && SliceLanes.Classes.ContainsKey(r.highway) && which(r)))
        {
            var pts = SliceRoadData.Points(r);
            for (int i = 1; i < pts.Count; i++)
            {
                Vector3 seg = pts[i] - pts[i - 1];
                for (float s = step * 0.5f; s < seg.magnitude; s += step) yield return (pts[i - 1] + seg.normalized * s, seg.normalized, r);
            }
        }
    }

    static IEnumerable<T> Spread<T>(IEnumerable<T> all, int count)
    {
        var l = all.ToList();
        for (int i = 0; i < count && l.Count > 0 && i < l.Count; i++) yield return l[(int)((long)i * l.Count / Mathf.Min(count, l.Count))];
    }

    static IEnumerable<(Vector3, Vector3)> OpenStreet(SliceRoadData data, int count) =>
        Spread(Along(data, 90f, r => r.highway == "tertiary" || r.highway == "secondary").Where(p => data.CutDepth(p.Item1.x, p.Item1.z) <= 0f
            && !Physics.CheckSphere(Ground(p.Item1) + Vector3.up * 2f, 1.5f) && !Physics.SphereCast(Ground(p.Item1) + Vector3.up * 2.2f, 1.6f, p.Item2, out _, 25f)), count)
        .Select(p => (Ground(p.Item1), p.Item2));

    /// <summary>Pulled up with the driver's door 25 cm from a house wall (every other place: the passenger's side), or between two houses.</summary>
    static IEnumerable<(Vector3, Vector3)> AgainstWall(SliceRoadData data, int count, float half, float longHalf, bool two)
    {
        var res = new List<(Vector3, Vector3)>();
        int k = 0;
        foreach (var (m, dir, r) in Along(data, 14f, r => r.highway == "residential" && !r.sunk))
        {
            Vector3 g = Ground(m), side = Vector3.Cross(Vector3.up, dir);
            if (float.IsNaN(g.y) || data.CutDepth(m.x, m.z) > 0f) continue;
            bool right = Wall(g, side, out float dr), left = Wall(g, -side, out float dl);
            if (two ? !(right && left && dr + dl < 9f) : !(right || left)) continue;
            bool toRight = right && (!left || dr < dl);
            Vector3 d = toRight ? side : -side;
            Vector3 at = Ground(g + d * ((toRight ? dr : dl) - half - 0.25f));
            Vector3 facing = k % 2 == 0 ? dir : -dir;
            if (float.IsNaN(at.y) || Physics.OverlapBox(at + Vector3.up * 1.3f, new Vector3(half + 0.05f, 0.9f, longHalf + 0.1f), Quaternion.LookRotation(facing)).Any(h => h.name.EndsWith("_Buildings"))) continue;
            res.Add((at, facing));
            k++;
        }
        return Spread(res, count);
    }

    /// <summary>In the left lane of the upper or lower road through a bridge crossing.</summary>
    static (Vector3, Vector3)? Lane(SliceRoadData data, Vector3 c, bool sunk, float left)
    {
        var line = Through(data, c, sunk, 12f);
        if (line == null) return null;
        int i = Enumerable.Range(0, line.Count).OrderBy(k => (line[k] - Flat(c)).sqrMagnitude).First();
        Vector3 dir = Flat(line[Mathf.Min(i + 1, line.Count - 1)] - line[Mathf.Max(i - 1, 0)]).normalized;
        Vector3 at = Flat(c) - Vector3.Cross(Vector3.up, dir) * left;
        float y = sunk ? SliceGeo.RoadSurfaceY(at.x, at.z, true) : SliceGeo.DeckY(at.x, at.z);
        return float.IsNaN(y) ? null : (new Vector3(at.x, y, at.z), dir);
    }

    /// <summary>On level ground with the driver's side a metre or so from where the 7th Avenue cutting falls away.</summary>
    static IEnumerable<(Vector3, Vector3)> CutEdge(SliceRoadData data, int count, float half)
    {
        var res = new List<(Vector3, Vector3)>();
        foreach (var (m, dir, _) in Along(data, 20f, r => r.sunk))
        {
            if (data.CutDepth(m.x, m.z) < 3f) continue;
            foreach (float s in new[] { 1f, -1f })
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir) * s;
                for (float d = 4f; d < 25f; d += 0.5f)
                {
                    Vector3 q = m + side * d;
                    if (data.CutDepth(q.x, q.z) > 0.02f) continue;
                    Vector3 at = Ground(m + side * (d + half + 0.4f));
                    if (!float.IsNaN(at.y) && data.CutDepth(at.x, at.z) < 0.02f && !SliceGeo.OnRoad(at) && !Physics.CheckSphere(at + Vector3.up * 1.8f, 1.4f))
                        res.Add((at, dir * -s));          // the driver's door (right) towards the cutting
                    break;
                }
            }
        }
        return Spread(res, count);
    }

    // ------------------------------------------------------------------ chase camera
    /// <summary>The camera behind each vehicle, turned all the way round beside houses, under and on bridges, never looks through a wall.</summary>
    static void ChaseCamera(PlayerDriver driver, CarController[] cars, SliceRoadData data)
    {
        var chase = driver.carCamera;
        var cam = chase.GetComponent<Camera>();
        int frames = 0, bad = 0, blind = 0; float openBack = 0f;
        foreach (var car in cars)
        {
            var home = (car.transform.position, car.transform.rotation);
            var box = car.GetComponent<BoxCollider>();
            var places = AgainstWall(data, 8, box.size.x * 0.5f, box.size.z * 0.5f, false).Concat(AgainstWall(data, 4, box.size.x * 0.5f, box.size.z * 0.5f, true))
                .Concat(data.CrossingPoints().Where((_, i) => i % 8 == 0).Select(c => Lane(data, c, true, 1.8f)).Where(v => v.HasValue).Select(v => v.Value)).ToList();
            chase.target = car.transform;
            foreach (var (at, dir) in places)
                for (int a = 0; a < 72; a++)
                {
                    car.transform.SetPositionAndRotation(at + Vector3.up * 0.05f, Quaternion.LookRotation(Quaternion.Euler(0f, a * 5f, 0f) * dir));
                    Physics.SyncTransforms();
                    if (a == 0) chase.transform.position = car.transform.position + Vector3.up * 2f;
                    for (int k = 0; k < 4; k++) chase.Step(0.05f);
                    frames++;
                    Vector3 roof = car.transform.position + Vector3.up * Mathf.Max(1.5f, box.size.y - 0.3f), eye = cam.transform.position;
                    if (Physics.RaycastAll(roof, (eye - roof).normalized, (eye - roof).magnitude, ~0, QueryTriggerInteraction.Ignore).Any(h => !h.rigidbody && !(h.collider is CharacterController)))
                        if (++bad <= 4) log.AppendLine($"INFO    {car.displayName} at {car.transform.position:F0}, turned {a * 5}: the camera is behind a wall");
                    Vector3 plain = car.transform.position - car.transform.forward * 6.5f + Vector3.up * 2.4f;
                    if (Physics.Linecast(roof, plain, out var w) && !w.rigidbody) blind++;
                }
            var (open, way) = OpenStreet(data, 3).First();
            car.transform.SetPositionAndRotation(open, Quaternion.LookRotation(way));
            Physics.SyncTransforms();
            chase.transform.position = open - way * 5f + Vector3.up * 2f;
            for (int k = 0; k < 200; k++) chase.Step(0.02f);
            float back = Flat(chase.transform.position - open).magnitude;
            openBack = openBack == 0f ? back : Mathf.Min(openBack, back);
            car.transform.SetPositionAndRotation(home.Item1, home.Item2);
            Physics.SyncTransforms();
        }
        chase.target = null;
        Check(bad == 0 && blind > 200 && openBack > 6f, $"chase camera: {bad} of {frames} views from behind a wall (a camera that ignores walls: {blind}); on open road at least {openBack:0.0} m back");
    }

    // ------------------------------------------------------------------ never trapped
    /// <summary>The player must always get out of, and back into use, a vehicle that lies on its side or roof or left the map.</summary>
    static void Trapped(PlayerDriver driver, CarController[] cars, SliceRoadData data)
    {
        var p = driver.GetComponent<PlayerCharacter>();
        var (mid, dir) = OpenStreet(data, 3).First();
        int cases = 0, outOk = 0, usable = 0, back = 0;
        foreach (var car in cars)
        {
            var home = (car.transform.position, car.transform.rotation);
            car.GetComponent<VehicleAccess>().right = VehicleAccess.Right.Owned;
            foreach (float roll in new[] { 90f, -90f, 180f })
            {
                cases++;
                p.SetOnFoot(true);
                Place(car, mid + Vector3.up * 1.6f, dir);
                driver.Take(car);
                car.brake = 1f;
                car.transform.rotation = Quaternion.LookRotation(dir) * Quaternion.Euler(0f, 0f, roll);
                car.Body.rotation = car.transform.rotation;
                bool two = car.twoWheeler;
                car.twoWheeler = false;                                  // a bike rights itself; hold it down for this
                Run(new[] { car }, 4f);
                car.twoWheeler = two;
                float lying = Vector3.Angle(car.transform.up, Vector3.up);
                driver.Ride();
                bool left = driver.TryExit();
                string bad = null;
                if (left)
                {
                    float ground = Ground(car.transform.position).y;
                    Vector3 chest = p.transform.position + Vector3.up;
                    if (Mathf.Abs(p.transform.position.y - ground) > 0.8f) bad = "wrong level";
                    else if (Vector3.Distance(car.GetComponent<BoxCollider>().ClosestPoint(chest), chest) < 0.2f) bad = "stands in the vehicle";
                    if (bad == null) outOk++;
                }
                if (!left || bad != null) log.AppendLine($"INFO    {car.displayName} lying at {lying:0} degrees: {bad ?? "could not get out: " + driver.Message}");
                if (left)
                {
                    for (int i = 0; i < 20; i++) p.Step(Dt);
                    bool entered = driver.TryEnter();
                    car.brake = 1f;
                    Run(new[] { car }, 2.5f);
                    bool upright = Vector3.Dot(car.transform.up, Vector3.up) > 0.9f;
                    if (entered && upright) usable++;
                    else log.AppendLine($"INFO    {car.displayName} after lying at {lying:0} degrees: got back in {entered} ({driver.Message}), on its wheels {upright}");
                }
                if (driver.Vehicle) ForceOut(driver);
            }
            // off the edge of the map
            Place(car, mid, dir);
            Run(new[] { car }, 1f);
            driver.Take(car);
            car.brake = 1f;
            for (float t = 0f; t < 3f; t += 0.02f) { driver.SendMessage("FixedUpdate", SendMessageOptions.DontRequireReceiver); car.Step(); Physics.Simulate(0.02f); }
            car.transform.position += Vector3.down * 8f;                  // through the ground, as at the map edge
            car.Body.position = car.transform.position;
            Physics.SyncTransforms();
            for (float t = 0f; t < 8f; t += 0.02f) { driver.SendMessage("FixedUpdate", SendMessageOptions.DontRequireReceiver); car.Step(); Physics.Simulate(0.02f); }
            float off = car.transform.position.y - Ground(car.transform.position).y;
            if (Mathf.Abs(off) < 1f && Vector3.Dot(car.transform.up, Vector3.up) > 0.9f && Flat(car.transform.position - mid).magnitude < 60f) back++;
            else log.AppendLine($"INFO    {car.displayName} fell off the map and is {off:0} m from the ground");
            if (driver.Vehicle) ForceOut(driver);
            car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
            car.transform.SetPositionAndRotation(home.Item1, home.Item2);
            Physics.SyncTransforms();
        }
        Check(outOk == cases, $"overturned vehicles (each side, roof): got out of {outOk}/{cases}");
        Check(usable == cases, $"and can use them again: {usable}/{cases}");
        Check(back == cars.Length, $"driving off the map puts the vehicle back: {back}/{cars.Length}");
        HungUp(driver, cars[0], data);
    }

    /// <summary>Whether it can move more than 2 m, backwards or forwards, with some steering: room enough to turn away.</summary>
    static bool DrivesAway(CarController car, out string how)
    {
        Vector3 from = car.transform.position;
        float gone = 0f;
        car.brake = 0f;
        foreach (var (throttle, steer) in new[] { (-1f, 0f), (-1f, 1f), (1f, -1f), (1f, 0f) })
        {
            if (gone > 2f) break;
            car.throttle = throttle; car.steer = steer;
            for (int k = 0; k < 8 && gone <= 2f; k++) { Run(new[] { car }, 0.5f); gone = Vector3.Distance(from, car.transform.position); }
        }
        car.throttle = car.steer = 0f;
        how = $"at {from:F0}, leaning {Vector3.Angle(car.transform.up, Vector3.up):0} degrees, moved {gone:0.0} m";
        return gone > 2f;
    }

    /// <summary>
    /// The player's car in trouble at the sides of the 7th Avenue cutting: nosing down them, as after leaving
    /// the road beside a bridge, and running into the foot of them from the road. Wherever it comes to rest it
    /// drives away, or the player is told how to free it, and that works.
    /// </summary>
    static void HungUp(PlayerDriver driver, CarController car, SliceRoadData data)
    {
        var p = driver.GetComponent<PlayerCharacter>();
        var box = car.GetComponent<BoxCollider>();
        var home = (car.transform.position, car.transform.rotation);
        car.GetComponent<VehicleAccess>().right = VehicleAccess.Right.Owned;
        foreach (bool down in new[] { true, false })
        {
            int cases = 0, stuck = 0, told = 0, good = 0;
            foreach (var cut in data.cuts)
                for (int i = 2; i + 5 < cut.xy.Length && cases < 90; i += 4)
                {
                    if (cut.d[i / 2] < 4.5f) continue;
                    Vector3 a = new(cut.xy[i], 0f, cut.xy[i + 1]), along = new Vector3(cut.xy[i + 2], 0f, cut.xy[i + 3]) - a;
                    along.Normalize();
                    foreach (float side in new[] { 1f, -1f })
                    {
                        Vector3 outward = Vector3.Cross(Vector3.up, along) * side;
                        Vector3 foot = a + outward * (cut.hw + data.cutEdge + 1.2f);
                        float low = data.CutDepth(foot.x, foot.z), high = data.CutDepth(foot.x + outward.x * 3f, foot.z + outward.z * 3f);
                        if (low < 3f || high > low - 1.5f) continue;                      // (no slope there: the next carriageway)
                        if (driver.Vehicle) ForceOut(driver);
                        p.SetOnFoot(true);
                        // down the slope: in the air above it, pitched like it. Up it: on the road, 30 km/h straight at it
                        float road = SliceGeo.RoadSurfaceY(a.x, a.z, true);
                        Vector3 ground = new(a.x, road, a.z);
                        if (down)                                                         // (from below the bridges)
                        {
                            var under = Physics.RaycastAll(new Vector3(foot.x, road + 4.2f, foot.z), Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore).Where(h => ExitSpot.IsGround(h.collider)).ToArray();
                            if (under.Length == 0) continue;
                            ground = under.OrderByDescending(h => h.point.y).First().point;
                        }
                        Vector3 way = down ? -outward : outward;
                        var turn = Quaternion.LookRotation(way) * Quaternion.Euler(down ? 38f : 0f, 0f, 0f);
                        float up = down ? 2.25f : 0.35f;
                        if (Physics.OverlapBox(ground + Vector3.up * up + turn * box.center, box.size * 0.5f, turn, ~0, QueryTriggerInteraction.Ignore)
                            .Any(c => c.attachedRigidbody != car.Body && !ExitSpot.IsGround(c))) continue;      // (a bridge or its wall is in the way)
                        cases++;
                        Place(car, ground + Vector3.up * (up - 0.25f), way);
                        driver.Take(car);
                        car.transform.rotation = turn;
                        car.Body.rotation = turn;
                        car.brake = 1f;
                        Run(new[] { car }, 0.02f);
                        if (car.SpeedKmh > 100f) { cases--; continue; }                   // (put into the edge of a bridge deck and thrown out)
                        if (!down) { car.brake = 0f; car.throttle = 1f; car.Body.linearVelocity = way * 30f / 3.6f; }
                        Run(new[] { car }, 3f);
                        car.throttle = 0f; car.brake = 1f;
                        for (int k = 0; k < 14 && car.SpeedKmh > 1f; k++) Run(new[] { car }, 0.5f);          // until it has come to rest
                        string how = null;
                        if (!ExitSpot.Helpless(car) && DrivesAway(car, out how)) { good++; continue; }
                        stuck++;
                        if (driver.Hint() != null) told++;
                        driver.Ride();
                        bool left = driver.TryExit();
                        for (int k = 0; k < 10; k++) p.Step(Dt);
                        bool entered = left ? driver.TryEnter() : driver.Vehicle;
                        car.brake = 0f;                                                   // (nobody holds the brake: it must not roll off again)
                        Run(new[] { car }, 2f);
                        float lean = Vector3.Angle(car.transform.up, Vector3.up);
                        Vector3 set = car.transform.position;
                        bool drives = DrivesAway(car, out string after);
                        if (entered && drives && lean < 12f) good++;
                        else log.AppendLine($"INFO    stuck {how}: got out {left}, in {entered} ({driver.Message}), set down at {set:F1} leaning {lean:0}, then {after}");
                    }
                }
            string what = down ? "nosing down the side of the cutting" : "running into the foot of it at 30 km/h";
            Check(cases >= 10 && told == stuck && (stuck > 0 || !down), $"{what}: stuck in {stuck} of {cases} places, and told how to get free in {told}");
            Check(good == cases, $"it drives away, at once or after being freed, in {good}/{cases}");
        }
        if (driver.Vehicle) ForceOut(driver);
        car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
        car.transform.SetPositionAndRotation(home.Item1, home.Item2);
        Physics.SyncTransforms();
    }

    // ------------------------------------------------------------------ traffic
    static void Traffic(PlayerDriver driver, CarController car, SliceRoadData data)
    {
        // A straight street, our car standing at the left; another car comes past the driver's door.
        car.GetComponent<VehicleAccess>().right = VehicleAccess.Right.Owned;
        var p = driver.GetComponent<PlayerCharacter>();
        var (mid, dir) = OpenStreet(data, 3).First();
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Vehicles/Shaheen16.prefab");
        int cases = 0, hit = 0, intoPath = 0, stayed = 0, opened = 0;
        foreach (float speed in new[] { 8f, 14f, 20f })
            foreach (float back in new[] { 6f, 15f, 30f, 45f })
                foreach (float lateral in new[] { 2.1f, -2.1f })
                {
                    cases++;
                    Place(car, mid, dir);
                    Run(new[] { car }, 1f);
                    p.SetOnFoot(true);
                    driver.Take(car);
                    car.brake = 1f;
                    var go = Object.Instantiate(prefab);
                    var other = go.GetComponent<CarController>();
                    other.Prepare();
                    Place(other, Ground(mid - dir * back + right * lateral), dir);
                    other.brake = 0f;
                    Run(new[] { car, other }, 0.4f);
                    other.Body.linearVelocity = dir * speed;
                    Physics.Simulate(0.02f);
                    float want = other.transform.InverseTransformPoint(car.transform.position).z;
                    if (driver.TryExit())
                    {
                        opened++;
                        bool close = false;
                        for (float t = 0f; t < 4f; t += 0.02f)
                        {
                            other.throttle = 0.3f; other.Step(); car.Step(); Physics.Simulate(0.02f);
                            var box = go.GetComponent<BoxCollider>();
                            Vector3 chest = p.transform.position + Vector3.up;
                            if (Vector3.Distance(box.ClosestPoint(chest), chest) < 0.45f) close = true;
                        }
                        if (close) { hit++; log.AppendLine($"INFO    car at {speed * 3.6f:0} km/h from {back:0} m behind, {lateral:0.0} m to the side: passed within 45 cm of the player at {p.transform.position:F1}"); }
                        bool sameSide = Mathf.Sign(Vector3.Dot(p.transform.position - car.transform.position, right)) == Mathf.Sign(lateral) && Mathf.Abs(Vector3.Dot(p.transform.position - car.transform.position, right)) > 0.7f;
                        if (sameSide && back / speed < 2.5f) intoPath++;
                    }
                    else { stayed++; ForceOut(driver); }
                    Object.DestroyImmediate(go);
                    Physics.SyncTransforms();
                }
        Check(cases > 0 && hit == 0 && intoPath == 0, $"passing traffic: {cases} cases, got out {opened} times (stayed in {stayed}); {intoPath} times into the path of the car, {hit} times passed closer than 45 cm");
    }

    // ================================================================== 6.4 permission
    internal static bool PermissionTests() => Report("Whose vehicle test", "PermissionTest.txt", () =>
    {
        var driver = OpenMapWithPlayer(out var data, out var switcher);
        var p = driver.GetComponent<PlayerCharacter>();
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        Run(switcher.cars, 1f);

        // the start of the game
        for (int i = 0; i < 30; i++) p.Step(Dt);
        var first = driver.Nearest();
        Check(p.OnFoot && !driver.Vehicle && first && first.displayName == "Kohsar Mehrbaan 800", $"start: on foot, nearest vehicle {(first ? first.displayName : "none")}");
        Check(driver.TryEnter() && driver.Vehicle == switcher.cars[0], "F at the start gets into the player's own Mehrbaan 800");
        Check(driver.TryExit() && p.OnFoot, "and out again");

        // every parked vehicle under every right
        int shut = 0, open = 0, tries = 0;
        foreach (var car in switcher.cars)
        {
            var access = car.GetComponent<VehicleAccess>();
            foreach (var o in switcher.cars) o.GetComponent<VehicleAccess>().right = VehicleAccess.Right.None;
            if (!ExitSpot.Find(car, out var beside)) { Check(false, $"{car.displayName}: nowhere to stand beside it"); continue; }
            foreach (VehicleAccess.Right right in Enum.GetValues(typeof(VehicleAccess.Right)))
            {
                access.right = right;
                p.SetOnFoot(true);
                p.Teleport(beside, Quaternion.identity);
                bool inside = driver.TryEnter();
                tries++;
                if (right == VehicleAccess.Right.None) { if (!inside && p.OnFoot && !car.playerControlled && driver.Message.Contains("not yours")) shut++; }
                else if (inside && driver.Vehicle == car) open++;
                if (driver.Vehicle) ForceOut(driver);
            }
        }
        int nCars = switcher.cars.Length;
        Check(shut == nCars && open == nCars * 3, $"parked vehicles: {shut}/{nCars} stay shut when not the player's, {open}/{nCars * 3} open when owned, rented or borrowed");
        var plain = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Vehicles/Sitara660.prefab"));
        Check(!VehicleAccess.Allowed(plain.GetComponent<CarController>(), out _), "a vehicle nobody has set a right for stays shut");
        Object.DestroyImmediate(plain);

        // AI cars, standing and moving, even if someone gave them a right by mistake
        var net = SliceTrafficBuilder.Ensure();
        net.Build(null, null, false);
        net.spawner.spawned.Clear();
        net.spawner.Spawn();
        int asked = 0, taken = 0;
        foreach (var agent in net.spawner.spawned)
        {
            var car = agent.GetComponent<CarController>();
            car.Prepare();
            var access = agent.gameObject.AddComponent<VehicleAccess>();
            access.right = VehicleAccess.Right.Owned;
            Physics.SyncTransforms();
            Vector3 beside = Ground(agent.transform.position + agent.transform.right * (car.GetComponent<BoxCollider>().size.x * 0.5f + 0.6f));
            p.SetOnFoot(true);
            p.Teleport(beside, Quaternion.identity);
            foreach (float speed in new[] { 0f, 10f })
            {
                car.Body.linearVelocity = agent.transform.forward * speed;
                asked++;
                if (driver.TryEnter() || driver.Vehicle || car.playerControlled) { taken++; if (driver.Vehicle) ForceOut(driver); }
            }
        }
        Check(asked == 80 && taken == 0, $"AI cars: asked {asked} times beside {net.spawner.spawned.Count} cars, standing and moving; got into {taken}");
        foreach (var a in net.spawner.spawned) if (a) Object.DestroyImmediate(a.gameObject);
        net.spawner.spawned.Clear();
        net.Clear();

        // Tab: testing only
        var none = new[] { "MargallaDrive.exe" };
        Check(!VehicleSwitcher.TestingAllowed(false, false, none), "Tab does nothing in the normal game");
        Check(VehicleSwitcher.TestingAllowed(true, false, none) && VehicleSwitcher.TestingAllowed(false, true, none) && VehicleSwitcher.TestingAllowed(false, false, new[] { "x.exe", "-margalla-test" }),
              "Tab works in the editor, in development builds and with -margalla-test");
        foreach (var o in switcher.cars) o.GetComponent<VehicleAccess>().right = VehicleAccess.Right.None;
        var seen = new HashSet<CarController>();
        for (int i = 0; i < nCars; i++) { switcher.SwitchForTest(); seen.Add(driver.Vehicle); }
        Check(seen.Count == nCars && switcher.cars.Count(c => c.playerControlled) == 1, $"test switching reaches all {seen.Count} vehicles, one driven at a time");
        Physics.simulationMode = previous;
    });
}
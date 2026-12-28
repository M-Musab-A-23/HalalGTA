using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The delivery job: a parcel to take from a pickup point to a drop-off point, both on the kerb of a
/// real street. Places are given roughly (near) and snapped when the map loads to the nearest footway
/// point that lies beside a drivable lane, not inside a building, not on or under a bridge. The route
/// length along the lanes sets the time allowance.
/// Walk or drive to the green beacon, press J to take the parcel, then drive to the amber beacon and
/// stop beside it (or walk up to it): the parcel is delivered. The routes follow one another in a loop.
/// </summary>
public class JobBoard : MonoBehaviour
{
    [Serializable] public class Place { public string name; public Vector2 near; }
    [Serializable] public class Route { public Place pickup = new(), dropoff = new(); }

    public List<Route> routes = new();
    public PlayerDriver player;
    public Material beaconMaterial;
    [Tooltip("How close (m, flat) to the marker counts as there in a vehicle (stopped in the lane beside it).")]
    public float reach = 10.5f;
    [Tooltip("How close (m, flat) to the marker counts as there on foot.")]
    public float footReach = 4f;
    [Tooltip("A vehicle counts as stopped below this speed.")]
    public float standstillKmh = 3f;
    public KeyCode acceptKey = KeyCode.J;
    [Tooltip("Load at start, save after each job and on quit (off for the frame-rate benchmark).")]
    public bool saving = true;

    /// <summary>A snapped place: the footway point and the lane nodes a driver stops on beside it.</summary>
    public class Stop
    {
        public string name;
        public Vector3 point;
        public List<LaneNode> lanes = new();
    }

    /// <summary>One route as it lies on this map.</summary>
    public class Leg
    {
        public Stop pickup, dropoff;
        public List<LaneNode> path;
        public float length, allowance;
    }

    public enum State { Offered, Carrying }

    static JobBoard current;
    public static JobBoard Current => current ? current : current = FindFirstObjectByType<JobBoard>();
    public List<Leg> Legs { get; private set; }
    public int LegIndex { get; private set; }
    public Leg Job => Legs != null && Legs.Count > 0 ? Legs[LegIndex] : null;
    public State Now { get; private set; }
    /// <summary>Seconds since the parcel was taken.</summary>
    public float Elapsed { get; private set; }
    public float TimeLeft => Job == null ? 0f : Job.allowance - Elapsed;
    /// <summary>The job is cancelled this long after the allowance runs out.</summary>
    public float HardLimit => Job == null ? 0f : Job.allowance * 1.5f;
    public Stop Target => Job == null ? null : Now == State.Offered ? Job.pickup : Job.dropoff;
    public bool AtPickup { get; private set; }
    public int Delivered { get; private set; }
    public int TimedOut { get; private set; }
    /// <summary>A mission is under way: no parcel is offered meanwhile (one being carried is not affected).</summary>
    public bool Suspended { get; set; }
    public string Message { get; private set; }

    /// <summary>The trust rating, 0 to 100 (see Trust).</summary>
    public int TrustScore { get; set; } = Trust.Start;
    /// <summary>Money earned, in rupees.</summary>
    public long Wallet { get; set; }
    /// <summary>Deliveries made, in all sessions.</summary>
    public int JobsDone { get; set; }

    /// <summary>How the last job ended, for the summary on screen.</summary>
    public class Summary
    {
        public bool delivered, onTime;
        public string to;
        public float seconds, allowance, parcel;
        public Fare.Result fare;
        public int trustBefore, trustAfter;
        public long wallet;

        public string[] Lines() => delivered
            ? new[]
            {
                $"Delivered to {to}",
                $"Time {Clock(seconds)} of {Clock(allowance)} allowed: {(onTime ? "on time" : $"{Clock(seconds - allowance)} late")}.   Parcel {parcel * 100f:0} %",
                $"Paid {Fare.Rs(fare.total)}   ({fare})",
                $"Trust {trustAfter} ({Signed(trustAfter - trustBefore)})   Wallet {Fare.Rs(wallet)}",
            }
            : new[]
            {
                $"Not delivered: the parcel for {to} went back to the sender",
                $"Nothing paid.   Trust {trustAfter} ({Signed(trustAfter - trustBefore)})   Wallet {Fare.Rs(wallet)}",
            };
    }

    public Summary Last { get; private set; }
    float summaryUntil;
    /// <summary>Condition of the parcel being carried, 1 = perfect.</summary>
    public float Parcel { get; private set; } = 1f;
    /// <summary>People or vehicles hit and red lights run since the parcel was taken.</summary>
    public int Incidents { get; private set; }
    /// <summary>Everything that changed the trust rating, newest last (tests and the summary read it).</summary>
    public readonly List<(Trust.Event what, int change)> TrustLog = new();

    float messageUntil;
    readonly List<LaneNode> signalNodes = new();
    readonly List<LaneNode> nearSignals = new();
    readonly Dictionary<LaneNode, float> along = new();
    readonly Dictionary<Object, float> lastHit = new();
    float nextSignalScan;
    GameObject pickupBeacon, dropBeacon;

    void Awake() { current = this; useGUILayout = false; }

    void Start()
    {
        if (Legs != null) return;
        var net = FindFirstObjectByType<SliceNetwork>();
        if (!net || net.Built == null) { Debug.LogWarning("JobBoard: no road network, no delivery jobs"); enabled = false; return; }
        var lanes = net.Built.lanes.SelectMany(l => l.nodes);
        if (!Setup(net.Built.footways, lanes, null)) Debug.LogWarning("JobBoard: a delivery place could not be placed");
        saving &= SaveStore.Allowed(Environment.GetCommandLineArgs());
        if (saving) LoadSave();
    }

    // ------------------------------------------------------------------ saving
    /// <summary>What the last load found (no save, loaded, unreadable...).</summary>
    public string SaveNote { get; private set; }

    public SaveStore.Status SaveState { get; private set; }
    /// <summary>The copy an unreadable save was kept as (file name), or null.</summary>
    public string BadCopy { get; private set; }
    /// <summary>The save could not be read, and the player has not yet chosen to restore the last good one or start afresh.</summary>
    public bool SaveLost => SaveState == SaveStore.Status.Unreadable && !freshChosen;
    bool freshChosen;

    /// <summary>The player starts afresh after an unreadable save. The last good save is set aside, not written over.</summary>
    public void StartFresh()
    {
        if (!SaveLost) return;
        freshChosen = true;
        SaveStore.SetBackupAside(SaveStore.Path);
    }

    /// <summary>Brings back the last good save. False when there is none that loads.</summary>
    public bool RestoreBackup()
    {
        if (!SaveStore.Restore(SaveStore.Path)) return false;
        LoadSave();
        return SaveState is SaveStore.Status.Loaded or SaveStore.Status.Repaired;
    }

    /// <summary>Takes wallet, trust, jobs and the next route from the save file.</summary>
    public void LoadSave()
    {
        var d = SaveStore.Load(SaveStore.Path, out var status, out string bad, out string note);
        SaveNote = note;
        SaveState = status;
        BadCopy = bad != null ? System.IO.Path.GetFileName(bad) : null;
        freshChosen = false;
        Wallet = d.wallet;
        TrustScore = d.trust;
        JobsDone = d.jobsDone;
        SetLeg(d.nextRoute);
        Last = null;
        Loaded?.Invoke(d);
        if (Application.isPlaying) Debug.Log($"JobBoard: save {note} ({SaveStore.Path}): {Fare.Rs(Wallet)}, trust {TrustScore}, {Words.Count(JobsDone, "job")}");
    }

    /// <summary>Writes the save now (after each job, and on quit). A job under way is not kept: its route is offered again.</summary>
    public bool SaveGame()
    {
        if (!saving) return false;
        var d = new SaveData { wallet = Wallet, trust = TrustScore, jobsDone = JobsDone, nextRoute = LegIndex };
        Saving?.Invoke(d);
        if (SaveStore.Save(d, SaveStore.Path, out string error)) return true;
        Debug.LogWarning($"JobBoard: could not save to {SaveStore.Path}: {error}");
        Say("The game could not be saved");
        return false;
    }

    /// <summary>Quitting saves, but not over an unreadable save the player has not decided about.</summary>
    void OnApplicationQuit() { if (!SaveLost) SaveGame(); }

    /// <summary>Other parts of the game add what they keep to the save, and take it back on loading.</summary>
    public static event Action<SaveData> Saving, Loaded;

    /// <summary>A new game: no money, starting trust, no deliveries, route 1 offered; a parcel under way is dropped.</summary>
    public void ResetProgress()
    {
        Wallet = 0;
        TrustScore = Trust.Start;
        JobsDone = 0;
        Delivered = TimedOut = 0;
        TrustLog.Clear();
        ImpactLog.Clear();
        Last = null;
        Message = null;
        Parcel = 1f;
        Incidents = 0;
        SetLeg(0);
        ShowBeacons();
    }

    // ------------------------------------------------------------------ places and routes
    /// <summary>
    /// Snaps every place to the footway and finds each route along the lanes. Log (tests) gets the details.
    /// True when every route has both places and a way between them.
    /// </summary>
    public bool Setup(IList<WalkNode> footways, IEnumerable<LaneNode> laneNodes, StringBuilder log)
    {
        var lanes = laneNodes.Where(n => n && n.next.Count > 0).ToList();
        Legs = new List<Leg>();
        bool ok = routes.Count > 0;
        foreach (var r in routes)
        {
            var leg = new Leg { pickup = SnapPlace(r.pickup, footways, lanes, StopLaneRadius, log), dropoff = SnapPlace(r.dropoff, footways, lanes, StopLaneRadius, log) };
            if (leg.pickup == null || leg.dropoff == null) { ok = false; continue; }
            leg.path = LaneRoute.Find(leg.pickup.lanes, leg.dropoff.lanes, out leg.length);
            if (leg.path == null) { ok = false; log?.AppendLine($"INFO  no way along the lanes from {r.pickup.name} to {r.dropoff.name}"); continue; }
            leg.allowance = Allowance(leg.length);
            Legs.Add(leg);
        }
        LegIndex = 0;
        Now = State.Offered;
        Elapsed = 0f;
        signalNodes.Clear();
        signalNodes.AddRange(lanes.Where(n => n.signal));
        if (Application.isPlaying)
            foreach (var a in FindObjectsByType<VehicleAccess>(FindObjectsSortMode.None))
                if (!a.GetComponent<ImpactWatch>()) a.gameObject.AddComponent<ImpactWatch>();
        log?.AppendLine($"INFO  {signalNodes.Count} signalled stop lines watched for red lights");
        MakeBeacons();
        return ok && Legs.Count == routes.Count;
    }

    public float StopLaneRadius => reach - 3f;

    /// <summary>Fair time for a route: a minute to get going, then 23 km/h on average (signals and junctions included).</summary>
    public static float Allowance(float metres) => Mathf.Ceil((60f + metres / 6.5f) / 10f) * 10f;

    /// <summary>
    /// Snaps a place to the nearest footway point (within 150 m) on open ground. With laneRadius above 0 the
    /// point must also have drivable lane points that close, where a driver stops beside it; with 0 any open
    /// footway point will do (places reached on foot).
    /// </summary>
    public static Stop SnapPlace(Place place, IList<WalkNode> footways, List<LaneNode> lanes, float laneRadius, StringBuilder log)
    {
        Vector3 near = new(place.near.x, 0f, place.near.y);
        int tried = 0;
        foreach (var w in footways.Where(w => w).OrderBy(w => SliceGeo.Flat(w.transform.position - near).sqrMagnitude).Take(40))
        {
            tried++;
            Vector3 p = w.transform.position;
            if (SliceGeo.Flat(p - near).magnitude > 150f) break;
            if (!OpenGround(p, out string why)) { log?.AppendLine($"INFO    {place.name}: footway point {p:F0} skipped, {why}"); continue; }
            // lanes close enough that a car stopping on them (its middle up to 3 m short) is still within reach
            if (laneRadius <= 0f)
            {
                log?.AppendLine($"INFO  {place.name}: footway point {p:F1}, {SliceGeo.Flat(p - near).magnitude:0} m from the given place, {tried} footway points looked at");
                return new Stop { name = place.name, point = p };
            }
            var beside = LaneRoute.Near(lanes, p, laneRadius);
            if (beside.Count == 0) { log?.AppendLine($"INFO    {place.name}: footway point {p:F0} skipped, no lane within {laneRadius:0} m"); continue; }
            log?.AppendLine($"INFO  {place.name}: kerb point {p:F1}, {SliceGeo.Flat(p - near).magnitude:0} m from the given place, {beside.Count} lane points beside it (nearest {SliceGeo.Flat(beside[0].transform.position - p).magnitude:0.0} m), {tried} footway points looked at");
            return new Stop { name = place.name, point = p, lanes = beside };
        }
        log?.AppendLine($"INFO  {place.name}: no footway point found near {near:F0}");
        return null;
    }

    /// <summary>Ground where a person can stand: not inside a building, not on a bridge deck, nothing overhead.</summary>
    public static bool OpenGround(Vector3 p, out string why)
    {
        why = null;
        if (Physics.OverlapSphere(p + Vector3.up * 1f, 0.5f, ~0, QueryTriggerInteraction.Ignore).Any(c => c.name.EndsWith("_Buildings"))) { why = "inside a building"; return false; }
        foreach (var h in Physics.RaycastAll(p + Vector3.up * 80f, Vector3.down, 78.5f, ~0, QueryTriggerInteraction.Ignore))
            if (h.collider.name.EndsWith("_Buildings") || h.collider.name.EndsWith("_Roads")) { why = $"under {h.collider.name}"; return false; }
        var roads = SliceGeo.SurfacesY(p.x, p.z, n => n.EndsWith("_Roads") || n.EndsWith("_Ground"));
        if (roads.Any(y => y < p.y - 3f)) { why = "on a bridge"; return false; }
        return true;
    }

    // ------------------------------------------------------------------ the job
    void Update()
    {
        if (Legs == null || Legs.Count == 0) return;
        if (Input.GetKeyDown(acceptKey) && !GameMenu.IsOpen && !MapHud.FullOpen) TryAccept();
        Tick(Time.deltaTime);
    }

    /// <summary>One step of the job; public so editor tests can run it with their own clock.</summary>
    public void Tick(float dt)
    {
        if (Job == null || !player) return;
        if (Message != null && Application.isPlaying && Time.time > messageUntil) Message = null;
        AtPickup = Now == State.Offered && !Suspended && There(Job.pickup);
        WatchSignals(dt);
        if (Now == State.Carrying && !Prayers.Busy)          // the customer waits while the player prays
        {
            Elapsed += dt;
            if (There(Job.dropoff)) Deliver();
            else if (Elapsed > HardLimit) TimeOut();
        }
        ShowBeacons();
    }

    /// <summary>The player is at the stop: close enough, and on foot or stopped.</summary>
    public bool There(Stop s)
    {
        Vector3 at = player.transform.position;
        if (SliceGeo.Flat(at - s.point).magnitude > (player.Vehicle ? reach : footReach) || Mathf.Abs(at.y - s.point.y) > 3f) return false;
        return !player.Vehicle || player.Vehicle.SpeedKmh < standstillKmh;
    }

    /// <summary>Takes the parcel at the pickup (the J key).</summary>
    public bool TryAccept()
    {
        if (Job == null || Now != State.Offered) return false;
        if (Suspended) return false;
        if (!There(Job.pickup))
        {
            if (player && player.Vehicle && SliceGeo.Flat(player.transform.position - Job.pickup.point).magnitude < reach) Say("Stop first to take the parcel");
            return false;
        }
        Now = State.Carrying;
        Elapsed = 0f;
        Parcel = 1f;
        Incidents = 0;
        Say($"Parcel taken: deliver it to {Job.dropoff.name} within {Clock(Job.allowance)}");
        ShowBeacons();
        return true;
    }

    void Deliver()
    {
        Delivered++;
        JobsDone++;
        bool onTime = Elapsed <= Job.allowance;
        int before = TrustScore;
        var fare = Fare.Compute(Job.length, Elapsed, Job.allowance, Parcel, TrustScore, Incidents);
        Wallet += fare.total;
        if (onTime)
        {
            Change(Trust.Event.OnTime);
            if (Trust.Careful(Incidents, Parcel)) Change(Trust.Event.Careful);
        }
        else Change(Trust.Event.Late);
        ShowSummary(new Summary { delivered = true, onTime = onTime, to = Job.dropoff.name, seconds = Elapsed, allowance = Job.allowance, parcel = Parcel,
                                  fare = fare, trustBefore = before, trustAfter = TrustScore, wallet = Wallet });
        Say($"Paid {Fare.Rs(fare.total)}. Delivered to {Job.dropoff.name} in {Clock(Elapsed)}{(onTime ? ", on time" : $", {Clock(Elapsed - Job.allowance)} late")}; trust {Signed(TrustScore - before)}", 6f);
        Next();
        SaveGame();
    }

    void TimeOut()
    {
        TimedOut++;
        int before = TrustScore;
        Change(Trust.Event.Cancelled);
        ShowSummary(new Summary { delivered = false, to = Job.dropoff.name, seconds = Elapsed, allowance = Job.allowance, parcel = Parcel, trustBefore = before, trustAfter = TrustScore, wallet = Wallet });
        Say($"Too late: the parcel for {Job.dropoff.name} goes back to the sender; trust {Signed(Trust.Change(Trust.Event.Cancelled))}", 6f);
        Now = State.Offered;
        Elapsed = 0f;
        SaveGame();
    }

    void ShowSummary(Summary s)
    {
        Last = s;
        summaryUntil = Application.isPlaying ? Time.time + 9f : float.MaxValue;
    }

    /// <summary>The summary is on screen (for nine seconds, or until the next parcel is taken).</summary>
    public bool SummaryShown => Last != null && (!Application.isPlaying || Time.time < summaryUntil) && Now == State.Offered;

    void Next()
    {
        LegIndex = (LegIndex + 1) % Legs.Count;
        Now = State.Offered;
        Elapsed = 0f;
    }

    /// <summary>Starts at the given route (tests, and the saved game).</summary>
    public void SetLeg(int index)
    {
        if (Legs == null || Legs.Count == 0) return;
        LegIndex = ((index % Legs.Count) + Legs.Count) % Legs.Count;
        Now = State.Offered;
        Elapsed = 0f;
    }

    // ------------------------------------------------------------------ trust
    int Change(Trust.Event e)
    {
        int before = TrustScore;
        TrustScore = Trust.Apply(TrustScore, e);
        TrustLog.Add((e, TrustScore - before));
        if (TrustLog.Count > 200) TrustLog.RemoveAt(0);
        return TrustScore - before;
    }

    /// <summary>Something that costs trust happened on the road (people or vehicles hit, a red light run).</summary>
    public void Incident(Trust.Event e)
    {
        int d = Change(e);
        if (Now == State.Carrying) Incidents++;
        Say($"{char.ToUpper(Trust.Describe(e)[0])}{Trust.Describe(e).Substring(1)}: trust {Signed(d)}");
    }

    /// <summary>
    /// The player's vehicle hit something (ImpactWatch). Knock: speed along the contact (m/s);
    /// closing: how fast the two came together; before: the vehicle's own velocity just before; contact: where
    /// they touched (from the collision: asking a building's mesh for its closest point does not work).
    /// </summary>
    public void Impact(CarController car, Collider other, float knock, float closing, Vector3 before, Vector3 contact)
    {
        if (!other || ExitSpot.IsGround(other) && knock < Trust.KnockFree) return;
        var walker = other.GetComponentInParent<PedestrianWalker>();
        var otherCar = other.attachedRigidbody ? other.attachedRigidbody.GetComponent<CarController>() : null;
        Object who = walker ? walker : otherCar ? (Object)otherCar : null;
        float now = Application.isPlaying ? Time.time : clock;
        bool fresh = who == null || !lastHit.TryGetValue(who, out float t) || now - t > 5f;    // one touch, one count
        if (who != null) lastHit[who] = now;
        // only what the player drives into counts: standing still, or being run into from behind, is no fault of theirs
        Vector3 v = before, to = contact - car.transform.position;
        bool driving = v.magnitude * 3.6f > 2f && Vector3.Dot(v, to) > 0f;
        ImpactLog.Add($"{other.name}: knock {knock:0.0} m/s, closing {closing:0.0} m/s, own {v.magnitude * 3.6f:0} km/h before, towards {Vector3.Dot(v.normalized, to.normalized):0.00}, fault {driving}");
        if (ImpactLog.Count > 30) ImpactLog.RemoveAt(0);
        if (walker && fresh && driving) Incident(Trust.Event.HitPerson);
        else if (otherCar && otherCar != car && fresh && driving && closing > 1.5f) Incident(Trust.Event.HitCar);
        var missions = MissionBoard.Current;
        if (missions && !walker) missions.Knock(knock);
        if (Now == State.Carrying && !walker)
        {
            float loss = Trust.Damage(knock);
            if (loss > 0f)
            {
                Parcel = Mathf.Max(0f, Parcel - loss);
                Say($"Heavy knock: the parcel is now at {Parcel * 100f:0} %");
            }
        }
    }

    float clock;
    /// <summary>The last impacts and how they were judged (tests and play tests read it).</summary>
    public readonly List<string> ImpactLog = new();

    /// <summary>Running a red light: crossing a signalled stop line, going its way, while it shows red.</summary>
    void WatchSignals(float dt)
    {
        clock += dt;
        var car = player.Vehicle;
        if (!car || signalNodes.Count == 0) { along.Clear(); return; }
        Vector3 at = car.transform.position;
        if (clock >= nextSignalScan)
        {
            nextSignalScan = clock + 0.5f;
            nearSignals.Clear();
            foreach (var n in signalNodes) if (n && (n.transform.position - at).sqrMagnitude < 50f * 50f) nearSignals.Add(n);
        }
        foreach (var n in nearSignals)
        {
            if (!n || n.next.Count == 0 || !n.next[0]) continue;
            Vector3 dir = SliceGeo.Flat(n.next[0].transform.position - n.transform.position).normalized;
            Vector3 rel = SliceGeo.Flat(at - n.transform.position);
            float a = Vector3.Dot(rel, dir), side = Vector3.Cross(dir, rel).magnitude;
            bool before = along.TryGetValue(n, out float last);
            along[n] = a;
            if (!before || last >= 0f || a < 0f || side > 2.6f || Mathf.Abs(at.y - n.transform.position.y) > 3f) continue;
            if (Vector3.Dot(SliceGeo.Flat(car.transform.forward).normalized, dir) < 0.7f || car.SpeedKmh < 8f) continue;
            if (n.signal.Current != TrafficLight.Phase.Red) continue;
            if (lastHit.TryGetValue(n.signal, out float t) && clock - t < 10f) continue;
            lastHit[n.signal] = clock;
            ImpactLog.Add($"red light run at {at:F0}, {car.SpeedKmh:0} km/h, signal {n.signal.name}");
            Incident(Trust.Event.RedLight);
        }
    }

    static string Signed(int d) => d > 0 ? $"+{d}" : d.ToString();

    void Say(string text, float seconds = 4f) { Message = text; messageUntil = Application.isPlaying ? Time.time + seconds : float.MaxValue; }

    public static string Clock(float seconds) { int s = Mathf.Max(0, Mathf.RoundToInt(seconds)); return $"{s / 60}:{s % 60:00}"; }
    public static string Distance(float m) => m < 1000f ? $"{Mathf.Round(m / 10f) * 10f:0} m" : $"{m / 1000f:0.00} km";

    /// <summary>Where the target lies seen from the camera: ahead, left, behind right...</summary>
    public static string Direction(Vector3 forward, Vector3 to)
    {
        forward.y = to.y = 0f;
        if (to.sqrMagnitude < 1f) return "here";
        float a = Vector3.SignedAngle(forward, to, Vector3.up);
        string side = a > 0f ? "right" : "left";
        float abs = Mathf.Abs(a);
        return abs < 22.5f ? "ahead" : abs < 67.5f ? "ahead " + side : abs < 112.5f ? side : abs < 157.5f ? "behind " + side : "behind";
    }

    /// <summary>The line at the top right: trust (and, while carrying, the parcel).</summary>
    public string Status() => $"{Fare.Rs(Wallet)}   Trust {TrustScore}/100   Jobs {JobsDone}{(Now == State.Carrying ? $"   Parcel {Parcel * 100f:0} %" : "")}";

    /// <summary>The objective line on screen.</summary>
    public string Objective()
    {
        if (Job == null || !player) return null;
        Vector3 at = player.transform.position;
        var cam = Camera.main;
        Vector3 fwd = cam ? cam.transform.forward : player.transform.forward;
        Vector3 to = Target.point - at;
        string where = $"{Distance(SliceGeo.Flat(to).magnitude)}, {Direction(fwd, to)}";
        if (Now == State.Offered)
            return AtPickup ? $"{acceptKey}: take the parcel for {Job.dropoff.name} ({Distance(Job.length)} by road, {Fare.Rs(Fare.ForDistance(Job.length))}, {Clock(Job.allowance)} allowed)"
                            : $"Job: collect a parcel at {Job.pickup.name} - {where}";
        string time = Elapsed <= Job.allowance ? $"{Clock(Job.allowance - Elapsed)} left" : $"{Clock(Elapsed - Job.allowance)} late";
        return $"Deliver to {Job.dropoff.name} - {where} - {time}";
    }

    // ------------------------------------------------------------------ beacons
    void MakeBeacons()
    {
        if (!pickupBeacon) pickupBeacon = Beacon("Pickup beacon", new Color(0.25f, 0.95f, 0.6f, 0.32f));
        if (!dropBeacon) dropBeacon = Beacon("Drop-off beacon", new Color(1f, 0.68f, 0.15f, 0.32f));
        ShowBeacons();
    }

    GameObject Beacon(string name, Color color)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;     // tests: never saved with the scene
        go.transform.SetParent(transform, false);
        var col = go.GetComponent<Collider>();
        if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
        go.transform.localScale = new Vector3(2.2f, 40f, 2.2f);                 // 80 m high, seen over the houses
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (beaconMaterial)
        {
            var m = new Material(beaconMaterial) { color = color, name = name };
            r.sharedMaterial = m;
        }
        go.SetActive(false);
        return go;
    }

    void ShowBeacons()
    {
        if (!pickupBeacon || !dropBeacon || Job == null) return;
        PutBeacon(pickupBeacon, Now == State.Offered && !Suspended ? Job.pickup : null);
        PutBeacon(dropBeacon, Now == State.Carrying ? Job.dropoff : null);
    }

    static void PutBeacon(GameObject beacon, Stop s)
    {
        if (beacon.activeSelf != (s != null)) beacon.SetActive(s != null);
        if (s != null) beacon.transform.position = s.point + Vector3.up * 39.5f;
    }

    public GameObject ActiveBeacon => pickupBeacon && pickupBeacon.activeSelf ? pickupBeacon : dropBeacon && dropBeacon.activeSelf ? dropBeacon : null;

    void OnDestroy() { if (current == this) current = null; }

    // ------------------------------------------------------------------ on screen
    GUIStyle style;

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Hud.Hidden || Job == null || !player || !player.enabled) return;
        style ??= new GUIStyle(GUI.skin.label);
        style.fontSize = Mathf.Max(13, Screen.height / 50);
        float line = style.fontSize * 1.7f;
        Label(new Rect(0f, 12f, Screen.width - 16f, line), Status(), TextAnchor.UpperRight, Color.white);
        bool offered = Now == State.Offered && !Suspended;
        if (offered || Now == State.Carrying) Label(new Rect(16f, 12f + line, Screen.width, line), Objective(), TextAnchor.UpperLeft, Now == State.Carrying && Elapsed > Job.allowance ? new Color(1f, 0.55f, 0.4f) : new Color(1f, 0.92f, 0.6f));
        if (Message != null) Label(new Rect(0f, Screen.height * 0.70f, Screen.width, line), Message, TextAnchor.MiddleCenter, Color.white);
        if (SummaryShown) Panel(Last.Lines(), line);
        if (offered || Now == State.Carrying) Marker(line);
    }

    /// <summary>A small square over the target with its distance, kept at the screen edge when out of view.</summary>
    void Marker(float line)
    {
        var cam = Camera.main;
        if (!cam || Target == null) return;
        Vector3 top = Target.point + Vector3.up * 3f;
        Vector3 s = cam.WorldToScreenPoint(top);
        bool behind = s.z < 0f;
        if (behind) s = -s;
        float x = s.x, y = Screen.height - s.y;
        float m = 40f;
        if (behind || x < m || x > Screen.width - m || y < m + line * 2f || y > Screen.height - m)
        {
            Vector2 c = new(Screen.width * 0.5f, Screen.height * 0.5f), d = new Vector2(x, y) - c;
            if (behind) d = d.sqrMagnitude > 1f ? d : Vector2.down;
            float k = Mathf.Min((Screen.width * 0.5f - m) / Mathf.Max(1f, Mathf.Abs(d.x)), (Screen.height * 0.5f - m - line) / Mathf.Max(1f, Mathf.Abs(d.y)));
            x = c.x + d.x * k; y = c.y + d.y * k;
        }
        Color col = Now == State.Offered ? new Color(0.25f, 0.95f, 0.6f) : new Color(1f, 0.68f, 0.15f);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(x - 7f, y - 7f, 14f, 14f), Texture2D.whiteTexture);
        GUI.color = col;
        GUI.DrawTexture(new Rect(x - 5f, y - 5f, 10f, 10f), Texture2D.whiteTexture);
        GUI.color = old;
        Label(new Rect(x - 100f, y + 8f, 200f, line), Distance(SliceGeo.Flat(Target.point - player.transform.position).magnitude), TextAnchor.UpperCenter, col);
    }

    /// <summary>The summary after a job: a dark box in the upper middle of the screen.</summary>
    void Panel(string[] lines, float line)
    {
        float w = Mathf.Min(Screen.width - 32f, style.fontSize * 44f), h = line * lines.Length + 20f;
        var box = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.2f, w, h);
        var old = GUI.color;
        GUI.color = new Color(0.05f, 0.07f, 0.09f, 0.72f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = old;
        for (int i = 0; i < lines.Length; i++)
            Label(new Rect(box.x, box.y + 10f + i * line, box.width, line), lines[i], TextAnchor.MiddleCenter, i == 0 ? new Color(1f, 0.92f, 0.6f) : Color.white);
    }

    void Label(Rect r, string text, TextAnchor anchor, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        style.alignment = anchor;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
        style.Draw(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, false, false, false, false);
        style.normal.textColor = color;
        style.Draw(r, text, false, false, false, false);
    }
}

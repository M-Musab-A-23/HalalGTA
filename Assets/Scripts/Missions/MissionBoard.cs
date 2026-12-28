using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Missions besides the deliveries: volunteer ambulance runs, rescues and community work. A mission is a
/// list of steps: get into the ambulance, reach a place (in a vehicle stopped beside it, or on foot),
/// hold E on foot to help, or pick up several things on foot. Places are snapped to real kerbs when the
/// map loads, like the delivery places. Missions are chosen from the menu (Esc, Missions), one at a time;
/// the delivery offer waits meanwhile. Urgent missions get a time allowance along the lanes from where
/// the player is when the clock starts (for the ambulance: on getting in). A patient feels every hard stop,
/// sharp turn and knock (comfort). Volunteer work earns trust, and the ambulance a fuel allowance; a
/// mission that fails or is cancelled costs nothing.
/// </summary>
public class MissionBoard : MonoBehaviour
{
    public enum Kind { Ambulance, Rescue, Community }
    public enum Do { Board, Reach, Hold, Collect }
    public enum Need { Any, OnFoot, InVehicle, Ambulance }

    [Serializable]
    public class StepSpec
    {
        public Do what;
        public string text;
        public JobBoard.Place place = new();
        public Need need;
        [Tooltip("Reach: seconds to stay there (loading). Hold: seconds E is held. Collect: seconds per item.")]
        public float seconds;
        [Tooltip("Collect: how many things, spread within radius metres of the place.")]
        public int count;
        public float radius;
        [Tooltip("Someone stands at the place (the patient, the stranded family).")]
        public bool person;
        [Tooltip("Someone gets in when this step is done (pickUp), or out (dropOff).")]
        public bool pickUp, dropOff;
    }

    [Serializable]
    public class Spec
    {
        public string title, brief;
        public Kind kind;
        public bool urgent;
        public long pay;
        public int trust;
        public List<StepSpec> steps = new();
    }

    public List<Spec> missions = new();
    public PlayerDriver player;
    public JobBoard jobs;
    [Tooltip("The volunteer ambulance, shut until an ambulance mission lends it.")]
    public CarController ambulance;
    public Material beaconMaterial, itemMaterial;
    public GameObject[] people = Array.Empty<GameObject>();
    public KeyCode helpKey = KeyCode.E;
    public float footReach = 4f, itemReach = 2.5f;
    [Tooltip("Above this (m/s^2, over half a second) the patient is shaken.")]
    public float gentleAccel = 3.5f;

    static MissionBoard current;
    public static MissionBoard Current => current ? current : current = FindFirstObjectByType<MissionBoard>();

    // ------------------------------------------------------------------ as placed on the map
    public class Step
    {
        public StepSpec spec;
        public JobBoard.Stop stop;
        public List<Vector3> items = new();
    }

    public class Mission
    {
        public Spec spec;
        public List<Step> steps = new();
        /// <summary>Metres along the lanes between the places driven to (from the car park for the ambulance).</summary>
        public float length;
        public bool ok;
    }

    public List<Mission> Missions { get; private set; }
    public Mission Active { get; private set; }
    public int StepIndex { get; private set; }
    public Step Now => Active != null && StepIndex < Active.steps.Count ? Active.steps[StepIndex] : null;
    public bool ClockRunning { get; private set; }
    public float Elapsed { get; private set; }
    public float Allowance { get; private set; }
    public float Progress { get; private set; }
    public float Comfort { get; private set; } = 1f;
    public bool Aboard { get; private set; }
    public readonly HashSet<int> Collected = new();
    public string Message { get; private set; }
    float messageUntil;
    /// <summary>Test hook: E held without the keyboard.</summary>
    public bool holdInput;
    List<LaneNode> lanes = new();

    // record (saved)
    public int ambulanceRuns, rescues, communityJobs, failed;

    public class Summary { public bool done; public string[] lines; }
    public Summary Last { get; private set; }
    float summaryUntil;

    Pose ambulanceHome;
    bool ambulanceLent;
    GameObject beacon, person;
    readonly List<GameObject> itemObjects = new();
    Vector3 windowV;
    float window;

    void Awake()
    {
        current = this; useGUILayout = false; Hook();
        if (ambulance && Application.isPlaying && !ambulance.GetComponent<Siren>()) ambulance.gameObject.AddComponent<Siren>();
    }

    void OnDestroy()
    {
        JobBoard.Saving -= Collect; JobBoard.Loaded -= Restore; Halal.Reset -= ResetRecord;
        if (current == this) current = null;
    }

    /// <summary>Joins the save, the load and the new game (Awake does it; editor tests call it).</summary>
    public void Hook()
    {
        JobBoard.Saving -= Collect; JobBoard.Loaded -= Restore; Halal.Reset -= ResetRecord;
        JobBoard.Saving += Collect; JobBoard.Loaded += Restore; Halal.Reset += ResetRecord;
    }

    void Collect(SaveData d) { d.ambulanceRuns = ambulanceRuns; d.rescues = rescues; d.communityJobs = communityJobs; d.missionsFailed = failed; }
    void Restore(SaveData d) { Drop(); ambulanceRuns = d.ambulanceRuns; rescues = d.rescues; communityJobs = d.communityJobs; failed = d.missionsFailed; Last = null; }
    void ResetRecord() { Drop(); ambulanceRuns = rescues = communityJobs = failed = 0; Last = null; Message = null; }

    void Start()
    {
        if (Missions != null) return;
        var net = FindFirstObjectByType<SliceNetwork>();
        if (!net || net.Built == null) { enabled = false; return; }
        if (!Setup(net.Built.footways, net.Built.lanes.SelectMany(l => l.nodes), null)) Debug.LogWarning("MissionBoard: a mission place could not be placed");
    }

    /// <summary>Places every mission on the map. Log (tests) gets the details. True when all of them could be placed.</summary>
    public bool Setup(IList<WalkNode> footways, IEnumerable<LaneNode> laneNodes, StringBuilder log)
    {
        lanes = laneNodes.Where(n => n && n.next.Count > 0).ToList();
        Missions = new List<Mission>();
        Active = null;
        bool all = missions.Count > 0;
        if (ambulance) ambulanceHome = new Pose(ambulance.transform.position, ambulance.transform.rotation);
        float stopRadius = jobs ? jobs.StopLaneRadius : 7.5f;
        foreach (var spec in missions)
        {
            var m = new Mission { spec = spec, ok = true };
            List<LaneNode> from = ambulance && spec.kind == Kind.Ambulance ? LaneRoute.Near(lanes, ambulance.transform.position, 40f) : null;
            foreach (var s in spec.steps)
            {
                var step = new Step { spec = s };
                m.steps.Add(step);
                if (s.what == Do.Board) { if (!ambulance) { m.ok = false; log?.AppendLine($"INFO  {spec.title}: no ambulance"); } continue; }
                bool byRoad = Driven(s);
                step.stop = JobBoard.SnapPlace(s.place, footways, lanes, byRoad ? stopRadius : 0f, log);
                if (step.stop == null) { m.ok = false; log?.AppendLine($"INFO  {spec.title}: '{s.place.name}' could not be placed"); continue; }
                if (s.what == Do.Collect)
                {
                    step.items = Scatter(step.stop.point, s.radius, s.count, footways);
                    if (step.items.Count < s.count) { m.ok = false; log?.AppendLine($"INFO  {spec.title}: only {step.items.Count} of {s.count} spots for things to pick up"); }
                }
                if (!byRoad) continue;
                if (from != null && from.Count > 0)
                {
                    var path = LaneRoute.Find(from, step.stop.lanes, out float len);
                    if (path == null) { m.ok = false; log?.AppendLine($"INFO  {spec.title}: no way along the lanes to {s.place.name}"); }
                    else m.length += len;
                }
                from = step.stop.lanes;
            }
            all &= m.ok;
            Missions.Add(m);
            log?.AppendLine($"INFO  mission '{spec.title}': {(m.ok ? "placed" : "NOT placed")}, {m.length:0} m by road between its places{(spec.urgent ? ", urgent" : "")}");
        }
        if (!beacon) beacon = Hud.Beacon(transform, "Mission beacon", new Color(0.45f, 0.75f, 1f, 0.32f), beaconMaterial);
        ShowBeacon();
        return all;
    }

    /// <summary>A step done from the road: reaching a place in (or possibly in) a vehicle.</summary>
    static bool Driven(StepSpec s) => s.what == Do.Reach && s.need != Need.OnFoot;

    /// <summary>Spots on open ground within radius of the centre, at least 8 m apart, from the footway points.</summary>
    static List<Vector3> Scatter(Vector3 centre, float radius, int count, IList<WalkNode> footways)
    {
        var spots = new List<Vector3>();
        foreach (var w in footways.Where(w => w).OrderBy(w => SliceGeo.Flat(w.transform.position - centre).sqrMagnitude))
        {
            Vector3 p = w.transform.position;
            if (SliceGeo.Flat(p - centre).magnitude > radius) break;
            if (Mathf.Abs(p.y - centre.y) > 4f || spots.Any(s => SliceGeo.Flat(s - p).magnitude < 8f) || !JobBoard.OpenGround(p, out _)) continue;
            spots.Add(p);
            if (spots.Count >= count) break;
        }
        return spots;
    }

    // ------------------------------------------------------------------ choosing
    /// <summary>Why a mission cannot start now (null when it can).</summary>
    public string Blocked(int index)
    {
        if (Missions == null || index < 0 || index >= Missions.Count) return "No such mission";
        if (!Missions[index].ok) return "This mission could not be set up on the map";
        if (Active != null) return $"Finish or cancel '{Active.spec.title}' first";
        if (jobs && jobs.Now == JobBoard.State.Carrying) return "Deliver the parcel you are carrying first";
        return null;
    }

    public bool Accept(int index)
    {
        string why = Blocked(index);
        if (why != null) { Say(why); return false; }
        Active = Missions[index];
        StepIndex = 0;
        Elapsed = Allowance = 0f;
        ClockRunning = false;
        Progress = 0f;
        Comfort = 1f;
        Aboard = false;
        Collected.Clear();
        Last = null;
        if (jobs) jobs.Suspended = true;
        if (Active.spec.kind == Kind.Ambulance) Lend(true);
        else if (Active.spec.urgent) StartClock();
        Begin();
        ShowBeacon();
        Say($"{Active.spec.title}: {Active.spec.brief}", 7f);
        return true;
    }

    public void Cancel()
    {
        if (Active == null) return;
        string t = Active.spec.title;
        End(false, "cancelled", cancelled: true);
        Say($"'{t}' cancelled");
    }

    /// <summary>
    /// The clock of an urgent mission starts: the allowance is the way along the lanes from where the player
    /// (or their vehicle) is now through every place still to be driven to, as for a delivery, plus the
    /// time spent at the places.
    /// </summary>
    void StartClock()
    {
        float metres = 0f;
        Vector3 at = player ? player.transform.position : Vector3.zero;
        var from = LaneRoute.Near(lanes, at, 40f);
        Vector3 last = at;
        float hold = 0f;
        for (int i = StepIndex; i < Active.steps.Count; i++)
        {
            var s = Active.steps[i];
            hold += s.spec.seconds;
            if (s.stop == null) continue;
            List<LaneNode> path = null;
            float len = 0f;
            if (Driven(s.spec) && from != null && from.Count > 0) path = LaneRoute.Find(from, s.stop.lanes, out len);
            metres += path != null ? len : SliceGeo.Flat(s.stop.point - last).magnitude * 1.4f;
            if (Driven(s.spec)) from = s.stop.lanes;
            last = s.stop.point;
        }
        Allowance = JobBoard.Allowance(metres) + hold + 30f;
        Elapsed = 0f;
        ClockRunning = true;
    }

    void Lend(bool lend)
    {
        if (!ambulance) return;
        var access = ambulance.GetComponent<VehicleAccess>();
        if (access) access.right = lend ? VehicleAccess.Right.Borrowed : VehicleAccess.Right.None;
        ambulanceLent = lend;
        var lights = ambulance.GetComponent<VehicleLights>();
        if (lights) lights.indicator = lend ? VehicleLights.Indicator.Hazard : VehicleLights.Indicator.Off;
    }

    // ------------------------------------------------------------------ each step
    void Update()
    {
        if (Missions == null) return;
        Tick(Time.deltaTime, Time.timeScale > 0f && (Input.GetKey(helpKey) || holdInput));
        ReturnAmbulance();
    }

    /// <summary>One step of the mission (public for tests): dt seconds, with E held or not.</summary>
    public void Tick(float dt, bool holding)
    {
        if (Message != null && Application.isPlaying && Time.time > messageUntil) Message = null;
        var step = Now;
        if (step == null || !player) { ShowBeacon(); return; }
        if (Prayers.Busy) return;
        if (ClockRunning) Elapsed += dt;
        Feel(dt);
        switch (step.spec.what)
        {
            case Do.Board:
                if (player.Vehicle && player.Vehicle == ambulance) { StartClock(); Advance(); }
                break;
            case Do.Reach:
                if (There(step.stop, step.spec.need)) { Progress += dt; if (Progress >= step.spec.seconds) Advance(); }
                else Progress = 0f;
                break;
            case Do.Hold:
                if (!player.Vehicle && SliceGeo.Flat(player.transform.position - step.stop.point).magnitude <= footReach && holding)
                { Progress += dt; if (Progress >= step.spec.seconds) Advance(); }
                else Progress = 0f;
                break;
            case Do.Collect:
                int near = NearestItem(out float d);
                if (near >= 0 && !player.Vehicle && d <= itemReach && holding)
                {
                    Progress += dt;
                    if (Progress >= step.spec.seconds)
                    {
                        Collected.Add(near);
                        if (near < itemObjects.Count && itemObjects[near]) itemObjects[near].SetActive(false);
                        Progress = 0f;
                        Say($"Picked up {Collected.Count} of {step.items.Count}");
                        if (Collected.Count >= step.items.Count) Advance();
                    }
                }
                else Progress = 0f;
                break;
        }
        if (Active != null && Active.spec.urgent && ClockRunning && Elapsed > Allowance * 1.5f)
        {
            string t = Active.spec.title;
            End(false, "another crew took over: it took too long");
            Say($"Too late: another crew took over '{t}'", 6f);
        }
        ShowBeacon();
    }

    /// <summary>The patient feels hard braking, sharp cornering and bumps: comfort falls for every bit above gentleAccel.</summary>
    void Feel(float dt)
    {
        var car = player.Vehicle;
        if (!car || !Aboard || Active == null || Active.spec.kind != Kind.Ambulance) { window = 0f; windowV = car ? car.Body.linearVelocity : Vector3.zero; return; }
        window += dt;
        if (window < 0.5f) return;                 // what a passenger feels: pushes that last, not the wheels' jitter
        Vector3 v = car.Body.linearVelocity;
        Vector3 a = (v - windowV) / window;
        a.y = 0f;
        float over = a.magnitude - gentleAccel;
        if (over > 0f) Comfort = Mathf.Max(0f, Comfort - over * window * 0.02f);
        PeakAccel = Mathf.Max(PeakAccel, a.magnitude);
        windowV = v;
        window = 0f;
    }

    /// <summary>The strongest push the patient felt (m/s^2), for tests and the summary.</summary>
    public float PeakAccel { get; private set; }

    /// <summary>A knock to the vehicle (the job board passes on what the impact watch reports).</summary>
    public void Knock(float knock)
    {
        if (Active == null || !Aboard || Active.spec.kind != Kind.Ambulance || knock < Trust.KnockFree) return;
        float loss = Trust.Damage(knock);
        if (loss <= 0f) return;
        Comfort = Mathf.Max(0f, Comfort - loss);
        Say($"Heavy knock: the patient's comfort is now {Comfort * 100f:0} %");
    }

    /// <summary>The player is at the stop as the step needs: on foot, in a vehicle (stopped), or in the ambulance.</summary>
    public bool There(JobBoard.Stop s, Need need)
    {
        var car = player.Vehicle;
        switch (need)
        {
            case Need.OnFoot: if (car) return false; break;
            case Need.InVehicle: if (!car) return false; break;
            case Need.Ambulance: if (!car || car != ambulance) return false; break;
        }
        Vector3 at = player.transform.position;
        float reach = car ? (jobs ? jobs.reach : 10.5f) : footReach;
        if (SliceGeo.Flat(at - s.point).magnitude > reach || Mathf.Abs(at.y - s.point.y) > 3f) return false;
        return !car || car.SpeedKmh < (jobs ? jobs.standstillKmh : 3f);
    }

    int NearestItem(out float metres)
    {
        metres = float.MaxValue;
        var step = Now;
        if (step == null || !player) return -1;
        int best = -1;
        for (int i = 0; i < step.items.Count; i++)
        {
            if (Collected.Contains(i)) continue;
            float d = SliceGeo.Flat(step.items[i] - player.transform.position).magnitude;
            if (d < metres) { metres = d; best = i; }
        }
        return best;
    }

    void Begin()
    {
        Progress = 0f;
        ClearItems();
        var step = Now;
        if (step == null) return;
        if (step.spec.what == Do.Collect)
        {
            Collected.Clear();
            for (int i = 0; i < step.items.Count; i++) itemObjects.Add(Item(step.items[i], i));
        }
        if (step.spec.person && step.stop != null) ShowPerson(step.stop.point);
    }

    void Advance()
    {
        var step = Now;
        if (step.spec.pickUp) { Aboard = true; HidePerson(); PeakAccel = 0f; }
        if (step.spec.dropOff) { Aboard = false; ShowPerson(step.stop.point); }
        StepIndex++;
        if (StepIndex >= Active.steps.Count) { Complete(); return; }
        Begin();
        Say(step.spec.pickUp ? $"Aboard. {Now.spec.text}" : Now.spec.text, 5f);
    }

    void Complete()
    {
        var m = Active;
        bool onTime = !m.spec.urgent || Elapsed <= Allowance;
        bool gentle = m.spec.kind != Kind.Ambulance || Comfort >= 0.7f;
        int before = jobs ? jobs.TrustScore : 0;
        int trust = onTime && gentle ? m.spec.trust : m.spec.trust / 2;
        if (jobs)
        {
            jobs.Wallet += m.spec.pay;
            jobs.TrustScore = Mathf.Clamp(jobs.TrustScore + trust, Trust.Min, Trust.Max);
        }
        switch (m.spec.kind) { case Kind.Ambulance: ambulanceRuns++; break; case Kind.Rescue: rescues++; break; default: communityJobs++; break; }
        var lines = new List<string> { $"{m.spec.title}: done" };
        if (m.spec.urgent) lines.Add($"Time {JobBoard.Clock(Elapsed)} of {JobBoard.Clock(Allowance)} allowed: {(onTime ? "in time" : $"{JobBoard.Clock(Elapsed - Allowance)} late")}");
        if (m.spec.kind == Kind.Ambulance) lines.Add($"Patient comfort {Comfort * 100f:0} %{(gentle ? "" : ": a rough ride")}");
        int change = jobs ? jobs.TrustScore - before : trust;
        lines.Add($"{(m.spec.pay > 0 ? $"Fuel allowance {Fare.Rs(m.spec.pay)}   " : "")}Trust {(jobs ? jobs.TrustScore : 0)} ({(change >= 0 ? "+" : "")}{change}){(jobs ? $"   Wallet {Fare.Rs(jobs.Wallet)}" : "")}");
        ShowSummary(new Summary { done = true, lines = lines.ToArray() });
        Say($"{m.spec.title}: done, thank you", 5f);
        End(true, null);
    }

    /// <summary>A mission ends: done, cancelled by the player (counts for nothing), or failed (kept in the record as not finished).</summary>
    void End(bool done, string why, bool cancelled = false)
    {
        if (!done)
        {
            if (!cancelled) failed++;
            ShowSummary(new Summary { done = false, lines = new[] { $"{Active.spec.title}: {why}", cancelled ? "Nothing lost: there is always more to help with" : "Not finished this time. You can try it again from the missions menu" } });
        }
        if (Active.spec.kind == Kind.Ambulance && !(player && player.Vehicle == ambulance)) Lend(false);
        Active = null;
        StepIndex = 0;
        Progress = 0f;
        Aboard = false;
        ClockRunning = false;
        ClearItems();
        HidePerson(5f);
        if (jobs) jobs.Suspended = false;
        ShowBeacon();
        if (jobs) jobs.SaveGame();
    }

    /// <summary>Drops a mission under way without a summary or a save (loading, a new game).</summary>
    void Drop()
    {
        if (Active == null) return;
        if (Active.spec.kind == Kind.Ambulance) Lend(false);
        Active = null;
        StepIndex = 0;
        Progress = 0f;
        Aboard = false;
        ClockRunning = false;
        ClearItems();
        HidePerson();
        if (jobs) jobs.Suspended = false;
        ShowBeacon();
    }

    void ShowSummary(Summary s) { Last = s; summaryUntil = Application.isPlaying ? Time.time + 9f : float.MaxValue; }
    public bool SummaryShown => Last != null && (!Application.isPlaying || Time.time < summaryUntil);

    /// <summary>
    /// After a mission the ambulance is shut again once the player has got out, and goes back to its post
    /// when the player is well away from both (tests call it too).
    /// </summary>
    public void ReturnAmbulance()
    {
        if (!ambulance || Active != null && Active.spec.kind == Kind.Ambulance) return;
        if (player && player.Vehicle == ambulance) return;
        if (ambulanceLent) Lend(false);
        if (SliceGeo.Flat(ambulance.transform.position - ambulanceHome.position).magnitude < 3f) return;
        if (player && (SliceGeo.Flat(player.transform.position - ambulance.transform.position).magnitude < 80f
                    || SliceGeo.Flat(player.transform.position - ambulanceHome.position).magnitude < 40f)) return;
        ambulance.transform.SetPositionAndRotation(ambulanceHome.position, ambulanceHome.rotation);
        ambulance.Body.position = ambulanceHome.position;
        ambulance.Body.rotation = ambulanceHome.rotation;
        ambulance.Body.linearVelocity = ambulance.Body.angularVelocity = Vector3.zero;
        ambulance.throttle = 0f;
        ambulance.brake = ambulance.handbrake = 1f;
        Physics.SyncTransforms();
    }

    public bool AmbulanceAtPost => ambulance && SliceGeo.Flat(ambulance.transform.position - ambulanceHome.position).magnitude < 3f;

    // ------------------------------------------------------------------ things in the world
    GameObject Item(Vector3 at, int i)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = $"Litter bag {i + 1}";
        if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(transform, false);
        var col = go.GetComponent<Collider>();
        if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
        go.transform.position = at + Vector3.up * 0.2f;
        go.transform.rotation = Quaternion.Euler(0f, i * 47f, 0f);
        go.transform.localScale = new Vector3(0.45f, 0.4f, 0.35f);
        var r = go.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (itemMaterial) r.sharedMaterial = itemMaterial;
        return go;
    }

    public int ItemsShown => itemObjects.Count(o => o && o.activeSelf);

    void ClearItems()
    {
        foreach (var o in itemObjects) if (o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }
        itemObjects.Clear();
    }

    void ShowPerson(Vector3 at)
    {
        HidePerson();
        var models = (people ?? Array.Empty<GameObject>()).Where(m => m).ToArray();
        if (models.Length == 0) return;
        var model = models[Mathf.Abs(Active != null ? Active.spec.title.Length * 7 + StepIndex : 0) % models.Length];
        person = new GameObject("Mission person");
        if (!Application.isPlaying) person.hideFlags = HideFlags.DontSave;
        person.transform.SetParent(transform, false);
        person.transform.position = at;
        var visual = Instantiate(model, person.transform);
        visual.name = model.name;
        visual.transform.localPosition = Vector3.zero;
        float yaw = SliceFootways.ModelYaw(person);
        var holder = visual.transform;
        Vector3 look = player ? SliceGeo.Flat(player.transform.position - at) : Vector3.forward;
        person.transform.rotation = Quaternion.LookRotation(look.sqrMagnitude > 0.01f ? look : Vector3.forward);
        holder.localRotation = Quaternion.Euler(0f, yaw, 0f) * holder.localRotation;
    }

    public bool PersonShown => person;

    void HidePerson(float after = 0f)
    {
        if (!person) return;
        if (Application.isPlaying) Destroy(person, after); else DestroyImmediate(person);
        person = null;
    }

    /// <summary>Where the player should go now (the ambulance, a place, the nearest thing to pick up).</summary>
    public Vector3? TargetPoint
    {
        get
        {
            var step = Now;
            if (step == null || !player) return null;
            if (step.spec.what == Do.Board) return ambulance && player.Vehicle != ambulance ? ambulance.transform.position : null;
            if (step.spec.what == Do.Collect) { int i = NearestItem(out _); return i >= 0 ? step.items[i] : step.stop.point; }
            return step.stop.point;
        }
    }

    public GameObject Beacon => beacon;
    void ShowBeacon() => Hud.Put(beacon, Active != null ? TargetPoint : null);

    // ------------------------------------------------------------------ on screen
    public void Say(string text, float seconds = 4f) { Message = text; messageUntil = Application.isPlaying ? Time.time + seconds : float.MaxValue; }

    public string Objective()
    {
        var step = Now;
        if (step == null || !player) return null;
        Vector3? to = TargetPoint;
        var cam = Camera.main;
        string where = to.HasValue ? $" - {JobBoard.Distance(SliceGeo.Flat(to.Value - player.transform.position).magnitude)}, {JobBoard.Direction(cam ? cam.transform.forward : player.transform.forward, to.Value - player.transform.position)}" : "";
        string extra = step.spec.what switch
        {
            Do.Collect => $" ({Collected.Count} of {step.items.Count})",
            Do.Hold when Progress > 0f => $" ({Progress / Mathf.Max(0.01f, step.spec.seconds) * 100f:0} %)",
            Do.Reach when Progress > 0f && step.spec.seconds > 0f => " - wait...",
            _ => "",
        };
        string time = Active.spec.urgent && ClockRunning ? (Elapsed <= Allowance ? $" - {JobBoard.Clock(Allowance - Elapsed)} left" : $" - {JobBoard.Clock(Elapsed - Allowance)} over") : "";
        string text = step.spec.text.Length > 0 ? char.ToUpperInvariant(step.spec.text[0]) + step.spec.text.Substring(1) : "";
        return text + extra + where + time;
    }

    /// <summary>The hint for E, when holding it would do something here.</summary>
    public string HelpHint()
    {
        var step = Now;
        if (step == null || !player || player.Vehicle) return null;
        if (step.spec.what == Do.Hold && SliceGeo.Flat(player.transform.position - step.stop.point).magnitude <= footReach) return $"Hold {helpKey}: {step.spec.text}";
        if (step.spec.what == Do.Collect && NearestItem(out float d) >= 0 && d <= itemReach) return $"Hold {helpKey}: pick it up";
        return null;
    }

    GUIStyle style;

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Hud.Hidden || !player || !player.enabled) return;
        style ??= new GUIStyle(GUI.skin.label);
        style.fontSize = Mathf.Max(13, Screen.height / 50);
        float line = style.fontSize * 1.7f;
        if (Active != null)
        {
            Hud.Label(style, new Rect(16f, 12f + line, Screen.width, line), Objective(), TextAnchor.UpperLeft,
                      Active.spec.urgent && ClockRunning && Elapsed > Allowance ? new Color(1f, 0.55f, 0.4f) : new Color(0.65f, 0.85f, 1f));
            if (Active.spec.kind == Kind.Ambulance && Aboard)
                Hud.Label(style, new Rect(16f, 12f + line * 2f, Screen.width, line), $"Patient comfort {Comfort * 100f:0} %", TextAnchor.UpperLeft, Comfort >= 0.7f ? Color.white : new Color(1f, 0.55f, 0.4f));
            var to = TargetPoint;
            if (to.HasValue) Hud.Marker(style, to.Value + Vector3.up * 3f, JobBoard.Distance(SliceGeo.Flat(to.Value - player.transform.position).magnitude), new Color(0.45f, 0.75f, 1f), line);
        }
        string hint = Message ?? HelpHint();
        if (hint != null) Hud.Label(style, new Rect(0f, Screen.height * 0.64f, Screen.width, line), hint, TextAnchor.MiddleCenter, Color.white);
        if (SummaryShown && Active == null && !(jobs && jobs.SummaryShown)) Hud.Panel(style, Last.lines, line);
    }
}

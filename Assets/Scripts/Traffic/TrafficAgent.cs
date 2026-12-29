using UnityEngine;

/// <summary>
/// Drives a CarController along LaneNodes: steers toward a look-ahead point,
/// holds the node's speed limit, keeps a safe gap to the car ahead and stops
/// at red or amber signals. Indicators come on before turns.
/// </summary>
[RequireComponent(typeof(CarController))]
public class TrafficAgent : MonoBehaviour
{
    public LaneNode target;
    /// <summary>Keeping left for an ambulance behind (siren on).</summary>
    public bool Yielding { get; private set; }
    public float arriveRadius = 4f;
    [Tooltip("Gap kept to the car ahead, in seconds of travel.")]
    public float headwaySeconds = 1.8f;
    public float minGap = 5f;
    public int seed;
    [Tooltip("Buses: choose only branches that stay on main roads.")]
    public bool mainRoadsOnly;

    /// <summary>How much further the nose reaches ahead of the centre than a car's (0 for cars).</summary>
    float noseExtra;

    CarController car;
    VehicleLights lights;
    System.Random rng;
    static readonly RaycastHit[] gapHits = new RaycastHit[16];
    LaneNode previous;
    LaneNode planned;     // branch already chosen for after the current target
    LaneNode committed;   // stop line the car was already too close to stop for when the signal changed

    [Tooltip("Hardest braking (m/s²) a driver will use for an amber light before choosing to continue.")]
    public float amberBrakeLimit = 5f;

    public float DesiredSpeedKmh { get; private set; }

    [Header("Backing out")]
    [Tooltip("Seconds of pushing against something solid before the driver backs up to try the turn again.")]
    public float pinnedSeconds = 0.7f;
    /// <summary>True while the driver is backing away from a wall.</summary>
    public bool BackingOut => backLeft > 0f;
    float pinned, backLeft, backSteer;
    Vector3 backFrom;

    /// <summary>Sends the car along another lane (after it was moved): nothing of the old way is kept.</summary>
    public void Retarget(LaneNode node)
    {
        target = node;
        previous = planned = committed = null;
        backLeft = pinned = 0f;
    }

    void Awake() => Init();

    /// <summary>Wires the agent to its car; runs on Awake, or lazily when stepped from editor tests.</summary>
    public void Init()
    {
        if (car) return;
        car = GetComponent<CarController>();
        lights = GetComponent<VehicleLights>();
        car.playerControlled = false;
        var box = GetComponent<BoxCollider>();
        float nose = box ? box.center.z + box.size.z * 0.5f : 0f;
        noseExtra = nose > 3f ? nose - 2f : 0f;           // cars stop with the centre 2 m short of the line
        rng = new System.Random(seed == 0 ? GetInstanceID() : seed);
    }

    void FixedUpdate() => Drive();

    /// <summary>One decision step; public so editor tests can run it.</summary>
    public void Drive()
    {
        if (!car) Init();
        if (!target) { car.throttle = 0f; car.brake = 1f; return; }

        Vector3 pos = transform.position;
        Vector3 toTarget = target.transform.position - pos;
        toTarget.y = 0f;
        if (toTarget.magnitude < arriveRadius && (!target.MustStop || committed == target))
        {
            var after = Planned();
            previous = target;
            committed = null;
            target = after;
            planned = null;
            if (!target) return;
            toTarget = target.transform.position - pos;
            toTarget.y = 0f;
        }

        // an ambulance with its siren on behind, going the same way: keep to the left and let it by
        Yielding = false;
        var siren = Siren.Sounding;
        if (siren && siren != transform)
        {
            Vector3 rel = transform.position - siren.position; rel.y = 0f;
            if (rel.sqrMagnitude < 45f * 45f && Vector3.Dot(rel, siren.forward) > 2f && Vector3.Dot(transform.forward, siren.forward) > 0.7f)
            {
                Yielding = true;
                toTarget += -transform.right * 1.4f;
            }
        }
        Vector3 local = transform.InverseTransformDirection(toTarget.normalized);
        float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        car.steer = Mathf.Clamp(angle / car.maxSteerAngle, -1f, 1f);

        float limit = previous ? previous.speedLimitKmh : target.speedLimitKmh;
        float speed = limit * Mathf.Lerp(1f, 0.45f, Mathf.Abs(car.steer));
        float distance = toTarget.magnitude;

        // Slow down before a sharp bend at the next node, not only once already steering hard:
        // the safe speed for the turn, plus what can still be shed over the distance left (~3 m/s²).
        float bend = Mathf.Abs(TurnAhead());
        if (bend > 25f)
        {
            float turnKmh = Mathf.Lerp(35f, 12f, Mathf.InverseLerp(25f, 150f, bend));
            float reachable = Mathf.Sqrt(turnKmh / 3.6f * (turnKmh / 3.6f) + 2f * 3f * Mathf.Max(0f, distance - 2f)) * 3.6f;
            speed = Mathf.Min(speed, reachable);
        }
        if (target.MustStop && committed != target)
        {
            float v = car.SpeedKmh / 3.6f, room = Mathf.Max(0.1f, distance - 2f - noseExtra);
            bool amber = target.signal.Current == TrafficLight.Phase.Amber;
            bool cannotStop = v * v / (2f * room) > amberBrakeLimit;
            bool clearsInTime = room / Mathf.Max(v, 0.1f) < target.signal.SecondsLeftInPhase;
            if (amber && cannotStop && clearsInTime) committed = target;   // too close to stop: clear the junction
            else speed = Mathf.Min(speed, StopSpeed(distance - 2f - noseExtra));
        }
        speed = Mathf.Min(speed, GapSpeed());
        if (Yielding) speed = Mathf.Min(speed, 12f);
        float person = PlayerGap(toTarget);
        speed = Mathf.Min(speed, StopSpeed(person));
        speed = Mathf.Min(speed, StopSpeed(BesideGap(toTarget)));
        DesiredSpeedKmh = speed;
        if (BackOut(speed, angle, Time.fixedDeltaTime)) return;

        float error = speed - car.SpeedKmh;
        car.throttle = error > 0f ? Mathf.Clamp01(error / 15f) : 0f;
        car.brake = error < -3f ? Mathf.Clamp01(-error / 20f) : (speed < 0.5f ? 1f : 0f);
        float now = car.SpeedKmh / 3.6f;
        if (person < float.MaxValue && now * now > 2f * 2.5f * Mathf.Max(0.1f, person)) { car.throttle = 0f; car.brake = 1f; }   // brake hard for a person

        if (lights)
        {
            float turn = TurnAhead();
            lights.indicator = turn > 25f ? VehicleLights.Indicator.Right
                : turn < -25f ? VehicleLights.Indicator.Left : VehicleLights.Indicator.Off;
        }
    }

    /// <summary>Speed that lets the car stop comfortably within the given distance (about 3 m/s²).</summary>
    static float StopSpeed(float distance) => distance <= 0f ? 0f : distance == float.MaxValue ? float.MaxValue : Mathf.Sqrt(2f * 3f * distance) * 3.6f;

    /// <summary>
    /// A car that wants to drive but stands still has its nose against a wall: on a 6 m street a sharp
    /// turn does not fit in one go. The driver backs up a few metres on opposite lock, which swings the
    /// nose towards the lane, then drives on; repeated as needed, this is a three-point turn.
    /// Queues and red lights never trigger it, because there the wanted speed is about zero.
    /// </summary>
    bool BackOut(float wantedKmh, float angle, float dt)
    {
        if (backLeft <= 0f)
        {
            pinned = wantedKmh > 5f && car.SpeedKmh < 1.5f ? pinned + dt : 0f;
            // The turn will not fit: on full lock at a crawl with a wall just ahead. Do not wait to touch it.
            if (Mathf.Abs(car.steer) > 0.9f && car.SpeedKmh < 18f && car.ForwardSpeed > 0f && WallAhead() < 0.4f + car.ForwardSpeed * 0.25f) pinned = pinnedSeconds;
            if (yieldedBy) pinned = 0f;                                   // the other car is making room
            bool makeRoom = giveWay;
            giveWay = false;
            if (!makeRoom && pinned < pinnedSeconds || ClearBehind() < 1.5f) return false;
            pinned = 0f;
            backLeft = 3f;
            backFrom = transform.position;
            backSteer = makeRoom || Mathf.Abs(angle) < 5f ? 0f : -Mathf.Sign(angle);
        }
        backLeft -= dt;
        bool far = (transform.position - backFrom).sqrMagnitude > 4.5f * 4.5f;
        if (backLeft <= 0f || far || ClearBehind() < 0.8f)
        {
            backLeft = 0f;
            car.throttle = 0f;
            car.brake = 1f;
            return true;
        }
        car.steer = backSteer;
        car.brake = car.ForwardSpeed < -2.8f ? 0.3f : 0f;           // walking pace
        car.throttle = car.ForwardSpeed < -2.3f ? 0f : -0.9f;
        return true;
    }

    /// <summary>Distance from the front bumper to a wall straight ahead, up to 3 m. Vehicles and people do not count.</summary>
    float WallAhead()
    {
        var box = GetComponent<BoxCollider>();
        float nose = box ? box.center.z + box.size.z * 0.5f : 2f;
        float half = box ? box.size.x * 0.5f : 0.8f;               // the full width: a front corner can touch first
        const float reach = 3f, from = 0.5f;
        int n = Physics.BoxCastNonAlloc(transform.position + Vector3.up * 1.1f + transform.forward * (nose - from), new Vector3(half, 0.4f, 0.05f), transform.forward,
                                        gapHits, transform.rotation, reach + from, ~0, QueryTriggerInteraction.Ignore);
        float free = reach;
        for (int i = 0; i < n; i++)
            if (!gapHits[i].rigidbody && !(gapHits[i].collider is CharacterController)) free = Mathf.Min(free, gapHits[i].distance - from);
        return free;
    }

    /// <summary>Free distance behind the rear bumper in metres (up to 5): walls, vehicles and people.</summary>
    float ClearBehind()
    {
        var box = GetComponent<BoxCollider>();
        float tail = box ? box.size.z * 0.5f - box.center.z : 2f;
        const float r = 0.7f, reach = 5f;
        Vector3 origin = transform.position + Vector3.up * 1.1f - transform.forward * (tail - 1f);
        int n = Physics.SphereCastNonAlloc(origin, r, -transform.forward, gapHits, reach + 1f, ~0, QueryTriggerInteraction.Ignore);
        float free = reach;
        for (int i = 0; i < n; i++)
            if (gapHits[i].rigidbody != car.Body) free = Mathf.Min(free, gapHits[i].distance + r - 1f);
        return free;
    }

    /// <summary>
    /// Room in metres between the nose and the player on foot, if the car's own way ahead (to its target
    /// and on round the next turn) meets where the player is or will be when the car gets there; MaxValue
    /// if it does not. Two metres are kept free. The player has no rigidbody, so GapSpeed cannot see them.
    /// </summary>
    float PlayerGap(Vector3 toTarget)
    {
        var p = PlayerCharacter.Current;
        if (!p || !p.OnFoot) return float.MaxValue;
        Vector3 rel = p.transform.position - transform.position;
        if (Mathf.Abs(rel.y) > 3f || rel.sqrMagnitude > 70f * 70f) return float.MaxValue;   // on the bridge above, or far off
        rel.y = 0f;
        var box = GetComponent<BoxCollider>();
        float half = box ? box.size.x * 0.5f : 0.8f, nose = box ? box.center.z + box.size.z * 0.5f : 2f;
        float tail = box ? box.size.z * 0.5f - box.center.z : 2f;
        float v = Mathf.Max(2f, car.SpeedKmh / 3.6f), look = v * v / 5f + nose + 12f;
        Vector3 walk = p.Velocity;
        LaneNode next = Planned();
        Vector3 at = Vector3.zero, end = toTarget;
        for (float s = 0f; s < look;)
        {
            float leg = (end - at).magnitude;
            Vector3 dir = leg > 0.01f ? (end - at) / leg : transform.forward;
            for (float k = 0f; k < leg && s < look; k += 0.5f, s += 0.5f)
            {
                Vector3 here = at + dir * k;
                float wide = half + (s < nose ? 0.45f : 0.8f);              // beside the car is closer than in front of it
                if ((here - rel).sqrMagnitude < wide * wide) return Mathf.Max(0f, s - nose - 2f);
                // from the moment the nose gets here until the tail has gone by: a person let past the nose of a
                // bus must not walk into its side
                float first = Mathf.Min(3f, Mathf.Max(0f, s - nose) / v), last = Mathf.Min(3.5f, (s + tail) / v);
                for (float when = first; when <= last; when += 0.25f)
                    if ((here - rel - walk * when).sqrMagnitude < wide * wide) return Mathf.Max(0f, s - nose - 2f);
            }
            if (!next) break;
            at = end;
            end = next.transform.position - transform.position;
            end.y = 0f;
            next = next.next.Count > 0 ? next.next[0] : null;
            if ((end - at).sqrMagnitude < 0.01f) break;
        }
        return float.MaxValue;
    }

    /// <summary>
    /// Room in metres before this car's turn would take it across the vehicle the player is driving, when
    /// that is beside it or coming up from behind (GapSpeed only sees what is straight in front); MaxValue if their
    /// ways do not meet. Overtaking in the next lane and then turning across the player's nose cost the
    /// player a collision they could not avoid.
    /// </summary>
    float BesideGap(Vector3 toTarget)
    {
        var other = PlayerDriver.Driven;
        if (!other || other == car) return float.MaxValue;
        Vector3 rel = other.transform.position - transform.position, go = other.Body.linearVelocity;
        if (Mathf.Abs(rel.y) > 3f || rel.sqrMagnitude > 40f * 40f) return float.MaxValue;
        rel.y = go.y = 0f;
        var box = GetComponent<BoxCollider>();
        float half = box ? box.size.x * 0.5f : 0.8f, nose = box ? box.center.z + box.size.z * 0.5f : 2f;
        float sideways = Vector3.Dot(rel, transform.right);
        // straight in front is GapSpeed's business; straight behind follows; standing still is not on its way anywhere
        if (Mathf.Abs(sideways) < half + 0.6f || go.magnitude < 1f) return float.MaxValue;
        LaneNode next = Planned();
        if (!next) return float.MaxValue;
        Vector3 on = next.transform.position - transform.position; on.y = 0f;
        // a way that does not turn towards the player's side stays clear of it
        if (Vector3.Dot(on - toTarget, transform.right) * Mathf.Sign(sideways) < 1f && Vector3.Dot(toTarget, transform.right) * Mathf.Sign(sideways) < 1f) return float.MaxValue;
        float v = Mathf.Max(2.5f, car.SpeedKmh / 3.6f), first = toTarget.magnitude, second = (on - toTarget).magnitude;
        for (float s = 0.5f; s < first + second && s < 30f; s += 0.5f)
        {
            Vector3 here = s < first ? toTarget * (s / first) : toTarget + (on - toTarget) * ((s - first) / Mathf.Max(0.01f, second));
            // it may get here at its present speed, or later when it has slowed for the bend
            float soon = s / v, late = s / Mathf.Min(v, 5f);
            if (soon > 4f) break;
            for (float when = Mathf.Max(0f, soon - 0.5f); when <= Mathf.Min(late, 5f) + 0.5f; when += 0.25f)
                if ((here - rel - go * when).sqrMagnitude < 3.2f * 3.2f) return Mathf.Max(0f, s - nose - 3f);
        }
        return float.MaxValue;
    }

    float GapSpeed()
    {
        // Cast from just behind the front bumper: starting 3 m ahead missed a car crossing right in
        // front, and both cars ended up wedged together. A cast ignores colliders it starts inside,
        // so take every hit and keep the nearest other vehicle (own wheels/body are skipped).
        const float start = 1.5f, legacy = 3.0f;   // gaps are still measured from the old 3 m point
        Vector3 origin = transform.position + Vector3.up * 1.0f + transform.forward * start;
        float look = Mathf.Max(minGap, car.SpeedKmh / 3.6f * headwaySeconds) + 15f + (legacy - start) + noseExtra;
        // 1.1 m radius covers the car's full width plus a margin: at 0.7 m a person on a crossing
        // beside the front corner went unseen (test near miss, 1.4 m to the side at 15 km/h).
        // Cars in the next lane (3-4 m away) are still outside it.
        int n = Physics.SphereCastNonAlloc(origin, 1.1f, transform.forward, gapHits, look);
        float nearest = float.MaxValue;
        Rigidbody ahead = null;
        for (int i = 0; i < n; i++)
        {
            var hit = gapHits[i];
            // Only other vehicles count. Reacting to static scenery (a wall, the road rising ahead)
            // made a car that had drifted against a building wait there forever, as if queuing.
            if (hit.rigidbody == null || hit.rigidbody == car.Body) continue;
            if (yieldedBy && hit.rigidbody == yieldedBy) continue;
            if (hit.distance < nearest) { nearest = hit.distance; ahead = hit.rigidbody; }
        }
        SettleWhoGoes(ahead);
        if (yieldedBy) return Mathf.Min(10f, nearest == float.MaxValue ? 10f : StopSpeed(nearest - (legacy - start) - minGap - noseExtra));
        if (nearest == float.MaxValue) return float.MaxValue;
        return StopSpeed(nearest - (legacy - start) - minGap - noseExtra);
    }

    /// <summary>
    /// Cars that merge side by side each see the other in front and would both wait for ever. When a
    /// standing car finds that the car it waits for waits, directly or through others, for this one, the
    /// car with the lowest number in that ring goes first, slowly, while the others roll back a little.
    /// </summary>
    void SettleWhoGoes(Rigidbody ahead)
    {
        float dt = Time.fixedDeltaTime;
        if (yieldedBy)
        {
            if ((yieldTime -= dt) <= 0f) yieldedBy = null;
            return;
        }
        bool standing = ahead && car.SpeedKmh < 2f;
        waitsFor = standing ? (ahead == waitBody ? waitsFor : ahead.GetComponent<TrafficAgent>()) : null;
        waitBody = standing ? ahead : null;
        waited = waitsFor ? waited + dt : 0f;
        if (waited < 2f) return;
        int lowest = seed;
        var other = waitsFor;
        for (int guard = 0; other && other != this && guard < 12; guard++) { lowest = Mathf.Min(lowest, other.seed); other = other.waitsFor; }
        if (other != this) return;
        if (lowest != seed) { giveWay = true; waited = 0f; return; }       // roll back and make room
        yieldedBy = ahead;
        yieldTime = 5f;
        waited = 0f;
    }

    TrafficAgent waitsFor;
    Rigidbody waitBody, yieldedBy;
    float waited, yieldTime;
    bool giveWay;

    /// <summary>The branch the car will take after its current target, chosen once in advance so
    /// that braking for the bend and the indicators match the turn actually taken.</summary>
    LaneNode Planned()
    {
        if (!target) return null;
        if (!planned || !target.next.Contains(planned)) planned = target.PickNext(rng, mainRoadsOnly);
        return planned;
    }

    float TurnAhead()
    {
        if (!target || target.next.Count == 0) return 0f;
        var after = Planned();
        if (!after) return 0f;
        Vector3 a = target.transform.position - transform.position;
        Vector3 b = after.transform.position - target.transform.position;
        a.y = b.y = 0f;
        return Vector3.SignedAngle(a, b, Vector3.up);
    }
}

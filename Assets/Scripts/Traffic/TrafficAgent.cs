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
        DesiredSpeedKmh = speed;

        float error = speed - car.SpeedKmh;
        car.throttle = error > 0f ? Mathf.Clamp01(error / 15f) : 0f;
        car.brake = error < -3f ? Mathf.Clamp01(-error / 20f) : (speed < 0.5f ? 1f : 0f);

        if (lights)
        {
            float turn = TurnAhead();
            lights.indicator = turn > 25f ? VehicleLights.Indicator.Right
                : turn < -25f ? VehicleLights.Indicator.Left : VehicleLights.Indicator.Off;
        }
    }

    /// <summary>Speed that lets the car stop comfortably within the given distance (about 3 m/s²).</summary>
    static float StopSpeed(float distance) => distance <= 0f ? 0f : Mathf.Sqrt(2f * 3f * distance) * 3.6f;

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
        for (int i = 0; i < n; i++)
        {
            var hit = gapHits[i];
            // Only other vehicles count. Reacting to static scenery (a wall, the road rising ahead)
            // made a car that had drifted against a building wait there forever, as if queuing.
            if (hit.rigidbody == null || hit.rigidbody == car.Body) continue;
            nearest = Mathf.Min(nearest, hit.distance);
        }
        if (nearest == float.MaxValue) return float.MaxValue;
        return StopSpeed(nearest - (legacy - start) - minGap - noseExtra);
    }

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

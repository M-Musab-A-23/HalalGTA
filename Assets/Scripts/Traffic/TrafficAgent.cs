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

    CarController car;
    VehicleLights lights;
    System.Random rng;
    LaneNode previous;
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
            previous = target;
            committed = null;
            target = target.PickNext(rng);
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
        if (target.MustStop && committed != target)
        {
            float v = car.SpeedKmh / 3.6f, room = Mathf.Max(0.1f, distance - 2f);
            bool amber = target.signal.Current == TrafficLight.Phase.Amber;
            bool cannotStop = v * v / (2f * room) > amberBrakeLimit;
            bool clearsInTime = room / Mathf.Max(v, 0.1f) < target.signal.SecondsLeftInPhase;
            if (amber && cannotStop && clearsInTime) committed = target;   // too close to stop: clear the junction
            else speed = Mathf.Min(speed, StopSpeed(distance - 2f));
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
        Vector3 origin = transform.position + Vector3.up * 1.0f + transform.forward * 3.0f;
        float look = Mathf.Max(minGap, car.SpeedKmh / 3.6f * headwaySeconds) + 15f;
        if (!Physics.SphereCast(origin, 0.7f, transform.forward, out var hit, look)) return float.MaxValue;
        if (hit.rigidbody == car.Body) return float.MaxValue;
        return StopSpeed(hit.distance - minGap);
    }

    float TurnAhead()
    {
        if (!target || target.next.Count == 0) return 0f;
        var after = target.next[0];
        if (!after) return 0f;
        Vector3 a = target.transform.position - transform.position;
        Vector3 b = after.transform.position - target.transform.position;
        a.y = b.y = 0f;
        return Vector3.SignedAngle(a, b, Vector3.up);
    }
}

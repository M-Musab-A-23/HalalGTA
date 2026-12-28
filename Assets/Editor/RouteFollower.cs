using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives a car along a path of lane nodes like a careful driver: keeps to the speed limit and slows
/// for bends, stops at red and amber signals (unless too close to stop), queues behind whatever is in
/// front, and comes to a stop at the end of the path. Used by the delivery drive tests (stepped and live).
/// </summary>
internal class RouteFollower
{
    readonly CarController car;
    readonly List<LaneNode> path;
    int index;
    float stuck, reverse;

    public float cruiseKmh = 42f;
    /// <summary>Drives as for a patient: slower through bends, softer and earlier braking, a longer gap.</summary>
    public bool gentle;
    public bool Arrived { get; private set; }
    public bool Queued { get; private set; }
    public bool HeldBySignal { get; private set; }
    public int Reversals { get; private set; }
    public int Index => index;
    public List<LaneNode> Path => path;
    public float Left => Remaining();

    public RouteFollower(CarController car, List<LaneNode> path)
    {
        this.car = car;
        this.path = path;
        index = 0;
        Advance();
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    void Advance()
    {
        Vector3 at = car.transform.position;
        while (index < path.Count - 1)
        {
            Vector3 n = path[index].transform.position, next = path[index + 1].transform.position;
            bool passed = Vector3.Dot(Flat(at - n), Flat(next - n)) > 0f;
            if (Flat(at - n).magnitude < 4f || passed) index++;
            else break;
        }
    }

    float Remaining()
    {
        if (path.Count == 0) return 0f;
        float d = Flat(path[index].transform.position - car.transform.position).magnitude;
        for (int i = index + 1; i < path.Count; i++) d += Flat(path[i].transform.position - path[i - 1].transform.position).magnitude;
        return d;
    }

    /// <summary>A point the given distance ahead along the path from the car.</summary>
    Vector3 Ahead(float metres)
    {
        Vector3 from = car.transform.position;
        for (int i = index; i < path.Count; i++)
        {
            Vector3 p = path[i].transform.position;
            float seg = Flat(p - from).magnitude;
            if (seg >= metres) return from + (p - from).normalized * metres;
            metres -= seg;
            from = p;
        }
        return path[^1].transform.position;
    }

    /// <summary>Sets the car's controls for this step.</summary>
    public void Drive(float dt)
    {
        if (Arrived) { car.throttle = 0f; car.brake = 1f; car.steer = 0f; return; }
        Advance();
        float v = car.SpeedKmh / 3.6f;
        Vector3 target = Ahead(4.5f + v * 0.45f);
        Vector3 local = car.transform.InverseTransformDirection(Flat(target - car.transform.position).normalized);
        float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;

        // how fast: limit, bends ahead, signals, the end of the path, whatever is in front
        float want = Mathf.Min(cruiseKmh, path[index].speedLimitKmh);
        float dist = Flat(path[index].transform.position - car.transform.position).magnitude;
        HeldBySignal = false;
        // Advance() moves on within 4 m of a node, but the car waits 2.5 m short of a stop line: keep
        // obeying the signal just passed until the car is over its line (it once pulled away on red).
        if (index > 0 && path[index - 1].MustStop)
        {
            Vector3 n0 = path[index - 1].transform.position, n1 = path[index].transform.position;
            float toLine = -Vector3.Dot(Flat(car.transform.position - n0), Flat(n1 - n0).normalized);
            bool tooClose0 = path[index - 1].signal.Current == TrafficLight.Phase.Amber && v * v / (2f * 6f) > toLine - 1.5f;
            if (toLine > 0f && !tooClose0)
            {
                want = Mathf.Min(want, Mathf.Sqrt(2f * (gentle ? 2f : 3.5f) * Mathf.Max(0f, toLine - 2.5f)) * 3.6f);
                HeldBySignal = true;
            }
        }
        for (int i = index; i < path.Count - 1 && dist < 45f && !HeldBySignal; i++)
        {
            Vector3 a = path[i].transform.position, b = path[i + 1].transform.position;
            if (i > 0)
            {
                float bend = Vector3.Angle(Flat(a - path[i - 1].transform.position), Flat(b - a));
                if (bend > 25f) want = Mathf.Min(want, gentle ? Mathf.Lerp(Mathf.Lerp(18f, 10f, Mathf.InverseLerp(25f, 90f, bend)), 34f, dist / 45f) : Mathf.Lerp(16f, 40f, dist / 45f));
            }
            if (path[i].MustStop)
            {
                float stopIn = Mathf.Max(0f, dist - 2.5f);
                bool tooClose = path[i].signal.Current == TrafficLight.Phase.Amber && v * v / (2f * 6f) > stopIn + 1f;
                if (!tooClose) { want = Mathf.Min(want, Mathf.Sqrt(2f * (gentle ? 2f : 3.5f) * stopIn) * 3.6f); HeldBySignal = true; }
                break;
            }
            dist += Flat(b - a).magnitude;
        }
        // gently: slow while the wheel is turned (sideways push grows with speed squared and the steering angle)
        if (gentle) want = Mathf.Min(want, Mathf.Lerp(cruiseKmh, 12f, Mathf.Clamp01(Mathf.Abs(angle) / car.maxSteerAngle)));
        float left = Remaining();
        want = Mathf.Min(want, Mathf.Sqrt(2f * (gentle ? 1.8f : 3f) * Mathf.Max(0f, left - 1.5f)) * 3.6f);
        Vector3 eye = car.transform.position + Vector3.up * 1.1f + car.transform.forward * 2.4f;
        Queued = Physics.SphereCast(eye, 0.9f, car.transform.forward, out var hit, 3.5f + v * (gentle ? 1.5f : 0.9f), ~0, QueryTriggerInteraction.Ignore)
                 && hit.rigidbody && hit.rigidbody != car.Body;
        if (Queued) want = 0f;

        if (left < 2.5f && car.SpeedKmh < 2f) { Arrived = true; car.throttle = 0f; car.brake = 1f; return; }

        // no headway while nothing holds it: back off a little and try again
        stuck = car.SpeedKmh < 1.5f && want > 5f ? stuck + dt : 0f;
        if (stuck > 5f) { stuck = 0f; reverse = 1.6f; Reversals++; }
        if ((reverse -= dt) > 0f)
        {
            car.throttle = -0.6f; car.brake = 0f; car.steer = -Mathf.Sign(angle) * 0.6f;
            return;
        }
        car.steer = Mathf.Clamp(angle / car.maxSteerAngle, -1f, 1f);
        float kmh = car.SpeedKmh;
        car.throttle = kmh < want - 1f ? Mathf.Clamp01((want - kmh) / (gentle ? 20f : 10f) + (gentle ? 0.1f : 0.25f)) : 0f;
        car.brake = kmh > want + 2f ? Mathf.Clamp01((kmh - want) / (gentle ? 30f : 12f) + (gentle ? 0.05f : 0.2f)) : want < 0.5f && kmh < 3f ? 1f : 0f;
        car.handbrake = 0f;
    }
}

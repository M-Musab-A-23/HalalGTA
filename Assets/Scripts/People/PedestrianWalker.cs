using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Walks a segmented person (parts named Hips, Torso, Head, UpperArm_L/R, LowerArm_L/R,
/// Thigh_L/R, Shin_L/R, each pivoted on its joint) along WalkNodes. Movement is kinematic and
/// follows the ground; the joints swing in a walk cycle tied to the distance walked. Before a
/// crossing the person waits until no moving car is near. A kinematic rigidbody lets AI cars see
/// and stop for pedestrians.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class PedestrianWalker : MonoBehaviour
{
    public WalkNode target;
    public float speed = 1.3f;                 // m/s
    [Tooltip("Thigh swing in degrees; smaller for long dresses.")]
    public float legSwing = 24f;
    public float armSwing = 18f;
    [Tooltip("Yaw added so the model's front matches the walking direction.")]
    public float modelYaw;
    public int seed;
    [Tooltip("Cars faster than this within crossingClearance block a crossing.")]
    public float crossingClearance = 14f;

    public bool Waiting { get; private set; }
    public bool OnCrossing { get; private set; }
    public float Walked { get; private set; }

    WalkNode previous;
    System.Random rng;
    PersonRig rig;
    float stride;
    static readonly Collider[] near = new Collider[32];

    void Awake() => Init();

    /// <summary>Finds the joints; runs on Awake, or lazily when stepped from editor tests.</summary>
    public void Init()
    {
        if (rng != null) return;
        rng = new System.Random(seed == 0 ? GetInstanceID() : seed);
        rig = new PersonRig(transform);
        stride = 1.35f * rig.Size;
        var body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
    }

    /// <summary>Puts the walker down at another place, on the way to the given point.</summary>
    public void Place(WalkNode at, WalkNode to)
    {
        if (rng == null) Init();
        Vector3 p = at.transform.position;
        transform.position = p;
        GetComponent<Rigidbody>().position = p;
        previous = at;
        target = to;
        Waiting = false;
        OnCrossing = at.IsCrossing(to);
        Vector3 way = to.transform.position - p;
        way.y = 0f;
        if (way.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(way) * Quaternion.Euler(0f, modelYaw, 0f);
    }

    /// <summary>A person's shadow is eleven pieces: only near the camera is it worth drawing.</summary>
    const float ShadowWithin = 38f;
    Renderer[] parts;
    bool shadows = true;
    float nextShadow;

    void Shadows()
    {
        if (Time.time < nextShadow) return;
        nextShadow = Time.time + 0.5f + (seed & 15) * 0.01f;
        var cam = Camera.main;
        bool on = cam && (cam.transform.position - transform.position).sqrMagnitude < ShadowWithin * ShadowWithin;
        if (on == shadows) return;
        shadows = on;
        parts ??= GetComponentsInChildren<Renderer>(true);
        foreach (var r in parts) if (r) r.shadowCastingMode = on ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void Update() { Step(Time.deltaTime); Shadows(); }

    /// <summary>One movement + animation step; public so editor tests can run it.</summary>
    public void Step(float dt)
    {
        if (rng == null) Init();
        if (!target) { Pose(0f); return; }

        Vector3 pos = transform.position;
        Vector3 to = target.transform.position - pos;
        to.y = 0f;
        if (to.magnitude < (PlayerStandsAt(target.transform.position) ? 1.4f : 0.4f))
        {
            var next = Choose();
            if (next && target.IsCrossing(next) && !CrossingClear(target.transform.position, next.transform.position))
            {
                Waiting = true;                                   // wait at the kerb
                Pose(0f);
                Face(next.transform.position - pos);
                return;
            }
            Waiting = false;
            OnCrossing = next && target.IsCrossing(next);
            previous = target;
            target = next;
            if (!target) return;
            to = target.transform.position - pos;
            to.y = 0f;
        }
        Waiting = false;
        if (VehicleInTheWay(to.normalized, dt)) { Pose(0f); return; }
        float move = Mathf.Min(speed * dt, to.magnitude);
        Vector3 step = RoundThePlayer(to.normalized) * move;
        if (step == Vector3.zero) { Pose(0f); return; }
        Vector3 p = pos + step;
        p.y = Ground(p, pos.y);
        transform.position = p;
        Face(step);
        Walked += move;
        Pose(Walked);
    }

    static bool PlayerStandsAt(Vector3 p)
    {
        var player = PlayerCharacter.Current;
        if (!player || !player.OnFoot) return false;
        Vector3 d = player.transform.position - p;
        return Mathf.Abs(d.y) < 2f && d.x * d.x + d.z * d.z < 1f;
    }

    /// <summary>
    /// Steps aside for the player: bends the way ahead to the free side while passing, backs off when
    /// they come right up, and stands still if a house leaves no room.
    /// </summary>
    Vector3 RoundThePlayer(Vector3 dir)
    {
        var player = PlayerCharacter.Current;
        if (!player || !player.OnFoot) return dir;
        Vector3 rel = player.transform.position - transform.position;
        if (Mathf.Abs(rel.y) > 2f) return dir;
        rel.y = 0f;
        float d = rel.magnitude;
        if (d > 2.6f) return dir;
        Vector3 right = Vector3.Cross(Vector3.up, dir), way = dir;
        float ahead = Vector3.Dot(rel, dir), aside = Vector3.Dot(rel, right);
        const float room = 0.85f;                                         // middle to middle while passing
        if (d < 0.65f) way = d > 0.01f ? -rel / d : right;                // too close: give ground
        else if (ahead > -0.2f && Mathf.Abs(aside) < room)
        {
            float side = aside > 0f ? -1f : 1f;
            if (Mathf.Abs(aside) < 0.1f) side = -1f;                      // dead ahead: pass on the left
            float need = room - Mathf.Abs(aside);
            way = (dir * Mathf.Max(0.15f, ahead - 0.5f) + right * side * (need + 0.25f)).normalized;
        }
        if (way == dir) return dir;
        if (!HouseAt(way)) return way;
        Vector3 other = way - 2f * Vector3.Dot(way, right) * right;       // the other side instead
        return HouseAt(other) || d < 0.95f && Vector3.Dot(other, rel) > 0f ? Vector3.zero : other;
    }

    bool HouseAt(Vector3 way)
    {
        int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up + way * 0.35f, 0.3f, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (near[i].name.EndsWith("_Buildings")) return true;
        return false;
    }

    float vehicleCheck, vehicleWait;
    bool vehicleAhead;

    /// <summary>
    /// A vehicle the player drives or left on the footway: wait for it, and turn round if it stays. (AI
    /// cars keep off the footways and stop for people on crossings.)
    /// </summary>
    bool VehicleInTheWay(Vector3 dir, float dt)
    {
        if ((vehicleCheck -= dt) <= 0f)
        {
            vehicleCheck = 0.2f;
            vehicleAhead = false;
            int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.9f + dir * 0.9f, 0.4f, near, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n && !vehicleAhead; i++)
            {
                var body = near[i].attachedRigidbody;
                vehicleAhead = body && !body.isKinematic && !body.GetComponent<TrafficAgent>();
            }
        }
        if (!vehicleAhead) { vehicleWait = 0f; return false; }
        vehicleWait += dt;
        if (vehicleWait > 2.5f && previous) { (previous, target) = (target, previous); vehicleWait = 0f; vehicleCheck = 0f; }
        return true;
    }

    WalkNode Choose()
    {
        var options = new List<WalkNode>();
        foreach (var n in target.links) if (n && n != previous) options.Add(n);
        if (options.Count == 0) return previous;                 // dead end: turn round
        return options[rng.Next(options.Count)];
    }

    /// <summary>
    /// Gap acceptance by time, as people actually judge it: a moving car close to the crossing, or
    /// one heading towards it that would arrive before the person is across (+2 s margin), blocks
    /// it. (Judging by distance alone let a car round the corner reach a person mid-crossing.)
    /// </summary>
    bool CrossingClear(Vector3 a, Vector3 b)
    {
        Vector3 mid = (a + b) * 0.5f;
        float crossTime = Vector3.Distance(a, b) / Mathf.Max(0.5f, speed) + 2f;
        float r = Mathf.Max(crossingClearance + Vector3.Distance(a, b) * 0.5f, 60f);
        int n = Physics.OverlapSphereNonAlloc(mid, r, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var body = near[i].attachedRigidbody;
            if (!body || body.isKinematic) continue;
            Vector3 v = body.linearVelocity;
            v.y = 0f;
            if (v.magnitude < 1f) continue;
            Vector3 to = mid - body.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < crossingClearance + Vector3.Distance(a, b) * 0.5f) return false;   // close and moving
            float closing = Vector3.Dot(v, to / Mathf.Max(dist, 0.01f));
            if (closing > 0.5f && dist / closing < crossTime) return false;               // arrives too soon
        }
        return true;
    }

    static float Ground(Vector3 p, float fallback)
    {
        float best = float.NaN;
        foreach (var hit in Physics.RaycastAll(p + Vector3.up * 3f, Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
        {
            string n = hit.collider.name;
            if ((n.EndsWith("_Ground") || n.EndsWith("_Roads") || n.EndsWith("_Paths") || n.EndsWith("_Green"))
                && (float.IsNaN(best) || hit.point.y > best)) best = hit.point.y;
        }
        return float.IsNaN(best) ? fallback : best;
    }

    void Face(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) return;
        var want = Quaternion.LookRotation(dir) * Quaternion.Euler(0f, modelYaw, 0f);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, want, 360f * Time.deltaTime + 5f);
    }

    /// <summary>Walk cycle: one full cycle per two strides of distance.</summary>
    void Pose(float walked)
    {
        float amp = walked > 0f ? 1f : 0f;
        rig.Pose(walked / stride * Mathf.PI, legSwing * amp, legSwing * 1.1f * amp, armSwing * amp, 10f * amp, 0f, 0.02f * amp);
    }
}

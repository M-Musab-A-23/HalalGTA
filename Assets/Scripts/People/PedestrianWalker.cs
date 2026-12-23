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
    Transform thighL, thighR, shinL, shinR, armL, armR, foreL, foreR, hips;
    Vector3 hipsRest;
    float stride;
    static readonly Collider[] near = new Collider[32];

    void Awake() => Init();

    /// <summary>Finds the joints; runs on Awake, or lazily when stepped from editor tests.</summary>
    public void Init()
    {
        if (rng != null) return;
        rng = new System.Random(seed == 0 ? GetInstanceID() : seed);
        var all = GetComponentsInChildren<Transform>(true);
        Transform Find(string n) => System.Array.Find(all, t => t.name == n || t.name.StartsWith(n + "."));
        hips = Find("Hips"); thighL = Find("Thigh_L"); thighR = Find("Thigh_R"); shinL = Find("Shin_L"); shinR = Find("Shin_R");
        armL = Find("UpperArm_L"); armR = Find("UpperArm_R"); foreL = Find("LowerArm_L"); foreR = Find("LowerArm_R");
        if (hips) hipsRest = hips.localPosition;
        stride = 1.35f * (hips ? Mathf.Max(0.6f, hips.position.y - transform.position.y) / 0.92f : 1f);
        var body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
    }

    void Update() => Step(Time.deltaTime);

    /// <summary>One movement + animation step; public so editor tests can run it.</summary>
    public void Step(float dt)
    {
        if (rng == null) Init();
        if (!target) { Pose(0f); return; }

        Vector3 pos = transform.position;
        Vector3 to = target.transform.position - pos;
        to.y = 0f;
        if (to.magnitude < 0.4f)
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
        float move = Mathf.Min(speed * dt, to.magnitude);
        Vector3 step = to.normalized * move;
        Vector3 p = pos + step;
        p.y = Ground(p, pos.y);
        transform.position = p;
        Face(step);
        Walked += move;
        Pose(Walked);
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
        float ph = walked / stride * Mathf.PI;
        float s = Mathf.Sin(ph), amp = walked > 0f ? 1f : 0f;
        Swing(thighL, legSwing * s * amp);
        Swing(thighR, -legSwing * s * amp);
        Swing(shinL, Mathf.Max(0f, -Mathf.Cos(ph)) * legSwing * 1.1f * amp);
        Swing(shinR, Mathf.Max(0f, Mathf.Cos(ph)) * legSwing * 1.1f * amp);
        Swing(armL, -armSwing * s * amp);
        Swing(armR, armSwing * s * amp);
        Swing(foreL, -10f * amp);
        Swing(foreR, -10f * amp);
        if (hips) hips.localPosition = hipsRest + Vector3.up * (0.02f * Mathf.Abs(Mathf.Cos(ph)) * amp);
    }

    static void Swing(Transform t, float deg)
    {
        if (t) t.localRotation = Quaternion.Euler(deg, 0f, 0f);
    }
}

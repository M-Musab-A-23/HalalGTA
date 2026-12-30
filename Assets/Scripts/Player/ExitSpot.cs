using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Finds a safe place to stand when getting out of a vehicle: on open ground at the vehicle's own
/// level, with nothing in the way, no drop beside it (the 7th Avenue cutting, a bridge edge) and no
/// traffic about to pass. Places off the tarmac come first. No safe place: the player stays in.
/// </summary>
public static class ExitSpot
{
    const float Radius = 0.28f, Height = 1.75f, Step = 0.6f;
    static readonly Collider[] near = new Collider[64];
    static readonly RaycastHit[] hits = new RaycastHit[32];

    public static bool Find(CarController car, out Vector3 feet)
    {
        Physics.SyncTransforms();
        foreach (bool offRoadOnly in new[] { true, false })
            foreach (var spot in Candidates(car))
                if (Safe(car, spot, out feet, out bool onRoad) && (!offRoadOnly || !onRoad)) return true;
        feet = default;
        return false;
    }

    /// <summary>Beside the doors first (driver on the right; the bus has its doors on the left), then behind and in front.</summary>
    static IEnumerable<Vector3> Candidates(CarController car)
    {
        var box = car.GetComponent<BoxCollider>();
        if (box && Overturned(car))
        {
            // On its side or roof there is no door side: anywhere round it, measured from how it lies now.
            Bounds b = box.bounds;
            Transform t = car.transform;
            Vector3 f = t.forward;
            f.y = 0f;
            f = f.sqrMagnitude > 0.01f ? f.normalized : Vector3.forward;
            Vector3 s = Vector3.Cross(Vector3.up, f), size = box.size * 0.5f;
            // its outline on the ground: half length along f, half width along s
            float Half(Vector3 d) => Mathf.Abs(Vector3.Dot(t.right, d)) * size.x + Mathf.Abs(Vector3.Dot(t.up, d)) * size.y + Mathf.Abs(Vector3.Dot(t.forward, d)) * size.z;
            float hf = Half(f), hs = Half(s);
            for (int ring = 0; ring < 2; ring++)
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8f, m = Radius + 0.3f + ring * 0.5f;
                    float x = Mathf.Clamp(Mathf.Cos(a) * 1.5f, -1f, 1f), z = Mathf.Clamp(Mathf.Sin(a) * 1.5f, -1f, 1f);
                    Vector3 q = b.center + s * (x * (hs + m)) + f * (z * (hf + m));
                    yield return new Vector3(q.x, b.min.y, q.z);
                }
            yield break;
        }
        Vector3 c = box ? box.center : Vector3.up, half = box ? box.size * 0.5f : new Vector3(0.8f, 0.7f, 2f);
        float side = half.x + Radius + 0.2f, end = half.z + Radius + 0.25f;
        float first = half.z > 4f ? -1f : 1f;
        float[] along = { 0.1f, 0.35f, -0.15f, 0.6f, -0.4f, -0.7f, 0.85f };
        foreach (float s in new[] { first, -first })
            foreach (float a in along)
                yield return car.transform.TransformPoint(new Vector3(c.x + s * side, 0f, c.z + a * half.z));
        foreach (float s in new[] { -1f, 1f })
            foreach (float x in new[] { 0f, 0.5f, -0.5f })
                yield return car.transform.TransformPoint(new Vector3(c.x + x * half.x, 0f, c.z + s * end));
    }

    /// <summary>Lying on its side or roof, or leaning too far to drive off.</summary>
    public static bool Overturned(CarController car) => car.transform.up.y < 0.6f;

    /// <summary>
    /// Hung up: at rest at a steep angle with half its wheels or more in the air, as when it has slid down
    /// the side of the 7th Avenue cutting nose first. It cannot drive out of that by itself.
    /// </summary>
    public static bool HungUp(CarController car)
    {
        if (car.transform.up.y > 0.95f || car.SpeedKmh > 2f) return false;
        int wheels = 0, down = 0;
        void Count(WheelCollider w) { if (!w) return; wheels++; if (w.isGrounded) down++; }
        Count(car.front.left); Count(car.front.right); Count(car.rear.left); Count(car.rear.right);
        return wheels > 0 && down * 2 <= wheels;
    }

    /// <summary>It needs setting back on its wheels.</summary>
    public static bool Helpless(CarController car) => Overturned(car) || HungUp(car);

    /// <summary>Height of the ground the vehicle stands or lies on.</summary>
    static float Level(CarController car)
    {
        if (!Overturned(car)) return car.transform.position.y;
        var box = car.GetComponent<BoxCollider>();
        return box ? box.bounds.min.y : car.transform.position.y;
    }

    public static bool IsGround(Collider c)
    {
        string n = c.name;
        return n.EndsWith("_Ground") || n.EndsWith("_Roads") || n.EndsWith("_Paths") || n.EndsWith("_Green");
    }

    /// <summary>The first thing under a point just above the vehicle's floor; false if that is not walkable ground.</summary>
    static bool GroundAt(CarController car, Vector3 p, out RaycastHit ground)
    {
        ground = default;
        float top = Level(car) + 1.2f, best = float.MaxValue;
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, top, p.z), Vector3.down, hits, 3f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].rigidbody != car.Body && !(hits[i].collider is CharacterController) && hits[i].distance < best) { best = hits[i].distance; ground = hits[i]; }
        return best < float.MaxValue && IsGround(ground.collider);
    }

    static bool Safe(CarController car, Vector3 spot, out Vector3 feet, out bool onRoad)
    {
        feet = default;
        onRoad = false;
        if (!GroundAt(car, spot, out var g) || g.normal.y < 0.8f) return false;
        if (Mathf.Abs(g.point.y - Level(car)) > Step) return false;
        feet = g.point;
        onRoad = g.collider.name.EndsWith("_Roads");

        // no edge within a step: the ground goes on at the same level all round
        for (int k = 0; k < 8; k++)
        {
            Vector3 q = feet + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * 0.9f;
            if (Physics.Linecast(feet + Vector3.up * 0.9f, q + Vector3.up * 0.9f, out var block, ~0, QueryTriggerInteraction.Ignore) && block.rigidbody == null) continue;   // a wall there, not an edge
            float top = feet.y + 0.9f, low = float.NaN;
            int m = Physics.RaycastNonAlloc(new Vector3(q.x, top, q.z), Vector3.down, hits, 4f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < m; i++)
                if (!hits[i].rigidbody && !(hits[i].collider is CharacterController) && (float.IsNaN(low) || hits[i].point.y > low)) low = hits[i].point.y;
            if (float.IsNaN(low) || feet.y - low > Step) return false;
        }

        // room to stand
        int c = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * (Radius + 0.12f), feet + Vector3.up * (Height - Radius), Radius + 0.06f, near, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < c; i++)
            if (!(near[i] is CharacterController) && !IsGround(near[i])) return false;

        // nothing between the seat and that place (a thin wall, a parapet, the next car), seen from either side
        Vector3 chest = feet + Vector3.up, seat = car.transform.InverseTransformPoint(chest);
        var box = car.GetComponent<BoxCollider>();
        seat.x = box ? box.center.x : 0f;
        if (box) seat.z = Mathf.Clamp(seat.z, box.center.z - box.size.z * 0.4f, box.center.z + box.size.z * 0.4f);
        Vector3 inside = box && Overturned(car) ? new Vector3(box.bounds.center.x, Mathf.Min(chest.y, box.bounds.max.y - 0.1f), box.bounds.center.z) : car.transform.TransformPoint(seat);
        if (Blocked(car, inside, chest) || Blocked(car, chest, inside)) return false;
        return !TrafficComing(car, feet);
    }

    static bool Blocked(CarController car, Vector3 a, Vector3 b)
    {
        int n = Physics.RaycastNonAlloc(a, (b - a).normalized, hits, (b - a).magnitude, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].rigidbody != car.Body && !(hits[i].collider is CharacterController)) return true;
        return false;
    }

    /// <summary>True if a moving vehicle will pass within a metre of its body of this place in the next 5 seconds.</summary>
    public static bool TrafficComing(CarController own, Vector3 feet)
    {
        int n = Physics.OverlapSphereNonAlloc(feet, 110f, wide, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var body = wide[i].attachedRigidbody;
            if (!body || body.isKinematic || (own && body == own.Body) || !(wide[i] is BoxCollider box)) continue;
            Vector3 v = body.linearVelocity;
            v.y = 0f;
            if (v.magnitude < 1f || Mathf.Abs(body.position.y - feet.y) > 3f) continue;
            float half = box.size.x * 0.5f + Radius + 1f, nose = box.size.z * 0.5f, reach = v.magnitude * 5f + nose + 1f;
            var agent = body.GetComponent<TrafficAgent>();
            Vector3 at = body.position, dir = v.normalized;
            LaneNode next = agent ? agent.target : null;
            at -= dir * (nose + 0.5f);
            reach += nose + 0.5f;
            for (int guard = 0; reach > 0f && guard < 24; guard++)
            {
                Vector3 to = next ? next.transform.position : at + dir * reach;
                Vector3 seg = to - at;
                seg.y = 0f;
                float len = Mathf.Min(seg.magnitude, reach);
                Vector3 rel = feet - at, unit = seg.sqrMagnitude > 1e-4f ? seg.normalized : dir;
                rel.y = 0f;
                float along = Mathf.Clamp(Vector3.Dot(rel, unit), 0f, len);
                if ((rel - unit * along).magnitude < half) return true;
                reach -= Mathf.Max(0.1f, len);
                at = to;
                if (!next) break;
                next = next.next.Count > 0 ? next.next[0] : null;
                if (!next) break;
            }
        }
        return false;
    }

    static readonly Collider[] wide = new Collider[512];
}
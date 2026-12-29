using UnityEngine;

/// <summary>Smooth chase camera that follows whichever car is active and stays on the car's side of walls and poles.</summary>
public class CarCameraFollow : MonoBehaviour
{
    public Transform target;
    public float distance = 6.5f;
    public float height = 2.2f;
    public float lookHeight = 1.0f;
    public float followSharpness = 6f;

    Transform sized;
    float extraBack, extraUp;
    /// <summary>How near the camera has to be because of something in the way (m); eases back out when it is clear.</summary>
    float pulled = float.MaxValue;
    [Tooltip("How fast the camera moves back out after something was in the way (m/s).")]
    public float easeOut = 4f;

    const float Ball = 0.3f;
    static readonly RaycastHit[] hits = new RaycastHit[24];

    void LateUpdate() => Step(Time.deltaTime);

    /// <summary>
    /// Follows for one frame; public so editor tests can run it. If a house, bridge or slope comes between
    /// the car and the camera, the camera moves in front of it.
    /// </summary>
    public void Step(float dt)
    {
        if (!target) return;
        if (sized != target)                              // stand further back from a bus than from a car
        {
            sized = target;
            pulled = float.MaxValue;
            var box = target.GetComponent<BoxCollider>();
            extraBack = box ? Mathf.Max(0f, box.size.z * 0.5f - 2.9f) * 2f : 0f;
            extraUp = box ? Mathf.Max(0f, box.size.y - 1.8f) : 0f;
        }
        Vector3 back = -target.forward;
        back.y = 0f;
        if (back.sqrMagnitude < 0.01f) back = Vector3.back;
        Vector3 goal = target.position + back.normalized * (distance + extraBack) + Vector3.up * (height + extraUp);
        transform.position = Vector3.Lerp(transform.position, goal, 1f - Mathf.Exp(-followSharpness * dt));
        Vector3 roof = target.position + Vector3.up * (1.5f + extraUp), line = transform.position - roof;
        // in at once, so that nothing is ever between the camera and the car; out again slowly
        float free = Free(roof, line.normalized, line.magnitude);
        if (free < line.magnitude) pulled = Mathf.Min(free, pulled + easeOut * dt);
        else if (pulled < line.magnitude) pulled += easeOut * dt;
        else pulled = float.MaxValue;
        if (pulled < line.magnitude) transform.position = roof + line.normalized * pulled;
        transform.LookAt(target.position + Vector3.up * (lookHeight + extraUp * 0.5f));
    }

    /// <summary>How far a ball can move from the car before it meets something fixed. Vehicles and people do not count.</summary>
    static float Free(Vector3 from, Vector3 dir, float reach)
    {
        float free = reach;
        int n = Physics.SphereCastNonAlloc(from, Ball, dir, hits, reach, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            if (hits[i].rigidbody || hits[i].collider is CharacterController || CameraBlock.Ignored(hits[i].collider)) continue;
            float d = hits[i].distance;
            if (d <= 0f)                                          // the ball touches it already at the car: measure with a ray
                d = Physics.Raycast(from, dir, out var ray, reach, ~0, QueryTriggerInteraction.Ignore) && !ray.rigidbody ? Mathf.Max(0f, ray.distance - Ball) : reach;
            free = Mathf.Min(free, d);
        }
        return free;
    }
}

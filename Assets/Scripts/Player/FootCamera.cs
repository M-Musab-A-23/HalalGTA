using UnityEngine;

/// <summary>
/// Third-person camera for the player on foot, turned with the mouse. A ball as wide as the camera's
/// near plane is cast from the player's shoulders to the camera, and the camera stops where the ball
/// touches something, so it never sees through a wall, a bridge deck or the ground. It moves in at
/// once and eases out again.
/// </summary>
public class FootCamera : MonoBehaviour
{
    public PlayerCharacter target;
    public float distance = 3.4f, pivotHeight = 1.55f, radius = 0.22f;
    public float mouseSpeed = 2.4f, minPitch = -35f, maxPitch = 65f, easeOut = 3.5f;
    public bool acceptInput = true;
    [Tooltip("Mouse up looks down (settings).")]
    public bool invertY;
    public float yaw, pitch = 12f;

    /// <summary>Distance between camera and shoulders right now.</summary>
    public float Current { get; private set; } = 3.4f;
    public Vector3 Pivot { get; private set; }

    static readonly RaycastHit[] hits = new RaycastHit[24];

    void OnEnable() => Snap();

    /// <summary>Looks the way the player faces, straight away.</summary>
    public void Snap()
    {
        if (!target) return;
        yaw = target.transform.eulerAngles.y;
        pitch = 12f;
        Current = distance;
        Step(0f);
    }

    /// <summary>Like Snap, but if a wall is right behind the player, looks the nearest way round that has room.</summary>
    public void SnapWhereOpen()
    {
        Snap();
        float ahead = yaw, best = -1f, bestYaw = yaw;
        foreach (float turn in new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f })
        {
            float free = Free(Pivot, Quaternion.Euler(pitch, ahead + turn, 0f) * Vector3.back);
            if (free > best + 0.3f) { best = free; bestYaw = ahead + turn; }
            if (free > distance * 0.8f) break;
        }
        yaw = bestYaw;
        Current = distance;
        Step(0f);
    }

    void LateUpdate()
    {
        if (!target) return;
        if (acceptInput && Cursor.lockState == CursorLockMode.Locked)
        {
            yaw += Input.GetAxis("Mouse X") * mouseSpeed;
            pitch -= Input.GetAxis("Mouse Y") * mouseSpeed * (invertY ? -1f : 1f);
        }
        Step(Time.deltaTime);
    }

    /// <summary>Places the camera; public so editor tests can run it.</summary>
    public void Step(float dt)
    {
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
        Pivot = target.transform.position + Vector3.up * pivotHeight;
        var look = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 back = look * Vector3.back;
        float free = Free(Pivot, back);
        Current = free < Current ? free : Mathf.MoveTowards(Current, free, easeOut * dt);
        transform.SetPositionAndRotation(Pivot + back * Current, look);
        if (target.OnFoot) target.ShowModel(Current > 0.7f);          // too close: do not look through the head
    }

    float Free(Vector3 from, Vector3 dir)
    {
        float free = distance;
        int n = Physics.SphereCastNonAlloc(from, radius, dir, hits, distance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c.transform.IsChildOf(target.transform)) continue;
            if (c.attachedRigidbody && c.attachedRigidbody.isKinematic) continue;      // passers-by
            if (hits[i].distance <= 0f)                                                // already touching at the shoulders
            {
                if (Physics.Raycast(from, dir, out var ray, distance, ~0, QueryTriggerInteraction.Ignore) && ray.collider == c)
                    free = Mathf.Min(free, Mathf.Max(0f, ray.distance - radius));
                continue;
            }
            free = Mathf.Min(free, hits[i].distance);
        }
        return free;
    }
}
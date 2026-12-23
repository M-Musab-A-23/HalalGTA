using UnityEngine;

/// <summary>Smooth chase camera that follows whichever car is active.</summary>
public class CarCameraFollow : MonoBehaviour
{
    public Transform target;
    public float distance = 6.5f;
    public float height = 2.2f;
    public float lookHeight = 1.0f;
    public float followSharpness = 6f;

    Transform sized;
    float extraBack, extraUp;

    void LateUpdate()
    {
        if (!target) return;
        if (sized != target)                              // stand further back from a bus than from a car
        {
            sized = target;
            var box = target.GetComponent<BoxCollider>();
            extraBack = box ? Mathf.Max(0f, box.size.z * 0.5f - 2.9f) * 2f : 0f;
            extraUp = box ? Mathf.Max(0f, box.size.y - 1.8f) : 0f;
        }
        Vector3 back = -target.forward;
        back.y = 0f;
        if (back.sqrMagnitude < 0.01f) back = Vector3.back;
        Vector3 goal = target.position + back.normalized * (distance + extraBack) + Vector3.up * (height + extraUp);
        transform.position = Vector3.Lerp(transform.position, goal, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        transform.LookAt(target.position + Vector3.up * (lookHeight + extraUp * 0.5f));
    }
}

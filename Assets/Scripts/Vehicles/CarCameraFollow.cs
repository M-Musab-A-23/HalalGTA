using UnityEngine;

/// <summary>Smooth chase camera that follows whichever car is active.</summary>
public class CarCameraFollow : MonoBehaviour
{
    public Transform target;
    public float distance = 6.5f;
    public float height = 2.2f;
    public float lookHeight = 1.0f;
    public float followSharpness = 6f;

    void LateUpdate()
    {
        if (!target) return;
        Vector3 back = -target.forward;
        back.y = 0f;
        if (back.sqrMagnitude < 0.01f) back = Vector3.back;
        Vector3 goal = target.position + back.normalized * distance + Vector3.up * height;
        transform.position = Vector3.Lerp(transform.position, goal, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        transform.LookAt(target.position + Vector3.up * lookHeight);
    }
}

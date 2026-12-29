using UnityEngine;

/// <summary>
/// Something thin that cars and people pass through (the poles of the traffic lights) but that the cameras must
/// not: a trigger that only the camera scripts take notice of.
/// </summary>
public class CameraBlock : MonoBehaviour
{
    public static void Add(Transform parent, Vector3 middle, float height, float radius)
    {
        var go = new GameObject("Camera block");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = middle;
        var c = go.AddComponent<CapsuleCollider>();
        c.height = height;
        c.radius = radius;
        c.isTrigger = true;
        go.AddComponent<CameraBlock>();
    }

    /// <summary>The cameras' casts see triggers; of those, only these count.</summary>
    public static bool Ignored(Collider c) => c.isTrigger && !c.TryGetComponent<CameraBlock>(out _);
}

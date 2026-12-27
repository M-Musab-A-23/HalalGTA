using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// One realtime reflection probe that follows the camera, so glossy surfaces (car paint, chrome, window
/// glass, wet-looking glazing) reflect the street around them, not only the sky. It renders again (a face
/// a frame) after the camera has moved 100 m or every 8 s, at low resolution and a short range.
/// Off at the lowest quality levels.
/// </summary>
public class CameraReflections : MonoBehaviour
{
    public int resolution = 128;
    public float range = 220f, every = 8f, moveBy = 100f;
    ReflectionProbe probe;
    float next;
    int rendering = -1;
    Vector3 renderedAt = new(float.NaN, 0f, 0f);

    void Start()
    {
        probe = gameObject.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.resolution = resolution;
        probe.size = new Vector3(4000f, 1000f, 4000f);      // covers everything: every renderer uses it
        probe.farClipPlane = range;
        probe.nearClipPlane = 0.5f;
        probe.hdr = true;
        probe.shadowDistance = 0f;
        probe.importance = 1;
        probe.clearFlags = ReflectionProbeClearFlags.Skybox;
    }

    void LateUpdate()
    {
        bool on = QualitySettings.GetQualityLevel() >= 2;
        if (probe.enabled != on) probe.enabled = on;
        var cam = Camera.main;
        if (!on || !cam) return;
        if (rendering >= 0 && !probe.IsFinishedRendering(rendering)) return;
        // the street around changes slowly: render again after moving on, or now and then
        Vector3 at = cam.transform.position;
        bool moved = float.IsNaN(renderedAt.x) || (at - renderedAt).sqrMagnitude > moveBy * moveBy;
        if (!moved && Time.unscaledTime < next) return;
        next = Time.unscaledTime + every;
        renderedAt = at;
        transform.position = at + Vector3.up * 1.5f;
        rendering = probe.RenderProbe();
    }
}

using System.Linq;
using UnityEngine;

/// <summary>
/// A person at the wheel of a car: always in AI traffic, and in the player's car while the player drives
/// (in the player's own look). Vehicles that carry their own rider (bike, rickshaw, bus) are left alone.
/// The figure is a people model posed sitting, its hips placed behind the steering wheel (right-hand
/// drive). The joint turn direction is measured once, so the pose does not depend on the model's axes.
/// </summary>
public class SeatedDriver : MonoBehaviour
{
    public static GameObject[] Models = System.Array.Empty<GameObject>();
    public static string PlayerFigure = "Man_SkyBlue";

    CarController car;
    TrafficAgent ai;
    GameObject figure;
    bool forPlayer;

    void Start()
    {
        car = GetComponent<CarController>();
        ai = GetComponent<TrafficAgent>();
        // bike, rickshaw and bus carry their own rider (materials "Rider ..."); AI ones have no VehicleAccess
        bool rider = GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterials.Any(m => m && m.name.StartsWith("Rider ")));
        if (!car || rider) { enabled = false; return; }
    }

    void LateUpdate()
    {
        bool aiDriving = ai && ai.enabled;
        bool playerDriving = car.playerControlled;
        bool want = aiDriving || playerDriving;
        if (want && (!figure || forPlayer != playerDriving)) Make(playerDriving);
        if (figure && figure.activeSelf != want) figure.SetActive(want);
    }

    /// <summary>Test hook: seats a driver now (edit mode).</summary>
    public void MakeForTest(bool player) { car = GetComponent<CarController>(); Make(player); }

    void Make(bool player)
    {
        if (figure) { if (Application.isPlaying) Destroy(figure); else DestroyImmediate(figure); }
        forPlayer = player;
        var models = Models.Where(m => m).ToArray();
        if (models.Length == 0) { enabled = false; return; }
        // the seat, from the car itself: right-hand drive, behind the front axle, under the roof
        var all = GetComponentsInChildren<Transform>(true);
        var front = all.Where(t => t.name == "Wheel_FL" || t.name == "Wheel_FR").ToList();
        var rear = all.Where(t => t.name == "Wheel_RL" || t.name == "Wheel_RR").ToList();
        var body = GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.EndsWith("_Body_LOD0"));
        if (front.Count == 0 || rear.Count == 0 || !body) { enabled = false; return; }
        float zf = front.Average(t => transform.InverseTransformPoint(t.position).z);
        float zr = rear.Average(t => transform.InverseTransformPoint(t.position).z);
        float wheelY = front.Average(t => transform.InverseTransformPoint(t.position).y);
        var b = body.bounds;
        float roof = transform.InverseTransformPoint(b.center + Vector3.up * b.extents.y).y;
        float width = b.size.x;
        bool cabOver = car.displayName.Contains("Dhoke");                // the carry van: driver over the front wheels
        float wb = zf - zr;
        // seat cushion about a third of a metre above the axles (higher in a cab-over van), never so high the head is in the roof
        Vector3 seat = new(Mathf.Min(0.38f, width * 0.22f), Mathf.Max(wheelY + (cabOver ? 0.45f : 0.32f), roof - 1.0f), zf - (cabOver ? 0.08f : 0.6f) * wb);
        var model = player ? models.FirstOrDefault(m => m.name == PlayerFigure) ?? models[0]
                           : models.Where(m => !m.name.StartsWith("School")).ElementAt(Mathf.Abs(GetInstanceID()) % models.Count(m => !m.name.StartsWith("School")));
        // the model root keeps its FBX axis conversion: turn a wrapper instead (as the pedestrians do)
        figure = new GameObject("Driver");
        figure.transform.SetParent(transform, false);
        var visual = Instantiate(model, figure.transform);
        visual.name = model.name;
        visual.transform.localPosition = Vector3.zero;
        figure.transform.localRotation = Quaternion.Euler(0f, SliceFootways.ModelYaw(figure), 0f);
        foreach (var r in figure.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Sit(visual.transform, transform.forward);
        var hips = figure.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Hips" || t.name.StartsWith("Hips."));
        var head = figure.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Head" || t.name.StartsWith("Head."));
        if (!hips) return;
        // smaller if the head (about 0.3 m above the neck joint) would not clear the roof
        if (head)
        {
            float sitting = head.position.y - hips.position.y + 0.3f;
            float room = roof - seat.y - 0.03f;
            if (sitting > room && sitting > 0.1f) figure.transform.localScale = Vector3.one * Mathf.Max(0.7f, room / sitting);
        }
        figure.transform.localPosition += seat - transform.InverseTransformPoint(hips.position);
        float floor = transform.TransformPoint(new Vector3(0f, wheelY + 0.08f, 0f)).y;
        foreach (var r in figure.GetComponentsInChildren<Renderer>(true))
            if (r.transform.name.StartsWith("Shin_") && r.bounds.min.y < floor) r.enabled = false;
    }

    static void Sit(Transform root, Vector3 forward)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        Transform F(string n) => all.FirstOrDefault(t => t.name == n || t.name.StartsWith(n + "."));
        var thigh = F("Thigh_L");
        var shin = F("Shin_L");
        if (!thigh || !shin) return;
        // which way does a positive turn swing the leg? (forward = the car's forward)
        thigh.localRotation = Quaternion.Euler(60f, 0f, 0f);
        float fwd = Vector3.Dot(shin.position - thigh.position, forward);
        thigh.localRotation = Quaternion.identity;
        float s = fwd > 0f ? 1f : -1f;
        foreach (var side in new[] { "L", "R" })
        {
            Set(F("Thigh_" + side), s * 82f);
            Set(F("Shin_" + side), -s * 25f);          // legs stretched forward to the pedals, feet above the floor
            Set(F("UpperArm_" + side), s * 48f);
            Set(F("LowerArm_" + side), s * 38f);
        }
    }

    static void Set(Transform t, float deg) { if (t) t.localRotation = Quaternion.Euler(deg, 0f, 0f); }
}

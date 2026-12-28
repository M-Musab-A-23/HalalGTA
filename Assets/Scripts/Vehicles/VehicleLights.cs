using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives a car's lamps from its CarController: headlights (L), brake and reverse
/// lights, left/right indicators (Q/E) and hazards (X). Lamp glass is lit by
/// raising the emission of the LED and lens materials baked into the model, and
/// two spot lights are placed at the front corners for real light on the road.
/// </summary>
[RequireComponent(typeof(CarController))]
public class VehicleLights : MonoBehaviour
{
    public enum Indicator { Off, Left, Right, Hazard }

    public bool headlights;
    public Indicator indicator;
    public float blinkHz = 1.4f;
    public float headlightRange = 45f;

    CarController car;
    readonly List<Material> white = new List<Material>(), red = new List<Material>(), amber = new List<Material>();
    Light[] beams = new Light[0];
    Light[] blinkers = new Light[0];   // 0 front-left, 1 front-right, 2 rear-left, 3 rear-right

    static readonly Color WarmWhite = new Color(1f, 0.95f, 0.86f);
    static readonly Color BrakeRed = new Color(1f, 0.04f, 0.02f);
    static readonly Color Amber = new Color(1f, 0.45f, 0f);

    void Awake()
    {
        car = GetComponent<CarController>();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            foreach (var m in r.materials)
            {
                string n = m.name;
                if (n.StartsWith("LED white") || n.StartsWith("Lamp lens (") || n == "Lamp lens") white.Add(m);
                else if (n.StartsWith("LED red") || n.StartsWith("Lamp lens red")) red.Add(m);
                else if (n.StartsWith("LED amber") || n.StartsWith("Lamp lens amber")) amber.Add(m);
                else continue;
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
        }
        BuildLights();
    }

    void BuildLights()
    {
        var bounds = new Bounds(transform.position, Vector3.zero);
        foreach (var r in GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
        Vector3 local = transform.InverseTransformPoint(bounds.center);
        Vector3 ext = bounds.extents;
        float lampY = local.y - ext.y * 0.15f;
        Light Make(string name, Vector3 pos, LightType type, Color c, float range, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = type;
            l.color = c;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }
        float fz = local.z + ext.z * 0.98f, rz = local.z - ext.z * 0.98f, sx = ext.x * 0.7f;
        beams = new[]
        {
            Make("HeadBeamL", new Vector3(-sx, lampY, fz), LightType.Spot, WarmWhite, headlightRange, 2.2f),
            Make("HeadBeamR", new Vector3(sx, lampY, fz), LightType.Spot, WarmWhite, headlightRange, 2.2f),
        };
        foreach (var b in beams)
        {
            b.spotAngle = 62f;
            b.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
        }
        blinkers = new[]
        {
            Make("BlinkFL", new Vector3(-ext.x * 0.9f, lampY, fz), LightType.Point, Amber, 2.2f, 1.6f),
            Make("BlinkFR", new Vector3(ext.x * 0.9f, lampY, fz), LightType.Point, Amber, 2.2f, 1.6f),
            Make("BlinkRL", new Vector3(-ext.x * 0.9f, lampY, rz), LightType.Point, Amber, 2.2f, 1.6f),
            Make("BlinkRR", new Vector3(ext.x * 0.9f, lampY, rz), LightType.Point, Amber, 2.2f, 1.6f),
        };
    }

    void Update()
    {
        if (car.playerControlled && !GameMenu.IsOpen && !MapHud.FullOpen)
        {
            if (Input.GetKeyDown(KeyCode.L)) headlights = !headlights;
            if (Input.GetKeyDown(KeyCode.Q)) indicator = indicator == Indicator.Left ? Indicator.Off : Indicator.Left;
            if (Input.GetKeyDown(KeyCode.E)) indicator = indicator == Indicator.Right ? Indicator.Off : Indicator.Right;
            if (Input.GetKeyDown(KeyCode.X)) indicator = indicator == Indicator.Hazard ? Indicator.Off : Indicator.Hazard;
        }
        Refresh(Time.time);
    }

    /// <summary>Sets every lamp for the given time; public so tests can check a frame.</summary>
    public void Refresh(float time)
    {
        bool blinkOn = indicator != Indicator.Off && Mathf.Repeat(time * blinkHz, 1f) < 0.5f;
        bool braking = car.IsBraking, reversing = car.IsReversing;
        SetEmission(white, WarmWhite, headlights ? 3.5f : reversing ? 1.5f : 0f);
        SetEmission(red, BrakeRed, braking ? 4f : headlights ? 1.2f : 0f);
        SetEmission(amber, Amber, blinkOn ? 3f : 0f);
        // real light from the beams only for the player's car and cars near the camera (40 cars x 2 spots is too much)
        bool near = car.playerControlled || (Camera.main && (Camera.main.transform.position - transform.position).sqrMagnitude < 70f * 70f);
        foreach (var b in beams) b.enabled = headlights && near;
        bool left = blinkOn && (indicator == Indicator.Left || indicator == Indicator.Hazard);
        bool right = blinkOn && (indicator == Indicator.Right || indicator == Indicator.Hazard);
        for (int i = 0; i < blinkers.Length; i++) blinkers[i].enabled = i % 2 == 0 ? left : right;
    }

    static void SetEmission(List<Material> mats, Color c, float intensity)
    {
        foreach (var m in mats) m.SetColor("_EmissionColor", c * intensity);
    }
}

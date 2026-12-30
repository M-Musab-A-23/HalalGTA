using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives a car's lamps from its CarController: headlights (L), brake and reverse
/// lights, left/right indicators (Q/E) and hazards (X). Lamp glass is lit by
/// raising the emission of the LED and lens materials baked into the model (the
/// amber ones by side, with the Side lamp shader), and
/// two spot lights are placed at the front corners for real light on the road.
/// </summary>
[RequireComponent(typeof(CarController))]
public class VehicleLights : MonoBehaviour
{
    public enum Indicator { Off, Left, Right, Hazard }

    public bool headlights;
    public Indicator indicator;
    public float blinkHz = 1.4f;
    public float headlightRange = 55f;
    [Tooltip("Brightness of each headlight, its width and how far down it points (degrees).")]
    public float beamIntensity = 3.4f, beamAngle = 58f, beamDown = 10.5f;

    /// <summary>
    /// Set by DayNight for the cars of the traffic: of these only the few nearest the camera throw light on the
    /// road (Shines), the others just show lit lamps. Forty cars with two beams each would be too much to draw.
    /// </summary>
    [System.NonSerialized] public bool traffic, shines;

    CarController car;
    readonly List<Material> white = new List<Material>(), red = new List<Material>(), amber = new List<Material>();
    static readonly int Side = Shader.PropertyToID("_Side"), Lit = Shader.PropertyToID("_Lit"), Emission = Shader.PropertyToID("_EmissionColor");
    Light[] beams = new Light[0];
    Light[] blinkers = new Light[0];   // 0 front-left, 1 front-right, 2 rear-left, 3 rear-right

    static readonly Color WarmWhite = new Color(1f, 0.95f, 0.86f);
    static readonly Color BrakeRed = new Color(1f, 0.04f, 0.02f);
    static readonly Color Amber = new Color(1f, 0.45f, 0f);

    void Awake() => Init();

    /// <summary>
    /// Finds the lamps and gives this vehicle its own copies of their materials (Awake; editor tests call
    /// it). Everything else keeps the shared materials, so cars of one model still draw together.
    /// </summary>
    public void Init()
    {
        if (car) return;
        car = GetComponent<CarController>();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            var mats = r.sharedMaterials;
            bool any = false;
            for (int i = 0; i < mats.Length; i++)
            {
                string n = mats[i] ? mats[i].name : "";
                var list = n == "LED white" || n == "Lamp lens" ? white
                         : n == "LED red" || n == "Lamp lens red" ? red
                         : n == "LED amber" || n == "Lamp lens amber" ? amber : null;
                if (list == null) continue;
                var m = mats[i] = new Material(mats[i]) { name = n };
                any = true;
                list.Add(m);
                if (list == amber)                         // lit by side of the car: see SideLamp.shader
                {
                    Matrix4x4 toCar = transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                    m.SetVector(Side, toCar.GetRow(0));
                    m.SetColor(Emission, Amber);
                    continue;
                }
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            if (any) r.sharedMaterials = mats;
        }
        BuildLights();
    }

    void OnDestroy()
    {
        foreach (var list in new[] { white, red, amber })
            foreach (var m in list) if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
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
            Make("HeadBeamL", new Vector3(-sx, lampY, fz), LightType.Spot, WarmWhite, headlightRange, beamIntensity),
            Make("HeadBeamR", new Vector3(sx, lampY, fz), LightType.Spot, WarmWhite, headlightRange, beamIntensity),
        };
        foreach (var b in beams)
        {
            b.spotAngle = beamAngle;
            // The street lamps take the few lights that are drawn per pixel. Without this the beams fall back to
            // vertex lighting: a road of long triangles does not show that at all, and it knows no cone, so
            // whole trees and houses beside and behind the car would light up.
            b.renderMode = LightRenderMode.ForcePixel;
            b.transform.localRotation = Quaternion.Euler(beamDown, 0f, 0f);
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
            if (GameKeys.Down(GameKeys.Act.Headlights)) headlights = !headlights;
            if (GameKeys.Down(GameKeys.Act.IndicateLeft)) indicator = indicator == Indicator.Left ? Indicator.Off : Indicator.Left;
            if (GameKeys.Down(GameKeys.Act.IndicateRight)) indicator = indicator == Indicator.Right ? Indicator.Off : Indicator.Right;
            if (GameKeys.Down(GameKeys.Act.Hazard)) indicator = indicator == Indicator.Hazard ? Indicator.Off : Indicator.Hazard;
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
        bool near = car.playerControlled || (traffic ? shines : Camera.main && (Camera.main.transform.position - transform.position).sqrMagnitude < 70f * 70f);
        foreach (var b in beams)
        {
            b.enabled = headlights && near;
            b.intensity = traffic ? beamIntensity * 0.5f : beamIntensity;       // (a car close behind would bleach the player's)
        }
        bool left = blinkOn && (indicator == Indicator.Left || indicator == Indicator.Hazard);
        bool right = blinkOn && (indicator == Indicator.Right || indicator == Indicator.Hazard);
        LeftLit = left; RightLit = right;
        foreach (var m in amber) m.SetVector(Lit, new Vector4(left ? 3f : 0f, right ? 3f : 0f, 0f, 0f));
        for (int i = 0; i < blinkers.Length; i++) blinkers[i].enabled = i % 2 == 0 ? left : right;
    }

    /// <summary>Which indicator lamps are alight at this moment.</summary>
    public bool LeftLit { get; private set; }
    public bool RightLit { get; private set; }

    static void SetEmission(List<Material> mats, Color c, float intensity)
    {
        foreach (var m in mats) m.SetColor(Emission, c * intensity);
    }
}

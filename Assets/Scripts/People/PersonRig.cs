using UnityEngine;

/// <summary>
/// Poses a segmented person (parts named Hips, Torso, Head, UpperArm_L/R, LowerArm_L/R, Thigh_L/R,
/// Shin_L/R, each pivoted on its joint, made by Tools/people/build_people.py). Shared by the
/// pedestrians and the player. Also poses the player in prayer: standing, bowing, prostrating, sitting.
/// </summary>
public class PersonRig
{
    readonly Transform hips, torso, thighL, thighR, shinL, shinR, armL, armR, foreL, foreR;
    readonly Vector3 hipsRest, hipsUp;
    readonly Quaternion torsoRest = Quaternion.identity, hipsTurn = Quaternion.identity;

    /// <summary>Hip height above the feet as a share of a grown man's (0.92 m); scales the stride.</summary>
    public float Size { get; }
    public bool Complete => hips && torso && thighL && thighR && shinL && shinR && armL && armR && foreL && foreR;

    public PersonRig(Transform root)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        Transform Find(string n) => System.Array.Find(all, t => t.name == n || t.name.StartsWith(n + "."));
        hips = Find("Hips"); torso = Find("Torso");
        thighL = Find("Thigh_L"); thighR = Find("Thigh_R"); shinL = Find("Shin_L"); shinR = Find("Shin_R");
        armL = Find("UpperArm_L"); armR = Find("UpperArm_R"); foreL = Find("LowerArm_L"); foreR = Find("LowerArm_R");
        if (hips)
        {
            hipsRest = hips.localPosition;
            hipsTurn = hips.localRotation;
            // One metre up, in the space the hips move in: the imported model root is turned and scaled, so
            // plain Vector3.up there threw the body up to 2 m forward at every step.
            hipsUp = hips.parent ? hips.parent.InverseTransformVector(root.up) : Vector3.up;
        }
        if (torso) torsoRest = torso.localRotation;
        Size = hips ? Mathf.Max(0.6f, hips.position.y - root.position.y) / 0.92f : 1f;
    }

    /// <summary>One moment of the gait. phase: radians, 2 pi = one left and one right step. Angles in degrees.</summary>
    public void Pose(float phase, float leg, float knee, float arm, float elbow, float lean = 0f, float bob = 0.02f)
    {
        float s = Mathf.Sin(phase), c = Mathf.Cos(phase);
        Swing(thighL, leg * s);
        Swing(thighR, -leg * s);
        Swing(shinL, Mathf.Max(0f, -c) * knee);
        Swing(shinR, Mathf.Max(0f, c) * knee);
        Swing(armL, -arm * s);
        Swing(armR, arm * s);
        Swing(foreL, -elbow);
        Swing(foreR, -elbow);
        if (torso) torso.localRotation = torsoRest * Quaternion.Euler(lean, 0f, 0f);
        if (hips) { hips.localPosition = hipsRest + hipsUp * (bob * Mathf.Abs(c)); hips.localRotation = hipsTurn; }
    }

    /// <summary>One posture. Angles in degrees; a limb's end swings forward with a negative angle, the body leans forward with a positive one.</summary>
    struct Posture
    {
        public float hipHeight, hips, torso, thigh, shin, arm, elbow, cross;   // hipHeight: share of the standing height; cross: forearms turned inward
        public static Posture Lerp(Posture a, Posture b, float t) => new()
        {
            hipHeight = Mathf.Lerp(a.hipHeight, b.hipHeight, t), hips = Mathf.Lerp(a.hips, b.hips, t), torso = Mathf.Lerp(a.torso, b.torso, t),
            thigh = Mathf.Lerp(a.thigh, b.thigh, t), shin = Mathf.Lerp(a.shin, b.shin, t), arm = Mathf.Lerp(a.arm, b.arm, t),
            elbow = Mathf.Lerp(a.elbow, b.elbow, t), cross = Mathf.Lerp(a.cross, b.cross, t),
        };
    }

    static readonly Posture Standing = new() { hipHeight = 1f, arm = 12f, elbow = -98f, cross = 62f };
    static readonly Posture Upright = new() { hipHeight = 1f, arm = 0f, elbow = -5f };
    static readonly Posture Bowing = new() { hipHeight = 1f, torso = 78f, arm = -42f, elbow = -4f };
    static readonly Posture Prostrating = new() { hipHeight = 0.53f, hips = 55f, torso = 70f, thigh = -65f, shin = 100f, arm = -163f, elbow = -52f };
    static readonly Posture Sitting = new() { hipHeight = 0.27f, torso = 4f, thigh = -84f, shin = 168f, arm = -10f, elbow = -50f };

    static readonly (float from, Posture pose)[] Prayer =
    {
        (0f, Standing), (0.30f, Bowing), (0.44f, Upright), (0.52f, Prostrating), (0.66f, Sitting), (0.73f, Prostrating), (0.86f, Sitting),
    };

    /// <summary>The figure at one moment of a prayer (0 to 1): standing, bowing, prostrating twice, sitting. Movements are unhurried.</summary>
    public void Pray(float progress)
    {
        int i = Prayer.Length - 1;
        while (i > 0 && Prayer[i].from > progress) i--;
        var p = Prayer[i].pose;
        if (i > 0) p = Posture.Lerp(Prayer[i - 1].pose, p, Mathf.SmoothStep(0f, 1f, (progress - Prayer[i].from) / 0.055f));
        if (hips)
        {
            hips.localPosition = hipsRest - hipsUp * ((1f - p.hipHeight) * 0.92f * Size);
            hips.localRotation = hipsTurn * Quaternion.Euler(p.hips, 0f, 0f);
        }
        if (torso) torso.localRotation = torsoRest * Quaternion.Euler(p.torso, 0f, 0f);
        Swing(thighL, p.thigh); Swing(thighR, p.thigh);
        Swing(shinL, p.shin); Swing(shinR, p.shin);
        Swing(armL, p.arm); Swing(armR, p.arm);
        if (foreL) foreL.localRotation = Quaternion.AngleAxis(-p.cross, Vector3.forward) * Quaternion.Euler(p.elbow, 0f, 0f);
        if (foreR) foreR.localRotation = Quaternion.AngleAxis(p.cross, Vector3.forward) * Quaternion.Euler(p.elbow, 0f, 0f);
    }

    static void Swing(Transform t, float deg)
    {
        if (t) t.localRotation = Quaternion.Euler(deg, 0f, 0f);
    }
}
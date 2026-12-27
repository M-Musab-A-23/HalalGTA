using UnityEngine;

/// <summary>
/// Poses a segmented person (parts named Hips, Torso, Head, UpperArm_L/R, LowerArm_L/R, Thigh_L/R,
/// Shin_L/R, each pivoted on its joint, made by Tools/people/build_people.py). Shared by the
/// pedestrians and the player.
/// </summary>
public class PersonRig
{
    readonly Transform hips, torso, thighL, thighR, shinL, shinR, armL, armR, foreL, foreR;
    readonly Vector3 hipsRest, hipsUp;
    readonly Quaternion torsoRest = Quaternion.identity;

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
        if (hips) hips.localPosition = hipsRest + hipsUp * (bob * Mathf.Abs(c));
    }

    static void Swing(Transform t, float deg)
    {
        if (t) t.localRotation = Quaternion.Euler(deg, 0f, 0f);
    }
}
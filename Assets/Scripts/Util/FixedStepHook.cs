using System;
using UnityEngine;

/// <summary>
/// Calls Step once per physics step. Only the live play tests create one: they steer their scripted
/// driver here, in step with the physics, so an editor stall cannot leave stale throttle on the car.
/// Runs before the cars' own physics step (which uses the controls set here; a car the player drives
/// takes its controls from the keyboard in Update, so they must be set again every step).
/// </summary>
[DefaultExecutionOrder(-1000)]
public class FixedStepHook : MonoBehaviour
{
    public static event Action<float> Step;

    void FixedUpdate() => Step?.Invoke(Time.fixedDeltaTime);
}

using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Who may use this vehicle. The player only ever drives vehicles that are their own, rented or
/// borrowed; a vehicle without this component, or one somebody else is driving, stays shut.
/// Also takes the modelled rider or driver (motorbike, rickshaw, bus) off a parked vehicle.
/// </summary>
[RequireComponent(typeof(CarController))]
public class VehicleAccess : MonoBehaviour
{
    public enum Right { None, Owned, Rented, Borrowed }

    public Right right = Right.None;
    [Tooltip("Material that draws nothing, shown instead of the rider.")]
    public Material invisible;

    readonly List<(Renderer r, Material[] with, Material[] without)> riders = new();

    void Start() => ShowRider(false);

    /// <summary>May the player get in? If not, why is the message to show.</summary>
    public static bool Allowed(CarController car, out string why)
    {
        why = null;
        if (!car) { why = ""; return false; }
        if (car.GetComponent<TrafficAgent>()) { why = $"Someone is driving this {car.displayName}"; return false; }
        var access = car.GetComponent<VehicleAccess>();
        if (!access || access.right == Right.None) { why = $"This {car.displayName} is not yours"; return false; }
        return true;
    }

    /// <summary>The rider's parts carry their own materials ("Rider ..."); swapping those hides the figure.</summary>
    public void ShowRider(bool visible)
    {
        if (riders.Count == 0 && invisible)
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                var with = r.sharedMaterials;
                if (!with.Any(m => m && m.name.StartsWith("Rider "))) continue;
                riders.Add((r, with, with.Select(m => m && m.name.StartsWith("Rider ") ? invisible : m).ToArray()));
            }
        foreach (var (r, with, without) in riders) if (r) r.sharedMaterials = visible ? with : without;
    }

    public bool HasRider => GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterials.Any(m => m && m.name.StartsWith("Rider ")));
}
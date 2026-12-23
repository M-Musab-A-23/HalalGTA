using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One point on a driving lane. Nodes link forward to the next nodes, carry the
/// speed limit for the stretch that starts here, and can be held by a signal.
/// </summary>
public class LaneNode : MonoBehaviour
{
    public List<LaneNode> next = new List<LaneNode>();
    [Tooltip("Speed limit in km/h for the stretch leaving this node.")]
    public float speedLimitKmh = 60f;
    [Tooltip("Signal that controls the stop line at this node, if any.")]
    public TrafficLight signal;
    [Tooltip("On a primary or secondary road with a way on along such roads: buses keep to these.")]
    public bool mainRoad;

    /// <summary>True when a car must stop before passing this node.</summary>
    public bool MustStop => signal && !signal.IsGo;

    /// <summary>Picks a following node, spreading cars across branches.</summary>
    public LaneNode PickNext(System.Random rng, bool mainRoadsOnly = false)
    {
        if (next.Count == 0) return null;
        if (mainRoadsOnly)
        {
            var main = next.FindAll(n => n && n.mainRoad);
            if (main.Count > 0) return main[rng.Next(main.Count)];
        }
        return next[rng.Next(next.Count)];
    }

    void OnDrawGizmos()
    {
        Gizmos.color = signal ? (signal.IsGo ? Color.green : Color.red) : Color.cyan;
        Gizmos.DrawSphere(transform.position, 0.4f);
        Gizmos.color = Color.cyan;
        foreach (var n in next)
            if (n) Gizmos.DrawLine(transform.position, n.transform.position);
    }
}

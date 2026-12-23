using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A point on the footway network. Links are two-way. A link marked as a crossing runs over a
/// road: pedestrians only step onto it when no moving car is close.
/// </summary>
public class WalkNode : MonoBehaviour
{
    public List<WalkNode> links = new List<WalkNode>();
    [Tooltip("Same order as links: true where that link crosses a carriageway.")]
    public List<bool> crossing = new List<bool>();

    public bool IsCrossing(WalkNode other)
    {
        int i = links.IndexOf(other);
        return i >= 0 && i < crossing.Count && crossing[i];
    }

    void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawSphere(transform.position, 0.25f);
        for (int i = 0; i < links.Count; i++)
            if (links[i])
            {
                Gizmos.color = i < crossing.Count && crossing[i] ? Color.magenta : Color.yellow;
                Gizmos.DrawLine(transform.position, links[i].transform.position);
            }
    }
}

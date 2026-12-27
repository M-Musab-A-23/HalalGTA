using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shortest way along the lane graph (lanes run one way, so this is the real driving distance).
/// Used for the length of a delivery route, its time allowance, and by the route drivers in the tests.
/// </summary>
public static class LaneRoute
{
    /// <summary>
    /// The shortest path from any start node to any goal node, start and goal included, or null when
    /// there is none. Length is in metres along the lanes.
    /// </summary>
    public static List<LaneNode> Find(IEnumerable<LaneNode> starts, ICollection<LaneNode> goals, out float length)
    {
        length = float.PositiveInfinity;
        var goal = new HashSet<LaneNode>(goals);
        var dist = new Dictionary<LaneNode, float>();
        var from = new Dictionary<LaneNode, LaneNode>();
        var open = new Heap();
        foreach (var s in starts)
        {
            if (!s || dist.ContainsKey(s)) continue;
            dist[s] = 0f;
            open.Push(s, 0f);
        }
        while (open.Count > 0)
        {
            var (n, d) = open.Pop();
            if (d > dist[n]) continue;
            if (goal.Contains(n))
            {
                length = d;
                var path = new List<LaneNode> { n };
                while (from.TryGetValue(n, out var p)) { path.Add(p); n = p; }
                path.Reverse();
                return path;
            }
            Vector3 at = n.transform.position;
            foreach (var m in n.next)
            {
                if (!m) continue;
                float nd = d + Vector3.Distance(at, m.transform.position);
                if (dist.TryGetValue(m, out var old) && old <= nd) continue;
                dist[m] = nd;
                from[m] = n;
                open.Push(m, nd);
            }
        }
        return null;
    }

    /// <summary>Lane nodes within reach of a kerb point: same level, nothing built in between.</summary>
    public static List<LaneNode> Near(IEnumerable<LaneNode> nodes, Vector3 point, float radius)
    {
        var list = new List<(LaneNode n, float d)>();
        foreach (var n in nodes)
        {
            if (!n || n.next.Count == 0) continue;
            Vector3 p = n.transform.position;
            float d = new Vector2(p.x - point.x, p.z - point.z).magnitude;
            if (d > radius || Mathf.Abs(p.y - point.y) > 2.5f) continue;
            if (Blocked(point + Vector3.up * 1.2f, p + Vector3.up * 1.2f)) continue;
            list.Add((n, d));
        }
        list.Sort((a, b) => a.d.CompareTo(b.d));
        return list.ConvertAll(x => x.n);
    }

    /// <summary>A building, wall or bridge side between two points (ground, roads and vehicles do not count).</summary>
    public static bool Blocked(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        foreach (var h in Physics.RaycastAll(a, d.normalized, d.magnitude, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.rigidbody || h.collider is CharacterController) continue;
            string n = h.collider.name;
            if (n.EndsWith("_Roads") || n.EndsWith("_Ground") || n.EndsWith("_Paths") || n.EndsWith("_Green")) continue;
            return true;
        }
        return false;
    }

    /// <summary>Length of a path of nodes in metres.</summary>
    public static float Length(IList<LaneNode> path)
    {
        float s = 0f;
        for (int i = 1; i < path.Count; i++) s += Vector3.Distance(path[i - 1].transform.position, path[i].transform.position);
        return s;
    }

    /// <summary>Binary min-heap (the runtime has no priority queue of its own).</summary>
    class Heap
    {
        readonly List<(LaneNode n, float d)> items = new();
        public int Count => items.Count;

        public void Push(LaneNode n, float d)
        {
            items.Add((n, d));
            int i = items.Count - 1;
            while (i > 0)
            {
                int up = (i - 1) / 2;
                if (items[up].d <= items[i].d) break;
                (items[up], items[i]) = (items[i], items[up]);
                i = up;
            }
        }

        public (LaneNode, float) Pop()
        {
            var top = items[0];
            int last = items.Count - 1;
            items[0] = items[last];
            items.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, s = i;
                if (l < items.Count && items[l].d < items[s].d) s = l;
                if (r < items.Count && items[r].d < items[s].d) s = r;
                if (s == i) break;
                (items[s], items[i]) = (items[i], items[s]);
                i = s;
            }
            return top;
        }
    }
}

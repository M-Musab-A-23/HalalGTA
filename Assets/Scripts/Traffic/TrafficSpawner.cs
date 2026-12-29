using System.Linq;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Places AI cars on lane nodes at start, spaced apart, choosing models from a
/// weighted list so the common small cars appear most often, as on local roads.
/// </summary>
public class TrafficSpawner : MonoBehaviour
{
    [System.Serializable]
    public class Entry
    {
        public GameObject prefab;
        [Min(0)] public float weight = 1f;
        [Tooltip("Spawned on and kept to main roads (buses).")]
        public bool mainRoadsOnly;
    }

    public List<Entry> models = new List<Entry>();
    [Tooltip("Place one car of every model before filling the rest by weight.")]
    public bool everyModelFirst = true;
    public List<LaneNode> spawnNodes = new List<LaneNode>();
    public int count = 8;
    public float minSpacing = 18f;
    public int seed = 1987;

    [Header("Recycling (open road networks)")]
    [Tooltip("Move cars that reach a dead end (e.g. the edge of the map) or stay stuck back onto a spawn node.")]
    public bool recycle;
    [Tooltip("Seconds a car may want to move but make no progress (stays within 5 m) before it is recycled.")]
    public float stuckSeconds = 20f;
    [Tooltip("Cars are never recycled onto a node this close to it (usually the player).")]
    public Transform avoid;
    public float avoidRadius = 80f;
    [Tooltip("If > 0: cars driving further than this from the origin in x or z have left the map and are recycled.")]
    public float boundsHalfSize;
    /// <summary>Map area, set by SliceNetwork: cars within 25 m of its edge have driven out.</summary>
    [System.NonSerialized] public SliceRoadData area;

    bool Outside(Vector3 p, float margin) => area != null ? area.NearEdge(p, margin)
        : boundsHalfSize > 0f && (Mathf.Abs(p.x) > boundsHalfSize - margin + 25f || Mathf.Abs(p.z) > boundsHalfSize - margin + 25f);

    public readonly List<TrafficAgent> spawned = new List<TrafficAgent>();
    public int RecycledCount { get; private set; }
    public int StuckCount { get; private set; }
    public int DeadEndCount { get; private set; }
    public int LeftMapCount { get; private set; }

    readonly Dictionary<TrafficAgent, (Vector3 anchor, float time)> stuck = new Dictionary<TrafficAgent, (Vector3, float)>();
    System.Random recycleRng;

    void Start() => Spawn();

    void FixedUpdate()
    {
        if (recycle) Recycle(Time.fixedDeltaTime);
    }

    /// <summary>
    /// Moves agents that have no lane left (dead end) or have been stuck for stuckSeconds to a
    /// free spawn node. Public so editor tests can step it.
    /// </summary>
    public void Recycle(float dt)
    {
        recycleRng ??= new System.Random(seed + 7);
        foreach (var agent in spawned)
        {
            if (!agent) continue;
            // Stuck = wanted to move, but stayed within 5 m of the same spot for stuckSeconds.
            // (A car pinned against a wall can jitter above walking pace, so speed alone is not enough.)
            // Waiting at a red light or in a queue wants ~0 km/h and never counts.
            Vector3 pos = agent.transform.position;
            var (anchor, t) = stuck.TryGetValue(agent, out var s) ? s : (pos, 0f);
            if (agent.DesiredSpeedKmh <= 5f || (pos - anchor).sqrMagnitude > 25f) { anchor = pos; t = 0f; }
            else t += dt;
            stuck[agent] = (anchor, t);
            bool leftMap = Outside(pos, 25f);
            if (agent.target && t < stuckSeconds && !leftMap) continue;

            bool wasStuck = agent.target && t >= stuckSeconds && !leftMap;
            var node = FreeNode(agent.mainRoadsOnly);
            if (!node) continue;
            Put(agent, node);
            if (wasStuck) StuckCount++; else if (leftMap) LeftMapCount++; else DeadEndCount++;
            RecycledCount++;
        }
    }

    /// <summary>Moves a car to a lane node, standing, headed along the lane.</summary>
    public void Put(TrafficAgent agent, LaneNode node)
    {
        Vector3 ahead = node.next[0].transform.position - node.transform.position;
        ahead.y = 0f;
        var rot = Quaternion.LookRotation(ahead);
        var dest = node.transform.position + Vector3.up * 0.3f;
        agent.transform.SetPositionAndRotation(dest, rot);
        var car = agent.GetComponent<CarController>();
        if (car)
        {
            car.Body.position = dest;
            car.Body.rotation = rot;
            car.Body.linearVelocity = Vector3.zero;
            car.Body.angularVelocity = Vector3.zero;
        }
        agent.Retarget(agent.mainRoadsOnly ? node.PickNext(recycleRng ??= new System.Random(seed + 7), true) : node.next[0]);
        stuck[agent] = (dest, 0f);
    }

    LaneNode FreeNode(bool mainRoadsOnly)
    {
        for (int i = 0; i < (mainRoadsOnly ? 200 : 30) && spawnNodes.Count > 0; i++)
        {
            var node = spawnNodes[recycleRng.Next(spawnNodes.Count)];
            if (!node || node.next.Count == 0) continue;
            if (mainRoadsOnly && !node.mainRoad) continue;
            Vector3 p = node.transform.position;
            if (Outside(p, 75f)) continue;
            if (avoid && (avoid.position - p).sqrMagnitude < avoidRadius * avoidRadius) continue;
            if (spawned.Exists(a => a && (a.transform.position - p).sqrMagnitude < minSpacing * minSpacing)) continue;
            return node;
        }
        return null;
    }

    public void Spawn()
    {
        var rng = new System.Random(seed);
        var used = new List<Vector3>();
        int attempts = 0;
        while (spawned.Count < count && attempts++ < count * 40 && spawnNodes.Count > 0 && models.Count > 0)
        {
            var node = spawnNodes[rng.Next(spawnNodes.Count)];
            if (!node || node.next.Count == 0) continue;
            Vector3 p = node.transform.position;
            if (used.Exists(u => (u - p).sqrMagnitude < minSpacing * minSpacing)) continue;
            // One of each model first (a weighted draw can leave a model out entirely), then by weight.
            var present = models.Where(m => m.prefab).ToList();
            var entry = everyModelFirst && spawned.Count < present.Count ? present[spawned.Count] : Pick(rng);
            if (entry == null || !entry.prefab || (entry.mainRoadsOnly && !node.mainRoad)) continue;
            var prefab = entry.prefab;
            var ahead = node.next[0].transform.position - p;
            ahead.y = 0f;
            var go = Instantiate(prefab, p + Vector3.up * 0.3f, Quaternion.LookRotation(ahead), transform);
            var agent = go.GetComponent<TrafficAgent>() ?? go.AddComponent<TrafficAgent>();
            agent.seed = rng.Next(1, int.MaxValue);
            agent.mainRoadsOnly = entry.mainRoadsOnly;
            agent.target = entry.mainRoadsOnly ? node.PickNext(rng, true) : node.next[0];
            if (Application.isPlaying && !go.GetComponent<SeatedDriver>()) go.AddComponent<SeatedDriver>();
            spawned.Add(agent);
            used.Add(p);
        }
    }

    Entry Pick(System.Random rng)
    {
        float total = 0f;
        foreach (var e in models) total += e.prefab ? e.weight : 0f;
        double roll = rng.NextDouble() * total;
        foreach (var e in models)
        {
            if (!e.prefab) continue;
            roll -= e.weight;
            if (roll <= 0) return e;
        }
        return null;
    }
}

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
    }

    public List<Entry> models = new List<Entry>();
    public List<LaneNode> spawnNodes = new List<LaneNode>();
    public int count = 8;
    public float minSpacing = 18f;
    public int seed = 1987;

    public readonly List<TrafficAgent> spawned = new List<TrafficAgent>();

    void Start() => Spawn();

    public void Spawn()
    {
        var rng = new System.Random(seed);
        var used = new List<Vector3>();
        int attempts = 0;
        while (spawned.Count < count && attempts++ < count * 20 && spawnNodes.Count > 0 && models.Count > 0)
        {
            var node = spawnNodes[rng.Next(spawnNodes.Count)];
            if (!node || node.next.Count == 0) continue;
            Vector3 p = node.transform.position;
            if (used.Exists(u => (u - p).sqrMagnitude < minSpacing * minSpacing)) continue;
            var prefab = Pick(rng);
            if (!prefab) continue;
            var ahead = node.next[0].transform.position - p;
            ahead.y = 0f;
            var go = Instantiate(prefab, p + Vector3.up * 0.3f, Quaternion.LookRotation(ahead), transform);
            var agent = go.GetComponent<TrafficAgent>() ?? go.AddComponent<TrafficAgent>();
            agent.seed = rng.Next(1, int.MaxValue);
            agent.target = node.next[0];
            spawned.Add(agent);
            used.Add(p);
        }
    }

    GameObject Pick(System.Random rng)
    {
        float total = 0f;
        foreach (var e in models) total += e.prefab ? e.weight : 0f;
        double roll = rng.NextDouble() * total;
        foreach (var e in models)
        {
            if (!e.prefab) continue;
            roll -= e.weight;
            if (roll <= 0) return e.prefab;
        }
        return null;
    }
}

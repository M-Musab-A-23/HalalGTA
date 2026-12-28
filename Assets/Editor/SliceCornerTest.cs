using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Drives every car model through every turn at the tight residential corners where traffic used to
/// stick against houses. The open traffic run meets these corners only by chance; here each turn is
/// forced, one car at a time, from about 30 m before the corner to about 40 m after it.
/// Batch: Unity -batchmode -quit -projectPath . -executeMethod SliceCornerTest.BuildAndTest
/// </summary>
public static class SliceCornerTest
{
    const string ReportPath = "Verification/Map/CornerTest.txt";
    static readonly (string name, Vector3 at)[] Spots =
    {
        ("Gali 102", new Vector3(664f, 0f, -1365f)),
        ("Gali 103", new Vector3(708f, 0f, -1430f)),
        ("Street 61", new Vector3(-186f, 0f, 175f)),
    };

    [MenuItem("Margalla Drive/Map/Test Tight Corners")]
    public static void BuildAndTest()
    {
        bool ok = CornerTests();
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    internal static bool CornerTests()
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        var net = SliceTrafficBuilder.Ensure();
        var parked = GameObject.Find("Vehicles");
        if (parked) parked.SetActive(false);             // the scene is not saved; saves simulating them
        Physics.SyncTransforms();
        var built = net.Build(null, null, false);
        var log = new StringBuilder();
        bool ok = true;
        var models = net.spawner.models.Where(m => m.prefab && !m.mainRoadsOnly).Select(m => m.prefab).ToList();
        var preds = new Dictionary<LaneNode, List<LaneNode>>();
        foreach (var n in built.lanes.SelectMany(l => l.nodes))
            foreach (var m in n.next)
            {
                if (!preds.TryGetValue(m, out var l)) preds[m] = l = new List<LaneNode>();
                l.Add(n);
            }

        // Everywhere traffic can get to from the places it starts.
        var reachable = new HashSet<LaneNode>(built.spawnNodes);
        var queue = new Queue<LaneNode>(built.spawnNodes);
        while (queue.Count > 0)
            foreach (var m in queue.Dequeue().next)
                if (m && reachable.Add(m)) queue.Enqueue(m);
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        foreach (var (name, at) in Spots)
        {
            var routes = new List<List<LaneNode>>();
            foreach (var end in built.lanes.Select(l => l.nodes[^1]))
            {
                if (SliceGeo.Flat(end.transform.position - at).magnitude > 40f) continue;
                foreach (var next in end.next) routes.Add(Route(end, next, preds));
            }
            int runs = 0, stuck = 0, late = 0; float slowest = 0f, longestHalt = 0f; string worst = "";
            var notes = new List<string>();
            if (routes.Count < 3)
                foreach (var l in built.lanes.Where(l => l.nodes.Any(n => SliceGeo.Flat(n.transform.position - at).magnitude < 60f)))
                    log.AppendLine($"INFO    lane {l.edge.name} ({l.edge.highway}, one way {l.edge.oneway}) {l.nodes[0].transform.position:F0} -> {l.nodes[^1].transform.position:F0}, used for spawning {l.nodes.Any(built.spawnNodes.Contains)}, reached by traffic {l.nodes.Any(reachable.Contains)}, " +
                                   $"ways in: {(preds.TryGetValue(l.nodes[0], out var ins) ? string.Join("; ", ins.Select(q => $"{q.name} with {q.next.Count} ways on")) : "none")}");
            foreach (var route in routes)
                foreach (var model in models)
                {
                    runs++;
                    var (arrived, seconds, halt, note) = Drive(model, route, net.spawner.stuckSeconds);
                    slowest = Mathf.Max(slowest, seconds);
                    if (halt > longestHalt) { longestHalt = halt; worst = note; }
                    if (halt >= net.spawner.stuckSeconds) stuck++;
                    if (!arrived) late++;
                    if (!arrived || halt >= net.spawner.stuckSeconds) notes.Add(note);
                }
            bool pass = runs > 0 && stuck == 0 && late == 0;
            ok &= pass;
            log.AppendLine($"{(pass ? "PASS" : "FAIL")}  {name} ({at.x:0}, {at.z:0}): {routes.Count} turns x {models.Count} models = {runs} drives, " +
                           $"{stuck} stuck, {late} did not arrive; longest time in one place {longestHalt:0.0} s, slowest drive {slowest:0} s");
            foreach (var n in notes.Take(30)) log.AppendLine("INFO    " + n);
            log.AppendLine($"INFO    longest: {worst}");
        }
        Physics.simulationMode = previous;
        net.Clear();
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        log.Insert(0, $"Tight corner test - {(ok ? "PASS" : "FAIL")}\n");
        File.WriteAllText(ReportPath, log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    /// <summary>Lane nodes from about 30 m before the turn end -> next to about 40 m after it.</summary>
    static List<LaneNode> Route(LaneNode end, LaneNode next, Dictionary<LaneNode, List<LaneNode>> preds)
    {
        var route = new List<LaneNode> { end };
        for (float back = 0f; back < 30f && preds.TryGetValue(route[0], out var before);)
        {
            // straightest way in, so the run-up does not add a second sharp turn
            Vector3 dir = route[0].next.Count > 0 ? route[0].next[0].transform.position - route[0].transform.position : Vector3.forward;
            var p = before.Where(b => !route.Contains(b)).OrderBy(b => Vector3.Angle(dir, route[0].transform.position - b.transform.position)).FirstOrDefault();
            if (!p) break;
            back += Vector3.Distance(p.transform.position, route[0].transform.position);
            route.Insert(0, p);
        }
        route.Add(next);
        for (float on = 0f; on < 40f && route[^1].next.Count > 0;)
        {
            var n = route[^1].next[0];
            if (route.Contains(n)) break;
            on += Vector3.Distance(n.transform.position, route[^1].transform.position);
            route.Add(n);
        }
        return route;
    }

    static (bool arrived, float seconds, float halt, string note) Drive(GameObject model, List<LaneNode> route, float limit)
    {
        // A private copy of the route with one way on at every node, so the turn is certain.
        var root = new GameObject("tmp corner run");
        var chain = new List<LaneNode>();
        foreach (var n in route)
        {
            var g = new GameObject(n.name);
            g.transform.SetParent(root.transform);
            g.transform.position = n.transform.position;
            var c = g.AddComponent<LaneNode>();
            c.speedLimitKmh = n.speedLimitKmh;
            if (chain.Count > 0) chain[^1].next.Add(c);
            chain.Add(c);
        }
        Vector3 dir = SliceGeo.Flat(chain[1].transform.position - chain[0].transform.position).normalized;
        var go = Object.Instantiate(model, chain[0].transform.position + Vector3.up * 0.3f, Quaternion.LookRotation(dir), root.transform);
        var agent = go.GetComponent<TrafficAgent>();
        if (!agent) agent = go.AddComponent<TrafficAgent>();
        agent.seed = 11;
        agent.target = chain[1];
        var car = go.GetComponent<CarController>();
        car.Prepare();
        const float dt = 0.02f;
        float t = 0f, still = 0f, halt = 0f;
        Vector3 anchor = go.transform.position, haltAt = anchor;
        LaneNode haltTarget = null;
        var trace = new List<string>();
        for (; t < 60f && agent.target; t += dt)
        {
            agent.Drive(); car.Step(); Physics.Simulate(dt);
            var p = go.transform.position;
            if (Mathf.FloorToInt(t) != Mathf.FloorToInt(t - dt))
                trace.Add($"{t:0}s {p.x:0.0},{p.z:0.0} hdg {go.transform.eulerAngles.y:0} {car.ForwardSpeed:0.0}m/s st{car.steer:0.0}{(agent.BackingOut ? " back" : "")}");
            if ((p - anchor).sqrMagnitude > 25f) { anchor = p; still = 0f; } else still += dt;
            if (still > halt) { halt = still; haltAt = p; haltTarget = agent.target; }
            if (halt >= limit) break;
        }
        bool arrived = !agent.target;
        var tr = go.transform;
        string ahead = Physics.SphereCast(tr.position + Vector3.up + tr.forward * 1.5f, 0.7f, tr.forward, out var hit, 25f)
            ? $"{hit.collider.name} at {hit.distance:0.0} m" : "nothing";
        string note = $"{car.displayName} {(arrived ? "arrived" : "did not arrive")}, {halt:0.0} s near {haltAt.x:0.0},{haltAt.z:0.0} heading for '{(haltTarget ? haltTarget.name : "-")}', " +
                      $"ahead {ahead}; trace {string.Join(" | ", trace.Skip(Mathf.Max(0, trace.Count - 24)))}; route {string.Join(" ", route.Select(n => $"({n.transform.position.x:0.0},{n.transform.position.z:0.0} wall {Clearance(n.transform.position):0.0})"))}";
        Object.DestroyImmediate(root);
        return (arrived, t, halt, note);
    }

    /// <summary>Distance from a lane point to the nearest building, up to 6 m.</summary>
    static float Clearance(Vector3 p)
    {
        for (float r = 0.5f; r < 6f; r += 0.5f)
            if (Physics.OverlapSphere(p + Vector3.up * 1.2f, r).Any(h => h.name.EndsWith("_Buildings"))) return r;
        return 6f;
    }
}

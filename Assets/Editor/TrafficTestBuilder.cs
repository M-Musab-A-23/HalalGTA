using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Adds a one-way traffic loop with a signal to the vehicle test track and runs
/// an edit-mode simulation: AI cars must keep moving, stay upright, keep their
/// distance and wait at the red light.
/// </summary>
public static class TrafficTestBuilder
{
    const string ScenePath = "Assets/Scenes/VehicleTestTrack.unity";
    const float HalfStraight = 40f, Radius = 50f, CentreZ = 420f, Spacing = 12f;

    static readonly Dictionary<string, float> Weights = new Dictionary<string, float>
    {
        { "Mehrbaan800", 3f }, { "Sitara660", 3f }, { "Shaheen16", 2f },
        { "Kohistan", 1.5f }, { "Pothohar", 1f }, { "Dhoke", 2f },
    };

    [MenuItem("Margalla Drive/Traffic/Build Traffic Test Loop")]
    public static void Build()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var old = GameObject.Find("TrafficLoop");
        if (old) Object.DestroyImmediate(old);
        var root = new GameObject("TrafficLoop");

        var points = LoopPoints();
        var nodes = new List<LaneNode>();
        for (int i = 0; i < points.Count; i++)
        {
            var go = new GameObject($"Node{i:00}");
            go.transform.SetParent(root.transform, false);
            go.transform.position = points[i];
            var n = go.AddComponent<LaneNode>();
            bool bend = Mathf.Abs(points[i].z - CentreZ) > HalfStraight + 0.5f;
            n.speedLimitKmh = bend ? 40f : 60f;
            nodes.Add(n);
        }
        for (int i = 0; i < nodes.Count; i++) nodes[i].next.Add(nodes[(i + 1) % nodes.Count]);

        // signal on the east straight, at the node nearest the middle
        var stop = nodes.Where(n => n.transform.position.x > 0f)
                        .OrderBy(n => Mathf.Abs(n.transform.position.z - CentreZ)).First();
        var signal = MakeSignal(root.transform, stop.transform.position + new Vector3(5f, 0f, 0f));
        stop.signal = signal;

        var spawner = new GameObject("TrafficSpawner").AddComponent<TrafficSpawner>();
        spawner.transform.SetParent(root.transform, false);
        spawner.count = 6;
        spawner.minSpacing = 24f;
        spawner.spawnNodes = nodes.Where(n => n != stop).ToList();
        foreach (var kv in Weights)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Vehicles/{kv.Key}.prefab");
            if (prefab) spawner.models.Add(new TrafficSpawner.Entry { prefab = prefab, weight = kv.Value });
        }

        RunTest(spawner, signal, stop);
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorSceneManager.SaveScene(root.scene);
    }

    static List<Vector3> LoopPoints()
    {
        var pts = new List<Vector3>();
        float arc = Mathf.PI * Radius;
        void Straight(float x, float z0, float z1)
        {
            int n = Mathf.CeilToInt(Mathf.Abs(z1 - z0) / Spacing);
            for (int i = 0; i < n; i++) pts.Add(new Vector3(x, 0f, Mathf.Lerp(z0, z1, i / (float)n)));
        }
        void Bend(float cz, float startAngle)
        {
            int n = Mathf.CeilToInt(arc / Spacing);
            for (int i = 0; i < n; i++)
            {
                float a = startAngle + Mathf.PI * i / n;
                pts.Add(new Vector3(Radius * Mathf.Cos(a), 0f, cz + Radius * Mathf.Sin(a)));
            }
        }
        // anticlockwise seen from above: up the east side, down the west side
        Straight(Radius, CentreZ - HalfStraight, CentreZ + HalfStraight);
        Bend(CentreZ + HalfStraight, 0f);
        Straight(-Radius, CentreZ + HalfStraight, CentreZ - HalfStraight);
        Bend(CentreZ - HalfStraight, Mathf.PI);
        return pts;
    }

    static TrafficLight MakeSignal(Transform parent, Vector3 at)
    {
        var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pole.name = "SignalPole";
        pole.transform.SetParent(parent, false);
        pole.transform.position = at + Vector3.up * 1.75f;
        pole.transform.localScale = new Vector3(0.18f, 1.75f, 0.18f);
        var head = GameObject.CreatePrimitive(PrimitiveType.Cube);
        head.name = "SignalHead";
        head.transform.SetParent(pole.transform, true);
        head.transform.position = at + new Vector3(0f, 3.9f, 0f);
        head.transform.localScale = new Vector3(2.2f, 0.55f, 2.2f);
        var light = pole.AddComponent<TrafficLight>();
        Renderer Lamp(string name, float y, Color c)
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            s.name = name;
            Object.DestroyImmediate(s.GetComponent<Collider>());
            s.transform.SetParent(parent, true);
            s.transform.position = at + new Vector3(0f, y, -0.3f);
            s.transform.localScale = Vector3.one * 0.24f;
            s.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = c * 0.35f };
            return s.GetComponent<Renderer>();
        }
        light.redLamp = Lamp("LampRed", 4.2f, Color.red);
        light.amberLamp = Lamp("LampAmber", 3.9f, new Color(1f, 0.55f, 0f));
        light.greenLamp = Lamp("LampGreen", 3.6f, Color.green);
        return light;
    }

    static void RunTest(TrafficSpawner spawner, TrafficLight signal, LaneNode stop)
    {
        var log = new StringBuilder();
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        spawner.spawned.Clear();
        spawner.Spawn();
        var agents = spawner.spawned;
        var cars = agents.Select(a => a.GetComponent<CarController>()).ToList();
        foreach (var c in cars) c.Prepare();
        var travelled = new float[agents.Count];
        var last = agents.Select(a => a.transform.position).ToArray();
        int redRuns = 0, waits = 0;
        float closest = float.MaxValue;
        const float dt = 0.02f, seconds = 90f;
        bool[] wasInside = new bool[agents.Count];
        for (int step = 0; step < seconds / dt; step++)
        {
            float time = step * dt;
            signal.Tick(time);
            Physics.SyncTransforms();
            for (int i = 0; i < agents.Count; i++) { agents[i].Drive(); cars[i].Step(); }
            Physics.Simulate(dt);
            for (int i = 0; i < agents.Count; i++)
            {
                Vector3 p = agents[i].transform.position;
                travelled[i] += Vector3.Distance(p, last[i]);
                last[i] = p;
                Vector3 rel = agents[i].transform.InverseTransformPoint(stop.transform.position);
                bool inside = Mathf.Abs(rel.x) < 3f && Mathf.Abs(rel.z) < 1.5f;
                if (inside && !wasInside[i] && signal.Current == TrafficLight.Phase.Red && cars[i].SpeedKmh > 8f) redRuns++;
                wasInside[i] = inside;
                if (!signal.IsGo && rel.z > 0f && rel.z < 8f && Mathf.Abs(rel.x) < 3f && cars[i].SpeedKmh < 1f) waits++;
                for (int j = i + 1; j < agents.Count; j++)
                    closest = Mathf.Min(closest, Vector3.Distance(p, agents[j].transform.position));
            }
        }
        bool allPass = true;
        for (int i = 0; i < agents.Count; i++)
        {
            float upright = Vector3.Dot(agents[i].transform.up, Vector3.up);
            bool ok = travelled[i] > 150f && upright > 0.9f;
            allPass &= ok;
            log.AppendLine($"{cars[i].displayName}: {(ok ? "PASS" : "FAIL")}  travelled {travelled[i]:0} m in {seconds:0} s, " +
                           $"upright {upright:0.00}, now {cars[i].SpeedKmh:0} km/h");
        }
        bool signalOk = redRuns == 0 && waits > 0;
        bool gapOk = closest > 3.5f;
        log.AppendLine($"Signal: {(signalOk ? "PASS" : "FAIL")}  entries on red above 8 km/h: {redRuns}, waiting samples at stop line: {waits}");
        log.AppendLine($"Spacing: {(gapOk ? "PASS" : "FAIL")}  closest centre-to-centre distance {closest:0.0} m");
        log.Insert(0, $"Traffic loop test: {agents.Count} cars, {(allPass && signalOk && gapOk ? "PASS" : "FAIL")}\n");

        foreach (var a in agents.ToList()) Object.DestroyImmediate(a.gameObject);
        spawner.spawned.Clear();
        Physics.simulationMode = previous;
        Directory.CreateDirectory("Verification/Unity");
        File.WriteAllText("Verification/Unity/TrafficLoopTest.txt", log.ToString());
    }
}

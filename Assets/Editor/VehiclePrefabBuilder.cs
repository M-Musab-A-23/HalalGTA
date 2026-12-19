using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Turns every exported car under Assets/Art/Vehicles into a drivable prefab:
/// glass and lamp materials, physics body, wheel colliders and a CarController.
/// </summary>
public static class VehiclePrefabBuilder
{
    const string ArtRoot = "Assets/Art/Vehicles";
    const string PrefabRoot = "Assets/Prefabs/Vehicles";
    const string MaterialRoot = "Assets/Materials/Vehicles";
    static readonly StringBuilder report = new StringBuilder();

    static readonly Dictionary<string, string> DisplayNames = new Dictionary<string, string>
    {
        { "Mehrbaan800", "Kohsar Mehrbaan 800" }, { "Sitara660", "Kohsar Sitara 660" },
        { "Shaheen16", "Kohsar Shaheen 1.6" }, { "Kohistan", "Kohsar Kohistan" },
        { "Pothohar", "Kohsar Pothohar Double Cab" }, { "Dhoke", "Mehran Motors Dhoke" },
    };

    /// <summary>Models whose real-world counterparts drive the rear axle.</summary>
    static readonly HashSet<string> RearDriven = new HashSet<string> { "Pothohar", "Dhoke" };

    [MenuItem("Margalla Drive/Vehicles/Build Vehicle Prefabs")]
    public static void BuildAll()
    {
        report.Clear();
        Directory.CreateDirectory(PrefabRoot);
        Directory.CreateDirectory(MaterialRoot);
        foreach (var dir in Directory.GetDirectories(ArtRoot))
        {
            string name = Path.GetFileName(dir);
            string fbx = $"{ArtRoot}/{name}/{name}.fbx";
            if (name == "Kit" || !File.Exists(fbx)) continue;
            RemapTransparentMaterials(fbx);
            Build(name, fbx);
        }
        AssetDatabase.SaveAssets();
        WriteReport("VehicleBuild.txt");
    }

    static void RemapTransparentMaterials(string fbx)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        bool changed = false;
        foreach (var m in AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>())
        {
            float alpha = m.name.StartsWith("Glass") ? 0.32f : m.name.StartsWith("Lamp lens") ? 0.55f : 1f;
            if (alpha >= 1f) continue;
            string path = $"{MaterialRoot}/{m.name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(Shader.Find("Standard"));
                Color c = m.HasProperty("_Color") ? m.color : Color.white;
                c.a = alpha;
                mat.color = c;
                mat.SetFloat("_Glossiness", 0.95f);
                mat.SetFloat("_Mode", 3f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
                AssetDatabase.CreateAsset(mat, path);
            }
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name), mat);
            changed = true;
        }
        if (changed) importer.SaveAndReimport();
    }

    static void Build(string name, string fbx)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        var root = new GameObject(name);
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
        visual.name = "Model";
        visual.transform.SetParent(root.transform, false);

        Transform W(string id) => visual.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Wheel_" + id);
        var fl = W("FL"); var fr = W("FR"); var rl = W("RL"); var rr = W("RR");
        if (!fl || !fr || !rl || !rr) { report.AppendLine($"{name}: wheels not found, skipped"); Object.DestroyImmediate(root); return; }

        // Orient the model from its wheels: front axle toward +Z, body above the wheels.
        var bodyRenderer = visual.GetComponentsInChildren<Renderer>().FirstOrDefault(r => r.name.EndsWith("_Body_LOD0"));
        Vector3 C(Transform t) => t.GetComponent<Renderer>().bounds.center;
        Vector3 fwd = (C(fl) + C(fr) - C(rl) - C(rr)).normalized;
        Vector3 across = (C(fr) - C(fl)).normalized;
        Vector3 up = Vector3.Cross(fwd, across).normalized;
        Vector3 mid = (C(fl) + C(fr) + C(rl) + C(rr)) / 4f;
        if (bodyRenderer && Vector3.Dot(bodyRenderer.bounds.center - mid, up) < 0f) up = -up;
        visual.transform.rotation = Quaternion.Inverse(Quaternion.LookRotation(fwd, up)) * visual.transform.rotation;
        float r0 = fl.GetComponent<Renderer>().bounds.extents.y;
        mid = (C(fl) + C(fr) + C(rl) + C(rr)) / 4f;
        visual.transform.position += new Vector3(-mid.x, r0 - mid.y, -mid.z);
        bool flipped = Vector3.Angle(fwd, Vector3.forward) > 1f;

        Bounds body = bodyRenderer ? bodyRenderer.bounds : new Bounds(root.transform.position, new Vector3(1.6f, 1.4f, 4f));
        Bounds wheelBounds = fl.GetComponent<Renderer>().bounds;
        float radius = wheelBounds.extents.y;
        float wheelY = wheelBounds.center.y;

        EnsureLodGroup(visual, name);

        var rb = root.AddComponent<Rigidbody>();
        float length = body.size.z;
        rb.mass = Mathf.Round(length * length * 65f / 10f) * 10f;
        rb.linearDamping = 0.02f;
        rb.angularDamping = 0.6f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        var box = root.AddComponent<BoxCollider>();
        float bottom = wheelY + 0.02f;
        box.center = new Vector3(body.center.x, (bottom + body.max.y) / 2f, body.center.z);
        box.size = new Vector3(body.size.x * 0.96f, body.max.y - bottom, body.size.z * 0.97f);

        var car = root.AddComponent<CarController>();
        car.displayName = DisplayNames.TryGetValue(name, out var dn) ? dn : name;
        car.centerOfMass = new Vector3(0f, wheelY - 0.02f, body.center.z + 0.1f);
        car.antiRoll = rb.mass * 9f;
        car.motorTorque = rb.mass * 1.15f;
        car.brakeTorque = rb.mass * 3.2f;
        car.topSpeedKmh = length > 4.2f ? 185f : 145f;

        var colliders = new GameObject("WheelColliders").transform;
        colliders.SetParent(root.transform, false);
        WheelCollider Make(Transform mesh, string id)
        {
            var go = new GameObject(id);
            go.transform.SetParent(colliders, false);
            const float travel = 0.18f;
            go.transform.position = mesh.GetComponent<Renderer>().bounds.center + Vector3.up * travel * 0.5f;
            var wc = go.AddComponent<WheelCollider>();
            wc.radius = radius;
            wc.mass = 18f;
            wc.suspensionDistance = travel;
            wc.forceAppPointDistance = 0.1f;
            float k = rb.mass * 9.81f / 4f / (travel * 0.5f);
            wc.suspensionSpring = new JointSpring { spring = k * 1.4f, damper = Mathf.Sqrt(k * rb.mass / 4f) * 1.1f, targetPosition = 0.5f };
            var fwd = wc.forwardFriction; fwd.stiffness = 1.6f; wc.forwardFriction = fwd;
            var side = wc.sidewaysFriction; side.stiffness = 1.9f; wc.sidewaysFriction = side;
            return wc;
        }
        car.front.left = Make(fl, "FL"); car.front.right = Make(fr, "FR");
        car.rear.left = Make(rl, "RL"); car.rear.right = Make(rr, "RR");
        car.front.leftMesh = fl; car.front.rightMesh = fr; car.rear.leftMesh = rl; car.rear.rightMesh = rr;
        car.front.steer = true;
        bool rearDrive = RearDriven.Contains(name);
        car.front.drive = !rearDrive;
        car.rear.drive = rearDrive;
        if (name == "Dhoke") car.topSpeedKmh = 110f;
        if (name == "Pothohar") { car.motorTorque = rb.mass * 1.3f; car.topSpeedKmh = 170f; }

        root.AddComponent<VehicleLights>();

        string path = $"{PrefabRoot}/{name}.prefab";
        report.AppendLine($"{name}: prefab {path}, flipped={flipped}, length={length:0.00} m, width={body.size.x:0.00} m, " +
                          $"height={body.size.y:0.00} m, wheel radius={radius:0.000} m, mass={rb.mass} kg, drive={(rearDrive ? "RWD" : "FWD")}");
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }

    static void EnsureLodGroup(GameObject visual, string name)
    {
        var lods = new List<Renderer>[3];
        for (int i = 0; i < 3; i++)
            lods[i] = visual.GetComponentsInChildren<Renderer>().Where(r => r.name.EndsWith("_Body_LOD" + i)).ToList();
        if (lods[0].Count == 0) return;
        var group = visual.GetComponent<LODGroup>() ?? visual.GetComponentInChildren<LODGroup>();
        if (!group) group = visual.AddComponent<LODGroup>();
        group.SetLODs(new[]
        {
            new LOD(0.35f, lods[0].ToArray()), new LOD(0.12f, lods[1].ToArray()), new LOD(0.02f, lods[2].ToArray()),
        });
        group.RecalculateBounds();
    }

    public static void WriteReport(string file)
    {
        Directory.CreateDirectory("Verification/Unity");
        File.WriteAllText($"Verification/Unity/{file}", report.ToString());
    }
}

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
        { "Rawal18", "Kohsar Rawal 1.8" }, { "Sawari", "Mehran Motors Sawari Rickshaw" },
        { "Shahbaz70", "Kohsar Shahbaz 70" }, { "MargallaMetro", "Margalla Metro Bus" },
    };

    /// <summary>Models whose real-world counterparts drive the rear axle.</summary>
    static readonly HashSet<string> RearDriven = new HashSet<string> { "Pothohar", "Dhoke", "Sawari", "Shahbaz70", "MargallaMetro" };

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
            SideLamps();
            Build(name, fbx);
            SimpleShadow(name);
        }
        AssetDatabase.SaveAssets();
        WriteReport("VehicleBuild.txt");
    }

    /// <summary>Metallic and smoothness for the vehicle kit's materials, by name (null: leave as imported).</summary>
    static (float metal, float gloss)? Pbr(string n) =>
        n.StartsWith("Paint") ? (0.45f, 0.86f) :
        n == "Chrome" || n == "Lamp reflector" ? (1f, 0.95f) :
        n.StartsWith("Wheel alloy") ? (1f, 0.72f) :
        n == "Brake disc" || n == "Exhaust steel" ? (1f, 0.55f) :
        n == "Steel wheel" ? (0.6f, 0.45f) :
        n == "Brake caliper" ? (0.4f, 0.5f) :
        n.StartsWith("Tyre") ? (0f, 0.16f) :
        n == "Black plastic trim" ? (0f, 0.32f) :
        n == "Gloss black trim" ? (0f, 0.85f) :
        n.StartsWith("Interior fabric") ? (0f, 0.08f) :
        n.StartsWith("Interior plastic") ? (0f, 0.35f) :
        n == "Bench fabric" ? (0f, 0.08f) :
        n == "Interior lining" ? (0f, 0.2f) :
        n == "Number plate" ? (0f, 0.55f) :
        n == "Door seal" || n == "Underbody" ? (0f, 0.15f) :
        n.StartsWith("LED") ? (0f, 0.8f) :
        ((float, float)?)null;

    static void RemapTransparentMaterials(string fbx)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        bool changed = false;
        foreach (var m in AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>())
        {
            float alpha = m.name.StartsWith("Glass") ? 0.32f : m.name.StartsWith("Lamp lens") ? 0.55f : 1f;
            if (alpha >= 1f)
            {
                // opaque: a project copy with physically based values by name (Phase 9 detail)
                var pbr = Pbr(m.name);
                if (pbr == null) continue;
                string opath = $"{MaterialRoot}/{m.name}.mat";
                var om = AssetDatabase.LoadAssetAtPath<Material>(opath);
                if (!om) { om = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(om, opath); }
                Color oc = m.HasProperty("_Color") ? m.color : Color.white;
                if (m.name.StartsWith("Paint")) oc = new Color(Mathf.Min(1f, oc.r * 1.08f), Mathf.Min(1f, oc.g * 1.08f), Mathf.Min(1f, oc.b * 1.08f), 1f);
                om.color = oc;
                om.SetFloat("_Metallic", pbr.Value.metal);
                om.SetFloat("_Glossiness", pbr.Value.gloss);
                om.enableInstancing = true;
                if (m.IsKeywordEnabled("_EMISSION") || m.name.StartsWith("LED")) { om.EnableKeyword("_EMISSION"); om.SetColor("_EmissionColor", Color.black); }
                EditorUtility.SetDirty(om);
                var oid = new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name);
                if (!importer.GetExternalObjectMap().TryGetValue(oid, out var cur) || cur != om) { importer.AddRemap(oid, om); changed = true; }
                continue;
            }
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

    /// <summary>The amber lamps use the shader that lights left and right apart (VehicleLights sets the side).</summary>
    public static void SideLamps()
    {
        var shader = Shader.Find("Margalla/Side lamp");
        foreach (var n in new[] { "LED amber", "Lamp lens amber" })
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialRoot}/{n}.mat");
            if (!m || m.shader == shader) continue;
            int queue = m.renderQueue;
            m.shader = shader;
            m.renderQueue = queue;
            m.SetColor("_EmissionColor", new Color(1f, 0.45f, 0f));
            m.SetVector("_Lit", Vector4.zero);
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
    }

    /// <summary>The one material of all number plates' lettering (the sheet is made by Tools/signs/plate_font.py).</summary>
    public static Material PlateLetters()
    {
        const string sheet = "Assets/Art/Signs/PlateFont.png", path = MaterialRoot + "/Plate letters.mat";
        var imp = (TextureImporter)AssetImporter.GetAtPath(sheet);
        if (imp && (!imp.alphaIsTransparency || imp.textureCompression != TextureImporterCompression.CompressedHQ))
        {
            imp.alphaIsTransparency = true; imp.mipmapEnabled = true; imp.wrapMode = TextureWrapMode.Clamp; imp.anisoLevel = 4;
            imp.npotScale = TextureImporterNPOTScale.None; imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m) { m = new Material(Shader.Find("Margalla/Plate text")); AssetDatabase.CreateAsset(m, path); }
        m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(sheet);
        EditorUtility.SetDirty(m);
        return m;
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
        // Single wheels ("Wheel_F" on three-wheelers, both on bikes) become the axle's left wheel, no right one.
        bool singleFront = !fl && !fr && W("F");
        if (singleFront) fl = W("F");
        bool singleRear = !rl && !rr && W("R");
        if (singleRear) rl = W("R");
        bool bike = singleFront && singleRear;
        if (!fl || (!fr && !singleFront) || !rl || (!rr && !singleRear)) { report.AppendLine($"{name}: wheels not found, skipped"); Object.DestroyImmediate(root); return; }

        // Orient the model from its wheels: front axle toward +Z, body above the wheels.
        var bodyRenderer = visual.GetComponentsInChildren<Renderer>().FirstOrDefault(r => r.name.EndsWith("_Body_LOD0"));
        Vector3 C(Transform t) => t.GetComponent<Renderer>().bounds.center;
        Vector3 Front() => singleFront ? C(fl) : (C(fl) + C(fr)) / 2f;
        Vector3 Rear() => singleRear ? C(rl) : (C(rl) + C(rr)) / 2f;
        Vector3 fwd = (Front() - Rear()).normalized;
        Vector3 mid = (Front() + Rear()) / 2f;
        // No axle to take "across" from on a bike: up is where the body is, square to the wheelbase.
        Vector3 up = bike ? Vector3.ProjectOnPlane(bodyRenderer.bounds.center - mid, fwd).normalized
                          : Vector3.Cross(fwd, (C(rr) - C(rl)).normalized).normalized;
        if (bodyRenderer && Vector3.Dot(bodyRenderer.bounds.center - mid, up) < 0f) up = -up;
        visual.transform.rotation = Quaternion.Inverse(Quaternion.LookRotation(fwd, up)) * visual.transform.rotation;
        float r0 = fl.GetComponent<Renderer>().bounds.extents.y;
        mid = (Front() + Rear()) / 2f;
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
        if (bike) rb.mass = 170f;                 // 85 kg bike and rider
        rb.linearDamping = 0.02f;
        rb.angularDamping = 0.6f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        var box = root.AddComponent<BoxCollider>();
        float bottom = wheelY + 0.02f;
        box.center = new Vector3(body.center.x, (bottom + body.max.y) / 2f, body.center.z);
        box.size = new Vector3(body.size.x * 0.96f, body.max.y - bottom, body.size.z * 0.97f);

        if (name == "MargallaMetro") box.size = new Vector3(2.5f, box.size.y, box.size.z);   // without the mirror arms

        var car = root.AddComponent<CarController>();
        car.displayName = DisplayNames.TryGetValue(name, out var dn) ? dn : name;
        car.centerOfMass = new Vector3(0f, wheelY - 0.02f, body.center.z + 0.1f);
        if (bike)
        {
            car.twoWheeler = true;
            car.centerOfMass.y = 0.15f;           // low, so hard braking does not lift the rear wheel
            var pivot = new GameObject("Lean").transform;
            pivot.SetParent(root.transform, false);
            visual.transform.SetParent(pivot, true);
            car.leanPivot = pivot;
        }
        car.antiRoll = rb.mass * 9f;
        car.motorTorque = rb.mass * 1.15f;
        car.brakeTorque = rb.mass * 3.2f;
        car.topSpeedKmh = length > 4.2f ? 185f : 145f;

        var colliders = new GameObject("WheelColliders").transform;
        colliders.SetParent(root.transform, false);
        // Share of the weight on each wheel: a quarter each on four wheels; on three, the single front
        // wheel carries its axle alone.
        float zf = Front().z, zr = Rear().z;
        float frontShare = singleFront ? Mathf.Clamp01((car.centerOfMass.z - zr) / (zf - zr)) : 0.25f;
        float rearShare = bike ? 1f - frontShare : singleFront ? (1f - frontShare) / 2f : 0.25f;
        WheelCollider Make(Transform mesh, string id, float share)
        {
            var go = new GameObject(id);
            go.transform.SetParent(colliders, false);
            const float travel = 0.18f;
            go.transform.position = mesh.GetComponent<Renderer>().bounds.center + Vector3.up * travel * 0.5f;
            var wc = go.AddComponent<WheelCollider>();
            wc.radius = radius;
            wc.mass = Mathf.Max(18f, rb.mass / 120f);
            wc.suspensionDistance = travel;
            wc.forceAppPointDistance = 0.1f;
            float load = rb.mass * share, k = load * 9.81f / (travel * 0.5f);
            wc.suspensionSpring = new JointSpring { spring = k * 1.4f, damper = Mathf.Sqrt(k * load) * 1.1f, targetPosition = 0.5f };
            var fwd = wc.forwardFriction; fwd.stiffness = 1.6f; wc.forwardFriction = fwd;
            var side = wc.sidewaysFriction; side.stiffness = 1.9f; wc.sidewaysFriction = side;
            return wc;
        }
        car.front.left = Make(fl, singleFront ? "F" : "FL", frontShare);
        car.front.right = singleFront ? null : Make(fr, "FR", frontShare);
        car.rear.left = Make(rl, singleRear ? "R" : "RL", rearShare);
        car.rear.right = singleRear ? null : Make(rr, "RR", rearShare);
        car.front.leftMesh = fl; car.front.rightMesh = fr; car.rear.leftMesh = rl; car.rear.rightMesh = rr;
        car.front.steer = true;
        bool rearDrive = RearDriven.Contains(name);
        car.front.drive = !rearDrive;
        car.rear.drive = rearDrive;
        if (name == "Dhoke") car.topSpeedKmh = 110f;
        if (name == "Sawari") car.topSpeedKmh = 65f;
        if (name == "Shahbaz70") car.topSpeedKmh = 85f;
        if (name == "MargallaMetro") { car.motorTorque = rb.mass * 0.75f; car.topSpeedKmh = 80f; car.maxSteerAngle = 42f; }
        if (name == "Pothohar") { car.motorTorque = rb.mass * 1.3f; car.topSpeedKmh = 170f; }

        root.AddComponent<VehicleLights>();
        root.AddComponent<VehiclePlate>().letters = PlateLetters();

        string path = $"{PrefabRoot}/{name}.prefab";
        report.AppendLine($"{name}: prefab {path}, flipped={flipped}, length={length:0.00} m, width={body.size.x:0.00} m, " +
                          $"height={body.size.y:0.00} m, wheel radius={radius:0.000} m, mass={rb.mass} kg, drive={(rearDrive ? "RWD" : "FWD")}");
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }

    /// <summary>
    /// A car near the camera is tens of thousands of triangles in some twenty pieces, and the shadow maps would
    /// draw all of it again up to four times. Its shadow comes from the simple one-mesh copy instead.
    /// </summary>
    static void SimpleShadow(string name)
    {
        var mesh = StreetLifeBuilder.MeshOf(name);
        if (!mesh) return;                                         // (bike, rickshaw and bus: the rider may be shown or not)
        string path = $"{PrefabRoot}/{name}.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var go = new GameObject("Shadow");
        go.transform.SetParent(root.transform, false);
        float ground = root.GetComponentsInChildren<WheelCollider>(true).Min(w => root.transform.InverseTransformPoint(w.transform.position).y - w.suspensionDistance * 0.5f - w.radius);
        go.transform.localPosition = Vector3.up * ground;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var s = go.AddComponent<MeshRenderer>();
        s.sharedMaterial = StreetLifeBuilder.ParkedMaterial();
        s.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        var group = root.GetComponentInChildren<LODGroup>(true);
        var lods = group.GetLODs();
        for (int i = 0; i < lods.Length; i++) lods[i].renderers = lods[i].renderers.Append(s).ToArray();
        group.SetLODs(lods);
        PrefabUtility.SaveAsPrefabAsset(root, path);
        PrefabUtility.UnloadPrefabContents(root);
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
            // full detail until the car is small on screen (it was 0.15 / 0.05 before the streets near the player got busier)
            new LOD(0.2f, lods[0].ToArray()), new LOD(0.07f, lods[1].ToArray()), new LOD(0.008f, lods[2].ToArray()),
        });
        group.RecalculateBounds();
    }

    public static void WriteReport(string file)
    {
        Directory.CreateDirectory("Verification/Unity");
        File.WriteAllText($"Verification/Unity/{file}", report.ToString());
    }
}

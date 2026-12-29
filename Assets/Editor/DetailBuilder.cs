using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Puts the Phase 9 detail into the map scene: the surface materials (procedural facades, roofs and
/// ground), the street detail (road paint, trees, street lamps; built when the scene loads) and the
/// minimap with its baked map picture. Called by IslamabadSliceBuilder whenever it builds the scene.
/// </summary>
public static class DetailBuilder
{
    const string MapMats = "Assets/Materials/Map", TreeArt = "Assets/Art/Trees", TreeMats = "Assets/Materials/Trees";

    public static readonly (string kind, float avenue, float park, bool trunk, Color leaves, Color bark)[] Kinds =
    {
        ("Sheesham", 0.45f, 0.30f, true, new Color(0.20f, 0.33f, 0.12f), new Color(0.24f, 0.19f, 0.15f)),
        ("Amaltas", 0.22f, 0.10f, true, new Color(0.27f, 0.38f, 0.13f), new Color(0.30f, 0.25f, 0.20f)),
        ("Safeda", 0.15f, 0.15f, true, new Color(0.33f, 0.40f, 0.27f), new Color(0.78f, 0.74f, 0.66f)),
        ("ChirPine", 0.12f, 0.30f, true, new Color(0.14f, 0.26f, 0.13f), new Color(0.27f, 0.20f, 0.15f)),
        ("Shrub", 0.06f, 0.15f, false, new Color(0.17f, 0.30f, 0.11f), new Color(0.20f, 0.16f, 0.12f)),
    };

    static Material Mat(string folder, string name, string shader)
    {
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), Path.GetFileName(folder));
        string path = $"{folder}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var sh = Shader.Find(shader);
        if (!m) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        else if (m.shader != sh) m.shader = sh;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Standard(string folder, string name, Color c, float metal, float gloss, Color? emit = null)
    {
        var m = Mat(folder, name, "Standard");
        m.color = c;
        m.SetFloat("_Metallic", metal);
        m.SetFloat("_Glossiness", gloss);
        if (emit.HasValue) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emit.Value); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
        return m;
    }

    /// <summary>The map's own materials on the procedural shaders (called from MakeMaterials).</summary>
    public static void SurfaceMaterials()
    {
        void Ground(string name, int pattern, Color a, Color b, float scale, float gloss)
        {
            var m = Mat(MapMats, name, "Margalla/Ground");
            m.SetColor("_Color", a); m.SetColor("_Color2", b);
            m.SetFloat("_Pattern", pattern); m.SetFloat("_Scale", scale); m.SetFloat("_Glossiness", gloss);
        }
        Ground("Map ground", 4, new Color(0.40f, 0.43f, 0.29f), new Color(0.47f, 0.45f, 0.33f), 22f, 0.06f);
        Ground("Map grass", 2, new Color(0.26f, 0.43f, 0.18f), new Color(0.33f, 0.47f, 0.21f), 14f, 0.10f);
        Ground("Map paving", 3, new Color(0.66f, 0.63f, 0.57f), new Color(0.60f, 0.55f, 0.50f), 9f, 0.15f);
        Ground("Map asphalt", 1, new Color(0.17f, 0.17f, 0.18f), new Color(0.21f, 0.21f, 0.215f), 16f, 0.16f);
        Ground("Map concrete", 5, new Color(0.62f, 0.61f, 0.58f), new Color(0.56f, 0.55f, 0.52f), 10f, 0.15f);
        var facade = Mat(MapMats, "Map facade", "Margalla/Facade");
        facade.SetFloat("_Roof", 0f);
        facade.SetTexture("_Signs", Sheet("Assets/Art/Signs/ShopSigns.png", TextureImporterFormat.BC4));
        var roof = Mat(MapMats, "Map roof", "Margalla/Facade");
        roof.SetFloat("_Roof", 1f);
        // parts the building detail adds (BuildingDetailPostprocessor)
        Standard(MapMats, "Map tank black", new Color(0.05f, 0.05f, 0.055f), 0f, 0.45f);
        Standard(MapMats, "Map tank white", new Color(0.86f, 0.86f, 0.84f), 0f, 0.4f);
        Standard(MapMats, "Map tank blue", new Color(0.12f, 0.28f, 0.55f), 0f, 0.45f);
        Standard(MapMats, "Map AC unit", new Color(0.82f, 0.82f, 0.80f), 0.1f, 0.45f);
        Standard(MapMats, "Map dark metal", new Color(0.12f, 0.12f, 0.13f), 0.6f, 0.4f);
        AssetDatabase.SaveAssets();
        EnsureChunkDetail();
    }

    /// <summary>A sheet of lettering, compressed, with smaller copies for the distance.</summary>
    public static Texture2D Sheet(string path, TextureImporterFormat format)
    {
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        if (!imp) { Debug.LogError($"DetailBuilder: {path} is missing"); return null; }
        var pc = imp.GetPlatformTextureSettings("Standalone");
        if (!pc.overridden || pc.format != format || imp.wrapMode != TextureWrapMode.Clamp || !imp.mipmapEnabled)
        {
            imp.wrapMode = TextureWrapMode.Clamp; imp.mipmapEnabled = true; imp.anisoLevel = 6; imp.sRGBTexture = format != TextureImporterFormat.BC4;
            pc.overridden = true; pc.format = format; pc.maxTextureSize = 2048;
            imp.SetPlatformTextureSettings(pc);
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>
    /// The building detail is made when a chunk is imported, and needs the materials above. If the chunks
    /// were imported before those existed (first run), import them again.
    /// </summary>
    public static void EnsureChunkDetail()
    {
        var paths = AssetDatabase.FindAssets("t:Model", new[] { IslamabadSliceBuilder.ChunkFolder })
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx")).ToList();
        bool missing = paths.Select(AssetDatabase.LoadAssetAtPath<GameObject>)
            .Any(g => g && g.GetComponentsInChildren<MeshFilter>(true).Any(f => f.name.EndsWith("_Buildings"))
                        && !g.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.name.Contains("_BuildingDetail_") && r.sharedMaterials.All(m => m)));
        if (!missing) return;
        AssetDatabase.StartAssetEditing();
        try { foreach (var p in paths) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate); }
        finally { AssetDatabase.StopAssetEditing(); }
    }

    public static void Ensure(StringBuilder log = null)
    {
        SurfaceMaterials();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        var sd = Object.FindFirstObjectByType<StreetDetail>();
        if (!sd) sd = new GameObject("Street detail (paint, trees, lamps; built when the scene loads)").AddComponent<StreetDetail>();
        sd.network = net;
        sd.nearDistance = 80f; sd.farDistance = 750f; sd.lampDistance = 350f;   // (x the quality LOD bias: 160 / 700 m on Ultra)
        sd.paintWhite = Standard(MapMats, "Road paint white", new Color(0.86f, 0.86f, 0.82f), 0f, 0.35f);
        sd.paintYellow = Standard(MapMats, "Road paint yellow", new Color(0.88f, 0.70f, 0.12f), 0f, 0.35f);
        sd.lampPole = Standard(MapMats, "Lamp pole", new Color(0.45f, 0.47f, 0.49f), 0.7f, 0.45f);
        sd.lampHead = Standard(MapMats, "Lamp glass", new Color(0.9f, 0.88f, 0.8f), 0f, 0.8f, Color.black);
        sd.kinds = Kinds.Select(k =>
        {
            string fbx = $"{TreeArt}/{k.kind}.fbx";
            var meshes = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().ToList();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var bark = Mat(TreeMats, k.kind + " bark", "Margalla/Foliage");
            bark.SetColor("_Color", k.bark); bark.SetFloat("_Sway", 0.08f); bark.SetFloat("_Tint", 0.1f);
            var leaves = Mat(TreeMats, k.kind + " leaves", "Margalla/Foliage");
            leaves.SetColor("_Color", k.leaves); leaves.SetFloat("_Sway", k.kind == "Shrub" ? 0.05f : 0.22f);
            var flowers = Mat(TreeMats, "Amaltas flowers", "Margalla/Foliage");
            flowers.SetColor("_Color", new Color(0.98f, 0.78f, 0.1f)); flowers.SetFloat("_Sway", 0.25f); flowers.SetFloat("_Tint", 0.08f);
            Matrix4x4 MeshTo(string lod)
            {
                var r = model ? model.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(x => x.name.EndsWith(lod)) : null;
                return r ? model.transform.worldToLocalMatrix * r.transform.localToWorldMatrix : Matrix4x4.identity;
            }
            var m0 = MeshTo("_LOD0");
            var lod0 = meshes.FirstOrDefault(m => m.name.EndsWith("_LOD0"));
            float height = 10f;
            if (lod0)
            {
                var b = lod0.bounds;
                height = Enumerable.Range(0, 8).Select(i => m0.MultiplyPoint3x4(new Vector3(i % 2 == 0 ? b.min.x : b.max.x, (i / 2) % 2 == 0 ? b.min.y : b.max.y, i < 4 ? b.min.z : b.max.z)).y).Max();
            }
            Material[] For(string lod)
            {
                var r = model ? model.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(x => x.name.EndsWith(lod)) : null;
                return r ? r.sharedMaterials.Select(m => m && m.name.StartsWith("Bark") ? bark : m && m.name.StartsWith("Flowers") ? flowers : leaves).ToArray()
                         : new[] { bark, leaves, flowers };
            }
            return new StreetDetail.Kind
            {
                name = k.kind, avenue = k.avenue, park = k.park, trunk = k.trunk,
                lod0 = lod0, lod1 = meshes.FirstOrDefault(m => m.name.EndsWith("_LOD1")),
                mesh0 = m0, mesh1 = MeshTo("_LOD1"), height = height,
                materials = For("_LOD0"), materials1 = For("_LOD1"),
                minScale = k.kind == "Shrub" ? 0.8f : 0.8f, maxScale = k.kind == "Shrub" ? 1.3f : 1.25f,
            };
        }).Where(k => k.lod0).ToArray();
        log?.AppendLine($"INFO  tree kinds in the scene: {sd.kinds.Length} ({string.Join(", ", sd.kinds.Select(k => k.name))})");

        var dn = Object.FindFirstObjectByType<DayNight>();
        if (!dn) dn = new GameObject("Day and night (sun, sky, lamps from the game clock)").AddComponent<DayNight>();
        dn.sun = RenderSettings.sun;
        dn.fixedHour = -1f;
        EditorUtility.SetDirty(dn);

        var hills = Object.FindFirstObjectByType<Hills>();
        if (!hills) hills = new GameObject("Margalla Hills (backdrop)").AddComponent<Hills>();
        hills.material = Mat(MapMats, "Margalla Hills", "Margalla/Hills");
        hills.material.SetVector("_Haze", new Vector4(0.24f, 0.62f, 0f, 0f));
        hills.GetComponent<MeshRenderer>().sharedMaterial = hills.material;
        EditorUtility.SetDirty(hills);

        MasjidBuilder.Ensure(log);

        if (!Object.FindFirstObjectByType<CitySound>()) new GameObject("Sounds of the city").AddComponent<CitySound>();

        if (!Object.FindFirstObjectByType<CameraReflections>())
            new GameObject("Reflections (follow the camera)").AddComponent<CameraReflections>();

        // minimap and full map
        var hud = Object.FindFirstObjectByType<MapHud>();
        if (!hud) hud = new GameObject("Map HUD (minimap and full map)").AddComponent<MapHud>();
        hud.network = net;
        hud.player = Object.FindFirstObjectByType<PlayerDriver>();
        var data = SliceRoadData.Parse(net && net.roadsJson ? net.roadsJson.text : "{}");
        hud.area = MapAtlasBuilder.Area(data);
        hud.radarShader = Shader.Find("Hidden/Margalla/Radar");      // (referenced from the scene, or the build leaves it out)
        AlwaysInclude(hud.radarShader);
        hud.atlas = AtlasUpToDate() ? AssetDatabase.LoadAssetAtPath<Texture2D>(MapAtlasBuilder.AtlasPath) : null;
        if (!hud.atlas)
        {
            var chunks = AssetDatabase.FindAssets("t:Model", new[] { IslamabadSliceBuilder.ChunkFolder })
                .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx")).Select(AssetDatabase.LoadAssetAtPath<GameObject>);
            hud.atlas = MapAtlasBuilder.Bake(data, chunks, log);
        }
        EditorUtility.SetDirty(sd);
        EditorUtility.SetDirty(hud);
    }

    /// <summary>Lists a shader under Always Included Shaders in the project's graphics settings (once).</summary>
    static void AlwaysInclude(Shader shader)
    {
        if (!shader || AlwaysIncluded(shader)) return;
        var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        var list = so.FindProperty("m_AlwaysIncludedShaders");
        list.InsertArrayElementAtIndex(list.arraySize);
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
        so.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
    }

    internal static bool AlwaysIncluded(Shader shader)
    {
        var list = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]).FindProperty("m_AlwaysIncludedShaders");
        return Enumerable.Range(0, list.arraySize).Any(i => list.GetArrayElementAtIndex(i).objectReferenceValue == shader);
    }

    /// <summary>Batch: refresh jobs, halal systems and detail in the saved map scene (-executeMethod DetailBuilder.EnsureAndSave).</summary>
    public static void EnsureAndSave()
    {
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath);
        VehiclePrefabBuilder.SideLamps();
        SliceTrafficBuilder.Ensure();
        JobBuilder.Ensure();
        HalalBuilder.Ensure();
        Ensure();
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    /// <summary>The atlas is newer than every chunk and the road data.</summary>
    static bool AtlasUpToDate()
    {
        if (!File.Exists(MapAtlasBuilder.AtlasPath)) return false;
        var t = File.GetLastWriteTimeUtc(MapAtlasBuilder.AtlasPath);
        return Directory.GetFiles(IslamabadSliceBuilder.ChunkFolder).Where(f => f.EndsWith(".fbx") || f.EndsWith(".json"))
            .All(f => File.GetLastWriteTimeUtc(f) < t)
            && File.GetLastWriteTimeUtc("Assets/Editor/MapAtlasBuilder.cs") < t;
    }
}

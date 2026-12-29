using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The neighbourhood masjids (Tools/landmarks/build_masjids.py): puts each model on its own footprint in
/// place of the plain block that stood there (BuildingDetailPostprocessor leaves those out at import), and
/// gives each a few worshippers around the prayer times (MasjidLife). Faisal Masjid is a landmark of its own.
/// </summary>
public static class MasjidBuilder
{
    public const string Folder = "Assets/Art/Landmarks/Masjids", Data = Folder + "/masjids.json", Mats = "Assets/Materials/Landmarks";
    public const string RootName = "Neighbourhood masjids";

    [Serializable]
    public class Spec
    {
        public string id, name, urdu, style;
        public float x, z, width, depth, yaw;
        public float[] remove;
        /// <summary>The way the gate looks, and across to its right.</summary>
        public Vector3 Out => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        public Vector3 Side => Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        /// <summary>A point of the plot: across (-1 to 1) and from the gate (0) to the back (1).</summary>
        public Vector3 At(float across, float back) => new Vector3(x, 0f, z) + Side * (across * width * 0.5f) + Out * (depth * (0.5f - back));
        /// <summary>Depth of the courtyard (as in build_masjids.py).</summary>
        public float Courtyard => Mathf.Min(Mathf.Max(6f, depth * 0.42f), 17f);
    }

    [Serializable] class Sheet { public Spec[] masjids = Array.Empty<Spec>(); }
    static Spec[] all;
    static DateTime read;

    public static Spec[] All
    {
        get
        {
            var t = File.Exists(Data) ? File.GetLastWriteTimeUtc(Data) : default;
            if (all == null || t != read) { read = t; all = File.Exists(Data) ? JsonUtility.FromJson<Sheet>(File.ReadAllText(Data)).masjids : Array.Empty<Spec>(); }
            return all;
        }
    }

    /// <summary>This plain building (its middle, measured two ways) stands where a masjid's own model goes.</summary>
    public static bool Replaces(Vector3 middle, Vector3 centre)
    {
        foreach (var m in All)
            for (int i = 0; i + 1 < m.remove.Length; i += 2)
            {
                var at = new Vector2(m.remove[i], m.remove[i + 1]);
                if ((new Vector2(middle.x, middle.z) - at).magnitude < 5f || (new Vector2(centre.x, centre.z) - at).magnitude < 5f) return true;
            }
        return false;
    }

    /// <summary>Adds each masjid's own ground, so that praying in its courtyard counts as praying there.</summary>
    public static List<Prayers.Masjid> WithPlots(List<Prayers.Masjid> list)
    {
        foreach (var m in list)
        {
            var s = All.FirstOrDefault(a => a.name == m.name);
            if (s == null) continue;
            m.plot = new Vector2(s.x, s.z);
            m.plotRadius = Mathf.Min(s.width, s.depth) * 0.5f;
        }
        return list;
    }

    static Material Mat(string name, Color c, float metal, float gloss)
    {
        if (!AssetDatabase.IsValidFolder(Mats)) AssetDatabase.CreateFolder("Assets/Materials", "Landmarks");
        string path = $"{Mats}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
        m.color = c; m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", gloss);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Dictionary<string, Material> Materials()
    {
        var sign = Mat("Landmark masjid sign", Color.white, 0f, 0.35f);
        sign.mainTexture = DetailBuilder.Sheet("Assets/Art/Signs/MasjidSigns.png", TextureImporterFormat.BC7);
        sign.EnableKeyword("_EMISSION");
        sign.SetTexture("_EmissionMap", sign.mainTexture);
        sign.SetColor("_EmissionColor", Color.white * 0.12f);              // a lit board: readable at night, not glaring by day
        sign.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return new Dictionary<string, Material>
        {
            ["Landmark masjid wall"] = Mat("Landmark masjid wall", new Color(0.90f, 0.88f, 0.82f), 0f, 0.25f),
            ["Landmark marble shade"] = Mat("Landmark masjid trim", new Color(0.70f, 0.68f, 0.63f), 0f, 0.3f),
            ["Landmark courtyard paving"] = Mat("Landmark masjid paving", new Color(0.72f, 0.69f, 0.63f), 0f, 0.3f),
            ["Landmark dark glazing"] = Mat("Landmark masjid windows", new Color(0.05f, 0.08f, 0.09f), 0.1f, 0.85f),
            ["Landmark gold"] = Mat("Landmark masjid gold", new Color(0.85f, 0.64f, 0.22f), 0.9f, 0.7f),
            ["Landmark masjid dome"] = Mat("Landmark masjid dome", new Color(0.09f, 0.40f, 0.24f), 0f, 0.65f),
            ["Landmark masjid sign"] = sign,
            ["Landmark masjid door"] = Mat("Landmark masjid door", new Color(0.30f, 0.17f, 0.09f), 0f, 0.4f),
        };
    }

    static GameObject Model(Spec s, Dictionary<string, Material> mats)
    {
        string fbx = $"{Folder}/Masjid_{s.id}.fbx";
        var imp = AssetImporter.GetAtPath(fbx) as ModelImporter;
        if (!imp) return null;
        bool changed = !imp.bakeAxisConversion || !imp.addCollider;
        imp.bakeAxisConversion = true; imp.addCollider = true; imp.importAnimation = false;
        imp.animationType = ModelImporterAnimationType.None;
        imp.importCameras = imp.importLights = false;
        foreach (var (name, m) in mats)
        {
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), name);
            if (imp.GetExternalObjectMap().TryGetValue(id, out var now) && now == m) continue;
            imp.AddRemap(id, m);
            changed = true;
        }
        if (changed) imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
    }

    static float Ground(float x, float z)
    {
        float best = float.NaN;
        foreach (var h in Physics.RaycastAll(new Vector3(x, 1500f, z), Vector3.down, 3000f, ~0, QueryTriggerInteraction.Ignore))
        {
            string n = h.collider.name;
            if (n.StartsWith("Chunk_") && (n.EndsWith("_Ground") || n.EndsWith("_Green") || n.EndsWith("_Paths")) && (float.IsNaN(best) || h.point.y > best)) best = h.point.y;
        }
        return best;
    }

    /// <summary>Places all of them in the open scene (again) and checks each place. True when everything fits.</summary>
    internal static bool Ensure(StringBuilder log)
    {
        bool ok = true;
        void Check(bool c, string what)
        {
            log?.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}");
            ok &= c;
            if (!c && log == null) Debug.LogWarning("MasjidBuilder: " + what);
        }
        var old = GameObject.Find(RootName);
        if (old) Object.DestroyImmediate(old);
        var root = new GameObject(RootName);
        var life = root.AddComponent<MasjidLife>();
        var mats = Materials();
        Physics.SyncTransforms();
        foreach (var s in All)
        {
            var model = Model(s, mats);
            if (!model) { Check(false, $"{s.name}: model missing"); continue; }
            // the floor is level with the highest ground under it; foundations and steps reach down to the rest
            float high = float.MinValue, low = float.MaxValue;
            int blocks = 0, roads = 0, points = 0;
            for (float a = -1f; a <= 1.001f; a += 0.1f)
                for (float b = 0f; b <= 1.001f; b += 0.05f)
                {
                    var p = s.At(a, b);
                    float y = Ground(p.x, p.z);
                    if (float.IsNaN(y)) continue;
                    points++;
                    high = Mathf.Max(high, y); low = Mathf.Min(low, y);
                    if (Mathf.Abs(a) > 0.95f || b < 0.03f || b > 0.97f) continue;
                    if (SliceGeo.SurfacesY(p.x, p.z, n => n.StartsWith("Chunk_") && n.EndsWith("_Buildings")).Count > 0) blocks++;
                    if (SliceGeo.SurfacesY(p.x, p.z, n => n.EndsWith("_Roads")).Count > 0) roads++;
                }
            var go = new GameObject(s.name);
            go.transform.SetParent(root.transform, false);
            PrefabUtility.InstantiatePrefab(model, go.transform);
            go.transform.position = new Vector3(s.x, high + 0.02f, s.z);
            foreach (var c in go.GetComponentsInChildren<MeshCollider>()) c.name = $"Masjid_{s.id}_Buildings";      // (the rules for buildings hold for it)
            foreach (var t in go.GetComponentsInChildren<Transform>())
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
            Check(points > 300 && high - low < 2.6f && blocks == 0 && roads == 0,
                  $"{s.name}: on its footprint, {s.width:0} x {s.depth:0} m, ground {high - low:0.0} m uneven; points in another building {blocks}, on a road {roads}");
            float mr = s.width < 22f ? 0.62f : 0.8f;                        // the minaret (as in build_masjids.py)
            life.yards.Add(new MasjidLife.Yard
            {
                name = s.name, gate = s.At(0f, 0f) + Vector3.up * (high + 0.17f) - s.Out * 1.2f,
                middle = s.At(0f, (0.9f + s.Courtyard) * 0.5f / s.depth) + Vector3.up * (high + 0.19f),
                side = s.Side, inward = -s.Out, half = new Vector2(s.width * 0.5f - 1.9f, (s.Courtyard - 3.5f) * 0.5f),
                minaret = s.At(-(s.width * 0.5f - mr * 1.6f) / (s.width * 0.5f), (s.Courtyard - mr * 1.7f) / s.depth),
            });
        }
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        life.people = net ? net.people.Where(p => p && p.name.StartsWith("Man")).ToArray() : Array.Empty<GameObject>();
        life.player = Object.FindFirstObjectByType<PlayerDriver>();
        EditorUtility.SetDirty(life);
        Physics.SyncTransforms();
        return ok;
    }
}

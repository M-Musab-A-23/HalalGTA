using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Puts StreetLife into the map scene and makes the meshes of its parked cars: each from the farthest detail
/// level of the vehicle model, with the colours of its parts in the vertices and four simple wheels, so that a
/// parked car is one mesh and all of them share one material.
/// </summary>
public static class StreetLifeBuilder
{
    const string Folder = "Assets/Art/Vehicles/Parked";
    static readonly (string model, float weight)[] Kinds =
        { ("Mehrbaan800", 3f), ("Sitara660", 3f), ("Shaheen16", 2.5f), ("Rawal18", 1.5f), ("Kohistan", 1.5f), ("Pothohar", 1f), ("Dhoke", 1.2f) };

    internal static StreetLife Ensure(SliceNetwork net)
    {
        var life = net.GetComponent<StreetLife>();
        if (!life) life = net.gameObject.AddComponent<StreetLife>();
        life.network = net;
        life.parkedMaterial = ParkedMaterial();
        life.carsNear = 18; life.peopleNear = 26;
        life.parkedKinds = Kinds.Select(k => Kind(k.model, k.weight)).Where(k => k != null).ToArray();
        EditorUtility.SetDirty(life);
        return life;
    }

    /// <summary>The one-mesh copy of a vehicle: for parked cars, and for the shadows of the driven ones. Null for models with a rider.</summary>
    internal static Mesh MeshOf(string model)
    {
        string prefabPath = $"Assets/Prefabs/Vehicles/{model}.prefab", meshPath = $"{Folder}/{model}.asset";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (!prefab || !Kinds.Any(k => k.model == model)) return null;
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        string fbx = $"Assets/Art/Vehicles/{model}/{model}.fbx";
        if (!mesh || System.IO.File.GetLastWriteTimeUtc(meshPath) < System.IO.File.GetLastWriteTimeUtc(fbx)) mesh = Bake(prefab, meshPath, mesh);
        return mesh;
    }

    internal static Material ParkedMaterial()
    {
        const string path = "Assets/Materials/Vehicles/Parked car.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m) { m = new Material(Shader.Find("Margalla/Parked car")); AssetDatabase.CreateAsset(m, path); }
        m.enableInstancing = true;
        return m;
    }

    static StreetLife.ParkedKind Kind(string model, float weight)
    {
        var mesh = MeshOf(model);
        if (!mesh) return null;
        return new StreetLife.ParkedKind { name = model, mesh = mesh, size = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Vehicles/{model}.prefab").GetComponent<BoxCollider>().size, weight = weight };
    }

    static Mesh Bake(GameObject prefab, string path, Mesh into)
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Art/Vehicles", "Parked");
        var go = Object.Instantiate(prefab);
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var tri = new List<int>();
        var body = go.GetComponentsInChildren<MeshFilter>(true).First(f => f.name.EndsWith("_Body_LOD2"));
        var mesh = body.sharedMesh;
        var mats = body.GetComponent<Renderer>().sharedMaterials;
        var mv = mesh.vertices; var mn = mesh.normals;
        var to = body.transform.localToWorldMatrix;
        bool mirrored = to.determinant < 0f;
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            var m = mats[Mathf.Min(s, mats.Length - 1)];
            string name = m ? m.name : "";
            // the glass is dark here: nothing behind it, or under the car, is ever seen
            if (name.StartsWith("Interior") || name.StartsWith("Bench") || name.StartsWith("Brake") || name == "Exhaust steel") continue;
            // alpha: 1 paint, 0.5 glossy, 0 dull (ParkedCar.shader)
            Color col = name.StartsWith("Paint") ? new Color(1f, 1f, 1f, 1f)
                : name.StartsWith("Glass") ? new Color(0.03f, 0.04f, 0.05f, 0.5f)
                : name is "Chrome" or "Lamp reflector" or "Lamp lens" or "LED white" ? new Color(0.72f, 0.73f, 0.74f, 0.5f)
                : name is "Lamp lens red" or "LED red" ? new Color(0.45f, 0.03f, 0.03f, 0.5f)
                : name is "Lamp lens amber" or "LED amber" ? new Color(0.75f, 0.38f, 0.05f, 0.5f)
                : name == "Number plate" ? new Color(0.85f, 0.85f, 0.82f, 0f)
                : m && m.HasProperty("_Color") ? new Color(m.color.r, m.color.g, m.color.b, 0f) : new Color(0.05f, 0.05f, 0.05f, 0f);
            var map = new Dictionary<int, int>();
            var t = mesh.GetTriangles(s);
            for (int i = 0; i < t.Length; i++)
            {
                int src = t[mirrored ? i - i % 3 + (2 - i % 3) : i];
                if (!map.TryGetValue(src, out int dst))
                {
                    map[src] = dst = v.Count;
                    v.Add(to.MultiplyPoint3x4(mv[src]));
                    n.Add(to.MultiplyVector(mn[src]).normalized);
                    c.Add(col);
                }
                tri.Add(dst);
            }
        }
        foreach (var w in go.GetComponentsInChildren<WheelCollider>(true))
            Wheel(w.transform.position - Vector3.up * w.suspensionDistance * 0.5f, w.radius, w.transform.position.x > 0f ? 1f : -1f, v, n, c, tri);
        // stands on the ground: the lowest point of the wheels at 0
        float low = v.Min(p => p.y);
        for (int i = 0; i < v.Count; i++) v[i] -= Vector3.up * low;
        Object.DestroyImmediate(go);
        var made = into ? into : new Mesh();
        made.Clear();
        made.name = System.IO.Path.GetFileNameWithoutExtension(path) + " parked";
        if (v.Count > 65000) made.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        made.SetVertices(v); made.SetNormals(n); made.SetColors(c); made.SetTriangles(tri, 0);
        made.RecalculateBounds();
        MeshUtility.Optimize(made);
        if (!into) AssetDatabase.CreateAsset(made, path);
        EditorUtility.SetDirty(made);
        AssetDatabase.SaveAssets();
        return made;
    }

    /// <summary>A tyre and a plain wheel disc.</summary>
    static void Wheel(Vector3 at, float r, float side, List<Vector3> v, List<Vector3> n, List<Color> c, List<int> tri)
    {
        const int steps = 14;
        const float half = 0.085f;
        Color tyre = new(0.03f, 0.03f, 0.032f, 0f), disc = new(0.42f, 0.43f, 0.45f, 0f);
        Vector3 outward = Vector3.right * side;
        void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 na, Vector3 nb, Color col)
        {
            int i = v.Count;
            v.AddRange(new[] { a, b, d, e }); n.AddRange(new[] { na, nb, nb, na });
            for (int k = 0; k < 4; k++) c.Add(col);
            bool flip = Vector3.Dot(Vector3.Cross(b - a, d - a), na + nb) < 0f;
            tri.AddRange(flip ? new[] { i, i + 2, i + 1, i, i + 3, i + 2 } : new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        for (int k = 0; k < steps; k++)
        {
            Vector3 R(int j) { float a = j * Mathf.PI * 2f / steps; return new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a)); }
            Vector3 p = R(k), q = R(k + 1), o = at + outward * half, i = at - outward * half;
            Quad(i + p * r, i + q * r, o + q * r, o + p * r, p, q, tyre);
            Quad(o + p * r, o + q * r, o + q * r * 0.66f, o + p * r * 0.66f, outward, outward, tyre);
            Quad(o + p * r * 0.66f, o + q * r * 0.66f, o + q * 0.01f, o + p * 0.01f, outward, outward, disc);
        }
    }
}

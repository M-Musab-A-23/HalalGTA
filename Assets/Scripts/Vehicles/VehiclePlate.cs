using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// The vehicle's number, written on its blank plates when the game starts. Every vehicle has a number of
/// its own, which stays the same as long as the game runs (cars that traffic moves elsewhere keep theirs).
/// The numbers are made up: Pakistani plates have no MGL series and no number that begins with 0. All plates
/// share one material, and the lettering is only drawn near the camera.
/// </summary>
public class VehiclePlate : MonoBehaviour
{
    public Material letters;
    [Tooltip("Letters are drawn within this distance of the camera (m).")]
    public float distance = 45f;

    public string Number { get; private set; }

    const string Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    const int Columns = 8, Rows = 5;
    static readonly HashSet<string> taken = new();

    MeshRenderer text;
    float nextLook;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ForgetAll() => taken.Clear();

    void Start() => Make();

    /// <summary>The series a vehicle belongs to.</summary>
    static string Series(string vehicle, System.Random rng) =>
        vehicle.Contains("ambulance") ? "MGA" : vehicle.Contains("Bus") ? "MGB" : vehicle.Contains("Rickshaw") ? "MGR" :
        vehicle.Contains("Shahbaz") ? "MGM" : vehicle.Contains("Dhoke") ? "MGV" : new[] { "MGL", "MGK", "MGS" }[rng.Next(3)];

    /// <summary>A number nobody has yet: the same vehicle gets the same one each time, unless it is taken.</summary>
    public static string Next(string vehicle, int seed)
    {
        var rng = new System.Random(seed);
        for (int i = 0; ; i++)
        {
            string n = $"{Series(vehicle, rng)} {rng.Next(1, 1000):0000}";
            if (taken.Add(n) || i > 5000) return n;
        }
    }

    static int Hash(string s) { unchecked { int h = 23; foreach (char c in s) h = h * 31 + c; return h; } }

    /// <summary>Chooses the number and writes it on the plates (Start; editor tests call it).</summary>
    public void Make()
    {
        if (Number != null) return;
        var car = GetComponent<CarController>();
        var ai = GetComponent<TrafficAgent>();
        string kind = car ? car.displayName : name;
        Number = Next(kind, ai && ai.seed != 0 ? ai.seed : Hash(kind + name));
        var anchors = GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("PlateAnchor_")).ToList();
        if (anchors.Count == 0 || !letters) return;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
        foreach (var a in anchors)
        {
            var m = Regex.Match(a.name, @"PlateAnchor_(F|R)_(\d+)x(\d+)");
            if (!m.Success) continue;
            Vector3 outward = m.Groups[1].Value == "F" ? transform.forward : -transform.forward, up = transform.up, right = Vector3.Cross(outward, up);
            Write(Number, a.position + outward * 0.002f, right, up, outward, int.Parse(m.Groups[2].Value) / 1000f, int.Parse(m.Groups[3].Value) / 1000f, v, uv, n, tri);
        }
        var go = new GameObject("Plate numbers");
        if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
        go.transform.SetPositionAndRotation(transform.position, transform.rotation);
        go.transform.SetParent(anchors[0].parent, true);              // (leans with a bike)
        for (int i = 0; i < v.Count; i++) { v[i] = go.transform.InverseTransformPoint(v[i]); n[i] = go.transform.InverseTransformDirection(n[i]); }
        var mesh = new Mesh { name = Number };
        mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n); mesh.SetTriangles(tri, 0);
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        text = go.AddComponent<MeshRenderer>();
        text.sharedMaterial = letters;
        text.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        text.receiveShadows = false;
        nextLook = Random.value * 0.5f;                               // not all in the same frame
    }

    /// <summary>One quad for each letter, as large as the plate allows. right: to the reader's right.</summary>
    static void Write(string s, Vector3 middle, Vector3 right, Vector3 up, Vector3 outward, float width, float height, List<Vector3> v, List<Vector2> uv, List<Vector3> n, List<int> tri)
    {
        const float cell = 64f / 96f, step = 0.80f;                   // a letter's cell, and how far to the next (of its width)
        float tall = height * 0.98f, wide = tall * cell * step;
        float all = s.Length * wide;
        if (all > width * 0.94f) { float k = width * 0.94f / all; tall *= k; wide *= k; all *= k; }
        float half = tall * cell * 0.5f;
        for (int i = 0; i < s.Length; i++)
        {
            int c = Chars.IndexOf(s[i]);
            if (c < 0) continue;
            Vector3 at = middle + right * (-all * 0.5f + (i + 0.5f) * wide);
            int b = v.Count;
            v.Add(at - right * half - up * tall * 0.5f); v.Add(at - right * half + up * tall * 0.5f);
            v.Add(at + right * half + up * tall * 0.5f); v.Add(at + right * half - up * tall * 0.5f);
            float u0 = c % Columns / (float)Columns, v1 = 1f - c / Columns / (float)Rows, u1 = u0 + 1f / Columns, v0 = v1 - 1f / Rows;
            uv.Add(new Vector2(u0, v0)); uv.Add(new Vector2(u0, v1)); uv.Add(new Vector2(u1, v1)); uv.Add(new Vector2(u1, v0));
            for (int k = 0; k < 4; k++) n.Add(outward);
            tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
        }
    }

    void Update()
    {
        if (!text || Time.time < nextLook) return;
        nextLook = Time.time + 0.4f;
        var cam = Camera.main;
        bool near = cam && (cam.transform.position - transform.position).sqrMagnitude < distance * distance;
        if (text.enabled != near) text.enabled = near;
    }

    void OnDestroy()
    {
        if (text && text.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh) { if (Application.isPlaying) Destroy(f.sharedMesh); else DestroyImmediate(f.sharedMesh); }
    }
}

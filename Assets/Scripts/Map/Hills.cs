using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The Margalla Hills behind the city: three ridges along the north-west, north and north-east, as they
/// stand seen from sectors F-6 and F-7, the highest a little west of north. Only a backdrop: its shader
/// draws it at the end of the view, round whatever camera is looking (see Hills.shader).
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class Hills : MonoBehaviour
{
    [Tooltip("Keeps the shader in the build and holds the colours.")]
    public Material material;

    /// <summary>Degrees from north where the ridge runs out: west-south-west and east.</summary>
    public const float West = -112f, East = 84f;
    public const int Ridges = 3;

    static readonly int Light = Shader.PropertyToID("_HillLight"), Sun = Shader.PropertyToID("_HillSun");
    Mesh mesh;

    void Awake() => Make();
    void OnDestroy() { if (mesh) { if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh); } }

    /// <summary>Height of a ridge (0 near, 2 far) in degrees above the horizon, seen from the city.</summary>
    public static float Height(int ridge, float degrees)
    {
        float t = Mathf.InverseLerp(West, East, degrees);
        float ends = Mathf.SmoothStep(0f, 1f, t / 0.22f) * Mathf.SmoothStep(0f, 1f, (1f - t) / 0.26f);
        float seed = 11.3f + ridge * 37.7f;
        float Noise(float f) => Mathf.PerlinNoise(seed + (degrees + 180f) * f, seed * 0.37f);
        float shape = Noise(0.035f) * 0.55f + Noise(0.11f) * 0.28f + Noise(0.42f) * 0.12f + Noise(1.4f) * 0.05f;
        float crest = Mathf.Exp(-Mathf.Pow((degrees + 18f) / 62f, 2f));          // highest behind Faisal Masjid
        float top = ridge switch { 0 => 3.6f, 1 => 6.2f, _ => 8.4f };
        return ends * top * (0.45f + 0.55f * crest) * (0.55f + 0.75f * shape);
    }

    /// <summary>Builds the ridges (Awake; editor tests call it).</summary>
    public void Make()
    {
        if (mesh) return;
        const int rows = 9;
        const float step = 0.4f;
        int columns = Mathf.CeilToInt((East - West) / step) + 1;
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var uv2 = new List<Vector2>(); var tri = new List<int>();
        for (int r = Ridges - 1; r >= 0; r--)                      // far to near: later ones cover earlier ones
            for (int c = 0; c < columns; c++)
            {
                float a = Mathf.Min(East, West + c * step), h = Height(r, a), az = a * Mathf.Deg2Rad;
                for (int k = 0; k < rows; k++)
                {
                    float up = Mathf.Lerp(-3f, h, k / (float)(rows - 1)) * Mathf.Deg2Rad;
                    v.Add(new Vector3(Mathf.Sin(az) * Mathf.Cos(up), Mathf.Sin(up), Mathf.Cos(az) * Mathf.Cos(up)));
                    uv.Add(new Vector2(a, h > 0.01f ? Mathf.Clamp01(up * Mathf.Rad2Deg / h) : 0f));
                    uv2.Add(new Vector2(r / (float)(Ridges - 1), 0f));
                    if (c == 0 || k == 0) continue;
                    int i = v.Count - 1;
                    tri.Add(i); tri.Add(i - 1); tri.Add(i - rows);
                    tri.Add(i - 1); tri.Add(i - rows - 1); tri.Add(i - rows);
                }
            }
        mesh = new Mesh { name = "Margalla Hills" };
        mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetUVs(1, uv2); mesh.SetTriangles(tri, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);           // (the vertices are directions: never cull it)
        if (!Application.isPlaying) mesh.hideFlags = HideFlags.HideAndDontSave;
        GetComponent<MeshFilter>().sharedMesh = mesh;
        var m = GetComponent<MeshRenderer>();
        m.sharedMaterial = material;
        m.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        m.receiveShadows = false;
        m.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        m.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    /// <summary>The light on the slopes, from DayNight: warm and low at dusk, almost none at night.</summary>
    public static void Shine(Color sun, float strength, Color sky, Vector3 toSun, float night)
    {
        Color c = sun * (strength * 0.75f) + sky * 0.55f;
        Shader.SetGlobalVector(Light, new Vector4(c.r, c.g, c.b, 1f) * Mathf.Lerp(1f, 0.3f, night));
        Vector2 flat = new Vector2(toSun.x, toSun.z).normalized;
        Shader.SetGlobalVector(Sun, new Vector4(flat.x, flat.y, 1f - Mathf.Clamp01(toSun.y), 0f));
    }
}

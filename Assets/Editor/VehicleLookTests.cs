using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests of what the vehicles look like: the indicators, each rendered on every model.
/// Reports in Verification/Vehicles. Batch: -executeMethod VehicleLookTests.RunAll
/// </summary>
public static class VehicleLookTests
{
    internal const string Folder = "Verification/Vehicles";
    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

    static bool Report(string title, string file, Action body)
    {
        log = new StringBuilder();
        ok = true;
        try { body(); }
        catch (Exception e) { Check(false, "stopped by an error: " + e); }
        Directory.CreateDirectory(Folder);
        log.Insert(0, $"{title} - {(ok ? "PASS" : "FAIL")}  ({DateTime.Now:yyyy-MM-dd HH:mm})\n");
        File.WriteAllText($"{Folder}/{file}", log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    public static void RunAll()
    {
        bool all = IndicatorTests();
        if (Application.isBatchMode) EditorApplication.Exit(all ? 0 : 2);
    }

    internal static GameObject[] Prefabs() => AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" })
        .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).OrderBy(p => p.name).ToArray();

    static Bounds BoundsOf(GameObject go)
    {
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>A flat picture of the vehicle from in front (dir forward) or behind.</summary>
    static Color[] Picture(Camera cam, RenderTexture rt, Texture2D read, Bounds b, Vector3 dir)
    {
        cam.transform.SetPositionAndRotation(b.center + dir * (b.extents.z + 5f), Quaternion.LookRotation(-dir));
        cam.orthographicSize = Mathf.Max(b.extents.y, b.extents.x) * 1.05f;
        cam.Render();
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        return read.GetPixels();
    }

    /// <summary>
    /// The indicators as seen: every model is drawn from in front and behind with the indicators off, left,
    /// right and hazard, and the pixels that light up must be on the right side of the car.
    /// </summary>
    internal static bool IndicatorTests() => Report("Indicator lamps test", "IndicatorTest.txt", () =>
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const int size = 512;
        var rt = new RenderTexture(size, size, 24);
        var read = new Texture2D(size, size, TextureFormat.RGB24, false);
        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.targetTexture = rt;
        cam.farClipPlane = 60f;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.25f, 0.25f, 0.25f);
        var prefabs = Prefabs();
        Check(prefabs.Length == 10, $"{prefabs.Length} vehicle models");
        foreach (var p in prefabs)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(p);
            var lights = go.GetComponent<VehicleLights>();
            lights.Init();
            var b = BoundsOf(go);
            void Set(VehicleLights.Indicator what, float time)
            {
                lights.indicator = what;
                lights.Refresh(time);
                foreach (var l in go.GetComponentsInChildren<Light>()) l.enabled = false;        // the lamp glass itself, not the glow round it
            }
            string seen = "";
            bool good = true;
            foreach (var (dir, from) in new[] { (Vector3.forward, "front"), (Vector3.back, "rear") })
            {
                Set(VehicleLights.Indicator.Off, 0f);
                var off = Picture(cam, rt, read, b, dir);
                (int left, int right) Lit()
                {
                    var now = Picture(cam, rt, read, b, dir);
                    int l = 0, r = 0;
                    for (int i = 0; i < now.Length; i++)
                    {
                        if (now[i].r - off[i].r < 0.15f) continue;
                        // seen from the front, the car's left is on the right of the picture
                        bool rightHalf = i % size >= size / 2;
                        if (rightHalf == (dir == Vector3.forward)) l++; else r++;
                    }
                    return (l, r);
                }
                Set(VehicleLights.Indicator.Left, 0f); var left = Lit();
                bool leftFlags = lights.LeftLit && !lights.RightLit;
                Set(VehicleLights.Indicator.Right, 0f); var right = Lit();
                bool rightFlags = !lights.LeftLit && lights.RightLit;
                Set(VehicleLights.Indicator.Hazard, 0f); var both = Lit();
                File.WriteAllBytes($"{Folder}/indicator_{p.name}_{from}.png", read.EncodeToPNG());
                Set(VehicleLights.Indicator.Hazard, 0.5f / lights.blinkHz + 0.01f); var dark = Lit();
                good &= left.left > 3 && left.right == 0 && right.right > 3 && right.left == 0 && both.left > 3 && both.right > 3 && dark == (0, 0) && leftFlags && rightFlags;
                seen += $"  {from}: Left {left.left}/{left.right}, Right {right.left}/{right.right}, Hazard {both.left}/{both.right}, between flashes {dark.left}/{dark.right}";
            }
            Check(good, $"{p.name} (lit pixels left/right){seen}");
            Object.DestroyImmediate(go);
        }
        cam.targetTexture = null;
        rt.Release();
        Object.DestroyImmediate(read);
    });
}

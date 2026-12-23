using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Turns the landmark models (Tools/landmarks/build_landmarks.py) into prefabs and checks them:
/// size, height, orientation against the OpenStreetMap footprints, solid colliders, materials.
/// The models are built in map orientation, so a prefab is placed at its map position unrotated.
/// Batch: Unity -batchmode -quit -projectPath . -executeMethod LandmarkBuilder.BuildAndTest
/// </summary>
public static class LandmarkBuilder
{
    const string Art = "Assets/Art/Landmarks", Prefabs = "Assets/Prefabs/Landmarks";
    const string Report = "Verification/Landmarks/LandmarkTest.txt";

    [MenuItem("Margalla Drive/Map/Build Landmarks")]
    public static void BuildAndTest()
    {
        bool ok = Run();
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 2);
    }

    internal static bool Run()
    {
        var log = new StringBuilder();
        bool ok = true;
        void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

        Directory.CreateDirectory(Prefabs);
        AssetDatabase.Refresh();
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        foreach (var name in new[] { "FaisalMasjid", "PakistanMonument" })
        {
            string fbx = $"{Art}/{name}.fbx";
            var imp = AssetImporter.GetAtPath(fbx) as ModelImporter;
            if (!imp) { Check(false, $"{name}: model missing ({fbx})"); continue; }
            imp.bakeAxisConversion = true;
            imp.addCollider = true;
            imp.importAnimation = false;
            imp.animationType = ModelImporterAnimationType.None;
            imp.importCameras = imp.importLights = false;
            imp.SaveAndReimport();

            var root = new GameObject(name) { isStatic = true };
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), root.transform);
            foreach (var t in root.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, $"{Prefabs}/{name}.prefab", InteractionMode.AutomatedAction);
            Physics.SyncTransforms();

            var rs = root.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            int tris = root.GetComponentsInChildren<MeshFilter>().Sum(m => m.sharedMesh.triangles.Length / 3);
            log.AppendLine($"INFO  {name}: {tris} triangles, {b.size.x:0} x {b.size.z:0} m, top {b.max.y:0.0} m, foundations to {b.min.y:0.0} m");
            Check(tris < 30000, $"{name}: triangle budget ({tris} < 30000)");
            Check(rs.SelectMany(r => r.sharedMaterials).All(m => m && m.name.StartsWith("Landmark")), $"{name}: every material present");
            Check(root.GetComponentsInChildren<MeshCollider>().Length > 0, $"{name}: solid (mesh colliders)");

            float Top(float x, float z) => Physics.Raycast(new Vector3(x, 300f, z), Vector3.down, out var hit, 600f) ? hit.point.y : float.NaN;
            if (name == "FaisalMasjid")
            {
                // OSM minaret outlines, relative to the middle of their square (Unity X = east, Z = north).
                var minarets = new[] { new Vector2(-34f, -56f), new Vector2(57f, -34f), new Vector2(33f, 57f), new Vector2(-56f, 34f) };
                foreach (var m in minarets)
                {
                    float best = 0f;
                    for (float dx = -3f; dx <= 3f; dx += 0.25f)
                        for (float dz = -3f; dz <= 3f; dz += 0.25f) best = Mathf.Max(best, Top(m.x + dx, m.y + dz));
                    Check(best > 84f && best < 92f, $"{name}: minaret at its mapped place ({m.x:0},{m.y:0}), {best:0} m high");
                }
                float hall = Top(0.6f, 0.6f);
                Check(hall > 38f && hall < 46f, $"{name}: prayer hall roof {hall:0.0} m at the middle");
                var pool = Quaternion.Euler(0f, -13.6f, 0f) * new Vector3(122f, 0f, 0f);
                float water = Top(pool.x, pool.z);
                Check(water > 0.5f && water < 1.5f, $"{name}: courtyard pool on the east side ({water:0.0} m)");
                Shot(new Vector3(230f, 34f, -120f), new Vector3(0f, 32f, 0f), $"Verification/Landmarks/Unity_{name}.png");
            }
            else
            {
                Check(b.max.y > 17f && b.max.y < 19.5f, $"{name}: {b.max.y:0.0} m high (published 18 m)");
                float star = Top(0f, 0f);
                Check(star > 1f && star < 1.5f, $"{name}: star platform in the middle ({star:0.0} m)");
                int large = Enumerable.Range(0, 4).Count(k => Petal(45f + 90f * k) > 15f), small = Enumerable.Range(0, 4).Count(k => Petal(90f * k) is > 8f and < 14f);
                Check(large == 4 && small == 3, $"{name}: {large} large and {small} small petals (need 4 and 3)");
                Shot(new Vector3(12f, 7f, -62f), new Vector3(0f, 8f, 0f), $"Verification/Landmarks/Unity_{name}.png");
                float Petal(float deg)
                {
                    float best = 0f;
                    for (float r = 12f; r < 26f; r += 0.1f) best = Mathf.Max(best, Top(r * Mathf.Cos(deg * Mathf.Deg2Rad), r * Mathf.Sin(deg * Mathf.Deg2Rad)));
                    return best;
                }
            }
            Object.DestroyImmediate(root);
        }
        AssetDatabase.SaveAssets();
        log.Insert(0, $"Landmark test - {(ok ? "PASS" : "FAIL")}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(Report));
        File.WriteAllText(Report, log.ToString());
        Debug.Log(log.ToString());
        return ok;
    }

    static void Shot(Vector3 from, Vector3 at, string path)
    {
        var cam = new GameObject("tmp cam").AddComponent<Camera>();
        cam.fieldOfView = 50f;
        cam.farClipPlane = 3000f;
        cam.transform.position = from;
        cam.transform.LookAt(at);
        var rt = new RenderTexture(1600, 900, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(cam.gameObject);
    }
}

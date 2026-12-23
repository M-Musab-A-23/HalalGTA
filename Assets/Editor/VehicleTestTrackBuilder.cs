using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds a flat test track with every vehicle prefab, renders a preview and
/// runs an edit-mode physics drive test for each car.
/// </summary>
public static class VehicleTestTrackBuilder
{
    const string ScenePath = "Assets/Scenes/VehicleTestTrack.unity";

    [MenuItem("Margalla Drive/Vehicles/Build Vehicle Test Track")]
    public static void Build()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.15f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.7f, 0.82f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.45f, 0.42f);
        RenderSettings.ambientGroundColor = new Color(0.2f, 0.19f, 0.17f);

        var asphalt = MakeMaterial("Assets/Materials/Track asphalt.mat", new Color(0.17f, 0.17f, 0.18f), 0.15f);
        var paintLine = MakeMaterial("Assets/Materials/Track line paint.mat", new Color(0.92f, 0.9f, 0.82f), 0.3f);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Track";
        ground.transform.localScale = new Vector3(600f, 1f, 600f);
        ground.transform.position = new Vector3(0f, -0.5f, 250f);
        ground.GetComponent<Renderer>().sharedMaterial = asphalt;
        for (int i = 0; i < 60; i++)
        {
            foreach (float x in new[] { -3.5f, 3.5f })
            {
                var dash = GameObject.CreatePrimitive(PrimitiveType.Cube);
                dash.name = "LaneDash";
                Object.DestroyImmediate(dash.GetComponent<Collider>());
                dash.transform.SetParent(ground.transform.parent, false);
                dash.transform.position = new Vector3(x, 0.005f, -20f + i * 9f);
                dash.transform.localScale = new Vector3(0.15f, 0.01f, 4.5f);
                dash.GetComponent<Renderer>().sharedMaterial = paintLine;
            }
        }

        var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Vehicles" })
            .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
        var cars = new CarController[prefabs.Length];
        for (int i = 0; i < prefabs.Length; i++)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i]);
            go.transform.position = new Vector3((i - (prefabs.Length - 1) / 2f) * 7f, 0.05f, 0f);
            cars[i] = go.GetComponent<CarController>();
        }

        var cam = new GameObject("Main Camera");
        cam.tag = "MainCamera";
        var camera = cam.AddComponent<Camera>();
        camera.fieldOfView = 55f;
        cam.AddComponent<AudioListener>();
        var follow = cam.AddComponent<CarCameraFollow>();
        var switcher = new GameObject("VehicleSwitcher").AddComponent<VehicleSwitcher>();
        switcher.cars = cars;
        switcher.cameraFollow = follow;

        // Far enough back to show the whole row, however many vehicles there are.
        cam.transform.position = new Vector3(0f, 1.6f + prefabs.Length * 0.45f, -prefabs.Length * 4.2f);
        cam.transform.LookAt(new Vector3(0f, 0.7f, 0f));
        Render(camera, "Verification/Unity/VehicleLineup.png");

        EditorSceneManager.SaveScene(scene, ScenePath);
        var scenes = EditorBuildSettings.scenes.ToList();
        if (!scenes.Any(s => s.path == ScenePath))
        {
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
        DriveTest(cars);
        EditorSceneManager.OpenScene(ScenePath);
    }

    [MenuItem("Margalla Drive/Vehicles/Run Vehicle Drive Test")]
    public static void DriveTestOpenScene()
    {
        DriveTest(Object.FindObjectsByType<CarController>(FindObjectsSortMode.None));
    }

    static void DriveTest(CarController[] cars)
    {
        var log = new StringBuilder();
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        foreach (var car in cars)
        {
            Vector3 start = car.transform.position;
            Quaternion startRot = car.transform.rotation;
            car.Prepare();
            const float dt = 0.02f;
            for (int i = 0; i < 100; i++) { car.throttle = 0; car.brake = 1; car.Step(); Physics.Simulate(dt); }   // settle
            float settledY = car.transform.position.y;
            float t0Forward = Vector3.Dot(car.transform.position - start, car.transform.forward);
            for (int i = 0; i < 400; i++) { car.throttle = 1; car.brake = 0; car.steer = 0; car.Step(); Physics.Simulate(dt); }
            float speed = car.SpeedKmh;
            float straight = Vector3.Dot(car.transform.position - start, startRot * Vector3.forward) - t0Forward;
            float drift = Vector3.Dot(car.transform.position - start, startRot * Vector3.right);
            float upright = Vector3.Dot(car.transform.up, Vector3.up);
            // Add the turn up step by step: comparing only start and end hides anything past 180 degrees.
            float turned = 0f, sideG = 0f;
            for (int i = 0; i < 150; i++)
            {
                Vector3 was = car.transform.forward;
                car.throttle = 0.4f; car.steer = 1; car.Step(); Physics.Simulate(dt);
                float step = Vector3.SignedAngle(Vector3.ProjectOnPlane(was, Vector3.up), Vector3.ProjectOnPlane(car.transform.forward, Vector3.up), Vector3.up);
                turned += step;
                if (i >= 50) sideG += car.SpeedKmh / 3.6f * step * Mathf.Deg2Rad / dt / 9.81f / 100f;   // average over the last 2 s
            }
            float uprightTurn = Vector3.Dot(car.transform.up, Vector3.up), lean = car.LeanDegrees;
            for (int i = 0; i < 300; i++) { car.throttle = 0; car.steer = 0; car.brake = 1; car.Step(); Physics.Simulate(dt); }
            float stopped = car.SpeedKmh;
            bool pass = straight > 30f && speed > 40f && upright > 0.95f && uprightTurn > 0.9f && turned > 20f && stopped < 3f
                        && (!car.twoWheeler || (lean > 5f && lean <= car.maxLean + 0.1f && sideG < 1f));   // steering right: a bike leans right
            log.AppendLine($"{car.displayName}: {(pass ? "PASS" : "FAIL")}  settled y={settledY:0.000}  8 s full throttle -> " +
                           $"{speed:0} km/h over {straight:0.0} m (sideways drift {drift:0.00} m), upright={upright:0.000}, " +
                           $"turned {turned:0} deg in 3 s (upright {uprightTurn:0.00}{(car.twoWheeler ? $", leaning {lean:0} deg right" : "")}, {sideG:0.0} g), after braking {stopped:0.0} km/h");
            car.transform.SetPositionAndRotation(start, startRot);
            car.Body.linearVelocity = Vector3.zero;
            car.Body.angularVelocity = Vector3.zero;
            car.throttle = car.steer = car.brake = 0;
        }
        Physics.simulationMode = previous;
        Directory.CreateDirectory("Verification/Unity");
        File.WriteAllText("Verification/Unity/VehicleDriveTest.txt", log.ToString());
    }

    static Material MakeMaterial(string path, Color color, float gloss)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat) return mat;
        mat = new Material(Shader.Find("Standard")) { color = color };
        mat.SetFloat("_Glossiness", gloss);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static void Render(Camera camera, string path)
    {
        var rt = new RenderTexture(1600, 900, 24);
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        tex.Apply();
        camera.targetTexture = null;
        RenderTexture.active = null;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
    }
}

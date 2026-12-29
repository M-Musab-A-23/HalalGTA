using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests of the world round the streets: the neighbourhood masjids, the Margalla Hills, the shop signs,
/// and streets that stay busy near the player. Reports and pictures in Verification/World.
/// Batch: -executeMethod WorldTests.RunAll
/// </summary>
public static partial class WorldTests
{
    internal const string Folder = "Verification/World";
    static StringBuilder log;
    static bool ok;
    static void Check(bool c, string what) { log.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}"); ok &= c; }

    static void Info(string what) => log.AppendLine($"INFO  {what}");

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
        bool all = MasjidTests() & HillTests() & SignTests() & StreetLifeTests() & SoundTests();
        if (Application.isBatchMode) EditorApplication.Exit(all ? 0 : 2);
    }

    static Camera cam;
    static RenderTexture rt;

    static void Eye(int w = 1280, int h = 720)
    {
        var main = Camera.main;
        cam = new GameObject("Test camera").AddComponent<Camera>();
        rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 1200f; cam.fieldOfView = 58f;
        if (main) cam.clearFlags = main.clearFlags;
    }

    static Color[] Shoot(string file)
    {
        cam.Render();
        var read = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        RenderTexture.active = rt;
        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        read.Apply();
        RenderTexture.active = null;
        if (file != null) { Directory.CreateDirectory(Folder); File.WriteAllBytes($"{Folder}/{file}", read.EncodeToPNG()); }
        var px = read.GetPixels();
        Object.DestroyImmediate(read);
        return px;
    }

    static SliceNetwork Open(bool people = false)
    {
        EditorSceneManager.OpenScene(IslamabadSliceBuilder.ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        net.Build(null, null, people);
        Physics.SyncTransforms();
        return net;
    }

    // ================================================================== masjids
    internal static bool MasjidTests() => Report("Neighbourhood masjids test", "MasjidTest.txt", () =>
    {
        var net = Open(true);
        try
        {
            var prayers = Object.FindFirstObjectByType<Prayers>();
            int placed = prayers.Setup(net.Built.footways, null);
            var root = GameObject.Find(MasjidBuilder.RootName);
            var life = root ? root.GetComponent<MasjidLife>() : null;
            Check(root && life && MasjidBuilder.All.Length == 10 && root.transform.childCount == 10, $"{(root ? root.transform.childCount : 0)} of 10 neighbourhood masjids in the scene (Faisal Masjid is the eleventh)");
            if (!root || !life) return;
            ok &= MasjidBuilder.Ensure(log);
            root = GameObject.Find(MasjidBuilder.RootName);
            life = root.GetComponent<MasjidLife>();
            var d = Object.FindFirstObjectByType<PlayerDriver>();
            var pc = d.GetComponent<PlayerCharacter>();
            pc.Init();
            prayers.player = d;
            foreach (var s in MasjidBuilder.All)
            {
                var place = prayers.Places.FirstOrDefault(p => p.name == s.name);
                var yard = life.yards.First(y => y.name == s.name);
                Vector3 gate = s.At(0f, 0f);
                float far = place != null ? SliceGeo.Flat(place.point - gate).magnitude : float.NaN;
                Check(far < 25f, $"{s.name}: the prayer point is {far:0} m from the gate");
                // in through the gate: nothing solid in the way from outside to the rows, at the height of a chest
                Vector3 from = yard.gate + s.Out * 1.6f + Vector3.up * 1.2f, to = yard.gate - s.Out * 1.5f + Vector3.up * 1.2f;
                Check(!Physics.SphereCast(from, 0.3f, (to - from).normalized, out var hit, (to - from).magnitude, ~0, QueryTriggerInteraction.Ignore), $"{s.name}: the gate is open{(hit.collider ? " (" + hit.collider.name + ")" : "")}");
                pc.Teleport(yard.middle, Quaternion.identity);
                Check(prayers.AtMasjid(out var here) && here.name == s.name, $"{s.name}: praying in the courtyard is praying there");
                // the model shows its name
                Check(root.transform.Find(s.name).GetComponentsInChildren<Renderer>().Any(r => r.sharedMaterials.Any(m => m && m.name == "Landmark masjid sign" && m.mainTexture)), $"{s.name}: has its name board");
            }

            // ---- worshippers
            pc.Teleport(d.transform.position + Vector3.right * 300f, Quaternion.identity);      // (the player is not one of them)
            var day = PrayerTimes.For(new DateTime(2026, 12, 24));
            Check(MasjidLife.Stage(day, day.dhuhr - 1.0) < 0f && MasjidLife.Stage(day, day.dhuhr - 0.1) == 0f && MasjidLife.Stage(day, day.dhuhr + 0.1) == 1f && MasjidLife.Stage(day, day.dhuhr + 0.35) == 2f && MasjidLife.Stage(day, day.dhuhr + 1.0) < 0f,
                  "people come a quarter of an hour before a prayer, pray, and leave");
            Check(life.people.Length > 0, $"{life.people.Length} models of men for the rows");
            for (int i = 0; i < life.yards.Count; i++)
            {
                life.Show(i, 1f, true);
                life.Pose(2f, 1f);
                var bodies = life.transform.Cast<Transform>().Where(t => t.name.StartsWith("Worshipper")).ToList();
                float tight = bodies.SelectMany((a, k) => bodies.Skip(k + 1).Select(b => (a.position - b.position).magnitude)).DefaultIfEmpty(9f).Min();
                bool inWall = bodies.Any(b => Physics.CheckSphere(b.position + Vector3.up * 1f, 0.22f, ~0, QueryTriggerInteraction.Ignore));
                Check(bodies.Count >= 7 && tight > 0.75f && !inWall, $"{life.yards[i].name}: {bodies.Count} at Jumu'ah in rows, {tight:0.00} m apart{(inWall ? ", someone in a wall" : "")}");
            }
            life.Show(0, -1f, false);
            Check(life.Present == 0, "nobody there between prayers");

            // ---- pictures
            Eye();
            foreach (var (id, stage) in new[] { ("JinnahAvenue", 1f), ("Street61", 1f), ("Street38", 0f), ("KohsarRoad", 1f), ("Street11", 0f), ("CollegeRoad", 1f), ("Street20", 1f), ("Street37", 1f), ("Street50", 0f), ("Street34G7", 1f) })
            {
                var s = MasjidBuilder.All.First(m => m.id == id);
                int i = life.yards.FindIndex(y => y.name == s.name);
                life.Show(i, stage, false);
                life.Pose(2f, stage);
                Vector3 g = life.yards[i].gate;
                cam.transform.position = g + s.Out * 15f + s.Side * 9f + Vector3.up * 5.5f;
                cam.transform.LookAt(g - s.Out * 6f + Vector3.up * 3.2f);
                Shoot($"masjid_{id}.png");
            }
            life.Clear();
        }
        finally { net.Clear(); }
    });

    // ================================================================== the Margalla Hills
    internal static bool HillTests() => Report("Margalla Hills test", "HillTest.txt", () =>
    {
        var net = Open();
        var sd = Object.FindFirstObjectByType<StreetDetail>();
        var dn = Object.FindFirstObjectByType<DayNight>();
        try
        {
            var hills = Object.FindFirstObjectByType<Hills>();
            Check(hills && hills.material && hills.material.shader.name == "Margalla/Hills" && AssetDatabase.Contains(hills.material), "the hills are in the scene, their shader kept by a material");
            if (!hills) return;
            hills.Make();
            sd.Build();
            float north = Enumerable.Range(-40, 60).Max(a => Hills.Height(2, a));
            Check(north is > 5f and < 11f && Hills.Height(2, Hills.West) < 0.01f && Hills.Height(2, Hills.East) < 0.01f, $"highest in the north ({north:0.0} degrees), running out in the west and east");
            Eye();
            cam.transform.position = new Vector3(-200f, 0f, -300f);
            cam.transform.position = new Vector3(-200f, SliceBenchmark.GroundY(-200f, -300f) + 45f, -300f);
            foreach (var (hour, tag) in new[] { (11f, "day"), (17.05f, "dusk"), (22f, "night") })
            {
                dn.fixedHour = hour;
                dn.ApplyNow();
                // what the hills change in the picture, looking each way
                float Share(float yaw, string file, out float lower, out Color colour)
                {
                    cam.transform.rotation = Quaternion.Euler(-4f, yaw, 0f);
                    hills.GetComponent<MeshRenderer>().enabled = false;
                    var without = Shoot(null);
                    hills.GetComponent<MeshRenderer>().enabled = true;
                    var with = Shoot(file);
                    int n = 0; Color sum = Color.black; int top = 0;
                    for (int i = 0; i < with.Length; i++)
                    {
                        Color a = with[i], b = without[i];
                        if (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.02f) continue;
                        n++; sum += a; top = Mathf.Max(top, i / 1280);
                    }
                    lower = top; colour = n > 0 ? sum / n : Color.black;
                    return n / (float)with.Length;
                }
                float ahead = Share(-15f, $"hills_{tag}.png", out _, out var c);
                float behind = Share(165f, null, out _, out _);
                Check(ahead > (tag == "night" ? 0.01f : 0.04f) && behind < 0.002f, $"{tag}: the hills fill {ahead * 100f:0.0} % of the view north, {behind * 100f:0.0} % south; colour {c.r:0.00} {c.g:0.00} {c.b:0.00}");
            }
            // they never cover anything of the city: a building in front stays as it is
            dn.fixedHour = 11f; dn.ApplyNow();
            cam.transform.rotation = Quaternion.Euler(35f, -15f, 0f);
            hills.GetComponent<MeshRenderer>().enabled = false;
            var ground = Shoot(null);
            hills.GetComponent<MeshRenderer>().enabled = true;
            var same = Shoot(null);
            Check(ground.Zip(same, (a, b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g)).Max() < 0.01f, "the city is drawn over them");
            // they do not move when the camera does
            cam.transform.rotation = Quaternion.Euler(-14f, -15f, 0f);      // the lowest third of this picture is the city
            var here = Shoot(null);
            cam.transform.position += new Vector3(300f, 120f, -200f);
            var there = Shoot(null);
            int moved = 0;
            for (int i = 1280 * 250; i < here.Length; i++) if (Mathf.Abs(here[i].g - there[i].g) > 0.08f) moved++;
            Check(moved < here.Length * 0.04f, $"the ridge stays put as the camera moves ({moved * 100f / here.Length:0.0} % of the picture changed)");
            cam.transform.position = new Vector3(-2300f, SliceBenchmark.GroundY(-2300f, 1100f) + 14f, 1060f);
            cam.transform.LookAt(new Vector3(-2610f, 95f, 1160f));
            Shoot("hills_faisal.png");
        }
        finally { dn.fixedHour = -1f; Shader.SetGlobalFloat("_Night", 0f); sd.Clear(); net.Clear(); }
    });

    // ================================================================== shop signs
    internal static bool SignTests() => Report("Shop signs test", "SignTest.txt", () =>
    {
        var facade = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Map/Map facade.mat");
        var sheet = facade ? facade.GetTexture("_Signs") as Texture2D : null;
        Check(sheet && sheet.width == 2048 && sheet.height == 2048 && sheet.mipmapCount > 8 && sheet.format == TextureFormat.BC4, $"the sheet of names is on the facades: {(sheet ? $"{sheet.width} x {sheet.height}, {sheet.format}, {sheet.mipmapCount} sizes, {UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(sheet) / 1048576f:0.0} MB" : "none")}");
        var net = Open();
        var dn = Object.FindFirstObjectByType<DayNight>();
        try
        {
            // the shops across from the car park where the game starts
            var d = Object.FindFirstObjectByType<PlayerDriver>();
            Eye(1920, 1080);
            Vector3 at = d.transform.position + Vector3.up * 2.4f;
            float best = 0f; Vector3 look = Vector3.forward, wall = at;
            for (int a = 0; a < 360; a += 4)
            {
                Vector3 dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                if (Physics.Raycast(at, dir, out var hit, 60f) && hit.collider.name.EndsWith("_Buildings") && !hit.collider.name.StartsWith("Masjid") && Vector3.Dot(hit.normal, -dir) > 0.97f)
                {
                    float score = 60f - hit.distance;
                    if (score > best) { best = score; look = -hit.normal; wall = hit.point; }
                }
            }
            cam.transform.position = wall - look * 9f + Vector3.up * 0.4f;
            cam.transform.rotation = Quaternion.LookRotation(look);
            dn.fixedHour = 11f; dn.ApplyNow();
            Shoot("signs_day.png");
            cam.transform.position = wall - look * 7f - Vector3.Cross(Vector3.up, look) * 9f + Vector3.up * 0.2f;
            cam.transform.rotation = Quaternion.LookRotation(look + Vector3.Cross(Vector3.up, look) * 0.9f);
            Shoot("signs_side.png");
            dn.fixedHour = 21f; dn.ApplyNow();
            Shoot("signs_night.png");
            string shader = File.ReadAllText("Assets/Shaders/Facade.shader");
            Check(shader.Contains("tex2Dgrad(_Signs") && shader.Contains("cid2 * 63.999"), "one name for each shop, chosen by the shop");
            Check(best > 0f, "a row of shops found for the pictures (signs_*.png)");
        }
        finally { dn.fixedHour = -1f; Shader.SetGlobalFloat("_Night", 0f); net.Clear(); }
    });
}

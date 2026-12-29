using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>The synthesised sounds, how they follow driving and the time of day, and the volume settings.</summary>
public static partial class WorldTests
{
    public static void RunSound()
    {
        bool pass = SoundTests();
        if (Application.isBatchMode) EditorApplication.Exit(pass ? 0 : 2);
    }

    static float Loudness(float[] d, int from, int n) { double s = 0; for (int i = from; i < from + n && i < d.Length; i++) s += d[i] * d[i]; return (float)Math.Sqrt(s / Math.Max(1, n)); }

    static void Wav(string file, float[] d)
    {
        using var w = new BinaryWriter(File.Create(file));
        w.Write("RIFF".ToCharArray()); w.Write(36 + d.Length * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Synth.Rate); w.Write(Synth.Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(d.Length * 2);
        foreach (var x in d) w.Write((short)(Mathf.Clamp(x, -1f, 1f) * 32000f));
    }

    internal static bool SoundTests() => Report("Sound test", "SoundTest.txt", () =>
    {
        // ---- every sound: heard, not clipped, no offset, and loops without a click
        Directory.CreateDirectory(Folder);
        foreach (var (name, make, loop) in new (string, Func<float[]>, bool)[]
        {
            ("engine", Synth.Engine, true), ("rolling", Synth.Rolling, true), ("skid", Synth.Skid, true), ("horn", Synth.Horn, true), ("city", Synth.City, true), ("crickets", Synth.Crickets, true),
            ("knock", Synth.Impact, false), ("step", () => Synth.Step(1), false), ("bird 0", () => Synth.Bird(0), false), ("bird 3", () => Synth.Bird(3), false), ("click", () => Synth.Click(true), false),
        })
        {
            var d = make();
            Wav($"{Folder}/sound_{name.Replace(" ", "")}.wav", d);
            float peak = d.Max(x => Mathf.Abs(x)), rms = Loudness(d, 0, d.Length), mean = Mathf.Abs(d.Average());
            // the jump over the seam against the largest jump anywhere in the sound
            float seam = Mathf.Abs(d[0] - d[^1]), jump = 0f;
            for (int i = 1; i < d.Length; i++) jump = Mathf.Max(jump, Mathf.Abs(d[i] - d[i - 1]));
            bool clean = loop ? seam <= jump * 1.05f : Mathf.Abs(d[0]) < 0.05f && Mathf.Abs(d[^1]) < 0.05f;
            Check(peak is > 0.2f and <= 0.95f && rms > 0.01f && mean < 0.02f && clean && d.All(x => !float.IsNaN(x)), $"{name}: {d.Length / (float)Synth.Rate:0.00} s, peak {peak:0.00}, loudness {rms:0.000}, {(loop ? $"seam {seam:0.000} (largest step inside {jump:0.000})" : $"starts and ends silent")}");
        }

        // ---- the engine follows speed and throttle
        float idle = CitySound.Revs(0f, 0f, 145f), gas = CitySound.Revs(0f, 1f, 145f), low = 9f, high = 0f; int changes = 0; float last = idle;
        for (float v = 0f; v <= 145f; v += 0.5f)
        {
            float r = CitySound.Revs(v, 0.6f, 145f);
            low = Mathf.Min(low, r); high = Mathf.Max(high, r);
            if (r < last - 0.3f) changes++;
            last = r;
        }
        Check(gas > idle && CitySound.Revs(20f, 0.5f, 145f) > idle && low >= 0.5f && high <= 3f && changes == 4, $"engine: idles at {idle * 1500f:0} a minute, up to {high * 1500f:0}, through five gears ({changes} changes)");

        // ---- day and night
        var (hd, bd, cd) = CitySound.Mix(0f); var (hn, bn, cn) = CitySound.Mix(1f);
        Check(hd > hn && bd == 1f && bn == 0f && cd == 0f && cn > 0.1f, "birds and more traffic hum by day, crickets by night");

        // ---- in the scene
        var net = Open();
        var spawner = net.spawner;
        try
        {
            var sound = Object.FindFirstObjectByType<CitySound>();
            Check(sound && Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length == 1, "the sounds and one listener are in the scene");
            if (!sound) return;
            sound.Make();
            Check(sound.LoopsForTest.All(s => s && s.clip && s.loop && !s.playOnAwake), "all loops ready");
            spawner.spawned.Clear();
            spawner.Spawn();
            sound.ListenForTest(spawner);
            // gather ten cars round one place
            for (int i = 0; i < 10; i++) spawner.spawned[i].transform.position = new Vector3(i * 5f, 0f, 0f);
            for (int i = 10; i < spawner.spawned.Count; i++) spawner.spawned[i].transform.position = new Vector3(500f + i * 10f, 0f, 0f);
            sound.PickNearest(Vector3.zero);
            Check(sound.Heard == CitySound.Pool, $"ten cars near, {sound.Heard} heard: a pool of {CitySound.Pool}");
            sound.PickNearest(new Vector3(0f, 0f, 3000f));
            Check(sound.Heard == 0, "far from any car, none");

            // ---- the volumes
            UseSoundSettings();
            Check(GameSettings.Current.masterVolume == 100 && GameSettings.Current.effectsVolume == 80 && GameSettings.Current.ambienceVolume == 70, "volumes to begin with: 100, 80 and 70 %");
            var menu = Object.FindFirstObjectByType<GameMenu>();
            menu.Show(GameMenu.Page.Settings);
            void Change(string start, int dir) { menu.Select(start); var it = menu.Items()[menu.Selected]; if (it.Can(dir)) it.change(dir); }
            for (int i = 0; i < 12; i++) Change("Effects volume", -1);
            Change("Volume", -1); Change("Surroundings volume", 1);
            Check(GameSettings.Current.effectsVolume == 0 && CitySound.Effects == 0f && GameSettings.Current.masterVolume == 90 && GameSettings.Current.ambienceVolume == 80, $"changed in the settings: {string.Join(", ", menu.Items().Where(i => i.text.ToLower().Contains("volume")).Select(i => i.text))}");
            Check(!menu.Items().First(i => i.text.StartsWith("Effects volume")).Can(-1), "and stop at silence");
            menu.Back();
            var kept = GameSettings.Load(GameSettings.Path, out _);
            Check(kept.effectsVolume == 0 && kept.masterVolume == 90, "kept in the settings file");
            File.WriteAllText(GameSettings.Path, "{\"version\": 2, \"masterVolume\": 900, \"effectsVolume\": -4}");
            kept = GameSettings.Load(GameSettings.Path, out _);
            Check(kept.masterVolume == 100 && kept.effectsVolume == 0 && kept.ambienceVolume == 70, "values out of range are set back within it; an older file gets the defaults");
            string code = File.ReadAllText("Assets/Scripts/Sound/CitySound.cs");
            Check(code.Contains("AudioListener.pause = still") && code.Contains("menu.ignoreListenerPause = true"), "the world is silent under the menus and the full map; the menu's own ticks are not");
            Check(GameKeys.Clashes(GameKeys.Act.Horn, GameKeys.Of(GameKeys.Act.Horn)).Count == 0, $"the horn has a key of its own ({GameKeys.Name(GameKeys.Act.Horn)})");
            Check(AssetDatabase.FindAssets("t:AudioClip").Length == 0, "no recordings and no music in the project");
        }
        finally
        {
            GameMenu.Current?.Close();
            GameSettings.PathOverride = null; GameSettings.Current = null;
            foreach (var a in spawner.spawned.ToList()) if (a) Object.DestroyImmediate(a.gameObject);
            spawner.spawned.Clear();
            net.Clear();
        }
    });

    static void UseSoundSettings()
    {
        string path = Path.GetFullPath($"{Folder}/test_settings.json");
        if (File.Exists(path)) File.Delete(path);
        GameSettings.PathOverride = path;
        GameSettings.Current = GameSettings.Load(path, out _);
    }
}

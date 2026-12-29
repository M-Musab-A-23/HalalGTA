using System;
using System.IO;
using UnityEngine;

/// <summary>
/// The player's settings, kept in margalla_settings.json beside the save (margalla_settings_editor.json
/// in the editor). Separate from the save, so starting a new game keeps them. Missing or unreadable ->
/// defaults. Apply() puts them into effect.
/// </summary>
[Serializable]
public class GameSettings
{
    /// <summary>2: the default nisab became the official 2026 figure.</summary>
    public const int CurrentVersion = 2;
    public int version = CurrentVersion;
    /// <summary>Unity quality level index; -1 keeps the project's default.</summary>
    public int quality = -1;
    public bool fullScreen = true;
    public float mouseSpeed = 2.4f;
    public bool invertMouseY;
    public bool prayerReminders = true;
    public int reminderMinutes = 10;
    public bool hanafiAsr = true;
    public bool realPrayerTimes;
    public float dayMinutes = 48f;
    public long nisab = Giving.DefaultNisab;
    /// <summary>Volume of everything, of the effects (engine, tyres, knocks, steps, menus) and of the surroundings (city, birds, crickets), in percent.</summary>
    public int masterVolume = 100, effectsVolume = 80, ambienceVolume = 70;
    /// <summary>Size of all text on screen, in percent.</summary>
    public int textSize = 100;
    /// <summary>The keys the player has changed (GameKeys).</summary>
    public string[] keys = Array.Empty<string>();
    /// <summary>First-time hints already shown, one bit each (FirstHints).</summary>
    public int hintsSeen;

    public static readonly int[] ReminderChoices = { 5, 10, 15, 20 };
    public static readonly float[] DayChoices = { 24f, 48f, 96f };
    public static readonly int[] TextChoices = { 100, 125, 150 };

    public const string FileName = "margalla_settings.json", EditorFileName = "margalla_settings_editor.json";
    public static string PathOverride;
    public static string Path => !string.IsNullOrEmpty(PathOverride) ? PathOverride
        : System.IO.Path.Combine(Application.persistentDataPath, Application.isEditor ? EditorFileName : FileName);

    static GameSettings current;
    /// <summary>The settings in use (loaded on first use).</summary>
    public static GameSettings Current { get { if (current == null) Current = Load(Path, out _); return current; } set { current = value; GameKeys.Load(value?.keys); } }

    public static GameSettings Load(string path, out string note)
    {
        try
        {
            if (!File.Exists(path)) { note = "no settings file, defaults"; return new GameSettings(); }
            string text = File.ReadAllText(path);
            var s = JsonUtility.FromJson<GameSettings>(text);
            if (s == null) { note = "unreadable, defaults"; return new GameSettings(); }
            if (!text.Contains("\"version\"")) s.version = 1;
            s.Migrate();
            s.Clamp();
            note = "loaded";
            return s;
        }
        catch (Exception e) { note = $"unreadable ({e.GetType().Name}), defaults"; return new GameSettings(); }
    }

    /// <summary>Brings an older settings file up to date. Only a nisab still at the old default moves; one the player chose stays.</summary>
    void Migrate()
    {
        if (version < 2 && nisab == Giving.OldDefaultNisab) nisab = Giving.DefaultNisab;
        version = CurrentVersion;
    }

    public const float MinMouse = 0.5f, MaxMouse = 6f;
    public const long MinNisab = 10000, MaxNisab = 10000000, NisabStep = 10000;

    /// <summary>The next nisab up or down: multiples of Rs 10,000, with the official figure as a stop of its own.</summary>
    public static long NextNisab(long now, int dir)
    {
        const long own = Giving.DefaultNisab;
        long next = dir > 0 ? (now / NisabStep + 1) * NisabStep : ((now + NisabStep - 1) / NisabStep - 1) * NisabStep;
        if (dir > 0 ? now < own && own < next : next < own && own < now) next = own;
        return Math.Clamp(next, MinNisab, MaxNisab);
    }

    public bool Save(string path, out string error)
    {
        error = null;
        string tmp = path + ".tmp";
        try
        {
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    /// <summary>Keeps every value within what the menu offers.</summary>
    public void Clamp()
    {
        quality = Mathf.Clamp(quality, -1, Mathf.Max(0, QualitySettings.names.Length - 1));
        mouseSpeed = Mathf.Clamp(mouseSpeed, MinMouse, MaxMouse);
        if (Array.IndexOf(ReminderChoices, reminderMinutes) < 0) reminderMinutes = 10;
        if (Array.IndexOf(DayChoices, dayMinutes) < 0) dayMinutes = 48f;
        nisab = Math.Clamp(nisab, MinNisab, MaxNisab);
        if (Array.IndexOf(TextChoices, textSize) < 0) textSize = 100;
        masterVolume = Mathf.Clamp(masterVolume, 0, 100);
        effectsVolume = Mathf.Clamp(effectsVolume, 0, 100);
        ambienceVolume = Mathf.Clamp(ambienceVolume, 0, 100);
        keys ??= Array.Empty<string>();
    }

    /// <summary>Puts the settings into effect in the running game.</summary>
    public void Apply()
    {
        Clamp();
        // in play mode only: in the editor this would change the project's own quality setting
        if (Application.isPlaying && quality >= 0 && quality != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(quality, true);
        if (Application.isPlaying && !Application.isEditor && Screen.fullScreen != fullScreen) Screen.fullScreen = fullScreen;
        foreach (var f in UnityEngine.Object.FindObjectsByType<FootCamera>(FindObjectsSortMode.None)) { f.mouseSpeed = mouseSpeed; f.invertY = invertMouseY; }
        var p = Prayers.Current;
        if (p)
        {
            p.reminders = prayerReminders;
            p.leadMinutes = reminderMinutes;
            p.asrRule = hanafiAsr ? PrayerTimes.AsrRule.Hanafi : PrayerTimes.AsrRule.Standard;
            p.realReminders = realPrayerTimes;
        }
        var c = GameClock.Current;
        if (c) c.dayMinutes = dayMinutes;
        var h = Halal.Current;
        if (h) h.nisab = nisab;
    }
}

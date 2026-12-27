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
    public int version = 1;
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

    public static readonly int[] ReminderChoices = { 5, 10, 15, 20 };
    public static readonly float[] DayChoices = { 24f, 48f, 96f };

    public const string FileName = "margalla_settings.json", EditorFileName = "margalla_settings_editor.json";
    public static string PathOverride;
    public static string Path => !string.IsNullOrEmpty(PathOverride) ? PathOverride
        : System.IO.Path.Combine(Application.persistentDataPath, Application.isEditor ? EditorFileName : FileName);

    static GameSettings current;
    /// <summary>The settings in use (loaded on first use).</summary>
    public static GameSettings Current { get => current ??= Load(Path, out _); set => current = value; }

    public static GameSettings Load(string path, out string note)
    {
        try
        {
            if (!File.Exists(path)) { note = "no settings file, defaults"; return new GameSettings(); }
            var s = JsonUtility.FromJson<GameSettings>(File.ReadAllText(path));
            if (s == null) { note = "unreadable, defaults"; return new GameSettings(); }
            s.Clamp();
            note = "loaded";
            return s;
        }
        catch (Exception e) { note = $"unreadable ({e.GetType().Name}), defaults"; return new GameSettings(); }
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
        mouseSpeed = Mathf.Clamp(mouseSpeed, 0.5f, 6f);
        if (Array.IndexOf(ReminderChoices, reminderMinutes) < 0) reminderMinutes = 10;
        if (Array.IndexOf(DayChoices, dayMinutes) < 0) dayMinutes = 48f;
        nisab = Math.Clamp(nisab, 10000L, 10000000L);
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

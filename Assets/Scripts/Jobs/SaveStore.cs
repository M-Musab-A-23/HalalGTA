using System;
using System.IO;
using UnityEngine;

/// <summary>
/// What is kept between sessions. Version 2 adds the game clock, zakat and sadaqah, and the prayer and
/// mission record; a version 1 save loads with those at their starting values.
/// </summary>
[Serializable]
public class SaveData
{
    public const int Current = 2;
    public int version = Current;
    public long wallet;
    public int trust = Trust.Start;
    public int jobsDone;
    /// <summary>Which route is offered next (the loop goes on where it stopped).</summary>
    public int nextRoute;

    /// <summary>Game clock: DateTime day number (0 = not saved yet) and minutes after midnight.</summary>
    public int clockDay;
    public double clockMinute;
    public Giving giving = new();
    public int prayed, prayedAtMasjid;
    /// <summary>Prayers already prayed on the saved day and the day before ("day:prayer").</summary>
    public string[] prayersDone = Array.Empty<string>();
    public int ambulanceRuns, rescues, communityJobs, missionsFailed;
}

/// <summary>
/// The save file: JSON in Application.persistentDataPath (margalla_save.json; margalla_save_editor.json
/// when playing in the editor, so trying things there leaves the game's save alone). Written to a
/// temporary file first, which then replaces the old one, so a crash mid-write cannot leave half a save.
/// A missing or unreadable file gives a fresh start, never an error; an unreadable one is kept as .bad
/// (.bad.2, .bad.3... when there is one already). The last good save before the current one is kept as
/// .bak, and Restore brings it back.
/// The path can be set with -margalla-save "file", or by tests through PathOverride.
/// </summary>
public static class SaveStore
{
    public const string FileName = "margalla_save.json", EditorFileName = "margalla_save_editor.json";
    public const string Flag = "-margalla-save";

    /// <summary>When set, every load and save uses this file (tests).</summary>
    public static string PathOverride;

    public static string DefaultPath => System.IO.Path.Combine(Application.persistentDataPath, Application.isEditor ? EditorFileName : FileName);

    public static string Path => !string.IsNullOrEmpty(PathOverride) ? PathOverride : FromArgs(Environment.GetCommandLineArgs()) ?? DefaultPath;

    /// <summary>The file named after -margalla-save, if any.</summary>
    public static string FromArgs(string[] args)
    {
        int i = Array.IndexOf(args, Flag);
        return i >= 0 && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) ? args[i + 1] : null;
    }

    /// <summary>The frame-rate benchmark plays no jobs and neither reads nor writes the save.</summary>
    public static bool Allowed(string[] args) => Array.IndexOf(args, "-margalla-bench") < 0;

    /// <summary>What a load found.</summary>
    public enum Status { Missing, Loaded, Repaired, Unreadable }

    public static string BackupOf(string path) => path + ".bak";

    /// <summary>Reads the save; anything wrong with it gives the starting values. Note says what happened.</summary>
    public static SaveData Load(string path, out string note) => Load(path, out _, out _, out note);

    /// <summary>The same, with what was found and the name of the copy an unreadable save was kept as (null: none).</summary>
    public static SaveData Load(string path, out Status status, out string badCopy, out string note)
    {
        var d = Read(path, out status, out string why);
        badCopy = null;
        if (status == Status.Unreadable)
        {
            badCopy = Keep(path);
            note = $"the save could not be read{(why != null ? $" ({why})" : "")}, starting fresh{(badCopy != null ? $" (kept as {System.IO.Path.GetFileName(badCopy)})" : "")}";
        }
        else note = status switch
        {
            Status.Missing => "no save yet, starting fresh",
            Status.Repaired => "loaded, values out of range set back within it",
            _ => "loaded",
        };
        return d;
    }

    /// <summary>Reads a save file without touching anything on disk.</summary>
    static SaveData Read(string path, out Status status, out string why)
    {
        why = null;
        try
        {
            if (!File.Exists(path)) { status = Status.Missing; return new SaveData(); }
            string text = File.ReadAllText(path);
            SaveData d = null;
            try { d = string.IsNullOrWhiteSpace(text) ? null : JsonUtility.FromJson<SaveData>(text); }
            catch (Exception) { d = null; }
            if (d == null || d.version < 1 || !text.TrimStart().StartsWith("{")) { status = Status.Unreadable; return new SaveData(); }
            d.giving ??= new Giving();
            d.prayersDone ??= Array.Empty<string>();
            bool fixedUp = d.wallet < 0 || d.trust < Trust.Min || d.trust > Trust.Max || d.jobsDone < 0 || d.nextRoute < 0
                           || d.clockDay < 0 || d.clockMinute < 0 || d.clockMinute >= 1440 || double.IsNaN(d.clockMinute)
                           || d.giving.zakatPaid < 0 || d.giving.sadaqahGiven < 0 || d.prayed < 0 || d.prayedAtMasjid < 0
                           || d.ambulanceRuns < 0 || d.rescues < 0 || d.communityJobs < 0 || d.missionsFailed < 0;
            d.wallet = Math.Max(0L, d.wallet);
            d.trust = Mathf.Clamp(d.trust, Trust.Min, Trust.Max);
            d.jobsDone = Math.Max(0, d.jobsDone);
            d.nextRoute = Math.Max(0, d.nextRoute);
            d.clockDay = Math.Max(0, d.clockDay);
            d.clockMinute = double.IsNaN(d.clockMinute) ? 0 : Math.Clamp(d.clockMinute, 0, 1439.99);
            d.giving.zakatPaid = Math.Max(0L, d.giving.zakatPaid);
            d.giving.sadaqahGiven = Math.Max(0L, d.giving.sadaqahGiven);
            d.prayed = Math.Max(0, d.prayed);
            d.prayedAtMasjid = Math.Clamp(d.prayedAtMasjid, 0, d.prayed);
            d.ambulanceRuns = Math.Max(0, d.ambulanceRuns); d.rescues = Math.Max(0, d.rescues);
            d.communityJobs = Math.Max(0, d.communityJobs); d.missionsFailed = Math.Max(0, d.missionsFailed);
            status = fixedUp ? Status.Repaired : Status.Loaded;
            return d;
        }
        catch (Exception e)
        {
            why = e.GetType().Name;
            status = Status.Unreadable;
            return new SaveData();
        }
    }

    static bool Good(string path) { Read(path, out var s, out _); return s is Status.Loaded or Status.Repaired; }

    /// <summary>There is a last good save that loads.</summary>
    public static bool CanRestore(string path) => Good(BackupOf(path));

    /// <summary>Puts the last good save back in place of the current one. False when there is none that loads.</summary>
    public static bool Restore(string path)
    {
        if (!CanRestore(path)) return false;
        try { File.Copy(BackupOf(path), path, true); return true; }
        catch (Exception) { return false; }
    }

    /// <summary>Sets the last good save aside (.bak.old, numbered), so a fresh start does not write over it.</summary>
    public static void SetBackupAside(string path)
    {
        try
        {
            if (!File.Exists(BackupOf(path))) return;
            string name = BackupOf(path) + ".old";
            for (int i = 2; File.Exists(name); i++) name = $"{BackupOf(path)}.old.{i}";
            File.Move(BackupOf(path), name);
        }
        catch (Exception) { }
    }

    /// <summary>Copies an unreadable save to .bad, or the next free number. An earlier copy is never written over; the same file is not copied twice.</summary>
    static string Keep(string path)
    {
        try
        {
            byte[] now = File.ReadAllBytes(path);
            for (int i = 1; ; i++)
            {
                string name = i == 1 ? path + ".bad" : $"{path}.bad.{i}";
                if (!File.Exists(name)) { File.WriteAllBytes(name, now); return name; }
                if (System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(name), now)) return name;
            }
        }
        catch (Exception) { return null; }
    }

    /// <summary>Writes the save: whole new file next to the old, then swapped in. False and why on failure.</summary>
    public static bool Save(SaveData d, string path, out string error)
    {
        error = null;
        string tmp = path + ".tmp";
        try
        {
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, JsonUtility.ToJson(d, true));
            if (File.Exists(path))
            {
                // the save being replaced becomes the last good one, unless it cannot be read
                try { File.Replace(tmp, path, Good(path) ? BackupOf(path) : null); }
                catch (PlatformNotSupportedException) { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            else File.Move(tmp, path);
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Every key of the game in one place. The player can change them (menu, Controls); the changes are kept
/// with the settings (GameSettings.keys). Two actions may share a key only when they are never both in use:
/// one on foot, the other at the wheel. The arrow keys always walk and drive too, and Esc is always the menu.
/// </summary>
public static class GameKeys
{
    public enum Act
    {
        Forward, Back, Left, Right,
        Run, Enter, Help, Pray,
        Brake, Handbrake, Headlights, IndicateLeft, IndicateRight, Hazard, Siren, Horn,
        Job, Map, Missions,
    }

    [Flags] public enum When { OnFoot = 1, Driving = 2, Anywhere = 3 }

    public class Def
    {
        public Act act;
        public When when;
        public KeyCode key;
        /// <summary>What the key does, as the controls page says it.</summary>
        public string text;
    }

    static Def D(Act a, When w, KeyCode k, string text) => new() { act = a, when = w, key = k, text = text };

    /// <summary>All actions with the keys the game comes with, in the order of the controls page.</summary>
    public static readonly Def[] All =
    {
        D(Act.Run, When.OnFoot, KeyCode.LeftShift, "Run (hold)"),
        D(Act.Help, When.OnFoot, KeyCode.E, "Help or pick up in a mission (hold)"),
        D(Act.Pray, When.OnFoot, KeyCode.P, "Pray"),
        D(Act.Brake, When.Driving, KeyCode.Space, "Brake"),
        D(Act.Handbrake, When.Driving, KeyCode.LeftShift, "Handbrake"),
        D(Act.Headlights, When.Driving, KeyCode.L, "Headlights"),
        D(Act.IndicateLeft, When.Driving, KeyCode.Q, "Left indicator"),
        D(Act.IndicateRight, When.Driving, KeyCode.E, "Right indicator"),
        D(Act.Hazard, When.Driving, KeyCode.X, "Hazard lights"),
        D(Act.Horn, When.Driving, KeyCode.B, "Horn"),
        D(Act.Siren, When.Driving, KeyCode.H, "Ambulance siren"),
        D(Act.Forward, When.Anywhere, KeyCode.W, "Walk or drive forward"),
        D(Act.Back, When.Anywhere, KeyCode.S, "Walk back, brake or reverse"),
        D(Act.Left, When.Anywhere, KeyCode.A, "Left"),
        D(Act.Right, When.Anywhere, KeyCode.D, "Right"),
        D(Act.Enter, When.Anywhere, KeyCode.F, "Get in or out of a vehicle"),
        D(Act.Job, When.Anywhere, KeyCode.J, "Take the parcel"),
        D(Act.Map, When.Anywhere, KeyCode.G, "Map"),
        D(Act.Missions, When.Anywhere, KeyCode.M, "Missions"),
    };

    static readonly Dictionary<Act, Def> defs = All.ToDictionary(d => d.act);
    static readonly Dictionary<Act, KeyCode> changed = new();

    public static KeyCode Of(Act a) => changed.TryGetValue(a, out var k) ? k : defs[a].key;
    public static bool Down(Act a) => Input.GetKeyDown(Of(a));
    public static bool Held(Act a) => Input.GetKey(Of(a));
    /// <summary>The key's name as the hints on screen show it.</summary>
    public static string Name(Act a) => Name(Of(a));

    public static string Name(KeyCode k) => k switch
    {
        KeyCode.LeftShift => "Left Shift", KeyCode.RightShift => "Right Shift",
        KeyCode.LeftControl => "Left Ctrl", KeyCode.RightControl => "Right Ctrl",
        KeyCode.LeftAlt => "Left Alt", KeyCode.RightAlt => "Right Alt",
        KeyCode.CapsLock => "Caps Lock", KeyCode.PageUp => "Page Up", KeyCode.PageDown => "Page Down",
        KeyCode.BackQuote => "`", KeyCode.Minus => "-", KeyCode.Equals => "=", KeyCode.LeftBracket => "[", KeyCode.RightBracket => "]",
        KeyCode.Semicolon => ";", KeyCode.Quote => "'", KeyCode.Backslash => "\\", KeyCode.Comma => ",", KeyCode.Period => ".", KeyCode.Slash => "/",
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)(k - KeyCode.Alpha0)).ToString(),
        >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Keypad " + (int)(k - KeyCode.Keypad0),
        _ => k.ToString(),
    };

    /// <summary>The four movement keys together, as the hints show them: "WASD", or "I/K/J/L" once changed.</summary>
    public static string MoveNames
    {
        get
        {
            var n = new[] { Name(Act.Forward), Name(Act.Left), Name(Act.Back), Name(Act.Right) };
            return string.Join(n.All(x => x.Length == 1) ? "" : "/", n);
        }
    }

    /// <summary>-1, 0 or 1 from the movement keys and the arrow keys.</summary>
    public static float Sideways => Axis(Act.Left, Act.Right, KeyCode.LeftArrow, KeyCode.RightArrow);
    public static float Forwards => Axis(Act.Back, Act.Forward, KeyCode.DownArrow, KeyCode.UpArrow);
    static float Axis(Act less, Act more, KeyCode less2, KeyCode more2) =>
        (Held(more) || Input.GetKey(more2) ? 1f : 0f) - (Held(less) || Input.GetKey(less2) ? 1f : 0f);

    /// <summary>A pedal or steering wheel follows its keys within a third of a second, and drops to the middle at once on changing direction.</summary>
    public static float Follow(float now, float wanted, float dt)
    {
        if (wanted != 0f && now != 0f && Mathf.Sign(now) != Mathf.Sign(wanted)) now = 0f;
        return Mathf.MoveTowards(now, wanted, 3f * dt);
    }

    // ------------------------------------------------------------------ changing
    /// <summary>Keys no action may have: they work the menus, or always walk and drive.</summary>
    public static bool Reserved(KeyCode k) => k is KeyCode.None or KeyCode.Escape or KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Tab or KeyCode.Backspace
        or KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.LeftArrow or KeyCode.RightArrow
        or KeyCode.LeftWindows or KeyCode.RightWindows or KeyCode.Print or KeyCode.SysReq or KeyCode.Menu || k >= KeyCode.Mouse0;

    /// <summary>The actions that would clash with this one on the given key.</summary>
    public static List<Act> Clashes(Act a, KeyCode k) => All.Where(d => d.act != a && (d.when & defs[a].when) != 0 && Of(d.act) == k).Select(d => d.act).ToList();

    /// <summary>
    /// Gives an action a new key. If another action has it already the two change places, so nothing is ever
    /// left without a key; false (and why) when that would clash again or the key cannot be used.
    /// </summary>
    public static bool Set(Act a, KeyCode k, out string said)
    {
        if (Reserved(k)) { said = $"{Name(k)} cannot be used here"; return false; }
        KeyCode was = Of(a);
        if (k == was) { said = $"{defs[a].text}: {Name(k)}, as before"; return true; }
        var others = Clashes(a, k);
        if (others.Count > 1 || others.Count == 1 && Clashes(others[0], was).Any(x => x != a))
        {
            said = $"{Name(k)} is already used: {string.Join(", ", others.Select(o => defs[o].text))}";
            return false;
        }
        Put(a, k);
        if (others.Count == 1) Put(others[0], was);
        said = others.Count == 1 ? $"{Name(k)} was in use, so the two changed places: {defs[others[0]].text} is now {Name(was)}" : $"{defs[a].text}: {Name(k)}";
        return true;
    }

    static void Put(Act a, KeyCode k) { if (k == defs[a].key) changed.Remove(a); else changed[a] = k; }

    public static void Reset() => changed.Clear();
    public static bool AnyChanged => changed.Count > 0;

    /// <summary>The changed keys as the settings file keeps them ("Job:K").</summary>
    public static string[] Save() => All.Where(d => changed.ContainsKey(d.act)).Select(d => $"{d.act}:{changed[d.act]}").ToArray();

    /// <summary>Takes the changed keys from the settings. Lines that make no sense are left out; if the whole would clash, the game's own keys are used.</summary>
    public static void Load(string[] lines)
    {
        changed.Clear();
        foreach (var l in lines ?? Array.Empty<string>())
        {
            var p = (l ?? "").Split(':');
            if (p.Length == 2 && Enum.TryParse(p[0], out Act a) && defs.ContainsKey(a) && Enum.TryParse(p[1], out KeyCode k) && Enum.IsDefined(typeof(KeyCode), k) && !Reserved(k)) Put(a, k);
        }
        if (All.Any(d => Clashes(d.act, Of(d.act)).Count > 0)) changed.Clear();
    }

    static KeyCode[] codes;
    /// <summary>The keyboard key pressed in this frame, or None.</summary>
    public static KeyCode Pressed()
    {
        if (!Input.anyKeyDown) return KeyCode.None;
        codes ??= ((KeyCode[])Enum.GetValues(typeof(KeyCode))).Where(k => k != KeyCode.None && k < KeyCode.Mouse0).Distinct().ToArray();
        foreach (var k in codes) if (Input.GetKeyDown(k)) return k;
        return KeyCode.None;
    }
}

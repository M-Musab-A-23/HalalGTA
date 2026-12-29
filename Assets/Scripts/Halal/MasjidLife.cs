using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// A few worshippers at the neighbourhood masjids around the prayer times: from a quarter of an hour before,
/// some stand by the gate and in the courtyard; when the time has come they pray in rows, facing the qibla;
/// a while later they are gone. More come to Jumu'ah. Only the masjid nearest the player is peopled.
/// </summary>
public class MasjidLife : MonoBehaviour
{
    [Serializable]
    public class Yard
    {
        public string name;
        [Tooltip("Just inside the gate, on the floor.")]
        public Vector3 gate;
        [Tooltip("Middle of the rows, on the floor; which way the yard runs, and half its size.")]
        public Vector3 middle, side, inward;
        public Vector2 half;
        [Tooltip("The minaret stands in a corner of the yard: nobody within a step of it.")]
        public Vector3 minaret;
    }

    public List<Yard> yards = new();
    public GameObject[] people = Array.Empty<GameObject>();
    public PlayerDriver player;
    [Tooltip("People are there when the player is this near (m).")]
    public float seen = 170f;

    /// <summary>Game minutes: people gather this long before the time, pray this long, and leave after.</summary>
    public const double Before = 15, Praying = 14, After = 12;
    public const int Usual = 7, Friday = 14;
    const float PrayerSeconds = 26f;

    class Person { public Transform body; public PersonRig rig; public Vector3 spot, wait; public float waitTurn, yaw; }
    readonly List<Person> crowd = new();
    int at = -1;
    float next;

    public int Present => crowd.Count(p => p.body);
    public string Where => at >= 0 ? yards[at].name : null;

    void Update()
    {
        var clock = GameClock.Current;
        var prayers = Prayers.Current;
        if (!clock || !prayers || !player) return;
        var today = prayers.Today(clock.Day);
        float stage = Stage(today, clock.Hours);
        if (Time.time >= next)
        {
            next = Time.time + 1f;
            var p = player.transform.position;
            int best = -1;
            float d = seen;
            for (int i = 0; i < yards.Count; i++)
            {
                float m = SliceGeo.Flat(yards[i].middle - p).magnitude;
                if (m < d) { d = m; best = i; }
            }
            Show(best, stage, clock.Date.DayOfWeek == DayOfWeek.Friday && Math.Abs(clock.Hours - today.dhuhr) < 1.0);
        }
        Pose(Time.time, stage);
    }

    /// <summary>-1: nobody there; 0: gathering; 1: praying; 2: leaving.</summary>
    public static float Stage(PrayerTimes.Day day, double hours)
    {
        foreach (PrayerTimes.Prayer p in Enum.GetValues(typeof(PrayerTimes.Prayer)))
        {
            double m = (hours - day[p]) * 60.0;
            if (m >= -Before && m < 0) return 0f;
            if (m >= 0 && m < Praying) return 1f;
            if (m >= Praying && m < Praying + After) return 2f;
        }
        return -1f;
    }

    /// <summary>The places of the rows: side by side across the qibla, one row behind another, nearest the middle first.</summary>
    public static List<Vector3> Rows(Yard y, int count)
    {
        Vector3 q = Quaternion.Euler(0f, PrayerTimes.Qibla, 0f) * Vector3.forward, across = Vector3.Cross(Vector3.up, q);
        var list = new List<(Vector3 p, float d)>();
        for (int row = -12; row <= 12; row++)
            for (int k = -30; k <= 30; k++)
            {
                Vector3 o = q * (row * 1.6f) + across * (k * 0.85f);
                if (Mathf.Abs(Vector3.Dot(o, y.side)) > y.half.x || Mathf.Abs(Vector3.Dot(o, y.inward)) > y.half.y) continue;
                if (SliceGeo.Flat(y.middle + o - y.minaret).magnitude < 1.9f) continue;
                list.Add((y.middle + o, Mathf.Abs(row) * 1.1f + Mathf.Abs(k) * 0.5f));
            }
        return list.OrderBy(e => e.d).Take(count).Select(e => e.p).ToList();
    }

    /// <summary>Peoples one yard (public for tests); stage below 0 or no yard: nobody.</summary>
    public void Show(int yard, float stage, bool friday)
    {
        if (yard < 0 || stage < 0f || people.Length == 0) { Clear(); return; }
        if (yard == at && crowd.Count > 0) return;
        Clear();
        at = yard;
        var y = yards[yard];
        var spots = Rows(y, friday ? Friday : Usual);
        var rng = new System.Random(yard * 31 + 5);
        foreach (var spot in spots)
        {
            var model = people[rng.Next(people.Length)];
            var go = new GameObject("Worshipper " + model.name);
            if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(transform, false);
            var visual = Instantiate(model, go.transform);
            visual.name = model.name;
            visual.transform.localPosition = Vector3.zero;
            float yaw = SliceFootways.ModelYaw(go);
            // before the prayer: between the gate and the rows
            Vector3 wait = Vector3.Lerp(y.gate, spot, 0.25f + 0.6f * (float)rng.NextDouble()) + y.side * ((float)rng.NextDouble() * 3f - 1.5f);
            crowd.Add(new Person { body = go.transform, rig = new PersonRig(go.transform), spot = spot, wait = wait, waitTurn = (float)rng.NextDouble() * 360f, yaw = yaw });
        }
    }

    /// <summary>One moment (public for tests).</summary>
    public void Pose(float time, float stage)
    {
        bool pray = stage is >= 1f and < 2f;
        foreach (var p in crowd)
        {
            if (!p.body) continue;
            p.body.SetPositionAndRotation(pray ? p.spot : p.wait, Quaternion.Euler(0f, (pray ? PrayerTimes.Qibla : p.waitTurn) + p.yaw, 0f));
            if (pray) p.rig.Pray(Mathf.Repeat(time / PrayerSeconds, 1f));      // all together, behind the imam
            else p.rig.Pose(0f, 0f, 0f, 0f, 6f, Mathf.Sin(time * 1.3f + p.waitTurn) * 0.8f);
        }
    }

    public void Clear()
    {
        foreach (var p in crowd) if (p.body) { if (Application.isPlaying) Destroy(p.body.gameObject); else DestroyImmediate(p.body.gameObject); }
        crowd.Clear();
        at = -1;
    }
}

using System;
using UnityEngine;

/// <summary>
/// Makes every sound of the game (as Siren does its own): no recordings, no music. Each method returns the
/// samples; Clip turns them into an AudioClip. Loops end where they begin, so they repeat without a click.
/// </summary>
public static class Synth
{
    public const int Rate = 22050;

    public static AudioClip Clip(string name, float[] data)
    {
        var c = AudioClip.Create(name, data.Length, 1, Rate, false);
        c.SetData(data, 0);
        return c;
    }

    static float[] Noise(int n, int seed)
    {
        var r = new System.Random(seed);
        var d = new float[n];
        for (int i = 0; i < n; i++) d[i] = (float)(r.NextDouble() * 2.0 - 1.0);
        return d;
    }

    /// <summary>One-pole low-pass, run twice over the loop so that its state has settled at the seam.</summary>
    static void Low(float[] d, float hz, bool loop = true)
    {
        float a = 1f - Mathf.Exp(-2f * Mathf.PI * hz / Rate), y = 0f;
        for (int pass = loop ? 0 : 1; pass < 2; pass++)
            for (int i = 0; i < d.Length; i++) { y += a * (d[i] - y); if (pass == 1) d[i] = y; }
    }

    static void High(float[] d, float hz, bool loop = true)
    {
        var low = (float[])d.Clone();
        Low(low, hz, loop);
        for (int i = 0; i < d.Length; i++) d[i] -= low[i];
    }

    /// <summary>The end of a loop fades into what comes before its beginning.</summary>
    static float[] Loop(float[] d, float seconds)
    {
        int f = (int)(seconds * Rate), n = d.Length - f;
        var o = new float[n];
        Array.Copy(d, 0, o, 0, n);
        for (int i = 0; i < f; i++) { float t = i / (float)f; o[i] = d[i] * Mathf.Sqrt(t) + d[n + i] * Mathf.Sqrt(1f - t); }
        return o;
    }

    static float[] Level(float[] d, float peak)
    {
        float m = 1e-6f;
        foreach (var x in d) m = Mathf.Max(m, Mathf.Abs(x));
        for (int i = 0; i < d.Length; i++) d[i] *= peak / m;
        return d;
    }

    /// <summary>A small petrol engine at 1500 turns a minute, four strokes: 50 firings a second, no two alike. Pitch follows the revs.</summary>
    public static float[] Engine()
    {
        const float firing = 50f;
        const int fires = 40;                                      // 0.8 s
        int n = (int)(fires / firing * Rate);
        var d = new float[n];
        var r = new System.Random(4);
        for (int k = 0; k < fires; k++)
        {
            float strength = 0.85f + 0.3f * (float)r.NextDouble() + (k % 4 == 0 ? 0.12f : 0f);
            int at = k * n / fires;
            for (int i = 0; i < n / 5; i++)
            {
                float t = i / (float)Rate;
                float s = Mathf.Sin(2f * Mathf.PI * 92f * t) * Mathf.Exp(-t * 38f) + 0.55f * Mathf.Sin(2f * Mathf.PI * 205f * t + 0.6f) * Mathf.Exp(-t * 60f)
                          + 0.22f * Mathf.Sin(2f * Mathf.PI * 480f * t) * Mathf.Exp(-t * 120f);
                d[(at + i) % n] += s * strength;
            }
        }
        var hiss = Noise(n, 9);
        Low(hiss, 1800f); High(hiss, 300f);
        for (int i = 0; i < n; i++) d[i] += hiss[i] * 0.10f;
        Low(d, 2600f);
        High(d, 35f);
        return Level(d, 0.8f);
    }

    /// <summary>Tyres rolling and wind, 2 s.</summary>
    public static float[] Rolling()
    {
        var d = Noise((int)(2.3f * Rate), 21);
        Low(d, 700f); Low(d, 900f); High(d, 60f);
        return Level(Loop(d, 0.3f), 0.7f);
    }

    /// <summary>Tyres sliding: a rough band of noise round 900 Hz with a wavering tone in it.</summary>
    public static float[] Skid()
    {
        int n = (int)(1.3f * Rate);
        var d = Noise(n, 33);
        Low(d, 1500f); High(d, 600f);
        Level(d, 0.6f);
        double phase = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            phase += 2.0 * Math.PI * (880.0 + 45.0 * Math.Sin(t * 31.0) + 30.0 * Math.Sin(t * 47.0)) / Rate;
            d[i] += 0.28f * (float)Math.Sin(phase) + 0.10f * (float)Math.Sin(phase * 2.0);
        }
        return Level(Loop(d, 0.3f), 0.7f);
    }

    /// <summary>A knock against something solid: a thud and a rattle.</summary>
    public static float[] Impact()
    {
        int n = (int)(0.55f * Rate);
        var d = Noise(n, 5);
        Low(d, 1400f, false);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            d[i] = d[i] * 1.6f * Mathf.Exp(-t * 16f) + Mathf.Sin(2f * Mathf.PI * (74f - 30f * t) * t) * Mathf.Exp(-t * 11f)
                   + 0.25f * Mathf.Sin(2f * Mathf.PI * 410f * t) * Mathf.Exp(-t * 26f);
            d[i] *= Mathf.Clamp01(t * 900f) * Mathf.Clamp01((0.55f - t) * 12f);
        }
        return Level(d, 0.9f);
    }

    /// <summary>One footstep: a sandal on paving; which gives small differences.</summary>
    public static float[] Step(int which)
    {
        int n = (int)(0.14f * Rate);
        var d = Noise(n, 60 + which);
        Low(d, 1100f + which * 170f, false); High(d, 160f, false);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float heel = Mathf.Exp(-t * 90f), toe = t > 0.045f ? 0.55f * Mathf.Exp(-(t - 0.045f) * 70f) : 0f;
            d[i] = (d[i] * 2.2f + 0.5f * Mathf.Sin(2f * Mathf.PI * (120f + which * 9f) * t)) * (heel + toe) * Mathf.Clamp01(t * 1500f) * Mathf.Clamp01((0.14f - t) * 40f);
        }
        return Level(d, 0.6f);
    }

    /// <summary>A two-note car horn, a loop held as long as the key.</summary>
    public static float[] Horn()
    {
        int n = Rate / 2;                                          // whole periods of both notes: no seam
        var d = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate, s = 0f;
            foreach (float f in new[] { 420f, 526f })
                for (int k = 1; k <= 7; k++) s += Mathf.Sin(2f * Mathf.PI * f * k * t + k) / (k * 0.8f + 0.6f);
            d[i] = s;
        }
        return Level(d, 0.7f);
    }

    /// <summary>The far-off hum of the city, 6 s: low noise that swells and falls a little.</summary>
    public static float[] City()
    {
        var d = Noise((int)(7f * Rate), 71);
        Low(d, 260f); Low(d, 420f); High(d, 45f);
        for (int i = 0; i < d.Length; i++) { float t = i / (float)Rate; d[i] *= 1f + 0.22f * Mathf.Sin(2f * Mathf.PI * t / 6f) + 0.12f * Mathf.Sin(2f * Mathf.PI * t / 2f + 1f); }
        return Level(Loop(d, 1f), 0.6f);
    }

    /// <summary>One bird: a few short whistles. Four kinds: sparrow, bulbul, myna, koel.</summary>
    public static float[] Bird(int kind)
    {
        var r = new System.Random(100 + kind);
        int notes = kind switch { 0 => 5, 1 => 4, 2 => 3, _ => 2 };
        float len = kind == 3 ? 0.42f : 0.09f + 0.03f * kind, gap = kind == 3 ? 0.30f : 0.07f + 0.02f * kind;
        int n = (int)((notes * (len + gap) + 0.05f) * Rate);
        var d = new float[n];
        double phase = 0;
        for (int k = 0; k < notes; k++)
        {
            float from = kind switch { 0 => 4300f, 1 => 2600f, 2 => 2100f, _ => 1050f } * (1f + 0.18f * (float)r.NextDouble());
            float to = kind switch { 0 => 3500f, 1 => 3300f, 2 => 1700f, _ => 1500f } * (1f + 0.1f * (float)r.NextDouble());
            int at = (int)(k * (len + gap) * Rate), m = (int)(len * Rate);
            for (int i = 0; i < m && at + i < n; i++)
            {
                float t = i / (float)m;
                phase += 2.0 * Math.PI * Mathf.Lerp(from, to, t * t) * (1.0 + 0.015 * Math.Sin(i * 0.02)) / Rate;
                d[at + i] = (float)(Math.Sin(phase) + 0.18 * Math.Sin(phase * 2.0)) * Mathf.Sin(Mathf.PI * t) * (0.7f + 0.3f * (float)r.NextDouble() * 0.1f);
            }
        }
        return Level(d, 0.6f);
    }

    /// <summary>Crickets at night, 3 s: several, each chirping at its own pace.</summary>
    public static float[] Crickets()
    {
        int n = 3 * Rate;
        var d = new float[n];
        foreach (var (hz, chirps, offset, loud) in new[] { (4200, 6, 0.0f, 1f), (4560, 9, 0.31f, 0.6f), (3900, 3, 0.62f, 0.8f) })
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, c = Mathf.Repeat(t * chirps / 3f + offset, 1f);            // whole chirps in the loop
                if (c > 0.36f) continue;
                float pulse = Mathf.Abs(Mathf.Sin(Mathf.PI * c / 0.36f * 4f));
                d[i] += Mathf.Sin(2f * Mathf.PI * hz * t) * pulse * pulse * Mathf.Sin(Mathf.PI * c / 0.36f) * loud;
            }
        return Level(d, 0.5f);
    }

    /// <summary>A soft tick for the menus; higher when something is chosen.</summary>
    public static float[] Click(bool chosen)
    {
        int n = (int)(0.05f * Rate);
        var d = new float[n];
        float f = chosen ? 1350f : 950f;
        for (int i = 0; i < n; i++) { float t = i / (float)Rate; d[i] = Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 130f) * Mathf.Clamp01(t * 2500f) * Mathf.Clamp01((0.05f - t) * 80f); }
        return Level(d, 0.35f);
    }
}

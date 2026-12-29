using UnityEngine;

/// <summary>
/// The volunteer ambulance's siren: on while an ambulance run is under way and the player drives it
/// (H turns it off and on). It sounds a two-tone wail (made here, no audio file) and lets the traffic
/// ahead know, so cars going the same way slow down and keep to the left to let it pass.
/// </summary>
[RequireComponent(typeof(CarController))]
public class Siren : MonoBehaviour
{
    public bool muted;

    /// <summary>The vehicle whose siren is sounding, if any (TrafficAgent gives way to it).</summary>
    public static Transform Sounding { get; private set; }
    public bool On { get; private set; }

    /// <summary>Test hook: as if this vehicle's siren were sounding (null: none).</summary>
    public static void SoundForTest(Transform t) => Sounding = t;

    CarController car;
    AudioSource source;

    void Awake()
    {
        car = GetComponent<CarController>();
        source = gameObject.AddComponent<AudioSource>();
        source.clip = Wail();
        source.loop = true;
        source.spatialBlend = 0.6f;
        source.volume = 0.35f;
        source.dopplerLevel = 0.5f;
        source.playOnAwake = false;
    }

    void OnDisable()
    {
        if (Sounding == transform) Sounding = null;
        if (source) source.Stop();
    }

    void Update()
    {
        var mb = MissionBoard.Current;
        bool run = mb && mb.Active != null && mb.Active.spec.kind == MissionBoard.Kind.Ambulance && car.playerControlled;
        if (run && GameKeys.Down(GameKeys.Act.Siren) && !GameMenu.IsOpen) muted = !muted;
        bool on = run && !muted;
        if (on != On)
        {
            On = on;
            if (on) source.Play(); else source.Stop();
        }
        if (on) Sounding = transform;
        else if (Sounding == transform) Sounding = null;
        source.volume = 0.35f * CitySound.Effects;
        // the clock stands still in the menus: so does the siren
        source.pitch = Time.timeScale > 0f ? 1f : 0f;
    }

    /// <summary>A hi-lo wail: 2.4 s, rising and falling between about 700 and 1350 Hz, softened by a second harmonic.</summary>
    static AudioClip Wail()
    {
        const int rate = 22050;
        float seconds = 2.4f;
        int n = (int)(rate * seconds);
        var data = new float[n];
        double phase = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float sweep = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * t / seconds);     // 0..1..0
            double f = 700.0 + 650.0 * sweep;
            phase += 2.0 * System.Math.PI * f / rate;
            float s = (float)(System.Math.Sin(phase) * 0.7 + System.Math.Sin(phase * 2.0) * 0.18 + System.Math.Sin(phase * 3.0) * 0.07);
            data[i] = s * 0.6f;
        }
        var clip = AudioClip.Create("Ambulance siren", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}

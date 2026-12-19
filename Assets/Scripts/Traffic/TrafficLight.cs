using UnityEngine;

/// <summary>
/// Fixed-time signal: green, amber, then red, offset so crossing roads alternate.
/// Optional lamp renderers glow in the active colour.
/// </summary>
public class TrafficLight : MonoBehaviour
{
    public enum Phase { Green, Amber, Red }

    public float greenSeconds = 14f;
    public float amberSeconds = 3f;
    public float redSeconds = 17f;
    [Tooltip("Seconds added to the clock, so signals at one junction can run out of step.")]
    public float offset;
    public Renderer redLamp, amberLamp, greenLamp;

    public float Cycle => greenSeconds + amberSeconds + redSeconds;
    public Phase Current { get; private set; }
    /// <summary>Clock time of the last tick.</summary>
    public float Clock { get; private set; }

    /// <summary>Seconds until the current phase ends, at the last tick.</summary>
    public float SecondsLeftInPhase
    {
        get
        {
            float t = Mathf.Repeat(Clock + offset, Cycle);
            if (t < greenSeconds) return greenSeconds - t;
            if (t < greenSeconds + amberSeconds) return greenSeconds + amberSeconds - t;
            return Cycle - t;
        }
    }
    /// <summary>Amber counts as stop: drivers are expected to wait rather than rush it.</summary>
    public bool IsGo => Current == Phase.Green;

    public Phase PhaseAt(float time)
    {
        float t = Mathf.Repeat(time + offset, Cycle);
        if (t < greenSeconds) return Phase.Green;
        return t < greenSeconds + amberSeconds ? Phase.Amber : Phase.Red;
    }

    void Update() => Tick(Time.time);

    /// <summary>Sets the phase for the given clock time and lights the lamps; editor tests drive it directly.</summary>
    public void Tick(float time)
    {
        Clock = time;
        Current = PhaseAt(time);
        Glow(redLamp, Color.red, Current == Phase.Red);
        Glow(amberLamp, new Color(1f, 0.55f, 0f), Current == Phase.Amber);
        Glow(greenLamp, Color.green, Current == Phase.Green);
    }

    static void Glow(Renderer r, Color c, bool on)
    {
        if (!r || !Application.isPlaying) return;   // edit mode would leak material copies into the scene
        var m = r.material;
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", on ? c * 4f : Color.black);
    }
}

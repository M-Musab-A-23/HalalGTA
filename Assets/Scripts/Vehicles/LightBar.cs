using UnityEngine;

/// <summary>
/// The ambulance's roof lights: a red and a blue lamp that flash in turn while the siren is on (two short
/// flashes each, about two turns in three seconds: slow enough not to be a strobe).
/// </summary>
public class LightBar : MonoBehaviour
{
    public Renderer red, blue;
    public Siren siren;
    [Tooltip("Turns a second.")]
    public float speed = 0.75f;

    static readonly int Emission = Shader.PropertyToID("_EmissionColor");
    static readonly Color RedLight = new(1f, 0.06f, 0.03f), BlueLight = new(0.08f, 0.25f, 1f);
    MaterialPropertyBlock block;
    Light redGlow, blueGlow;

    public bool RedLit { get; private set; }
    public bool BlueLit { get; private set; }

    void Start() { if (!siren) siren = GetComponentInParent<Siren>(); }

    void Update()
    {
        if (!siren) siren = GetComponentInParent<Siren>();
        Show(siren && siren.On, Time.time);
    }

    /// <summary>The lamps at the given time (public for tests).</summary>
    public void Show(bool on, float time)
    {
        float p = Mathf.Repeat(time * speed, 1f);
        static bool Flash(float q) => q is > 0f and < 0.13f or > 0.2f and < 0.36f;
        RedLit = on && Flash(p);
        BlueLit = on && Flash(p - 0.5f);
        Set(red, RedLit, RedLight, ref redGlow);
        Set(blue, BlueLit, BlueLight, ref blueGlow);
    }

    void Set(Renderer r, bool lit, Color c, ref Light glow)
    {
        if (!r) return;
        if (!glow)
        {
            var go = new GameObject("Glow");
            if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(transform, false);
            go.transform.position = r.bounds.center + Vector3.up * 0.25f;
            glow = go.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.range = 12f; glow.intensity = 0.9f; glow.color = c;
            glow.shadows = LightShadows.None;
            glow.enabled = false;
        }
        if (glow.enabled == lit && block != null) return;
        block ??= new MaterialPropertyBlock();
        block.SetColor(Emission, lit ? c * 4f : Color.black);
        r.SetPropertyBlock(block);
        glow.enabled = lit;
    }
}

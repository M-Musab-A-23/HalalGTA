using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Day and night from the game clock: the sun stands where it really is over Islamabad at that date and
/// time (so Fajr comes at first light and Maghrib at sunset, as the prayer times say), the sky, ambient
/// light and haze follow it, and after dark the moon lights the city, windows and shop signs glow,
/// street lamps come on (real lights at the lamps nearest the camera) and cars drive with headlights.
/// </summary>
[DefaultExecutionOrder(60)]
public class DayNight : MonoBehaviour
{
    public Light sun;
    public Material lampGlass;
    public int lampLights = 10;
    [Tooltip("Fixed hour for tests and the benchmark; below 0 the game clock decides.")]
    public float fixedHour = -1f;

    public static DayNight Current { get; private set; }
    /// <summary>0 in daylight, 1 at night.</summary>
    public float Night { get; private set; }
    public float SunElevation { get; private set; }
    public float SunAzimuth { get; private set; }

    Color daySky, dayEquator, dayGround, dayFog, daySun;
    float daySunIntensity, dayExposure, dayShadow;
    Material sky;
    readonly List<Light> pool = new();
    float[] bestD = new float[16];
    Vector3[] bestP = new Vector3[16];
    TrafficSpawner spawner;
    bool headlightsOn;
    float nextHeadlights;
    float nextPick;
    static readonly int NightId = Shader.PropertyToID("_Night");

    void Awake() => Current = this;
    void OnDestroy()
    {
        if (Current == this) Current = null;
        Shader.SetGlobalFloat(NightId, 0f);
        if (shadowLevel == QualitySettings.GetQualityLevel() && Application.isPlaying) QualitySettings.shadowDistance = baseShadowDistance;
    }

    bool ready;
    StreetDetail street;

    void Start() => Init();

    /// <summary>Takes the day look from the scene as built, and sets up the lamp lights (Start; tests call it).</summary>
    public void Init()
    {
        if (ready) return;
        ready = true;
        if (!sun) sun = RenderSettings.sun;
        // the street lamps' glass: a copy, so lighting it never changes the material asset
        var sd = street = StreetDetail.Instance ? StreetDetail.Instance : FindAnyObjectByType<StreetDetail>();
        if (sd && sd.lampHead) { lampGlass = new Material(sd.lampHead) { name = "Lamp glass (lit)" }; sd.lampHead = lampGlass; }
        daySky = RenderSettings.ambientSkyColor; dayEquator = RenderSettings.ambientEquatorColor; dayGround = RenderSettings.ambientGroundColor;
        dayFog = RenderSettings.fogColor;
        if (sun) { daySun = sun.color; daySunIntensity = sun.intensity; dayShadow = sun.shadowStrength; }
        if (RenderSettings.skybox)
        {
            sky = new Material(RenderSettings.skybox);
            RenderSettings.skybox = sky;
            dayExposure = sky.HasProperty("_Exposure") ? sky.GetFloat("_Exposure") : 1f;
        }
        bestD = new float[Mathf.Max(1, lampLights)];
        bestP = new Vector3[Mathf.Max(1, lampLights)];
        for (int i = 0; i < lampLights; i++)
        {
            var go = new GameObject("Street lamp light");
            if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 22f; l.intensity = 1.8f; l.color = new Color(1f, 0.82f, 0.55f);
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForcePixel;
            l.enabled = false;
            pool.Add(l);
        }
        Apply(true);
    }

    void Update() => Apply(false);

    /// <summary>Applies the light for the current (or fixed) time now (tests).</summary>
    public void ApplyNow() { Init(); Apply(true); }

    /// <summary>Street lamp lights switched on now.</summary>
    public int LampLightsOn => pool.Count(l => l && l.enabled);

    /// <summary>Sun elevation and azimuth (degrees; azimuth from north, clockwise) at Islamabad.</summary>
    public static (float elevation, float azimuth) SunAt(System.DateTime local)
    {
        double lat = PrayerTimes.Latitude * Mathf.Deg2Rad;
        int n = local.DayOfYear;
        double g = 2 * Mathf.PI / 365.0 * (n - 1 + (local.Hour - 12) / 24.0);
        double decl = 0.006918 - 0.399912 * System.Math.Cos(g) + 0.070257 * System.Math.Sin(g) - 0.006758 * System.Math.Cos(2 * g)
                      + 0.000907 * System.Math.Sin(2 * g) - 0.002697 * System.Math.Cos(3 * g) + 0.00148 * System.Math.Sin(3 * g);
        double eot = 229.18 * (0.000075 + 0.001868 * System.Math.Cos(g) - 0.032077 * System.Math.Sin(g) - 0.014615 * System.Math.Cos(2 * g) - 0.040849 * System.Math.Sin(2 * g));
        double minutes = local.Hour * 60 + local.Minute + local.Second / 60.0;
        double solar = minutes + eot + 4 * PrayerTimes.Longitude - 60 * PrayerTimes.TimeZone;
        double ha = (solar / 4 - 180) * Mathf.Deg2Rad;
        double cosZen = System.Math.Sin(lat) * System.Math.Sin(decl) + System.Math.Cos(lat) * System.Math.Cos(decl) * System.Math.Cos(ha);
        double zen = System.Math.Acos(System.Math.Max(-1, System.Math.Min(1, cosZen)));
        double az = System.Math.Atan2(System.Math.Sin(ha), System.Math.Cos(ha) * System.Math.Sin(lat) - System.Math.Tan(decl) * System.Math.Cos(lat));
        return ((float)(90 - zen * Mathf.Rad2Deg), (float)((az * Mathf.Rad2Deg + 180 + 360) % 360));
    }

    public System.DateTime LocalTime()
    {
        var clock = GameClock.Current;
        var date = clock ? clock.Date : System.DateTime.Today;
        if (fixedHour >= 0f) return date.AddHours(fixedHour);
        return clock ? clock.Now : System.DateTime.Now;
    }

    float nextApply;
    int shadowLevel = -1;
    float baseShadowDistance = 117f;

    void Apply(bool force)
    {
        // the sun moves about 0.01 deg a second at 48 minutes a game day: five updates a second are plenty
        if (!force && Time.unscaledTime < nextApply) return;
        nextApply = Time.unscaledTime + 0.2f;
        var (e, az) = SunAt(LocalTime());
        SunElevation = e; SunAzimuth = az;
        float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-7f, 3f, e));
        float dusk = Mathf.Clamp01(1f - Mathf.Abs(e - 2f) / 12f);          // warm light near the horizon
        Night = night;
        Shader.SetGlobalFloat(NightId, night);

        // a low sun throws very long shadows (many more casters in the shadow maps): draw them less far then
        int level = QualitySettings.GetQualityLevel();
        if (level != shadowLevel) { shadowLevel = level; baseShadowDistance = QualitySettings.shadowDistance; }
        float shadowScale = e > 0f ? Mathf.Lerp(0.6f, 1f, Mathf.InverseLerp(8f, 25f, e)) : 0.6f;
        if (Application.isPlaying) QualitySettings.shadowDistance = baseShadowDistance * shadowScale;   // (in edit mode it would rewrite the project settings)

        if (sun)
        {
            if (e > -3f)
            {
                var dir = Dir(Mathf.Max(e, 1.5f), az);
                sun.transform.rotation = Quaternion.LookRotation(-dir);
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-3f, 14f, e));
                sun.intensity = Mathf.Lerp(0.05f, daySunIntensity, k);
                sun.color = Color.Lerp(daySun, new Color(1f, 0.55f, 0.32f), dusk * 0.8f);
                sun.shadowStrength = dayShadow;
            }
            else
            {
                // moonlight from high in the opposite sky
                var dir = Dir(38f, (az + 180f) % 360f);
                sun.transform.rotation = Quaternion.LookRotation(-dir);
                sun.intensity = Mathf.Lerp(0.08f, 0.28f, Mathf.InverseLerp(-3f, -12f, e));
                sun.color = new Color(0.55f, 0.65f, 0.95f);
                sun.shadowStrength = 0.5f;
            }
        }
        if (sun) Hills.Shine(sun.color, sun.intensity, RenderSettings.ambientSkyColor, -sun.transform.forward, night);
        var nightSky = new Color(0.11f, 0.14f, 0.24f);           // bright enough to drive by
        var duskSky = new Color(0.55f, 0.45f, 0.45f);
        RenderSettings.ambientSkyColor = Color.Lerp(Color.Lerp(daySky, duskSky, dusk * 0.5f), nightSky, night);
        RenderSettings.ambientEquatorColor = Color.Lerp(Color.Lerp(dayEquator, new Color(0.5f, 0.38f, 0.32f), dusk * 0.5f), new Color(0.08f, 0.09f, 0.12f), night);
        RenderSettings.ambientGroundColor = Color.Lerp(dayGround, new Color(0.035f, 0.035f, 0.045f), night);
        RenderSettings.fogColor = Color.Lerp(Color.Lerp(dayFog, new Color(0.78f, 0.58f, 0.48f), dusk * 0.6f), new Color(0.04f, 0.05f, 0.08f), night);
        if (sky && sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", Mathf.Lerp(dayExposure, 0.12f, night));

        var lights = street ? street : StreetDetail.Instance;
        if (lampGlass) lampGlass.SetColor("_EmissionColor", new Color(1f, 0.8f, 0.5f) * (night * 4f));
        if (Time.unscaledTime >= nextPick || force)
        {
            nextPick = Time.unscaledTime + 0.3f;
            var cam = Camera.main;
            bool on = night > 0.5f && lights && cam;
            int used = 0;
            if (on)
            {
                // the nearest lamps, without sorting or allocating: keep the best few in a small array
                Vector3 c = cam.transform.position;
                int k = pool.Count;
                for (int i = 0; i < k; i++) bestD[i] = float.MaxValue;
                var lamps = lights.lampPositions;
                for (int i = 0; i < lamps.Count; i++)
                {
                    float d = (lamps[i] - c).sqrMagnitude;
                    if (d >= bestD[k - 1] || d > 160f * 160f) continue;
                    int j = k - 1;
                    while (j > 0 && bestD[j - 1] > d) { bestD[j] = bestD[j - 1]; bestP[j] = bestP[j - 1]; j--; }
                    bestD[j] = d; bestP[j] = lamps[i];
                }
                for (int i = 0; i < k; i++) if (bestD[i] < float.MaxValue) { pool[i].transform.position = bestP[i] - Vector3.up * 0.4f; used = i + 1; }
            }
            for (int i = 0; i < pool.Count; i++) if (pool[i].enabled != (i < used)) pool[i].enabled = i < used;
            // traffic headlights: only when it turns dark or light (and now and then for cars that joined)
            bool dark = night > 0.55f;
            if (Application.isPlaying && dark && spawner) PickBeams(spawner.spawned, cam);
            if (Application.isPlaying && (dark != headlightsOn || Time.unscaledTime >= nextHeadlights))
            {
                headlightsOn = dark;
                nextHeadlights = Time.unscaledTime + 5f;
                if (!spawner) spawner = FindAnyObjectByType<TrafficSpawner>();
                if (spawner)
                    foreach (var a in spawner.spawned)
                        if (a && a.TryGetComponent<VehicleLights>(out var vl)) { vl.traffic = true; vl.headlights = dark; }
            }
        }
    }

    [Tooltip("Cars of the traffic whose headlights throw light on the road: the nearest ones, within so many metres.")]
    public int beamCars = 2;
    public float beamsWithin = 45f;
    readonly List<VehicleLights> shining = new();

    /// <summary>Lets the nearest few cars of the traffic light the road (public for tests).</summary>
    public void PickBeams(List<TrafficAgent> cars, Camera cam)
    {
        foreach (var l in shining) if (l) l.shines = false;
        shining.Clear();
        if (!cam) return;
        Vector3 eye = cam.transform.position;
        for (int k = 0; k < beamCars; k++)
        {
            VehicleLights best = null;
            float bestAway = beamsWithin * beamsWithin;
            foreach (var a in cars)
            {
                if (!a) continue;
                float away = (a.transform.position - eye).sqrMagnitude;
                if (away >= bestAway || !a.TryGetComponent<VehicleLights>(out var l) || l.shines) continue;
                best = l; bestAway = away;
            }
            if (!best) break;
            best.traffic = best.shines = true;
            shining.Add(best);
        }
    }

    static Vector3 Dir(float elevation, float azimuth)
    {
        float e = elevation * Mathf.Deg2Rad, a = azimuth * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(e) * Mathf.Sin(a), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Cos(a));
    }
}

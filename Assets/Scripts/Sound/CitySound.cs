using System;
using UnityEngine;

/// <summary>
/// The sounds of the game, all made in code (Synth): the player's engine, tyres and brakes, horn, knocks and
/// footsteps; the engines of the nearest cars (a pool of six); the hum of the city and birds by day, crickets by
/// night; quiet ticks in the menus. No music, and no adhan: that would have to be a real one.
/// Three volumes in the settings: everything, effects, surroundings. The world is silent while a menu or the
/// full map is open.
/// </summary>
public class CitySound : MonoBehaviour
{
    public static CitySound Current { get; private set; }

    public const int Pool = 6;
    /// <summary>Other cars are heard within this distance (m).</summary>
    public const float Hearing = 60f;

    AudioSource engine, rolling, skid, horn, knock, steps, city, crickets, birds, menu;
    readonly AudioSource[] others = new AudioSource[Pool];
    readonly TrafficAgent[] heard = new TrafficAgent[Pool];
    AudioClip[] stepClips, birdClips;
    AudioClip knockClip, tick, chosen;
    TrafficSpawner spawner;
    PlayerDriver player;
    float nextPick, nextBird, walked, revs = 0.8f, sliding;
    Vector3 lastFeet;
    System.Random rng;

    /// <summary>Volumes in use, 0 to 1.</summary>
    public static float Effects => GameSettings.Current.effectsVolume / 100f;
    public static float Surroundings => GameSettings.Current.ambienceVolume / 100f;

    void Awake()
    {
        Current = this;
        Make();
    }

    void OnDestroy()
    {
        if (Current != this) return;
        Current = null;
        AudioListener.pause = false;
    }

    AudioSource Source(string name, float[] loop, float spatial)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.spatialBlend = spatial;
        s.dopplerLevel = 0.3f;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.minDistance = 4f; s.maxDistance = Hearing;
        s.volume = 0f;
        if (loop != null) { s.clip = Synth.Clip(name, loop); s.loop = true; }
        return s;
    }

    /// <summary>Makes the clips and sources (Awake; editor tests call it).</summary>
    public void Make()
    {
        if (engine) return;
        rng = new System.Random(12);
        var motor = Synth.Engine();
        engine = Source("Engine", motor, 0f);
        rolling = Source("Tyres rolling", Synth.Rolling(), 0f);
        skid = Source("Tyres sliding", Synth.Skid(), 0f);
        horn = Source("Horn", Synth.Horn(), 0f);
        city = Source("City", Synth.City(), 0f);
        crickets = Source("Crickets", Synth.Crickets(), 0f);
        for (int i = 0; i < Pool; i++) { others[i] = Source($"Traffic {i + 1}", null, 1f); others[i].clip = engine.clip; others[i].loop = true; }
        knock = Source("Knocks", null, 0.4f);
        steps = Source("Footsteps", null, 0f);
        birds = Source("Birds", null, 0.6f);
        birds.maxDistance = 90f;
        menu = Source("Menu", null, 0f);
        menu.ignoreListenerPause = true;
        knockClip = Synth.Clip("Knock", Synth.Impact());
        stepClips = new[] { 0, 1, 2, 3 }.Select2(i => Synth.Clip("Step", Synth.Step(i)));
        birdClips = new[] { 0, 1, 2, 3 }.Select2(i => Synth.Clip("Bird", Synth.Bird(i)));
        tick = Synth.Clip("Tick", Synth.Click(false));
        chosen = Synth.Clip("Chosen", Synth.Click(true));
    }

    void Start()
    {
        spawner = FindFirstObjectByType<TrafficSpawner>();
        player = FindFirstObjectByType<PlayerDriver>();
        // the clips are ready but silent: nothing is loaded in the middle of a drive
        foreach (var s in new[] { engine, rolling, skid, city, crickets }) s.Play();
        foreach (var s in others) { s.time = (float)rng.NextDouble() * s.clip.length; s.Play(); }
        nextBird = 3f;
    }

    void Update()
    {
        AudioListener.volume = GameSettings.Current.masterVolume / 100f;
        bool still = GameMenu.IsOpen || MapHud.FullOpen;
        if (AudioListener.pause != still) AudioListener.pause = still;
        if (still) return;
        Drive(Time.deltaTime);
        Walk();
        Around();
        Traffic();
    }

    // ------------------------------------------------------------------ the player
    /// <summary>The revs of an engine (1 = 1500 a minute) at this speed: five gears, changing up at about 3800.</summary>
    public static float Revs(float kmh, float throttle, float topKmh)
    {
        kmh = Mathf.Abs(kmh);
        float idle = 0.55f + 0.25f * Mathf.Clamp01(Mathf.Abs(throttle));
        float[] tops = { 0.17f, 0.32f, 0.50f, 0.72f, 1.05f };          // share of the top speed each gear reaches
        for (int g = 0; g < tops.Length; g++)
        {
            float top = tops[g] * topKmh;
            if (kmh > top && g < tops.Length - 1) continue;
            return Mathf.Max(idle, Mathf.Lerp(0.55f, 2.5f, kmh / top) + 0.12f * Mathf.Clamp01(throttle));
        }
        return 2.5f;
    }

    /// <summary>How hard the tyres slide, 0 to 1: sideways, or wheels locked or spinning.</summary>
    public static float Slide(CarController car)
    {
        if (car.SpeedKmh < 8f) return 0f;
        float worst = 0f;
        for (int i = 0; i < 4; i++)
        {
            var w = i switch { 0 => car.front.left, 1 => car.front.right, 2 => car.rear.left, _ => car.rear.right };
            if (!w || !w.GetGroundHit(out var hit)) continue;
            worst = Mathf.Max(worst, Mathf.InverseLerp(0.28f, 0.75f, Mathf.Abs(hit.sidewaysSlip)), Mathf.InverseLerp(0.45f, 1.1f, Mathf.Abs(hit.forwardSlip)));
        }
        return worst;
    }

    void Drive(float dt)
    {
        var car = player ? player.Vehicle : null;
        float fx = Effects;
        if (!car)
        {
            engine.volume = Mathf.MoveTowards(engine.volume, 0f, dt * 2f);
            rolling.volume = skid.volume = 0f;
            if (horn.isPlaying) horn.Stop();
            return;
        }
        float kmh = car.SpeedKmh, gas = Mathf.Abs(car.throttle);
        revs = Mathf.MoveTowards(revs, Revs(kmh, gas, car.topSpeedKmh), dt * 3.5f);
        engine.pitch = Mathf.Clamp(revs * (car.twoWheeler ? 1.25f : car.Body.mass > 4000f ? 0.62f : 1f), 0.3f, 3f);
        engine.volume = Mathf.MoveTowards(engine.volume, fx * (0.16f + 0.24f * gas + 0.10f * Mathf.InverseLerp(0f, 80f, kmh)), dt * 1.5f);
        rolling.volume = fx * 0.42f * Mathf.Pow(Mathf.InverseLerp(4f, 110f, kmh), 0.8f);
        rolling.pitch = 0.75f + kmh / 140f;
        sliding = Mathf.MoveTowards(sliding, Slide(car), dt * 6f);
        skid.volume = fx * 0.45f * sliding;
        skid.pitch = 0.9f + 0.15f * Mathf.InverseLerp(10f, 80f, kmh);
        bool blow = GameKeys.Held(GameKeys.Act.Horn);
        horn.volume = fx * 0.4f;
        if (blow && !horn.isPlaying) horn.Play(); else if (!blow && horn.isPlaying) horn.Stop();
    }

    void Walk()
    {
        var p = PlayerCharacter.Current;
        if (!p || !p.OnFoot || !p.Grounded || p.Praying) { walked = 0f; if (p) lastFeet = p.transform.position; return; }
        walked += SliceGeo.Flat(p.transform.position - lastFeet).magnitude;
        lastFeet = p.transform.position;
        float stride = p.CurrentGait == PlayerCharacter.Gait.Run ? 1.15f : 0.68f;
        if (walked < stride) return;
        walked = 0f;
        steps.pitch = 0.92f + (float)rng.NextDouble() * 0.16f;
        steps.PlayOneShot(stepClips[rng.Next(stepClips.Length)], Effects * (p.CurrentGait == PlayerCharacter.Gait.Run ? 0.5f : 0.3f));
        steps.volume = 1f;
    }

    /// <summary>The player's vehicle knocked against something (ImpactWatch): speed along the contact, m/s.</summary>
    public static void Knock(Vector3 at, float speed)
    {
        var c = Current;
        if (!c || !c.knock || speed < 0.8f) return;
        c.knock.transform.position = at;
        c.knock.volume = 1f;
        c.knock.pitch = Mathf.Lerp(1.2f, 0.75f, Mathf.InverseLerp(1f, 12f, speed));
        c.knock.PlayOneShot(c.knockClip, Effects * Mathf.Lerp(0.12f, 0.9f, Mathf.InverseLerp(0.8f, 10f, speed)));
    }

    /// <summary>A tick in the menus: moving on, or something chosen.</summary>
    public static void Tick(bool chose)
    {
        var c = Current;
        if (!c || !c.menu || !Application.isPlaying) return;
        AudioListener.volume = GameSettings.Current.masterVolume / 100f;
        c.menu.volume = 1f;
        c.menu.PlayOneShot(chose ? c.chosen : c.tick, Effects * 0.5f);
    }

    // ------------------------------------------------------------------ the city
    /// <summary>How loud the hum, the birds and the crickets are (0 to 1) for this much night.</summary>
    public static (float hum, float birds, float crickets) Mix(float night) =>
        (Mathf.Lerp(0.30f, 0.13f, night), Mathf.Clamp01(1f - night * 2f), Mathf.Clamp01(night * 2f - 1f) * 0.16f);

    void Around()
    {
        var (hum, song, chirp) = Mix(DayNight.Current ? DayNight.Current.Night : 0f);
        float v = Surroundings, inside = player && player.Vehicle ? 0.6f : 1f;             // quieter from inside a car
        city.volume = v * hum * inside;
        crickets.volume = v * chirp * inside;
        if (Time.time < nextBird) return;
        nextBird = Time.time + 1.6f + (float)rng.NextDouble() * 6f;
        var cam = Camera.main;
        if (song < 0.05f || !cam) return;
        // somewhere in the trees round about
        float a = (float)rng.NextDouble() * Mathf.PI * 2f;
        birds.transform.position = cam.transform.position + new Vector3(Mathf.Cos(a), 0.35f, Mathf.Sin(a)) * (12f + 25f * (float)rng.NextDouble());
        birds.volume = 1f;
        birds.pitch = 0.92f + 0.16f * (float)rng.NextDouble();
        birds.PlayOneShot(birdClips[rng.Next(birdClips.Length)], v * song * inside * 0.32f);
    }

    void Traffic()
    {
        var cam = Camera.main;
        if (!spawner || !cam) return;
        Vector3 ear = cam.transform.position;
        if (Time.time >= nextPick) { nextPick = Time.time + 0.35f; PickNearest(ear); }
        float fx = Effects;
        for (int i = 0; i < Pool; i++)
        {
            var a = heard[i];
            var s = others[i];
            if (!a) { s.volume = 0f; continue; }
            s.transform.position = a.transform.position + Vector3.up * 0.6f;
            var car = a.GetComponent<CarController>();
            float big = car.Body.mass > 4000f ? 0.62f : car.twoWheeler ? 1.3f : 0.95f;
            s.pitch = Mathf.Clamp(Revs(car.SpeedKmh, car.throttle, car.topSpeedKmh) * big, 0.3f, 3f);
            s.volume = Mathf.MoveTowards(s.volume, fx * (0.28f + 0.22f * Mathf.InverseLerp(0f, 50f, car.SpeedKmh)), Time.deltaTime * 1.5f);
        }
    }

    /// <summary>The pool goes to the cars nearest the ear; a car that keeps its place keeps its source (public for tests).</summary>
    public int PickNearest(Vector3 ear)
    {
        Span<float> best = stackalloc float[Pool];
        var near = new TrafficAgent[Pool];
        for (int i = 0; i < Pool; i++) best[i] = Hearing * Hearing;
        foreach (var a in spawner.spawned)
        {
            if (!a) continue;
            float d = (a.transform.position - ear).sqrMagnitude;
            if (d >= best[Pool - 1]) continue;
            int j = Pool - 1;
            while (j > 0 && best[j - 1] > d) { best[j] = best[j - 1]; near[j] = near[j - 1]; j--; }
            best[j] = d; near[j] = a;
        }
        for (int i = 0; i < Pool; i++) if (heard[i] && Array.IndexOf(near, heard[i]) < 0) { heard[i] = null; others[i].volume = 0f; }
        int count = 0;
        foreach (var a in near)
        {
            if (!a) continue;
            count++;
            if (Array.IndexOf(heard, a) >= 0) continue;
            int free = Array.FindIndex(heard, h => !h);
            if (free >= 0) heard[free] = a;
        }
        return count;
    }

    /// <summary>For tests: every looping source and the spawner it listens to.</summary>
    public AudioSource[] LoopsForTest => new[] { engine, rolling, skid, horn, city, crickets };
    public void ListenForTest(TrafficSpawner s) => spawner = s;
    public int Heard => Array.FindAll(heard, h => h).Length;
}

static class CitySoundTools
{
    public static B[] Select2<A, B>(this A[] from, Func<A, B> f) => Array.ConvertAll(from, x => f(x));
}

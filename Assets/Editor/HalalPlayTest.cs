using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Plays the halal systems in the editor's play mode, in the real frame loop with traffic and people:
/// the title menu, the pause menu, a prayer reminder and Dhuhr prayed at the masjid on Jinnah Avenue,
/// the ambulance run to Marvi Road driven gently, sadaqah given from the menu, then a walk back to the
/// player's own car and the food packs to three families (loaded on foot, delivered from the car).
/// Watches the delivery offer, the save file and the console. Open the map scene, press play, then call
/// Begin(); the report is Verification/Halal/PlayTest.txt, with screenshots play_*.png beside it. The
/// save goes to Verification/Halal/play_save.json, never to the game's own save.
/// </summary>
public static class HalalPlayTest
{
    const string Folder = "Verification/Halal", ReportPath = Folder + "/PlayTest.txt";
    enum Part { Title, Pause, ToMasjid, Pray, ToAmbulance, ToPatient, AtPatient, ToHospital, AtHospital, Give, ToCar, ToKitchen, OutAtKitchen, WalkKitchen, Load, BackToCar, ToHome, Done }

    static PlayerCharacter p; static PlayerDriver d; static FootCamera foot; static CarController own, amb, car;
    static JobBoard board; static MissionBoard mb; static Prayers prayers; static GameClock clock; static GameMenu menu; static Halal halal;
    static TrafficSpawner spawner; static RouteFollower follow;
    // The driver is steered every physics step (FixedStepHook), while Drive() keeps being called: an
    // editor stall then cannot leave stale throttle on the car (it once ran red lights that way).
    static FixedStepHook hook;
    static int driveFrame = -10;
    static void OnFixed(float dt) { if (follow != null && Time.frameCount - driveFrame <= 2) follow.Drive(dt); }
    static Part part; static float partSince, began, limit; static int frames, errors, rescues, shots, home;
    static float worstFrame, driven, walked, stuckFor; static Vector3 last, stuckAt;
    static readonly List<string> notes = new();
    static readonly List<(bool ok, string what)> checks = new();
    static bool sawReminder, sawPausedTime, deliverySuspended;
    static string reminderText;
    public static bool Running { get; private set; }

    static string SavePath => Path.GetFullPath(Folder + "/play_save.json");

    public static string Begin(float seconds = 1800f)
    {
        if (!Application.isPlaying) return "not in play mode";
        menu = GameMenu.Current; board = JobBoard.Current; mb = MissionBoard.Current; prayers = Prayers.Current; clock = GameClock.Current; halal = Halal.Current;
        if (!menu || !board || !mb || !prayers || !clock || !halal) return "the halal systems are not all in the scene";
        if (mb.Missions == null || board.Legs == null) return "the boards are not set up yet";
        d = board.player; p = d.GetComponent<PlayerCharacter>(); foot = d.footCamera;
        own = Object.FindFirstObjectByType<VehicleSwitcher>().cars[0]; amb = mb.ambulance;
        spawner = Object.FindFirstObjectByType<TrafficSpawner>();
        Directory.CreateDirectory(Folder);
        foreach (var f in Directory.GetFiles(Folder, "play_*.png")) File.Delete(f);
        if (File.Exists(SavePath)) File.Delete(SavePath);
        SaveStore.PathOverride = SavePath;
        board.saving = true;
        board.LoadSave();                                   // fresh: Rs 0, trust 50, clock 08:00 today
        board.TrustLog.Clear(); board.ImpactLog.Clear();
        frames = errors = rescues = shots = 0; worstFrame = driven = walked = 0f; home = 1;
        notes.Clear(); checks.Clear(); sawReminder = sawPausedTime = deliverySuspended = false; reminderText = null;
        p.acceptInput = false; foot.acceptInput = false;
        began = Time.realtimeSinceStartup; limit = seconds; last = p.transform.position; stuckAt = last; stuckFor = 0f;
        Running = true;
        Application.logMessageReceived += Log;
        EditorApplication.update += Tick;
        FixedStepHook.Step -= OnFixed;
        FixedStepHook.Step += OnFixed;
        driveFrame = -10;
        hook = new GameObject("Test driver step") { hideFlags = HideFlags.DontSave }.AddComponent<FixedStepHook>();
        Check(menu.Open == GameMenu.Page.Title && Time.timeScale == 0f, $"the game starts at the title menu, standing still (time scale {Time.timeScale})");
        Go(Part.Title);
        Note($"start: {board.Status()}, {clock.Text}; save {SavePath} ({board.SaveNote})");
        return "started";
    }

    static void Log(string text, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        errors++;
        Note($"{type}: {text} {stack.Split('\n').FirstOrDefault()}");
    }

    static float Now => Time.realtimeSinceStartup - began;
    static void Note(string s) { if (notes.Count < 80) notes.Add($"{Now:0} s: {s}"); }
    static void Check(bool ok, string what) { checks.Add((ok, what)); Note($"{(ok ? "PASS" : "FAIL")} {what}"); }
    static bool shotHere;
    static void Go(Part next) { route = null; shotHere = false; part = next; partSince = Time.realtimeSinceStartup; stuckFor = 0f; stuckAt = p.transform.position; }
    static float In => Time.realtimeSinceStartup - partSince;
    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    static void Shot(string name) { shots++; ScreenCapture.CaptureScreenshot($"{Folder}/play_{shots}_{name}.png"); }

    static int lastFrame = -1;
    static void Tick()
    {
        if (!Application.isPlaying) { Stop("play mode ended"); return; }
        if (Time.frameCount == lastFrame || EditorApplication.isPaused) return;
        lastFrame = Time.frameCount;
        frames++;
        if (frames > 5 && Time.timeScale > 0f) worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime);
        float moved = Flat(p.transform.position - last).magnitude;
        if (d.Vehicle) { if (moved < 5f) driven += moved; } else if (moved < 2f) walked += moved;
        last = p.transform.position;
        if (prayers.Message != null && prayers.Message.StartsWith("Dhuhr in")) { sawReminder = true; reminderText = prayers.Message; }
        if (mb.Active != null && board.Suspended && !board.ActiveBeacon) deliverySuspended = true;
        Act();
        if (part == Part.Done) Stop(null);
        else if (Now > limit) Stop("ran out of time");
    }

    static void Act()
    {
        Vector3 at = p.transform.position;
        switch (part)
        {
            case Part.Title:
                if (In < 1.5f) break;
                if (!shotHere) { shotHere = true; Shot("title"); break; }
                if (In < 2.5f) break;
                menu.Select(menu.Items()[0].text);          // Start (no save) or Continue
                menu.Choose();
                Check(!GameMenu.IsOpen && Time.timeScale == 1f, $"Start from the title menu: the game runs ({clock.Text})");
                // a quarter of an hour before Dhuhr, so the reminder comes on the way to the masjid
                var t = prayers.Today(clock.Day);
                clock.Set(clock.Day, t.dhuhr * 60.0 - 11.0);
                Go(Part.Pause);
                break;
            case Part.Pause:
                if (In < 1f) break;
                if (!GameMenu.IsOpen)
                {
                    menu.Show(GameMenu.Page.Pause);
                    double m0 = clock.Minute;
                    sawPausedTime = Time.timeScale == 0f && clock.frozen;
                    pausedAt = m0;
                    break;
                }
                if (In < 2.5f) break;
                if (!shotHere) { shotHere = true; Shot("pause_menu"); break; }
                if (In < 3.5f) break;
                Check(sawPausedTime && clock.Minute == pausedAt, $"Esc menu: the game and the clock stand still ({clock.Text})");
                menu.Back();
                Check(!GameMenu.IsOpen && Time.timeScale == 1f, "Esc again: back to the game");
                Go(Part.ToMasjid);
                break;
            case Part.ToMasjid:
            {
                var m = prayers.Places.First(x => x.name == "Masjid, Jinnah Avenue");
                Vector3 to = Flat(m.point - at);
                if (sawReminder && !shotHere) { shotHere = true; Shot("prayer_reminder"); }
                if (to.magnitude < 2f) { p.wish = Vector3.zero; Go(Part.Pray); break; }
                p.wish = WalkWish(at, m.point);
                if (In > WalkLimit) { Note($"did not reach the masjid, {to.magnitude:0} m left"); rescues++; p.Teleport(m.point, Quaternion.identity); }
                break;
            }
            case Part.Pray:
                p.wish = Vector3.zero;
                if (Prayers.Busy) { if (!shotHere) { shotHere = true; Shot("praying"); } break; }
                if (prayers.prayed > 0)
                {
                    Check(prayers.prayedAtMasjid == 1 && prayers.Message != null && prayers.Message.Contains("congregation"), $"Dhuhr prayed at the masjid: \"{prayers.Message}\"; reminder seen on the way: \"{reminderText}\"");
                    Check(sawReminder, "the reminder came before the time");
                    if (mb.Accept(1)) Note($"ambulance run accepted: {mb.Message}");
                    Go(Part.ToAmbulance);
                    break;
                }
                if (prayers.Within(clock.Day, clock.Hours, out _) == PrayerTimes.Prayer.Dhuhr) { if (!prayers.TryPray()) Note($"could not pray: {prayers.Message}"); }
                else if (In > 60f) { Note($"still waiting for Dhuhr at {clock.Text}"); Go(Part.Pray); }
                break;
            case Part.ToAmbulance:
            {
                Vector3 to = Flat(amb.transform.position - at);
                if (d.Nearest() == amb && In > 0.5f)
                {
                    p.wish = Vector3.zero;
                    if (d.TryEnter())
                    {
                        Check(d.Vehicle == amb, $"into the ambulance, as lent; delivery offer waiting {board.Suspended}");
                        OntoLane(amb);
                        StartDrive(amb, mb.Active.steps[1].stop.lanes, true);
                        Shot("ambulance");
                        Go(Part.ToPatient);
                    }
                    else Note("could not get in: " + d.Message);
                    break;
                }
                p.wish = WalkWish(at, amb.transform.position);
                if (In > WalkLimit) { Note("did not reach the ambulance; put beside it"); rescues++; if (ExitSpot.Find(amb, out var f)) p.Teleport(f, Quaternion.identity); Go(Part.ToAmbulance); }
                break;
            }
            case Part.ToPatient:
                if (!shotHere && mb.ClockRunning) { shotHere = true; Check(mb.StepIndex == 1, $"the ambulance clock runs: {JobBoard.Clock(mb.Allowance)} allowed for {mb.Active.steps[1].stop.name} and {mb.Active.steps[2].stop.name}"); }
                if (mb.Aboard) { Shot("patient_aboard"); StartDrive(amb, mb.Now.stop.lanes, true); Go(Part.ToHospital); break; }
                if (Drive()) { car.throttle = 0f; car.brake = 1f; }
                break;
            case Part.ToHospital:
                if (mb.Active == null)
                {
                    Check(mb.Last != null && mb.Last.done && mb.Last.lines.Any(l => l.Contains("in time")) && mb.ambulanceRuns == 1, $"ambulance run: {string.Join(" | ", mb.Last?.lines ?? new string[0])}");
                    Shot("ambulance_summary");
                    car.throttle = 0f; car.brake = 1f;
                    Go(Part.AtHospital);
                    break;
                }
                if (Drive()) { car.throttle = 0f; car.brake = 1f; }
                break;
            case Part.AtHospital:
                car.brake = 1f;
                if (In < 2f || car.SpeedKmh > 1f) break;
                if (d.TryExit()) { Go(Part.Give); break; }
                if (In > 6f) { Note("no safe place to get out of the ambulance; moved a little"); rescues++; OntoLane(amb); Go(Part.AtHospital); }
                break;
            case Part.Give:
                if (!GameMenu.IsOpen) { menu.Show(GameMenu.Page.Pause); menu.Select("Zakat and sadaqah"); menu.Choose(); break; }
                if (In < 1.5f) break;
                if (!shotHere) { shotHere = true; Shot("zakat_sadaqah"); break; }
                if (In < 2.5f) break;
                long w0 = board.Wallet;
                menu.Select("Give Rs 100"); menu.Choose(); menu.Select("Yes, give"); menu.Choose();
                Check(board.Wallet == w0 - 100 && halal.giving.sadaqahGiven == 100, $"sadaqah Rs 100 from the menu: \"{menu.Note}\"; {board.Status()}");
                menu.Back(); menu.Back();
                Check(!GameMenu.IsOpen, "back to the game");
                if (mb.Accept(4)) Note($"food packs accepted: {mb.Message}");
                Go(Part.ToCar);
                break;
            case Part.ToCar:
            {
                Vector3 to = Flat(own.transform.position - at);
                if (d.Nearest() == own && In > 0.5f)
                {
                    p.wish = Vector3.zero;
                    if (d.TryEnter()) { OntoLane(own); StartDrive(own, LaneRoute.Near(FindLanes(), mb.Now.stop.point, 30f), false); Go(Part.ToKitchen); }
                    else Note("could not get into the car: " + d.Message);
                    break;
                }
                p.wish = WalkWish(at, own.transform.position);
                if (In > WalkLimit) { Note($"did not reach the car, {to.magnitude:0} m left; put beside it"); rescues++; if (ExitSpot.Find(own, out var f)) p.Teleport(f, Quaternion.identity); Go(Part.ToCar); }
                break;
            }
            case Part.ToKitchen:
                if (Drive() && car.SpeedKmh < 1f) Go(Part.OutAtKitchen);
                break;
            case Part.OutAtKitchen:
                car.brake = 1f;
                if (d.TryExit()) { Go(Part.WalkKitchen); break; }
                if (In > 4f) { Note("no safe place to get out here"); rescues++; Go(Part.WalkKitchen); }
                break;
            case Part.WalkKitchen:
            {
                Vector3 to = Flat(mb.Now.stop.point - at);
                if (to.magnitude < 1.5f) { p.wish = Vector3.zero; Go(Part.Load); break; }
                p.wish = WalkWish(at, mb.Now.stop.point);
                if (In > WalkLimit) { Note($"could not walk to the masjid, {to.magnitude:0} m left"); rescues++; p.Teleport(mb.Now.stop.point, Quaternion.identity); }
                break;
            }
            case Part.Load:
                p.wish = Vector3.zero;
                if (mb.StepIndex == 0) { mb.holdInput = true; if (In > 1f && !shotHere) { shotHere = true; Shot("loading_food_packs"); } if (In > 10f) { Note($"loading did not finish: {mb.Objective()}"); Go(Part.Load); } break; }
                mb.holdInput = false;
                Check(mb.StepIndex == 1, $"food packs loaded on foot by holding E: \"{mb.Message}\"");
                Go(Part.BackToCar);
                break;
            case Part.BackToCar:
            {
                Vector3 to = Flat(own.transform.position - at);
                if (d.Nearest() == own && In > 0.5f)
                {
                    p.wish = Vector3.zero;
                    if (d.TryEnter()) { home = 1; StartDrive(own, mb.Now.stop.lanes, false); Go(Part.ToHome); }
                    break;
                }
                p.wish = WalkWish(at, own.transform.position);
                if (In > WalkLimit) { Note("did not get back to the car"); rescues++; if (ExitSpot.Find(own, out var f)) p.Teleport(f, Quaternion.identity); Go(Part.BackToCar); }
                break;
            }
            case Part.ToHome:
                if (mb.Active == null)
                {
                    Check(mb.Last != null && mb.Last.done && mb.communityJobs == 1, $"food packs: {string.Join(" | ", mb.Last?.lines ?? new string[0])}");
                    Shot("food_packs_done");
                    car.throttle = 0f; car.brake = 1f;
                    Go(Part.Done);
                    break;
                }
                if (mb.StepIndex > home) { home = mb.StepIndex; Note($"food pack {home - 1} handed over; next: {mb.Now.stop.name}"); StartDrive(own, mb.Now.stop.lanes, false); }
                if (Drive()) { car.throttle = 0f; car.brake = 1f; }
                break;
        }
        if (p.OnFoot) { foot.yaw = Mathf.MoveTowardsAngle(foot.yaw, Quaternion.LookRotation(p.transform.forward).eulerAngles.y, 90f * Time.deltaTime); foot.pitch = 14f; }
    }

    static double pausedAt;

    /// <summary>Follows the current path; true at its end. Gets going again if stuck for long.</summary>
    static bool Drive()
    {
        driveFrame = Time.frameCount;          // steered in OnFixed, every physics step
        if (!hook) hook = new GameObject("Test driver step") { hideFlags = HideFlags.DontSave }.AddComponent<FixedStepHook>();   // a scene load removes it
        Vector3 at = car.transform.position;
        if ((at - stuckAt).sqrMagnitude > 16f || follow.Queued || follow.HeldBySignal || follow.Arrived) { stuckAt = at; stuckFor = 0f; }
        else if ((stuckFor += Time.deltaTime) > 25f)
        {
            rescues++; stuckFor = 0f;
            Note($"no progress for 25 s at {at:F0}; set back on its lane");
            var path = follow.Path;
            int i = Mathf.Min(follow.Index + 1, path.Count - 2);
            Place(car, path[i].transform.position, path[i + 1].transform.position - path[i].transform.position);
            follow = new RouteFollower(car, path.Skip(i).ToList()) { gentle = follow.gentle, cruiseKmh = follow.cruiseKmh };
        }
        return follow.Arrived;
    }

    static void StartDrive(CarController c, List<LaneNode> to, bool gentle)
    {
        car = c;
        var from = LaneRoute.Near(spawner.spawnNodes.Concat(FindLanes()), c.transform.position, 12f).Where(n => Vector3.Dot(Flat(n.next[0].transform.position - n.transform.position), Flat(c.transform.forward)) > 0f).Take(3).ToList();
        var path = from.Count > 0 ? LaneRoute.Find(from, to, out _) : null;
        if (path == null) { Note($"no lane path from {c.transform.position:F0}; set on the nearest lane"); OntoLane(c); path = LaneRoute.Find(new[] { lane }, to, out _); }
        follow = new RouteFollower(c, path) { gentle = gentle, cruiseKmh = gentle ? 38f : 42f };
    }

    static LaneNode[] lanes;
    static IEnumerable<LaneNode> FindLanes() => lanes ??= Object.FindObjectsByType<LaneNode>(FindObjectsSortMode.None).Where(n => n.next.Count > 0).ToArray();
    static LaneNode lane;

    /// <summary>Sets the vehicle on the nearest free lane (out of the car park, as the delivery play test does).</summary>
    static void OntoLane(CarController c)
    {
        lane = FindLanes().OrderBy(n => (n.transform.position - c.transform.position).sqrMagnitude)
            .FirstOrDefault(n => !Physics.CheckSphere(n.transform.position + Vector3.up * 1.6f, 1.3f, ~0, QueryTriggerInteraction.Ignore)
                                 && spawner.spawned.All(a => !a || (a.transform.position - n.transform.position).sqrMagnitude > 200f));
        Place(c, lane.transform.position, lane.next[0].transform.position - lane.transform.position);
        Note($"{c.displayName} set on the lane at {lane.transform.position:F0}");
    }

    static void Place(CarController c, Vector3 at, Vector3 dir)
    {
        c.transform.SetPositionAndRotation(at + Vector3.up * 0.3f, Quaternion.LookRotation(Flat(dir)));
        c.Body.position = c.transform.position; c.Body.rotation = c.transform.rotation;
        c.Body.linearVelocity = c.Body.angularVelocity = Vector3.zero;
    }

    // ------------------------------------------------------------------ walking along the footways
    static List<Vector3> route;
    static float WalkLimit = 60f;
    static int routeAt;
    static Vector3 routeGoal;
    static WalkNode[] walkNodes;

    /// <summary>
    /// Which way to walk to the goal: straight there when it is near and nothing is in between, otherwise
    /// along the footway network (the pedestrians' paths), stepping round whatever stands in the way.
    /// </summary>
    static Vector3 WalkWish(Vector3 at, Vector3 goal)
    {
        if (route == null || Flat(routeGoal - goal).sqrMagnitude > 1f)
        {
            route = FootRoute(at, goal); routeAt = 0; routeGoal = goal;
            float len = Flat(route[0] - at).magnitude;
            for (int i = 1; i < route.Count; i++) len += Flat(route[i] - route[i - 1]).magnitude;
            WalkLimit = 40f + len / 2f;                     // running at about 5 m/s, with room for stepping round people
            Note($"walking {route.Count} footway points, {len:0} m, to {goal:F0}");
        }
        while (routeAt < route.Count - 1 && Flat(route[routeAt] - at).magnitude < 1.6f) routeAt++;
        Vector3 next = route[Mathf.Min(routeAt, route.Count - 1)];
        p.run = Flat(goal - at).magnitude > 12f;
        return Detour(at, Flat(next - at).normalized);
    }

    static bool Clear(Vector3 a, Vector3 b) => !LaneRoute.Blocked(a + Vector3.up * 0.9f, b + Vector3.up * 0.9f);

    static List<Vector3> FootRoute(Vector3 from, Vector3 to)
    {
        if (Flat(to - from).magnitude < 15f && Clear(from, to)) return new List<Vector3> { to };
        walkNodes ??= Object.FindObjectsByType<WalkNode>(FindObjectsSortMode.None).Where(n => n.links.Count > 0).ToArray();
        WalkNode Nearest(Vector3 p) => walkNodes.OrderBy(n => Flat(n.transform.position - p).sqrMagnitude).Take(12).FirstOrDefault(n => Clear(p, n.transform.position))
                                        ?? walkNodes.OrderBy(n => Flat(n.transform.position - p).sqrMagnitude).First();
        WalkNode a = Nearest(from), b = Nearest(to);
        var cost = new Dictionary<WalkNode, float> { [a] = 0f };
        var prev = new Dictionary<WalkNode, WalkNode>();
        var open = new SortedSet<(float f, int id, WalkNode n)>(Comparer<(float f, int id, WalkNode n)>.Create((x, y) => x.f != y.f ? x.f.CompareTo(y.f) : x.id.CompareTo(y.id)));
        open.Add((0f, a.GetInstanceID(), a));
        while (open.Count > 0)
        {
            var cur = open.Min; open.Remove(cur);
            if (cur.n == b) break;
            foreach (var nb in cur.n.links)
            {
                if (!nb) continue;
                float c = cost[cur.n] + Flat(nb.transform.position - cur.n.transform.position).magnitude;
                if (cost.TryGetValue(nb, out float old) && old <= c) continue;
                cost[nb] = c; prev[nb] = cur.n;
                open.Add((c + Flat(b.transform.position - nb.transform.position).magnitude, nb.GetInstanceID(), nb));
            }
        }
        var list = new List<Vector3> { to };
        if (!prev.ContainsKey(b) && a != b) return list;
        for (var n = b; n != null; n = prev.TryGetValue(n, out var q) ? q : null) list.Insert(0, n.transform.position);
        return list;
    }

    /// <summary>Straight on, or along whatever stands in the way.</summary>
    static Vector3 Detour(Vector3 at, Vector3 dir)
    {
        if ((at - stuckAt).sqrMagnitude > 1f) { stuckAt = at; stuckFor = 0f; }
        else if ((stuckFor += Time.deltaTime) > 2f) { stuckFor = 0f; dir = Quaternion.Euler(0f, 90f, 0f) * dir; }
        for (int k = 0; k < 9; k++)
        {
            float turn = (k + 1) / 2 * 22.5f * (k % 2 == 0 ? 1f : -1f);
            Vector3 way = Quaternion.Euler(0f, turn, 0f) * dir;
            if (!Physics.SphereCast(at + Vector3.up * 0.9f, 0.3f, way, out var h, 1.3f, ~0, QueryTriggerInteraction.Ignore) || ExitSpot.IsGround(h.collider)) return way;
        }
        return Quaternion.Euler(0f, 120f, 0f) * dir;
    }

    static void Stop(string why)
    {
        EditorApplication.update -= Tick;
        FixedStepHook.Step -= OnFixed;
        if (hook) UnityEngine.Object.Destroy(hook.gameObject);
        Application.logMessageReceived -= Log;
        Running = false;
        if (Application.isPlaying) { if (car) { car.throttle = 0f; car.brake = 1f; } p.wish = Vector3.zero; p.acceptInput = true; foot.acceptInput = true; mb.holdInput = false; }
        var saved = File.Exists(SavePath) ? SaveStore.Load(SavePath, out _) : null;
        bool savedOk = saved != null && saved.wallet == board.Wallet && saved.prayed == prayers.prayed && saved.ambulanceRuns == mb.ambulanceRuns && saved.communityJobs == mb.communityJobs
                       && saved.giving.sadaqahGiven == halal.giving.sadaqahGiven && saved.clockDay == clock.Day;
        Check(savedOk, $"save file after the run: {(saved == null ? "missing" : $"{Fare.Rs(saved.wallet)}, trust {saved.trust}, {saved.prayed} prayers ({saved.prayedAtMasjid} at a masjid), {saved.ambulanceRuns} ambulance runs, {saved.communityJobs} community jobs, sadaqah {Fare.Rs(saved.giving.sadaqahGiven)}, day {saved.clockDay - clock.Day:+0;-0}")}");
        Check(deliverySuspended, "while a mission ran, no parcel was offered and its beacon was hidden");
        Check(errors == 0, $"console errors: {errors}");
        Check(rescues == 0, $"set back or put in place by the test: {rescues} times");
        var lost = board.TrustLog.Where(e => e.change < 0).Select(e => $"{e.what} {e.change}").ToList();
        Check(lost.Count == 0, $"no trust lost on the road (red lights, people or vehicles hit): {(lost.Count == 0 ? "none" : string.Join(", ", lost))}");
        foreach (var i in board.ImpactLog) Note("impact " + i);
        bool ok = why == null && checks.All(c => c.ok) && part == Part.Done;
        float t = Mathf.Max(1f, Now);
        var sb = new StringBuilder();
        sb.AppendLine($"Live halal systems play test - {(ok ? "PASS" : "FAIL")}  ({System.DateTime.Now:yyyy-MM-dd HH:mm}){(why == null ? "" : "  " + why)}");
        sb.AppendLine($"INFO  {t:0} s, {frames} frames ({frames / t:0} fps in the editor, longest frame {worstFrame * 1000f:0} ms); driven {driven / 1000f:0.0} km, on foot {walked:0} m; reached part {part}");
        foreach (var (c, what) in checks) sb.AppendLine($"{(c ? "PASS" : "FAIL")}  {what}");
        sb.AppendLine($"INFO  on screen at the end: {board.Status()}   {clock.Text}");
        foreach (var n in notes) sb.AppendLine("INFO    " + n);
        File.WriteAllText(ReportPath, sb.ToString());
        Debug.Log(sb.ToString());
        board.saving = false;                               // quitting play mode writes nothing more
    }
}

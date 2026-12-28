using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The player on foot among traffic and pedestrians. 40 cars are spread over the whole map, so in an
/// ordinary walk they would hardly ever meet the player: here the player is put in front of one car
/// after another for 180 s and crosses, stops, turns back or runs, and nobody may touch them.
/// Batch: -executeMethod PlayerTests.RunStreet
/// </summary>
public static partial class PlayerTests
{
    [MenuItem("Margalla Drive/Player/Test Traffic And People")] public static void RunStreet() => Exit(StreetTests());

    internal static bool StreetTests() => Report("Player among traffic and people test", "StreetTest.txt", () =>
    {
        var driver = OpenMapWithPlayer(out _, out var switcher);
        var p = driver.GetComponent<PlayerCharacter>();
        var net = SliceTrafficBuilder.Ensure();
        var built = net.Build(null, null, true);
        var spawner = net.spawner;
        var previous = Physics.simulationMode;
        Physics.simulationMode = SimulationMode.Script;
        spawner.spawned.Clear();
        spawner.Spawn();
        var agents = spawner.spawned.ToList();
        var cars = agents.Select(a => a.GetComponent<CarController>()).ToList();
        foreach (var c in cars) c.Prepare();
        foreach (var w in built.walkers) w.Init();
        float clock = 0f;
        void Tick(bool people = true)
        {
            foreach (var l in built.lights) l.Tick(clock);
            for (int i = 0; i < agents.Count; i++) { agents[i].Drive(); cars[i].Step(); }
            spawner.Recycle(0.02f);
            if (people) foreach (var w in built.walkers) w.Step(0.02f);
            p.Step(0.02f);
            Physics.Simulate(0.02f);
            clock += 0.02f;
        }
        p.SetOnFoot(true);
        while (clock < 12f) Tick();                                        // traffic gets going

        // ---------------------------------------------------- 180 s of stepping out in front of cars
        string[] ways = { "walks across", "stops in the middle", "turns back half way", "runs across", "stands in the lane", "walks along the lane" };
        var rng = new System.Random(786);
        int meetings = 0, hits = 0, close = 0, held = 0, wentOn = 0, waited = 0;
        float nearest = float.MaxValue, hardest = 0f, end = 0f;
        var perWay = new int[ways.Length];
        var models = new HashSet<string>();
        var waiting = new List<(int car, Vector3 at, float since)>();
        void Meetings(float seconds)
        {
        end = clock + seconds;
        while (clock < end)
        {
            // the car: moving well, on a stretch where it will come past in 3 to 4.5 s
            int pick = -1; Vector3 meet = default, along = default; float eta = 3f + (float)rng.NextDouble() * 1.5f;
            foreach (int i in Enumerable.Range(0, agents.Count).OrderBy(i => models.Contains(cars[i].displayName) ? 1 : 0).ThenBy(_ => rng.Next()))
            {
                if (cars[i].SpeedKmh < 18f || !agents[i].target || agents[i].target.MustStop) continue;
                Vector3 to = agents[i].target.transform.position - agents[i].transform.position;
                float d = cars[i].SpeedKmh / 3.6f * eta;
                if (Flat(to).magnitude < d + 3f) continue;                 // must still be on this straight then
                meet = agents[i].transform.position + to.normalized * d;
                along = Flat(to).normalized;
                pick = i;
                break;
            }
            if (pick < 0) { Tick(); continue; }
            Vector3 left = -Vector3.Cross(Vector3.up, along);
            int way = meetings % ways.Length;
            float speed = way == 3 ? p.runSpeed : p.walkSpeed;
            // so timed that the player and the car would meet in the lane
            float start = Mathf.Min(speed * (eta - 0.4f), 7f);
            Vector3 from = Ground(meet + left * start);
            bool level = !float.IsNaN(from.y) && Mathf.Abs(from.y - meet.y) < 1.5f && !Physics.CheckCapsule(from + Vector3.up * 0.5f, from + Vector3.up * 1.5f, 0.4f)
                         && !Physics.Linecast(from + Vector3.up, meet + Vector3.up);
            if (way >= 4) { from = new Vector3(meet.x, meet.y, meet.z); level = Mathf.Abs(Ground(from).y - meet.y) < 0.5f; from = Ground(from); }
            if (!level || cars.Any(c => (Flat(c.transform.position) - Flat(from)).magnitude < 12f)) { Tick(); continue; }
            p.Teleport(from, Quaternion.LookRotation(way >= 4 ? along : -left));
            meetings++; perWay[way]++; models.Add(cars[pick].displayName);
            float began = clock, minHere = float.MaxValue, topDecel = 0f, was = cars[pick].SpeedKmh;
            bool stopped = false, touched = false;
            float last = way >= 4 ? 7f : 9f;
            while (clock - began < last && clock < end)
            {
                float t = clock - began, walked = Vector3.Dot(Flat(p.transform.position - from), -left);
                p.run = way == 3;
                p.wish = way switch
                {
                    1 => t > 2.6f && t < 5.5f ? Vector3.zero : -left,
                    2 => walked > start * 0.8f || t > 3f ? left : -left,
                    4 => t > 4.5f ? left : Vector3.zero,
                    5 => t > 5f ? left : along,
                    _ => -left,
                };
                if (way < 4 && walked > start + 7f) p.wish = Vector3.zero;
                Tick();
                Vector3 chest = p.transform.position + Vector3.up;
                for (int i = 0; i < cars.Count; i++)
                {
                    if ((cars[i].transform.position - p.transform.position).sqrMagnitude > 400f) continue;
                    var box = cars[i].GetComponent<BoxCollider>();
                    Vector3 q = box.ClosestPoint(new Vector3(chest.x, Mathf.Clamp(chest.y, box.bounds.min.y, box.bounds.max.y), chest.z));
                    float gap = Flat(q - chest).magnitude - PlayerBuilder.Radius;
                    if (cars[i].SpeedKmh > 1.5f)
                    {
                        minHere = Mathf.Min(minHere, gap);
                        if (gap < 0.05f && !touched)
                        {
                            touched = true; hits++;
                            Vector3 l = cars[i].transform.InverseTransformPoint(p.transform.position);
                            log.AppendLine($"INFO    HIT: {cars[i].displayName} at {cars[i].SpeedKmh:0} km/h, player {ways[way]} at {p.transform.position:F0} ({l.x:0.0} m to its side, {l.z:0.0} m ahead of its middle), {t:0.0} s in, wants {agents[i].DesiredSpeedKmh:0} km/h{(i == pick ? "" : ", another car")}");
                        }
                    }
                }
                topDecel = Mathf.Max(topDecel, (was - cars[pick].SpeedKmh) / 3.6f / 0.02f);
                was = cars[pick].SpeedKmh;
                if (cars[pick].SpeedKmh < 2f && !stopped) { stopped = true; held++; }
            }
            p.wish = Vector3.zero;
            nearest = Mathf.Min(nearest, minHere);
            if (minHere < 0.4f && !touched) { close++; log.AppendLine($"INFO    close: {cars[pick].displayName}, player {ways[way]}, {minHere:0.00} m"); }
            hardest = Mathf.Max(hardest, topDecel);
            // out of the road: the car must drive on
            Vector3 aside = Ground(p.transform.position + left * 40f);
            p.Teleport(float.IsNaN(aside.y) ? p.transform.position + Vector3.up * 0.1f : aside, Quaternion.identity);
            if (stopped) { waited++; waiting.Add((pick, cars[pick].transform.position, clock)); }
            foreach (var w in waiting.ToList())
            {
                if ((cars[w.car].transform.position - w.at).magnitude > 8f) { wentOn++; waiting.Remove(w); }
            }
        }
        }
        Meetings(180f);
        for (float t = 0f; t < 15f && waiting.Count > 0; t += 0.02f)
        {
            Tick();
            foreach (var w in waiting.ToList()) if ((cars[w.car].transform.position - w.at).magnitude > 8f) { wentOn++; waiting.Remove(w); }
        }
        log.AppendLine($"INFO  180 s: {meetings} meetings ({string.Join(", ", ways.Select((w, i) => $"{w} {perWay[i]}"))}) with {models.Count} vehicle models; " +
                       $"cars stopped {held} times; nearest a moving car came {nearest:0.0} m; hardest braking {hardest:0} m/s2");
        Check(meetings >= 15, $"enough meetings to judge by ({meetings})");
        Check(hits == 0, $"no car touches the player in 180 s ({hits} hits, {close} passes closer than 40 cm)");
        Check(waited > 0 && wentOn >= waited - 1, $"cars drive on once the player is out of the way ({wentOn} of {waited})");

        // Control: the same meetings with cars that do not see the player must end badly, or the test proves nothing.
        var seen = typeof(PlayerCharacter).GetProperty("Current");
        seen.SetValue(null, null);
        int hitsSeen = hits, meetingsSeen = meetings;
        var keep = log;
        log = new System.Text.StringBuilder();
        Meetings(60f);
        log = keep;
        seen.SetValue(null, p);
        Check(hits - hitsSeen >= 2, $"control: when cars cannot see the player, {hits - hitsSeen} of {meetings - meetingsSeen} such meetings end in a hit");

        // ---------------------------------------------------- pedestrians
        int passes = 0, passed = 0, bumped = 0, inWall = 0; float tight = float.MaxValue;
        foreach (string how in new[] { "stands in the way", "walks at them", "runs at them" })
            foreach (var w in built.walkers.Where(w => w.target && !w.OnCrossing && !w.Waiting).ToList())
            {
                Vector3 to = Flat(w.target.transform.position - w.transform.position);
                if (to.magnitude < 8f) continue;
                Vector3 d = to.normalized, stand = Ground(w.transform.position + d * 6f);
                if (float.IsNaN(stand.y) || Physics.CheckCapsule(stand + Vector3.up * 0.5f, stand + Vector3.up * 1.5f, 0.35f)) continue;
                p.Teleport(stand, Quaternion.LookRotation(-d));
                passes++;
                Vector3 origin = w.transform.position;
                bool bump = false, wall = false, by = false;
                for (float t = 0f; t < 12f; t += 0.02f)
                {
                    bool still = how[0] == 's' || Vector3.Dot(p.transform.position - origin, d) < -3f;
                    p.run = how[0] == 'r';
                    p.wish = still ? Vector3.zero : -d;
                    foreach (var o in built.walkers) if ((o.transform.position - p.transform.position).sqrMagnitude < 900f) o.Step(0.02f);
                    p.Step(0.02f);
                    Physics.SyncTransforms();
                    float gap = Flat(w.transform.position - p.transform.position).magnitude;
                    tight = Mathf.Min(tight, gap);
                    if (gap < 0.45f) bump = true;                       // bodies overlap (radii 0.25 + 0.28 m)
                    if (Physics.OverlapSphere(w.transform.position + Vector3.up, 0.2f).Any(h => h.name.EndsWith("_Buildings"))) wall = true;
                    if (Vector3.Dot(w.transform.position - p.transform.position, d) > 0.8f) by = true;
                }
                if (bump) { bumped++; log.AppendLine($"INFO    bodies overlapped: {w.name}, player {how}"); }
                if (wall) inWall++;
                if (by) passed++; else log.AppendLine($"INFO    did not get past: {w.name}, player {how}, at {w.transform.position:F1}");
            }
        Check(passes >= 40 && bumped == 0, $"pedestrians keep clear of the player: {passes} meetings, {bumped} overlaps (nearest {tight:0.00} m middle to middle)");
        Check(passed >= passes * 0.95f, $"and get past: {passed}/{passes}");
        Check(inWall == 0, $"without stepping into a house ({inWall})");

        // a vehicle left on the footway: nobody walks through it
        int cases = 0, through = 0; var own = switcher.cars[0];
        for (int round = 0; round < 5; round++)
        {
        Place(own, new Vector3(0f, -300f, 0f), Vector3.forward);
        own.Body.isKinematic = true;
        for (float t = 0f; t < 7f; t += 0.02f) { foreach (var w in built.walkers) w.Step(0.02f); Physics.Simulate(0.02f); }
        own.Body.isKinematic = false;
        foreach (var w in built.walkers.Where(w => w.target && !w.OnCrossing && !w.Waiting).ToList())
        {
            Vector3 to = Flat(w.target.transform.position - w.transform.position);
            if (to.magnitude < 8f) continue;
            Vector3 at = Ground(w.transform.position + to.normalized * 6f);
            if (float.IsNaN(at.y) || Physics.CheckBox(at + Vector3.up * 1.2f, new Vector3(1.7f, 0.8f, 1.7f))) continue;
            Place(own, at, Vector3.Cross(Vector3.up, to));
            cases++;
            bool inside = false;
            for (float t = 0f; t < 12f; t += 0.02f)
            {
                w.Step(0.02f); own.Step(); Physics.Simulate(0.02f);
                Vector3 mid = w.transform.position + Vector3.up * 0.8f;
                if ((own.GetComponent<BoxCollider>().ClosestPoint(mid) - mid).magnitude < 0.1f) inside = true;
            }
            if (inside) { through++; log.AppendLine($"INFO    walked into the parked car: {w.name}"); }
        }
        }
        Check(cases >= 10 && through == 0, $"a car left on the footway: {cases} pedestrians came to it, {through} walked through it");

        foreach (var a in agents) if (a) Object.DestroyImmediate(a.gameObject);
        spawner.spawned.Clear();
        net.Clear();
        Physics.simulationMode = previous;
    });
}
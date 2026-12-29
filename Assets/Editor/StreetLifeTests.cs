using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Streets that stay busy near the player: cars and walkers moved out of sight only, parked cars in their places.</summary>
public static partial class WorldTests
{
    internal static bool StreetLifeTests() => Report("Busy streets test", "StreetLifeTest.txt", () =>
    {
        var net = Open(true);
        var spawner = net.spawner;
        var life = net.GetComponent<StreetLife>();
        try
        {
            Check(life && life.parkedMaterial && life.parkedMaterial.enableInstancing && life.parkedKinds.Length == 7 && life.parkedKinds.All(k => k.mesh), $"the scene has it, with {(life ? life.parkedKinds.Length : 0)} kinds of parked car");
            if (!life) return;
            spawner.spawned.Clear();
            spawner.Spawn();
            foreach (var a in spawner.spawned) a.GetComponent<CarController>().Prepare();
            foreach (var w in net.Built.walkers) w.Init();
            Check(spawner.spawned.Count == 40 && net.Built.walkers.Count == 60, "the start is as before: 40 cars and 60 people over the whole map");
            life.Prepare();
            Eye();
            var driver = Object.FindFirstObjectByType<PlayerDriver>();
            foreach (var (where, name) in new[] { (driver.transform.position, "at the start"), (new Vector3(-1192f, 0f, 226f), "Street 20, F-7"), (new Vector3(456f, 0f, -919f), "Street 50, G-6"), (new Vector3(250f, 0f, -2160f), "Street 34, G-7") })
            {
                float y = SliceBenchmark.GroundY(where.x, where.z);
                cam.transform.SetPositionAndRotation(new Vector3(where.x, y + 2.4f, where.z), Quaternion.Euler(4f, 40f, 0f));
                int Near<T>(IEnumerable<T> all) where T : Component => all.Count(t => t && SliceGeo.Flat(t.transform.position - cam.transform.position).magnitude < life.far);
                int cars0 = Near(spawner.spawned), people0 = Near(net.Built.walkers), moved0 = life.CarsMoved + life.PeopleMoved;
                int wrong = 0, bus = 0, tight = 0, steps = 0;
                for (; steps < 300 && (Near(spawner.spawned) < life.carsNear || Near(net.Built.walkers) < life.peopleNear); steps++)
                {
                    // the camera looks round as a player would
                    cam.transform.rotation = Quaternion.Euler(4f, 40f + steps * 7f, 0f);
                    var before = spawner.spawned.Select(a => (c: (Component)a, p: a.transform.position, s: 6f)).Concat(net.Built.walkers.Select(w => (c: (Component)w, p: w.transform.position, s: 2f))).ToList();
                    life.Step(cam);
                    foreach (var (c, p, s) in before)
                    {
                        if ((c.transform.position - p).sqrMagnitude < 1f) continue;
                        float d = SliceGeo.Flat(c.transform.position - cam.transform.position).magnitude;
                        if (life.Seen(cam.transform.position, p, s) || life.Seen(cam.transform.position, c.transform.position, s)) wrong++;
                        if (SliceGeo.Flat(p - cam.transform.position).magnitude < life.far || d < life.least - 1f || d > life.most + 1f) wrong++;
                        if (c is TrafficAgent t)
                        {
                            if (t.mainRoadsOnly && !t.target.mainRoad) bus++;
                            if (spawner.spawned.Any(o => o != t && (o.transform.position - t.transform.position).magnitude < 15f)) tight++;
                        }
                    }
                    Physics.SyncTransforms();
                }
                Info($"{name}: {net.Built.spawnNodes.Count(n => n && SliceGeo.Flat(n.transform.position - cam.transform.position).magnitude < life.most)} lane points where a car may start within {life.most:0} m, {net.Built.lanes.SelectMany(l => l.nodes).Count(n => n && SliceGeo.Flat(n.transform.position - cam.transform.position).magnitude < life.most)} lane points in all");
                int cars1 = Near(spawner.spawned), people1 = Near(net.Built.walkers);
                Check(cars1 >= life.carsNear * 0.8f && people1 >= life.peopleNear * 0.8f, $"{name}: within 400 m {cars0} -> {cars1} cars and {people0} -> {people1} people ({life.CarsMoved + life.PeopleMoved - moved0} moved in {steps} looks)");
                Check(wrong == 0 && bus == 0 && tight == 0, $"{name}: none taken from or put into view, all 120-350 m away ({wrong} wrong, {bus} buses off the main roads, {tight} too close together)");
            }
            Check(spawner.spawned.Count == 40 && net.Built.walkers.Count == 60, "still 40 cars and 60 people");

            // ---- the car that was moved drives on
            var moved = spawner.spawned.OrderBy(a => SliceGeo.Flat(a.transform.position - cam.transform.position).magnitude).First(a => !a.mainRoadsOnly);
            var previous = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            Vector3 from = moved.transform.position;
            for (int i = 0; i < 500; i++)
            {
                foreach (var l in net.Built.lights) l.Tick(i * 0.02f);
                foreach (var a in spawner.spawned) { a.Drive(); a.GetComponent<CarController>().Step(); }
                Physics.Simulate(0.02f);
            }
            Physics.simulationMode = previous;
            Check((moved.transform.position - from).magnitude > 15f || moved.DesiredSpeedKmh < 5f, $"a moved car drives on ({(moved.transform.position - from).magnitude:0} m in 10 s)");

            // ---- parked cars
            life.ParkAll();
            Physics.SyncTransforms();
            int lots = life.parked.GroupBy(p => (Mathf.RoundToInt(p.transform.position.x / 120f), Mathf.RoundToInt(p.transform.position.z / 120f))).Count();
            int tris = life.parkedKinds.Max(k => k.mesh.triangles.Length / 3);
            Check(life.parked.Count >= 60 && life.parked.Count <= life.parkedMost && lots >= 6, $"{life.parked.Count} parked cars in about {lots} places, at most {tris} triangles each");
            Info(string.Join(", ", life.parkedKinds.Select(k => $"{k.name} {k.mesh.triangles.Length / 3}")));
            int bad = 0;
            foreach (var p in life.parked)
            {
                var box = p.GetComponent<BoxCollider>();
                if (Physics.OverlapBox(p.transform.TransformPoint(box.center) + Vector3.up * 0.25f, box.size * 0.5f - Vector3.one * 0.25f, p.transform.rotation, ~0, QueryTriggerInteraction.Ignore).Any(c => c != box)) bad++;
                float g = SliceBenchmark.GroundY(p.transform.position.x, p.transform.position.z);
                if (Mathf.Abs(g - p.transform.position.y) > 0.05f) bad++;
            }
            Check(bad == 0, $"each stands on open ground and touches nothing ({bad} wrong)");
            var lanes = net.Built.lanes.SelectMany(l => l.nodes).Where(n => n).ToList();
            float lane = life.parked.Min(p => lanes.Min(n => SliceGeo.Flat(n.transform.position - p.transform.position).magnitude));
            Check(lane > 3f, $"none in a lane (nearest lane point {lane:0.0} m)");
            var board = Object.FindFirstObjectByType<JobBoard>();
            var stops = board.routes.SelectMany(r => new[] { r.pickup.near, r.dropoff.near }).Concat(Object.FindFirstObjectByType<MissionBoard>().missions.SelectMany(m => m.steps).Where(s => s.what != MissionBoard.Do.Board).Select(s => s.place.near)).ToList();
            float stop = life.parked.Min(p => stops.Min(s => (new Vector2(p.transform.position.x, p.transform.position.z) - s).magnitude));
            Check(stop > 5f, $"none where parcels or missions stop (nearest {stop:0} m)");
            var pic = life.parked.OrderBy(p => (p.transform.position - driver.transform.position).sqrMagnitude).First().transform;
            cam.transform.position = pic.position + pic.forward * 9f + pic.right * 5f + Vector3.up * 3f;
            cam.transform.LookAt(pic.position + Vector3.up * 0.7f);
            Shoot("parked.png");
        }
        finally
        {
            foreach (var a in spawner.spawned.ToList()) if (a) Object.DestroyImmediate(a.gameObject);
            spawner.spawned.Clear();
            var root = life ? life.transform.Find("Parked cars") : null;
            if (root) Object.DestroyImmediate(root.gameObject);
            net.Clear();
        }
    });
}

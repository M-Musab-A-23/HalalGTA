using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Puts the halal systems into the map scene: the "Halal systems" object with the game clock and the
/// prayer reminders (and the masjids where the player can pray with the congregation), zakat and sadaqah. Called whenever
/// the map scene is built, after the job board.
/// </summary>
public static class HalalBuilder
{
    /// <summary>
    /// Masjids from OpenStreetMap (amenity=place_of_worship, religion=muslim) inside the map, each given at
    /// its door: the nearest open footway point. Named by their street; Faisal Masjid by its own name, at
    /// its east gate.
    /// </summary>
    public static List<Prayers.Masjid> Masjids() => new()
    {
        new Prayers.Masjid { name = "Faisal Masjid", near = new Vector2(-2302f, 1170f) },
        new Prayers.Masjid { name = "Masjid, Jinnah Avenue", near = new Vector2(-3f, -617f) },
        new Prayers.Masjid { name = "Masjid, Street 38", near = new Vector2(-934f, -385f) },
        new Prayers.Masjid { name = "Masjid, College Road", near = new Vector2(-528f, 411f) },
        new Prayers.Masjid { name = "Masjid, Street 61", near = new Vector2(-83f, 274f) },
        new Prayers.Masjid { name = "Masjid, Street 37", near = new Vector2(843f, 499f) },
        new Prayers.Masjid { name = "Masjid, Street 50", near = new Vector2(464f, -933f) },
        new Prayers.Masjid { name = "Masjid, Street 34, G-7", near = new Vector2(250f, -2173f) },
        new Prayers.Masjid { name = "Masjid, Street 20", near = new Vector2(-1192f, 226f) },
        new Prayers.Masjid { name = "Masjid, Kohsar Road", near = new Vector2(-796f, 242f) },
        new Prayers.Masjid { name = "Masjid, Street 11", near = new Vector2(-1617f, 922f) },
    };

    /// <summary>Adds or refreshes the halal systems in the open scene.</summary>
    internal static GameObject Ensure()
    {
        var go = GameObject.Find("Halal systems");
        if (!go) go = new GameObject("Halal systems");
        if (!go.GetComponent<GameClock>()) go.AddComponent<GameClock>();
        var prayers = go.GetComponent<Prayers>();
        if (!prayers) prayers = go.AddComponent<Prayers>();
        prayers.masjids = Masjids();
        prayers.player = Object.FindFirstObjectByType<PlayerDriver>();
        prayers.praySeconds = 10f;                         // time to see the standing, bowing and prostrating
        var halal = go.GetComponent<Halal>();
        if (!halal) halal = go.AddComponent<Halal>();
        halal.nisab = Giving.DefaultNisab;                 // (the scene keeps its own copy; the settings set it when the game starts)
        var mb = go.GetComponent<MissionBoard>();
        if (!mb) mb = go.AddComponent<MissionBoard>();
        mb.missions = Missions();
        mb.player = prayers.player;
        mb.jobs = Object.FindFirstObjectByType<JobBoard>();
        mb.beaconMaterial = mb.jobs ? mb.jobs.beaconMaterial : null;
        mb.itemMaterial = Material("Litter bag", new Color(0.12f, 0.2f, 0.14f), 0.35f);
        var net = Object.FindFirstObjectByType<SliceNetwork>();
        mb.people = net ? net.people : System.Array.Empty<GameObject>();
        mb.ambulance = Ambulance();
        var menu = go.GetComponent<GameMenu>();
        if (!menu) menu = go.AddComponent<GameMenu>();
        menu.player = prayers.player;
        menu.titleAtStart = true;
        EditorUtility.SetDirty(go);
        return go;
    }

    static Material Material(string name, Color color, float gloss)
    {
        string path = $"Assets/Materials/Halal/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m) return m;
        if (!AssetDatabase.IsValidFolder("Assets/Materials/Halal")) AssetDatabase.CreateFolder("Assets/Materials", "Halal");
        m = new Material(Shader.Find("Standard")) { color = color, name = name };
        m.SetFloat("_Glossiness", gloss);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>
    /// The volunteer ambulance: a Mehran Motors Dhoke carry van in white, parked nose-in beside the player's
    /// own car in the same car park (the free space before it). Shut (VehicleAccess None) until an ambulance
    /// mission lends it.
    /// </summary>
    internal static CarController Ambulance()
    {
        var existing = GameObject.Find("Volunteer ambulance");
        var switcher = Object.FindFirstObjectByType<VehicleSwitcher>();
        if (!switcher || switcher.cars.Length < 2) return existing ? existing.GetComponent<CarController>() : null;
        var own = switcher.cars[0];
        GameObject go = existing;
        if (!go)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Vehicles/Dhoke.prefab");
            go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, own.transform.parent);
            go.name = "Volunteer ambulance";
        }
        // one space before the player's car, in the line the cars stand in
        Vector3 step = own.transform.position - switcher.cars[1].transform.position;
        step.y = 0f;
        Vector3 p = own.transform.position + step;
        float g0 = SliceBenchmark.GroundY(own.transform.position.x, own.transform.position.z), g = SliceBenchmark.GroundY(p.x, p.z);
        p.y = own.transform.position.y + (float.IsNaN(g) || float.IsNaN(g0) ? 0f : g - g0);
        go.transform.SetPositionAndRotation(p, own.transform.rotation);
        var car = go.GetComponent<CarController>();
        car.displayName = "Volunteer ambulance";
        var white = Material("Ambulance white", new Color(0.95f, 0.96f, 0.95f), 0.6f);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++) if (mats[i] && mats[i].name.StartsWith("Paint ")) { mats[i] = white; changed = true; }
            if (changed) r.sharedMaterials = mats;
        }
        Fit(go, own.GetComponent<VehicleAccess>() ? own.GetComponent<VehicleAccess>().invisible : null);
        var access = go.GetComponent<VehicleAccess>();
        if (!access) access = go.AddComponent<VehicleAccess>();               // (Unity's fake null defeats ??)
        access.right = VehicleAccess.Right.None;
        access.invisible = own.GetComponent<VehicleAccess>() ? own.GetComponent<VehicleAccess>().invisible : null;
        if (!go.GetComponent<ImpactWatch>()) go.AddComponent<ImpactWatch>();
        EditorUtility.SetDirty(go);
        return car;
    }

    /// <summary>
    /// Makes the van an ambulance: stripes, a plain star and the word AMBULANCE (mirrored on the nose, to be
    /// read in a driving mirror), the roof lights, and a stretcher and cabinet in place of the benches. The
    /// parts come from Tools/vehicles/car_dhoke.py. The red cross and crescent are protected and not used.
    /// </summary>
    static void Fit(GameObject van, Material invisible)
    {
        const string fbx = "Assets/Art/Halal/AmbulanceKit.fbx";
        var kit = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        var model = van.transform.Find("Model");
        if (!kit || !model) { Debug.LogError($"HalalBuilder: {(kit ? "the van has no model" : fbx + " is missing")}"); return; }
        foreach (var old in van.GetComponentsInChildren<LightBar>(true)) if (old) Object.DestroyImmediate(old.gameObject);
        var parts = (GameObject)PrefabUtility.InstantiatePrefab(kit, van.transform);
        parts.name = "Ambulance parts";
        parts.transform.SetPositionAndRotation(model.position, model.rotation);
        parts.transform.localScale = model.localScale;
        Material Lamp(string n, Color c)
        {
            var m = Material(n, c, 0.85f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            EditorUtility.SetDirty(m);
            return m;
        }
        Material Of(string n) => n switch
        {
            "Ambulance red" => Material(n, new Color(0.80f, 0.06f, 0.05f), 0.55f),
            "Beacon red" => Lamp(n, new Color(0.75f, 0.05f, 0.04f)),
            "Beacon blue" => Lamp(n, new Color(0.05f, 0.18f, 0.8f)),
            "Stretcher sheet" => Material(n, new Color(0.80f, 0.86f, 0.88f), 0.15f),
            "Attendant seat" => Material(n, new Color(0.16f, 0.18f, 0.22f), 0.2f),
            _ => AssetDatabase.LoadAssetAtPath<Material>($"Assets/Materials/Vehicles/{n}.mat"),
        };
        foreach (var r in parts.GetComponentsInChildren<Renderer>(true))
        {
            r.sharedMaterials = r.sharedMaterials.Select(m => m && Of(m.name) ? Of(m.name) : m).ToArray();
            if (r.name.StartsWith("AmbulanceParts")) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        var bar = parts.AddComponent<LightBar>();
        bar.red = parts.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("BeaconRed"));
        bar.blue = parts.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("BeaconBlue"));
        var lod = parts.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(0.012f, parts.GetComponentsInChildren<Renderer>(true)) });
        lod.RecalculateBounds();
        // the benches make room for the stretcher
        if (invisible)
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterials.Any(m => m && m.name.StartsWith("Bench fabric")))
                    r.sharedMaterials = r.sharedMaterials.Select(m => m && m.name.StartsWith("Bench fabric") ? invisible : m).ToArray();
    }

    /// <summary>
    /// The missions, in the order the menu lists them. Streets are real; houses, the hospital, the clinic
    /// and the welfare trust are made up. Each place is snapped to the kerb when the map loads.
    /// </summary>
    public static List<MissionBoard.Spec> Missions()
    {
        static MissionBoard.StepSpec Board() => new() { what = MissionBoard.Do.Board, text = "Get into the volunteer ambulance in the car park on Jinnah Avenue" };
        static MissionBoard.StepSpec Reach(string text, string place, float x, float z, MissionBoard.Need need, float seconds = 0f, bool person = false, bool pickUp = false, bool dropOff = false) =>
            new() { what = MissionBoard.Do.Reach, text = text, place = new JobBoard.Place { name = place, near = new Vector2(x, z) }, need = need, seconds = seconds, person = person, pickUp = pickUp, dropOff = dropOff };
        static MissionBoard.StepSpec Hold(string text, string place, float x, float z, float seconds, bool person = false, bool pickUp = false) =>
            new() { what = MissionBoard.Do.Hold, text = text, place = new JobBoard.Place { name = place, near = new Vector2(x, z) }, seconds = seconds, person = person, pickUp = pickUp };
        const MissionBoard.Need Amb = MissionBoard.Need.Ambulance, Any = MissionBoard.Need.Any;
        return new List<MissionBoard.Spec>
        {
            new()
            {
                title = "Patient on Gali 60", kind = MissionBoard.Kind.Ambulance, urgent = true, pay = 300, trust = 3,
                brief = "an elderly man with chest pain at House 14, Gali 60 needs to go to hospital. Drive gently.",
                steps = { Board(),
                          Reach("Drive to the patient at House 14, Gali 60", "House 14, Gali 60", -293f, -2023f, Amb, 4f, person: true, pickUp: true),
                          Reach("Take him to Margalla Hospital, Sher-e-Bangla Road", "Margalla Hospital, Sher-e-Bangla Road", -655f, -1050f, Amb, 3f, dropOff: true) },
            },
            new()
            {
                title = "Patient on Marvi Road", kind = MissionBoard.Kind.Ambulance, urgent = true, pay = 300, trust = 3,
                brief = "a woman who fell at House 9, Marvi Road needs the Blue Area Medical Centre. Drive gently.",
                steps = { Board(),
                          Reach("Drive to the patient at House 9, Marvi Road", "House 9, Marvi Road", -700f, 150f, Amb, 4f, person: true, pickUp: true),
                          Reach("Take her to Blue Area Medical Centre, Marvi Road", "Blue Area Medical Centre, Marvi Road", -165f, -560f, Amb, 3f, dropOff: true) },
            },
            new()
            {
                title = "Stranded family", kind = MissionBoard.Kind.Rescue, urgent = true, pay = 0, trust = 4,
                brief = "a family's car has broken down on Sachal Sarmast Road, G-7, with their grandmother in the cold. Get there, help them, and take them home.",
                steps = { Reach("Get to the stranded family on Sachal Sarmast Road", "Sachal Sarmast Road, G-7", 290f, -1709f, Any, 0f, person: true),
                          Hold("help them out of the broken-down car", "Sachal Sarmast Road, G-7", 290f, -1709f, 3f, person: true, pickUp: true),
                          Reach("Drive them home to House 31, Street 50", "House 31, Street 50", 456f, -919f, MissionBoard.Need.InVehicle, 3f, dropOff: true) },
            },
            new()
            {
                title = "Clean-up on the green", kind = MissionBoard.Kind.Community, pay = 0, trust = 2,
                brief = "pick up the litter on the green on Service Road West, F-6, and take it to the bin by the road.",
                steps = { new() { what = MissionBoard.Do.Collect, text = "Pick up the litter on the green, Service Road West", place = new JobBoard.Place { name = "Green on Service Road West, F-6", near = new Vector2(651f, -190f) }, seconds = 1.2f, count = 6, radius = 70f },
                          Reach("Put the bags in the bin by the road", "Bin on Service Road West, F-6", 641f, -174f, MissionBoard.Need.OnFoot, 1f) },
            },
            new()
            {
                title = "Food packs for three families", kind = MissionBoard.Kind.Community, pay = 0, trust = 2,
                brief = "the Margalla Welfare Trust's food packs are ready at Masjid, Street 61. Take one to each of three families.",
                steps = { Hold("load the food packs", "Masjid, Street 61", -83f, 274f, 2f),
                          Reach("Take a food pack to House 7, Parbat Road", "House 7, Parbat Road", 100f, 400f, Any, 2f),
                          Reach("Take a food pack to House 18, Parbat Road", "House 18, Parbat Road", 200f, 300f, Any, 2f),
                          Reach("Take the last food pack to House 3, Street 52", "House 3, Street 52", 50f, 100f, Any, 2f) },
            },
        };
    }
}

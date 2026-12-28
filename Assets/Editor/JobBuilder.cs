using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Puts the delivery jobs into the map scene: the "Delivery jobs" object with its JobBoard, the two
/// routes that make the loop, and the beacon material. Called whenever the map scene is built.
/// </summary>
public static class JobBuilder
{
    const string MaterialPath = "Assets/Materials/Jobs/Beacon.mat";

    /// <summary>
    /// The routes, in the order they are offered. The second starts near where the first ends and ends near
    /// where the first starts, so the loop goes round. Shops and houses are made up; the streets are real.
    /// </summary>
    public static List<JobBoard.Route> Routes() => new()
    {
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Margalla Parcel Point, Jinnah Avenue", near = new Vector2(-105f, -566f) },
            dropoff = new JobBoard.Place { name = "House 5, Street 34", near = new Vector2(888f, 200f) },
        },
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Saba Bakery, Street 34", near = new Vector2(838f, 259f) },
            dropoff = new JobBoard.Place { name = "Office 3, Marvi Road", near = new Vector2(-269f, -507f) },
        },
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Blue Area Print House, Marvi Road", near = new Vector2(-158f, -590f) },
            dropoff = new JobBoard.Place { name = "House 9, Marvi Road", near = new Vector2(-664f, 104f) },
        },
        // each route starts near where the one before it ends, so the loop flows (the place test checks it)
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Marvi Road Tandoor", near = new Vector2(-610f, 40f) },
            dropoff = new JobBoard.Place { name = "House 7, Parbat Road", near = new Vector2(127f, 385f) },
        },
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Kohsar Pharmacy, Parbat Road", near = new Vector2(188f, 308f) },
            dropoff = new JobBoard.Place { name = "House 31, Street 50", near = new Vector2(455f, -918f) },
        },
        new JobBoard.Route
        {
            pickup = new JobBoard.Place { name = "Street 50 Fruit Shop", near = new Vector2(440f, -880f) },
            dropoff = new JobBoard.Place { name = "Flat 4, Jinnah Avenue", near = new Vector2(-250f, -650f) },
        },
    };

    /// <summary>Adds or refreshes the job board in the open scene.</summary>
    internal static JobBoard Ensure()
    {
        var go = GameObject.Find("Delivery jobs");
        if (!go) go = new GameObject("Delivery jobs");
        var board = go.GetComponent<JobBoard>();
        if (!board) board = go.AddComponent<JobBoard>();
        board.routes = Routes();
        board.player = Object.FindFirstObjectByType<PlayerDriver>();
        board.beaconMaterial = BeaconMaterial();
        board.reach = 10.5f;
        board.footReach = 4f;
        board.standstillKmh = 3f;
        // the vehicles the player may drive report what they hit
        foreach (var access in Object.FindObjectsByType<VehicleAccess>(FindObjectsSortMode.None))
            if (!access.GetComponent<ImpactWatch>()) access.gameObject.AddComponent<ImpactWatch>();
        EditorUtility.SetDirty(board);
        return board;
    }

    static Material BeaconMaterial()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (m) return m;
        if (!AssetDatabase.IsValidFolder("Assets/Materials/Jobs")) AssetDatabase.CreateFolder("Assets/Materials", "Jobs");
        // Unlit and see-through, and not greyed by the haze: the beacon shows from across the sector.
        m = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 1f, 1f, 0.32f) };
        AssetDatabase.CreateAsset(m, MaterialPath);
        return m;
    }
}

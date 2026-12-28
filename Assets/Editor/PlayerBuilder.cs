using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Builds the player on foot from one of the pedestrian models.</summary>
public static class PlayerBuilder
{
    const string Figure = "Man_SkyBlue";
    public const float Height = 1.75f, Radius = 0.28f;

    /// <summary>
    /// Puts the player into the map scene, on foot beside their own car (the first in the list), with both
    /// cameras. Only that car is theirs; the others stay shut until they are rented or borrowed.
    /// </summary>
    internal static PlayerDriver AddToScene(CarController[] cars, GameObject cam, VehicleSwitcher switcher)
    {
        var invisible = InvisibleMaterial();
        for (int i = 0; i < cars.Length; i++)
        {
            var access = cars[i].gameObject.AddComponent<VehicleAccess>();
            access.right = i == 0 ? VehicleAccess.Right.Owned : VehicleAccess.Right.None;
            access.invisible = invisible;
        }
        Vector3 feet = ExitSpot.Find(cars[0], out var spot) ? spot : cars[0].transform.position + cars[0].transform.right * 2f;
        Vector3 look = cars[0].transform.position - feet;
        look.y = 0f;
        var player = Make(feet, Quaternion.LookRotation(look));
        player.view = cam.transform;
        var follow = cam.GetComponent<CarCameraFollow>();
        follow.target = null;
        follow.enabled = false;
        var foot = cam.AddComponent<FootCamera>();
        foot.target = player;
        foot.Snap();
        var driver = player.gameObject.AddComponent<PlayerDriver>();
        driver.footCamera = foot;
        driver.carCamera = follow;
        switcher.player = driver;
        return driver;
    }

    static Material InvisibleMaterial()
    {
        const string path = "Assets/Materials/Vehicles/Invisible.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m) return m;
        AssetDatabase.Refresh();
        m = new Material(Shader.Find("Margalla/Invisible"));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>A player standing at the given feet position.</summary>
    internal static PlayerCharacter Make(Vector3 feet, Quaternion facing)
    {
        var model = SlicePedestrianBuilder.ConfigurePeople().First(m => m.name == Figure);
        var go = new GameObject("Player");
        go.transform.SetPositionAndRotation(feet, facing);
        var body = go.AddComponent<CharacterController>();
        body.height = Height;
        body.radius = Radius;
        body.center = new Vector3(0f, Height * 0.5f, 0f);
        body.skinWidth = 0.03f;
        body.stepOffset = 0.35f;            // kerbs and door steps, not walls
        body.slopeLimit = 50f;
        body.minMoveDistance = 0f;

        // The imported model root keeps its own axis conversion, so a holder is turned instead.
        var figure = new GameObject("Figure").transform;
        figure.SetParent(go.transform, false);
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(model, figure);
        visual.transform.localPosition = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        figure.localRotation = Quaternion.Euler(0f, SliceFootways.ModelYaw(go), 0f);
        figure.localPosition = Vector3.down * body.skinWidth;      // the controller floats by its skin width
        go.transform.rotation = facing;

        var player = go.AddComponent<PlayerCharacter>();
        player.model = figure;
        Physics.SyncTransforms();
        return player;
    }
}
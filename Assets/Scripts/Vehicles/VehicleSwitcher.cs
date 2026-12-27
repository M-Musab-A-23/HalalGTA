using System;
using UnityEngine;

/// <summary>
/// Tab cycles which car the player drives; the camera follows it. On the test track that is how cars
/// are chosen. Where there is a player on foot, Tab is for testing only: it ignores who a vehicle
/// belongs to, so it works in the editor, in development builds and with -margalla-test, never in
/// the normal game.
/// </summary>
public class VehicleSwitcher : MonoBehaviour
{
    public CarController[] cars;
    public CarCameraFollow cameraFollow;
    public PlayerDriver player;
    int index;
    bool testing;

    void Start()
    {
        testing = TestingAllowed(Application.isEditor, Debug.isDebugBuild, Environment.GetCommandLineArgs());
        if (player) Park();
        else Select(0);
    }

    public static bool TestingAllowed(bool editor, bool debugBuild, string[] args) =>
        editor || debugBuild || Array.IndexOf(args, "-margalla-test") >= 0;

    void Update()
    {
        if (!Input.GetKeyDown(KeyCode.Tab) || cars.Length == 0) return;
        if (!player) Select((index + 1) % cars.Length);
        else if (testing) SwitchForTest();
    }

    /// <summary>Next vehicle, whoever it belongs to. Testing only.</summary>
    public void SwitchForTest()
    {
        if (player.Vehicle) index = (Mathf.Max(0, Array.IndexOf(cars, player.Vehicle)) + 1) % cars.Length;
        player.Take(cars[index]);
    }

    /// <summary>All vehicles stand with the brakes on until someone gets in.</summary>
    void Park()
    {
        foreach (var c in cars) { c.playerControlled = false; c.throttle = c.steer = 0f; c.brake = 1f; }
    }

    void Select(int i)
    {
        index = i;
        for (int k = 0; k < cars.Length; k++)
        {
            cars[k].playerControlled = k == i;
            if (k != i) { cars[k].throttle = 0f; cars[k].steer = 0f; cars[k].brake = 1f; }
        }
        if (cameraFollow && cars.Length > 0) cameraFollow.target = cars[i].transform;
    }

    void OnGUI()
    {
        if (player || cars == null || cars.Length == 0) return;       // PlayerDriver shows its own line
        var c = cars[index];
        GUI.Label(new Rect(16, 16, 520, 24), $"{c.displayName}   {c.SpeedKmh:0} km/h   (Tab: next car, WASD: drive, Space: brake)");
    }
}
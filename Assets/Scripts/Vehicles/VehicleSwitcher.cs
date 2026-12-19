using UnityEngine;

/// <summary>Tab cycles which car the player drives; the camera follows it.</summary>
public class VehicleSwitcher : MonoBehaviour
{
    public CarController[] cars;
    public CarCameraFollow cameraFollow;
    int index;

    void Start() => Select(0);

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Tab) && cars.Length > 0) Select((index + 1) % cars.Length);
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
        if (cars == null || cars.Length == 0) return;
        var c = cars[index];
        GUI.Label(new Rect(16, 16, 520, 24), $"{c.displayName}   {c.SpeedKmh:0} km/h   (Tab: next car, WASD: drive, Space: brake)");
    }
}

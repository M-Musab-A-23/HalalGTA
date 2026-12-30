using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gets the player into and out of vehicles with F. In: the nearest vehicle within reach that the
/// player may use (VehicleAccess). Out: only at a standstill, at a place ExitSpot finds safe.
/// Switches between the on-foot and the chase camera and shows the on-screen hints.
/// </summary>
[RequireComponent(typeof(PlayerCharacter))]
public class PlayerDriver : MonoBehaviour
{
    public FootCamera footCamera;
    public CarCameraFollow carCamera;
    public float reach = 1.7f;

    /// <summary>The vehicle the player sits in, or null on foot.</summary>
    public CarController Vehicle { get => vehicle; private set => vehicle = Driven = value; }
    CarController vehicle;
    /// <summary>The vehicle the player is driving, or null (traffic gives way to it).</summary>
    public static CarController Driven { get; private set; }
    public static void DrivenForTest(CarController c) => Driven = c;
    public string Message { get; private set; }

    PlayerCharacter player;
    PlayerCharacter Player => player ? player : player = GetComponent<PlayerCharacter>();
    CarController offered;
    string offerText;
    float messageUntil, nextLook;
    static readonly Collider[] near = new Collider[64];
    static readonly RaycastHit[] line = new RaycastHit[16];

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        UseCamera();
        // the parts that write on the screen
        if (!TryGetComponent<HudText>(out _)) gameObject.AddComponent<HudText>().player = this;
        if (!TryGetComponent<FirstHints>(out _)) gameObject.AddComponent<FirstHints>().player = this;
    }

    void Update()
    {
        if (GameMenu.IsOpen || MapHud.FullOpen) return;    // the menu or the map has the keys and the mouse
        if (Input.GetKeyDown(KeyCode.Escape) && !GameMenu.Current) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        else if (Input.GetMouseButtonDown(0)) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        if (GameKeys.Down(GameKeys.Act.Enter)) { if (Vehicle) TryExit(); else TryEnter(); }
        if (Time.time > nextLook) { nextLook = Time.time + 0.15f; Look(); }
        if (Message != null && Time.time > messageUntil) Message = null;
    }

    void LateUpdate() => Ride();

    // Where the vehicle last stood on its wheels, one to two seconds ago.
    Vector3 safe, saferStill;
    Quaternion safeTurn, saferTurn;
    float safeTimer;

    /// <summary>The ground ends at the edge of the map: a vehicle that drives off it is put back.</summary>
    void FixedUpdate()
    {
        if (!Vehicle) return;
        var t = Vehicle.transform;
        bool standing = !ExitSpot.Helpless(Vehicle) && (Vehicle.front.left && Vehicle.front.left.isGrounded || Vehicle.rear.left && Vehicle.rear.left.isGrounded);
        if (standing && (safeTimer += Time.fixedDeltaTime) > 1f)
        {
            safeTimer = 0f;
            (saferStill, saferTurn) = (safe, safeTurn);
            (safe, safeTurn) = (t.position, t.rotation);
        }
        if (t.position.y < safe.y - 25f) Put(Vehicle, saferStill + Vector3.up * 0.3f, saferTurn);
    }

    static void Put(CarController car, Vector3 at, Quaternion turn)
    {
        turn = Quaternion.Euler(0f, turn.eulerAngles.y, 0f);
        car.transform.SetPositionAndRotation(at, turn);
        car.Body.position = at;
        car.Body.rotation = turn;
        car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
    }

    /// <summary>Sets an overturned or hung-up vehicle back on its wheels, in place or on the nearest level ground with room.</summary>
    static void SetUpright(CarController car)
    {
        var box = car.GetComponent<BoxCollider>();
        if (!box) return;
        Vector3 fwd = car.transform.forward;
        fwd.y = 0f;
        var turn = fwd.sqrMagnitude > 0.01f ? Quaternion.LookRotation(fwd) : Quaternion.identity;
        Bounds b = box.bounds;
        Vector3 middle = new Vector3(b.center.x, b.min.y + 0.3f, b.center.z), flat = new Vector3(box.center.x, 0f, box.center.z);
        Vector3 best = middle - turn * flat;
        var bestTurn = turn;
        float least = float.MaxValue;
        bool stuck = !ExitSpot.Overturned(car);            // on its wheels, but not able to move: it needs another place
        // as it faces if there is even ground for that, else across (along the road at the foot of a slope)
        for (int k = 0; k < 2 * (1 + 8 * Rings.Length) && least > Even; k++)
        {
            int j = k % (1 + 8 * Rings.Length);
            var way = k == j ? turn : turn * Quaternion.Euler(0f, 90f, 0f);
            Vector3 tryAt = middle - way * flat + (j == 0 ? Vector3.zero : Quaternion.Euler(0f, j * 45f, 0f) * Vector3.forward * Rings[(j - 1) / 8]);
            float slope = Slope(box, way, b.max.y + 0.5f, ref tryAt);
            if (slope >= least || tryAt.y > b.min.y + 1.2f || (stuck && (tryAt - car.transform.position).sqrMagnitude < 4f)) continue;
            int n = Physics.OverlapBoxNonAlloc(tryAt + way * box.center + Vector3.up * 0.1f, box.size * 0.5f, near, way, ~0, QueryTriggerInteraction.Ignore);
            bool free = true;
            for (int i = 0; i < n && free; i++)
                free = near[i].attachedRigidbody == car.Body || near[i] is CharacterController || ExitSpot.IsGround(near[i]);
            if (!free) continue;
            (best, bestTurn) = (tryAt, way);
            least = Mathf.Max(slope, Even);                // the first place as even as a road will do, else the evenest
        }
        Put(car, best, bestTurn);
        car.held = true;                                   // it must not roll off again at once
    }

    static readonly float[] Rings = { 1f, 2f, 3.5f, 5f, 7f };
    static readonly RaycastHit[] under = new RaycastHit[16];

    const float Even = 0.09f;

    /// <summary>
    /// How steep the ground is under the vehicle and a little round it (rise over length; no ground: endless).
    /// Puts the place just above it.
    /// </summary>
    static float Slope(BoxCollider box, Quaternion turn, float from, ref Vector3 at)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int x = -1; x <= 1; x++)
            for (int z = -2; z <= 2; z++)                   // (the middle too: a mound there would lift it off its wheels)
            {
                Vector3 p = at + turn * new Vector3(box.center.x + (box.size.x * 0.5f + 0.3f) * x, 0f, box.center.z + (box.size.z * 0.5f + 0.6f) * z * 0.5f);
                p.y = from;
                int n = Physics.RaycastNonAlloc(p, Vector3.down, under, 12f, ~0, QueryTriggerInteraction.Ignore);
                float y = float.MinValue;
                for (int i = 0; i < n; i++)
                    if (ExitSpot.IsGround(under[i].collider) && under[i].point.y > y) y = under[i].point.y;
                if (y == float.MinValue) return float.MaxValue;
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
            }
        at.y = high + 0.25f;
        return (high - low) / (box.size.z + 1.2f);
    }

    /// <summary>Keeps the hidden player at the vehicle, so everything that asks where the player is gets the right answer.</summary>
    public void Ride()
    {
        if (Vehicle) transform.SetPositionAndRotation(Vehicle.transform.position, Quaternion.Euler(0f, Vehicle.transform.eulerAngles.y, 0f));
    }

    void Look()
    {
        offered = Vehicle ? null : Nearest();
        offerText = offered ? VehicleAccess.Allowed(offered, out string why) ? (ExitSpot.Helpless(offered) ? $"{GameKeys.Name(GameKeys.Act.Enter)}: set it back on its wheels and get in ({offered.displayName})" : $"{GameKeys.Name(GameKeys.Act.Enter)}: get in ({offered.displayName})") : why : null;
    }

    void Say(string text)
    {
        Message = text;
        messageUntil = Application.isPlaying ? Time.time + 3f : float.MaxValue;
        HudText.Messages.Post(text, 3f);
    }

    /// <summary>The vehicle within arm's reach: one the player may use if there is any, else the nearest.</summary>
    public CarController Nearest()
    {
        Vector3 chest = transform.position + Vector3.up;
        int n = Physics.OverlapSphereNonAlloc(chest, reach + 1f, near, ~0, QueryTriggerInteraction.Ignore);
        CarController best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (!(near[i] is BoxCollider box) || !box.attachedRigidbody) continue;
            var car = box.attachedRigidbody.GetComponent<CarController>();
            if (!car) continue;
            Vector3 p = box.ClosestPoint(chest);
            float d = Vector3.Distance(p, chest);
            if (d > reach || WallBetween(chest, p, car)) continue;
            float score = d + (VehicleAccess.Allowed(car, out _) ? 0f : 100f);
            if (score < bestScore) { bestScore = score; best = car; }
        }
        return best;
    }

    static bool WallBetween(Vector3 a, Vector3 b, CarController car)
    {
        Vector3 d = b - a;
        int n = Physics.RaycastNonAlloc(a, d.normalized, line, d.magnitude, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (line[i].rigidbody != car.Body && !(line[i].collider is CharacterController)) return true;
        return false;
    }

    public bool TryEnter()
    {
        var car = Nearest();
        if (!car) return false;
        if (!VehicleAccess.Allowed(car, out string why)) { Say(why); return false; }
        if (car.SpeedKmh > 5f) { Say("Wait until it stops"); return false; }
        Take(car);
        return true;
    }

    /// <summary>Puts the player at the wheel without asking. TryEnter does the asking; test switching comes here directly.</summary>
    public void Take(CarController car)
    {
        if (Vehicle) Leave();
        if (ExitSpot.Helpless(car) && !car.GetComponent<TrafficAgent>()) SetUpright(car);
        Vehicle = car;
        safe = saferStill = car.transform.position;
        safeTurn = saferTurn = car.transform.rotation;
        safeTimer = 0f;
        Player.SetOnFoot(false);
        car.throttle = car.steer = car.brake = car.handbrake = 0f;
        car.playerControlled = true;
        if (Application.isPlaying && !car.GetComponent<SeatedDriver>()) car.gameObject.AddComponent<SeatedDriver>();
        var access = car.GetComponent<VehicleAccess>();
        if (access) access.ShowRider(true);
        Ride();
        UseCamera();
        Message = null;
    }

    public bool TryExit()
    {
        if (!Vehicle) return false;
        if (Vehicle.SpeedKmh > 5f) { Say("Stop first"); return false; }
        if (!ExitSpot.Find(Vehicle, out Vector3 feet))
        {
            if (!ExitSpot.Helpless(Vehicle)) { Say("No safe place to get out here"); return false; }
            SetUpright(Vehicle);                           // never stuck in a vehicle that can neither move nor be left
            Say("No room to get out here: the vehicle is back on its wheels");
            return false;
        }
        var car = Vehicle;
        Leave();
        Player.SetOnFoot(true);
        Player.Teleport(feet, Quaternion.LookRotation(car.transform.forward));
        UseCamera();
        return true;
    }

    /// <summary>Parks the vehicle: no longer driven, brakes on, rider off.</summary>
    void Leave()
    {
        var car = Vehicle;
        Vehicle = null;
        car.playerControlled = false;
        car.throttle = car.steer = 0f;
        car.brake = car.handbrake = 1f;
        var lights = car.GetComponent<VehicleLights>();
        if (lights) { lights.indicator = VehicleLights.Indicator.Off; lights.headlights = false; }
        var access = car.GetComponent<VehicleAccess>();
        if (access) access.ShowRider(false);
    }

    void UseCamera()
    {
        if (carCamera)
        {
            carCamera.target = Vehicle ? Vehicle.transform : null;
            carCamera.enabled = Vehicle;
        }
        if (footCamera)
        {
            footCamera.enabled = !Vehicle;
            if (!Vehicle) footCamera.SnapWhereOpen();
        }
    }

    // ------------------------------------------------------------------ hints (HudText draws them)
    static string K(GameKeys.Act a) => GameKeys.Name(a);

    /// <summary>The first line at the top left: the vehicle and its speed, or how to walk.</summary>
    public string TopLine() => Vehicle
        ? $"{Vehicle.displayName}   {Vehicle.SpeedKmh:0} km/h   ({GameKeys.MoveNames}: drive, {K(GameKeys.Act.Brake)}: brake, {K(GameKeys.Act.Enter)}: get out)"
        : $"{GameKeys.MoveNames}: walk, {K(GameKeys.Act.Run)}: run, mouse: look";

    /// <summary>What the key for getting in and out does here, or null.</summary>
    public string Hint()
    {
        if (!Vehicle) return offerText;
        return ExitSpot.Helpless(Vehicle) ? $"{K(GameKeys.Act.Enter)}: get out, then {K(GameKeys.Act.Enter)} again to {(ExitSpot.Overturned(Vehicle) ? "set it upright" : "free it")}" : null;
    }

    /// <summary>The lamps, the handbrake and (in the ambulance) the siren, and whether each is on.</summary>
    public List<(string name, bool on, Color color)> VehicleState()
    {
        var list = new List<(string, bool, Color)>();
        if (!Vehicle) return list;
        Color green = new(0.45f, 1f, 0.55f), amber = new(1f, 0.75f, 0.25f), red = new(1f, 0.45f, 0.4f), blue = new(0.6f, 0.85f, 1f);
        if (Vehicle.TryGetComponent<VehicleLights>(out var l))
        {
            list.Add(("Headlights", l.headlights, blue));
            list.Add(("< Left", l.indicator is VehicleLights.Indicator.Left or VehicleLights.Indicator.Hazard, green));
            list.Add(("Right >", l.indicator is VehicleLights.Indicator.Right or VehicleLights.Indicator.Hazard, green));
            list.Add(("Hazard", l.indicator == VehicleLights.Indicator.Hazard, amber));
        }
        list.Add(("Handbrake", Vehicle.handbrake > 0.1f, red));
        if (Vehicle.TryGetComponent<Siren>(out var s)) list.Add(("Siren", s.On, red));
        return list;
    }
}

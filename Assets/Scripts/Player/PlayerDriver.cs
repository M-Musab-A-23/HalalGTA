using System;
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
    }

    void Update()
    {
        if (GameMenu.IsOpen || MapHud.FullOpen) return;    // the menu or the map has the keys and the mouse
        if (Input.GetKeyDown(KeyCode.Escape) && !GameMenu.Current) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        else if (Input.GetMouseButtonDown(0)) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        if (Input.GetKeyDown(KeyCode.F)) { if (Vehicle) TryExit(); else TryEnter(); }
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
        bool standing = !ExitSpot.Overturned(Vehicle) && (Vehicle.front.left && Vehicle.front.left.isGrounded || Vehicle.rear.left && Vehicle.rear.left.isGrounded);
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

    /// <summary>Sets an overturned vehicle back on its wheels, in place or as near as there is room.</summary>
    static void SetUpright(CarController car)
    {
        var box = car.GetComponent<BoxCollider>();
        if (!box) return;
        Vector3 fwd = car.transform.forward;
        fwd.y = 0f;
        var turn = fwd.sqrMagnitude > 0.01f ? Quaternion.LookRotation(fwd) : Quaternion.identity;
        Bounds b = box.bounds;
        Vector3 at = new Vector3(b.center.x, b.min.y + 0.3f, b.center.z) - turn * new Vector3(box.center.x, 0f, box.center.z), best = at;
        for (int k = 0; k < 17; k++)
        {
            Vector3 tryAt = at + (k == 0 ? Vector3.zero : Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * (k <= 8 ? 1f : 2f));
            int n = Physics.OverlapBoxNonAlloc(tryAt + turn * box.center + Vector3.up * 0.1f, box.size * 0.5f, near, turn, ~0, QueryTriggerInteraction.Ignore);
            bool free = true;
            for (int i = 0; i < n && free; i++)
                free = near[i].attachedRigidbody == car.Body || near[i] is CharacterController || ExitSpot.IsGround(near[i]);
            if (!free) continue;
            best = tryAt;
            break;
        }
        Put(car, best, turn);
    }

    /// <summary>Keeps the hidden player at the vehicle, so everything that asks where the player is gets the right answer.</summary>
    public void Ride()
    {
        if (Vehicle) transform.SetPositionAndRotation(Vehicle.transform.position, Quaternion.Euler(0f, Vehicle.transform.eulerAngles.y, 0f));
    }

    void Look()
    {
        offered = Vehicle ? null : Nearest();
        offerText = offered ? VehicleAccess.Allowed(offered, out string why) ? (ExitSpot.Overturned(offered) ? $"F: set it back on its wheels and get in ({offered.displayName})" : $"F: get in ({offered.displayName})") : why : null;
    }

    void Say(string text) { Message = text; messageUntil = Application.isPlaying ? Time.time + 3f : float.MaxValue; }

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
        if (ExitSpot.Overturned(car) && !car.GetComponent<TrafficAgent>()) SetUpright(car);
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
        if (!ExitSpot.Find(Vehicle, out Vector3 feet)) { Say("No safe place to get out here"); return false; }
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

    // ------------------------------------------------------------------ hints
    GUIStyle style;

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Hud.Hidden) return;
        style ??= new GUIStyle(GUI.skin.label);
        style.fontSize = Mathf.Max(13, Screen.height / 50);
        float line = style.fontSize * 1.7f;
        string top = Vehicle ? $"{Vehicle.displayName}   {Vehicle.SpeedKmh:0} km/h   (WASD: drive, Space: brake, F: get out)"
                             : "WASD: walk, Left Shift: run, mouse: look";
        Label(new Rect(16f, 12f, Screen.width, line), top, TextAnchor.UpperLeft);
        string hint = Message ?? offerText;
        if (!string.IsNullOrEmpty(hint)) Label(new Rect(0f, Screen.height * 0.78f, Screen.width, line), hint, TextAnchor.MiddleCenter);
    }

    void Label(Rect r, string text, TextAnchor anchor)
    {
        style.alignment = anchor;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
        style.Draw(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, false, false, false, false);
        style.normal.textColor = Color.white;
        style.Draw(r, text, false, false, false, false);
    }
}
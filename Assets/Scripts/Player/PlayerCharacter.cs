using UnityEngine;

/// <summary>
/// The player on foot: idle, walk (WASD) and run (hold Left Shift), moving relative to the camera.
/// Uses a CharacterController, which steps up kerbs, follows slopes and is stopped by walls, and one
/// of the pedestrian models, posed by PersonRig.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerCharacter : MonoBehaviour
{
    public enum Gait { Idle, Walk, Run }

    public static PlayerCharacter Current { get; private set; }

    public float walkSpeed = 1.9f, runSpeed = 5.6f;
    public float acceleration = 14f, turnSpeed = 600f, gravity = 20f;
    [Tooltip("Movement is relative to where this camera looks.")]
    public Transform view;
    [Tooltip("Holds the person model; turned to face the way the player walks.")]
    public Transform model;
    public bool acceptInput = true;

    /// <summary>Wanted direction on the ground, world space, length 0..1. Set by input, or by tests.</summary>
    [System.NonSerialized] public Vector3 wish;
    [System.NonSerialized] public bool run;

    public Gait CurrentGait { get; private set; }
    public bool Grounded { get; private set; }
    /// <summary>Speed over the ground really reached, m/s.</summary>
    public float Speed { get; private set; }
    /// <summary>Movement over the ground, m/s.</summary>
    public Vector3 Velocity { get; private set; }
    /// <summary>False while sitting in a vehicle.</summary>
    public bool OnFoot { get; private set; } = true;

    CharacterController body;
    PersonRig rig;
    Vector3 flat;
    float fall, phase, idleTime, safeTimer;
    Vector3 safe, saferStill;

    void Awake() { Current = this; Init(); }
    void OnDestroy() { if (Current == this) Current = null; }

    /// <summary>Finds the parts; runs on Awake, or from editor tests.</summary>
    public void Init()
    {
        Current = this;
        if (rig != null) return;
        body = GetComponent<CharacterController>();
        rig = new PersonRig(model ? model : transform);
        safe = saferStill = transform.position;
    }

    void Update()
    {
        if (!OnFoot) return;
        if (acceptInput) ReadInput();
        Step(Time.deltaTime);
    }

    void ReadInput()
    {
        var keys = new Vector3(GameKeys.Sideways, 0f, GameKeys.Forwards);
        float yaw = view ? view.eulerAngles.y : transform.eulerAngles.y;
        wish = Quaternion.Euler(0f, yaw, 0f) * Vector3.ClampMagnitude(keys, 1f);
        run = GameKeys.Held(GameKeys.Act.Run);
    }

    /// <summary>One movement and animation step; public so editor tests can run it.</summary>
    public void Step(float dt)
    {
        if (rig == null) Init();
        if (dt <= 0f) return;
        Vector3 want = Vector3.ClampMagnitude(new Vector3(wish.x, 0f, wish.z), 1f) * (run ? runSpeed : walkSpeed);
        flat = Vector3.MoveTowards(flat, want, acceleration * dt);

        // Pressed onto the ground while on it, so walking downhill does not turn into small hops;
        // when the ground ends, the fall starts from rest.
        if (Grounded) fall = -Mathf.Max(3f, flat.magnitude);
        else fall = Mathf.Max(fall - gravity * dt, -40f);
        Vector3 before = transform.position;
        bool was = Grounded;
        var flags = body.Move((flat + Vector3.up * fall) * dt);
        Grounded = (flags & CollisionFlags.Below) != 0;
        if (was && !Grounded) fall = 0f;

        Vector3 moved = transform.position - before;
        moved.y = 0f;
        Velocity = moved / dt;
        Speed = Velocity.magnitude;
        if (Speed < flat.magnitude * 0.5f) flat = Vector3.MoveTowards(flat, Velocity, acceleration * 2f * dt);   // against a wall
        KeepOnMap(dt);

        if (Praying) return;                                // (posed by Pray)
        if (flat.sqrMagnitude > 0.05f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flat), turnSpeed * dt);
        Animate(dt);
    }

    /// <summary>The figure is praying: it faces the qibla and does not walk.</summary>
    public bool Praying { get; private set; }

    /// <summary>Shows the prayer at the given moment (0 to 1); Prayers calls it while the player prays.</summary>
    public void Pray(float progress)
    {
        if (rig == null) Init();
        Praying = true;
        wish = flat = Vector3.zero;
        transform.rotation = Quaternion.Euler(0f, PrayerTimes.Qibla, 0f);
        rig.Pray(progress);
    }

    public void StopPraying()
    {
        if (!Praying) return;
        Praying = false;
        rig.Pose(0f, 0f, 0f, 0f, 4f);
    }

    void Animate(float dt)
    {
        CurrentGait = Speed < 0.25f ? Gait.Idle : Speed < (walkSpeed + runSpeed) * 0.5f ? Gait.Walk : Gait.Run;
        float walking = Mathf.Clamp01(Speed / walkSpeed), running = Mathf.InverseLerp(walkSpeed, runSpeed, Speed);
        float stride = Mathf.Lerp(1.35f, 2.3f, running) * rig.Size;
        phase = Mathf.Repeat(phase + Speed * dt / stride * Mathf.PI, Mathf.PI * 2f);
        idleTime += dt;
        float breath = Mathf.Sin(idleTime * 1.6f) * (1f - walking);
        rig.Pose(phase,
                 leg: walking * Mathf.Lerp(24f, 40f, running),
                 knee: walking * Mathf.Lerp(27f, 80f, running),
                 arm: walking * Mathf.Lerp(18f, 42f, running),
                 elbow: Mathf.Lerp(Mathf.Lerp(4f, 10f, walking), 80f, running),
                 lean: running * 9f + breath * 0.8f,
                 bob: walking * Mathf.Lerp(0.02f, 0.05f, running));
    }

    /// <summary>The ground ends at the edge of the map: whoever steps off is put back where they last stood.</summary>
    void KeepOnMap(float dt)
    {
        if (Grounded && (safeTimer += dt) > 1f) { safeTimer = 0f; saferStill = safe; safe = transform.position; }
        if (transform.position.y < safe.y - 25f) Teleport(saferStill, transform.rotation);
    }

    /// <summary>Moves the player without walking there. The position is where the feet go.</summary>
    public void Teleport(Vector3 feet, Quaternion rotation)
    {
        if (rig == null) Init();
        bool on = body.enabled;
        body.enabled = false;
        transform.SetPositionAndRotation(feet + Vector3.up * (body.skinWidth + 0.02f), Quaternion.Euler(0f, rotation.eulerAngles.y, 0f));
        body.enabled = on;
        Physics.SyncTransforms();
        flat = Velocity = Vector3.zero;
        fall = Speed = 0f;
        Grounded = false;
        safe = saferStill = transform.position;
        safeTimer = 0f;
    }

    /// <summary>On foot: visible and solid. In a vehicle: neither; the vehicle carries the player along.</summary>
    public void SetOnFoot(bool on)
    {
        if (rig == null) Init();
        OnFoot = on;
        body.enabled = on;
        wish = flat = Velocity = Vector3.zero;
        Speed = 0f;
        ShowModel(on);
    }

    public void ShowModel(bool visible)
    {
        if (model && model.gameObject.activeSelf != visible) model.gameObject.SetActive(visible);
    }
}
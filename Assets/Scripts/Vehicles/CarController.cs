using UnityEngine;

/// <summary>
/// Wheel-collider car: front or rear drive, speed-sensitive steering, brakes,
/// reverse when holding back at standstill, and wheel mesh syncing.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CarController : MonoBehaviour
{
    [System.Serializable]
    public class Axle
    {
        public WheelCollider left, right;
        public Transform leftMesh, rightMesh;
        public bool steer, drive;
        [HideInInspector] public Quaternion leftRest = Quaternion.identity, rightRest = Quaternion.identity;
    }

    public string displayName = "Car";
    public Axle front = new Axle { steer = true, drive = true };
    public Axle rear = new Axle();
    public float motorTorque = 900f;
    public float brakeTorque = 2600f;
    public float maxSteerAngle = 33f;
    public float topSpeedKmh = 150f;
    public Vector3 centerOfMass = new Vector3(0f, 0.35f, 0.1f);
    [Tooltip("Anti-roll bar stiffness per axle (N per unit of suspension travel difference).")]
    public float antiRoll = 8000f;
    public bool playerControlled;

    [Range(-1, 1)] public float throttle;
    [Range(-1, 1)] public float steer;
    [Range(0, 1)] public float brake;
    [Tooltip("Rear-axle parking brake, held with Left Shift.")]
    [Range(0, 1)] public float handbrake;

    Rigidbody body;

    public Rigidbody Body => body ? body : body = GetComponent<Rigidbody>();
    public float SpeedKmh => Body.linearVelocity.magnitude * 3.6f;
    public float ForwardSpeed => Vector3.Dot(Body.linearVelocity, transform.forward);
    /// <summary>True while the driver is slowing the car (brake pedal, or holding back while still rolling forward).</summary>
    public bool IsBraking => brake > 0.05f || (throttle < -0.05f && ForwardSpeed > 1f) || (throttle > 0.05f && ForwardSpeed < -1f);
    /// <summary>True while the car is in reverse.</summary>
    public bool IsReversing => throttle < -0.05f && ForwardSpeed < 0.5f;

    void Awake() => Prepare();

    /// <summary>Applies the centre of mass and records each wheel mesh's rest rotation.</summary>
    public void Prepare()
    {
        Body.centerOfMass = centerOfMass;
        foreach (var a in new[] { front, rear })
        {
            if (a.left && a.leftMesh) a.leftRest = Quaternion.Inverse(a.left.transform.rotation) * a.leftMesh.rotation;
            if (a.right && a.rightMesh) a.rightRest = Quaternion.Inverse(a.right.transform.rotation) * a.rightMesh.rotation;
        }
    }

    void Update()
    {
        if (!playerControlled) return;
        throttle = Input.GetAxis("Vertical");
        steer = Input.GetAxis("Horizontal");
        brake = Input.GetKey(KeyCode.Space) ? 1f : 0f;
        handbrake = Input.GetKey(KeyCode.LeftShift) ? 1f : 0f;
    }

    void FixedUpdate() => Step();

    /// <summary>One physics step of drive input. Public so editor tests can step it.</summary>
    public void Step()
    {
        float t = throttle, b = brake;
        if (t < 0f && ForwardSpeed > 1f) { b = Mathf.Max(b, -t); t = 0f; }      // braking before reversing
        if (t > 0f && ForwardSpeed < -1f) { b = Mathf.Max(b, t); t = 0f; }
        float limiter = Mathf.Clamp01(1f - SpeedKmh / topSpeedKmh);
        float steerAngle = maxSteerAngle * steer * Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(SpeedKmh / 120f));
        Apply(front, t * limiter, b, steerAngle);
        Apply(rear, t * limiter * (1f - handbrake), Mathf.Max(b * 0.6f, handbrake * 1.5f), 0f);
    }

    void Apply(Axle a, float t, float b, float angle)
    {
        int driven = (front.drive ? 2 : 0) + (rear.drive ? 2 : 0);
        foreach (var w in new[] { a.left, a.right })
        {
            if (!w) continue;
            if (a.steer) w.steerAngle = angle;
            w.motorTorque = a.drive && driven > 0 ? t * motorTorque * 2f / driven : 0f;
            w.brakeTorque = b * brakeTorque;
        }
        AntiRoll(a.left, a.right);
        Sync(a.left, a.leftMesh, a.leftRest);
        Sync(a.right, a.rightMesh, a.rightRest);
    }

    void AntiRoll(WheelCollider l, WheelCollider r)
    {
        if (!l || !r) return;
        float travelL = 1f, travelR = 1f;
        bool groundedL = l.GetGroundHit(out var hitL), groundedR = r.GetGroundHit(out var hitR);
        if (groundedL) travelL = (-l.transform.InverseTransformPoint(hitL.point).y - l.radius) / l.suspensionDistance;
        if (groundedR) travelR = (-r.transform.InverseTransformPoint(hitR.point).y - r.radius) / r.suspensionDistance;
        float force = (travelL - travelR) * antiRoll;
        if (groundedL) Body.AddForceAtPosition(l.transform.up * -force, l.transform.position);
        if (groundedR) Body.AddForceAtPosition(r.transform.up * force, r.transform.position);
    }

    static void Sync(WheelCollider w, Transform mesh, Quaternion rest)
    {
        if (!w || !mesh) return;
        w.GetWorldPose(out var pos, out var rot);
        mesh.SetPositionAndRotation(pos, rot * rest);
    }
}

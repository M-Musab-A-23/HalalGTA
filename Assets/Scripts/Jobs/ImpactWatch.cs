using UnityEngine;

/// <summary>
/// Tells the job board when a vehicle the player is driving hits something: someone on foot, another
/// vehicle, a wall. The board decides what it costs (trust, the parcel's condition). The vehicle's
/// velocity is noted before every physics step: in the collision message it is already the velocity
/// after the bounce, which cannot tell driving into something from being run into.
/// </summary>
[ExecuteAlways]                      // the editor tests step physics outside play mode
[RequireComponent(typeof(CarController))]
public class ImpactWatch : MonoBehaviour
{
    CarController car;

    /// <summary>The vehicle's velocity just before the last physics step.</summary>
    public Vector3 Before { get; private set; }

    void FixedUpdate() => Remember();

    /// <summary>Notes the velocity before a physics step (FixedUpdate in the game; stepped tests call it).</summary>
    public void Remember()
    {
        if (!car) car = GetComponent<CarController>();
        Before = car.Body.linearVelocity;
    }

    void OnCollisionEnter(Collision c)
    {
        if (!car) car = GetComponent<CarController>();
        if (!car.playerControlled || !JobBoard.Current) return;
        float knock = 0f;
        for (int i = 0; i < c.contactCount; i++) knock = Mathf.Max(knock, Mathf.Abs(Vector3.Dot(c.relativeVelocity, c.GetContact(i).normal)));
        JobBoard.Current.Impact(car, c.collider, knock, c.relativeVelocity.magnitude, Before);
    }
}

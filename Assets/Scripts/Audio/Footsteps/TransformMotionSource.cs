using UnityEngine;

/// <summary>
/// Generic <see cref="IFootstepMotionSource"/>: infers motion from the
/// horizontal displacement of a transform between two Tick() calls. Works
/// whatever moves the object (NavMeshAgent, Rigidbody.MovePosition,
/// CharacterController, script snapped to the ground...).
/// Plain C# class, owned and ticked by the footstep component: no extra
/// MonoBehaviour, no allocation per frame.
/// </summary>
public sealed class TransformMotionSource : IFootstepMotionSource
{
    // Rigidbody.MovePosition only updates the transform on physics steps, so
    // the raw per-frame speed flickers between 0 and 2x: smooth it.
    const float SmoothingTime = 0.15f;

    // Displacement faster than this is a teleport (spawn, save load), not a walk.
    const float MaxPlausibleSpeed = 40f;

    readonly Transform target;
    readonly float movingThreshold;

    Vector3 lastPosition;
    float smoothedSpeed;

    /// <summary>Horizontal distance travelled during the last Tick (0 on teleport).</summary>
    public float LastStepDistance { get; private set; }

    public TransformMotionSource(Transform target, float movingThreshold)
    {
        this.target = target;
        this.movingThreshold = movingThreshold;
        Reset();
    }

    /// <summary>Forget the past (after a teleport / re-enable).</summary>
    public void Reset()
    {
        lastPosition = target.position;
        smoothedSpeed = 0f;
        LastStepDistance = 0f;
    }

    /// <summary>Sample the transform. Call once per frame with a positive deltaTime.</summary>
    public void Tick(float deltaTime)
    {
        Vector3 position = target.position;
        float dx = position.x - lastPosition.x;
        float dz = position.z - lastPosition.z;
        lastPosition = position;

        float distance = Mathf.Sqrt(dx * dx + dz * dz);
        float rawSpeed = distance / deltaTime;
        if (rawSpeed > MaxPlausibleSpeed)
        {
            distance = 0f;
            rawSpeed = 0f;
        }

        LastStepDistance = distance;
        float t = 1f - Mathf.Exp(-deltaTime / SmoothingTime);
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, rawSpeed, t);
    }

    public bool IsMoving() => smoothedSpeed > movingThreshold;

    public float GetHorizontalSpeed() => smoothedSpeed;
}

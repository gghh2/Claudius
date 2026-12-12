/// <summary>
/// Tells a footstep component whether (and how fast) its character walks.
/// Implemented by the player controller (input-driven truth) and by
/// <see cref="TransformMotionSource"/> (motion inferred from displacement),
/// so the footstep logic does not depend on how a character is moved.
/// </summary>
public interface IFootstepMotionSource
{
    /// <summary>True while the character walks/runs on its own (not idle).</summary>
    bool IsMoving();

    /// <summary>Current horizontal speed in m/s.</summary>
    float GetHorizontalSpeed();
}

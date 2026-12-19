using UnityEngine;

/// <summary>
/// True strafe in third person (BACKLOG « Locomotion joueur »): the « Player Locomotion » blend tree is a 2D
/// freeform directional tree on <see cref="LocoXParam"/> / <see cref="LocoZParam"/> (Tools/Claudius/Characters/
/// Player - Strafe Locomotion (2D)): walk and jog forward, left, right and backward (UAL clips). This component
/// splits the speed PlayerControllerCC writes in LocoSpeed along the body's own axes, from where the body really
/// goes: walking where it faces gives (0, LocoSpeed) as before; a side step with the bow drawn, or any move in
/// first person (the body faces the view), plays the side or backward clips instead of a forward walk sliding sideways.
/// Without the two parameters in the controller (menu not run yet) it does nothing.
/// Added on the player by <see cref="PlayerHeldWeapon"/>.
/// </summary>
[DefaultExecutionOrder(10)]   // after PlayerControllerCC.Update has written LocoSpeed, before the Animator evaluates
public class PlayerStrafeLocomotion : MonoBehaviour
{
    public const string LocoXParam = "LocoX";
    public const string LocoZParam = "LocoZ";
    const float Damping = 0.12f;          // seconds: a direction change blends instead of snapping
    const float MinSpeed = 0.05f;         // below this the body stands: forward, so the idle-to-walk start is unchanged

    static readonly int LocoSpeedId = Animator.StringToHash(UALLocomotion.LocoSpeedParam);
    static readonly int LocoXId = Animator.StringToHash(LocoXParam);
    static readonly int LocoZId = Animator.StringToHash(LocoZParam);

    PlayerControllerCC player;
    CharacterController cc;
    Animator bound;
    bool hasParams;

    void Awake()
    {
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
    }

    void Update()
    {
        Animator animator = player != null ? player.animator : null;
        if (animator == null) return;
        if (animator != bound) Bind(animator);
        if (!hasParams) return;

        float speed = animator.GetFloat(LocoSpeedId);
        Vector3 local = Vector3.forward;
        if (speed > MinSpeed && cc != null)
        {
            Vector3 v = cc.velocity;
            v.y = 0f;
            if (v.sqrMagnitude > 0.01f)
            {
                Vector3 l = animator.transform.InverseTransformDirection(v);
                l.y = 0f;
                if (l.sqrMagnitude > 1e-6f) local = l.normalized;
            }
        }
        animator.SetFloat(LocoXId, speed * local.x, Damping, Time.deltaTime);
        animator.SetFloat(LocoZId, speed * local.z, Damping, Time.deltaTime);
    }

    void Bind(Animator animator)
    {
        bound = animator;
        bool x = false, z = false;
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type != AnimatorControllerParameterType.Float) continue;
            if (p.nameHash == LocoXId) x = true;
            else if (p.nameHash == LocoZId) z = true;
        }
        hasParams = x && z;
    }
}

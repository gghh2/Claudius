using UnityEngine;

/// <summary>
/// Raises the player's torch hand while the torch is shown: hand IK toward a
/// carry point in front of the shoulder, so the torch (glued to the hand bone
/// by <see cref="PlayerTorch"/>) is held up instead of hanging at the hip or
/// floating in front of an arm posed for something else.
/// Lives on the Animator's GameObject (OnAnimatorIK); added by PlayerTorch.
/// Needs "IK Pass" on the Animator's base layer.
/// </summary>
[RequireComponent(typeof(Animator))]
public class TorchHoldIK : MonoBehaviour
{
    [Tooltip("Carry point of the hand in the player's space (x right, y up, z forward), at body scale 1")]
    public Vector3 carryPoint = new Vector3(-0.28f, 1.12f, 0.32f);
    [Tooltip("Hand IK weight while holding the torch")]
    [Range(0f, 1f)] public float weight = 0.9f;
    [Tooltip("Weight change per second when raising / lowering the arm")]
    public float blendRate = 4f;

    /// <summary>Hand holding the torch.</summary>
    public bool LeftHand { get; set; } = true;
    /// <summary>Set each frame by PlayerTorch: the torch is visible in the hand.</summary>
    public bool Holding { get; set; }

    Animator animator;
    Transform playerRoot;
    float current;

    void Awake()
    {
        animator = GetComponent<Animator>();
        PlayerControllerCC pc = GetComponentInParent<PlayerControllerCC>();
        playerRoot = pc != null ? pc.transform : transform.root;
    }

    void Update()
    {
        current = Mathf.MoveTowards(current, Holding ? weight : 0f, blendRate * Time.deltaTime);
    }

    void OnAnimatorIK(int layerIndex)
    {
        AvatarIKGoal goal = LeftHand ? AvatarIKGoal.LeftHand : AvatarIKGoal.RightHand;
        animator.SetIKPositionWeight(goal, current);
        animator.SetIKRotationWeight(goal, current * 0.5f);
        if (current <= 0.001f) return;

        float scale = transform.lossyScale.y;
        Vector3 local = new Vector3(LeftHand ? carryPoint.x : -carryPoint.x, carryPoint.y, carryPoint.z) * scale;
        // Crouched: the shoulder is lower, so is the carry point.
        animator.SetIKPosition(goal, playerRoot.TransformPoint(local) + Vector3.down * (PlayerIdentity.CrouchOf(playerRoot)?.HeightDrop ?? 0f));
        // Palm inward, fist closed around a vertical handle.
        animator.SetIKRotation(goal, playerRoot.rotation * Quaternion.Euler(0f, 0f, LeftHand ? -90f : 90f));
    }
}

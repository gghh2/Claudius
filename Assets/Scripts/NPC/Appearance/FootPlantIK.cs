using UnityEngine;

/// <summary>
/// Plants the feet of a humanoid while it stands still: on stopping, the
/// posed foot bones are captured (LateUpdate, before any foot IK) and their
/// positions held by foot IK (rotation left to the animation), so
/// the idle's breathing (which shifts the body) no longer slides the feet.
/// Released as soon as the character moves, turns noticeably or changes
/// posture (Animator transition, e.g. standing -> crouched).
/// Lives on the Animator's GameObject (OnAnimatorIK); needs "IK Pass" on the
/// base layer. Added by NPCAppearance (NPCs) and the player dressing tool.
/// </summary>
[RequireComponent(typeof(Animator))]
public class FootPlantIK : MonoBehaviour
{
    [Tooltip("Below this ground speed (m/s) the feet get planted")]
    public float plantSpeed = 0.05f;
    [Tooltip("Above this ground speed (m/s) the feet are released")]
    public float releaseSpeed = 0.15f;
    [Tooltip("Turning more than this (degrees) while planted re-plants the feet")]
    public float replantYaw = 20f;
    [Tooltip("Weight change per second (plant / release)")]
    public float blendRate = 6f;

    Animator animator;
    const float SettleTime = 0.25f;     // still for this long (s) before planting
    const float MaxHeightShift = 0.05f; // body moved vertically (m): release

    Vector3 lastPosition;
    float speed;
    float stillTime;
    float plantHeight;
    bool planted;
    bool captured;
    float plantYaw;
    float weight;
    Vector3 leftPos, rightPos;
    Transform leftFoot, rightFoot;

    void Awake()
    {
        animator = GetComponent<Animator>();
        lastPosition = transform.position;
        if (animator.isHuman)
        {
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        }
    }

    void Update()
    {
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        // 3D speed: falling / landing / climbing a step also releases the feet.
        Vector3 delta = transform.position - lastPosition;
        lastPosition = transform.position;
        speed = Mathf.Lerp(speed, delta.magnitude / dt, 0.5f);
        stillTime = speed < plantSpeed ? stillTime + dt : 0f;

        // Posture change (idle -> crouch...): the stance changes, plant again afterwards.
        if (animator.IsInTransition(0)) stillTime = 0f;
        bool turned = Mathf.Abs(Mathf.DeltaAngle(plantYaw, transform.eulerAngles.y)) > replantYaw;
        bool shifted = captured && Mathf.Abs(transform.position.y - plantHeight) > MaxHeightShift;
        if (planted && (speed > releaseSpeed || turned || shifted || animator.IsInTransition(0)))
            planted = false;
        else if (!planted && stillTime >= SettleTime && weight <= 0.001f)
        {
            planted = true;
            captured = false;
        }

        weight = Mathf.MoveTowards(weight, planted && captured ? 1f : 0f, blendRate * dt);
    }

    void LateUpdate()
    {
        // The clip's own foot goals may not match the pose (derived clips):
        // the posed bones, without IK (weight still 0), are the stance to hold.
        if (!planted || captured || weight > 0.001f || leftFoot == null || rightFoot == null) return;
        leftPos = leftFoot.position;
        rightPos = rightFoot.position;
        plantYaw = transform.eulerAngles.y;
        plantHeight = transform.position.y;
        captured = true;
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (animator == null || !animator.isHuman) return;

        animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, weight);
        animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, weight);
        if (weight <= 0.001f) return;

        animator.SetIKPosition(AvatarIKGoal.LeftFoot, leftPos);
        animator.SetIKPosition(AvatarIKGoal.RightFoot, rightPos);
    }
}

using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Crouched posture of the player while sneaking (<see cref="StealthMode.IsActive"/>):
/// - Animator: bool "Crouch" (+ float "CrouchAnimSpeed" for the crouch walk cadence),
///   states built by Tools/Claudius/Characters/Player - Crouch States;
/// - CharacterController: lower height, bottom kept on the ground; the player only
///   stands back up when there is headroom (stays crouched under a low ceiling);
/// - third-person camera: <see cref="CameraFollow.framingHeight"/> lowered with the body
///   (first person follows the head bone on its own).
/// Installs itself on the player in any scene that has one.
/// </summary>
public class PlayerCrouch : MonoBehaviour
{
    [Tooltip("CharacterController height while crouched, as a share of the standing height")]
    [Range(0.4f, 0.9f)] [SerializeField] float crouchHeightRatio = 0.72f;
    [Tooltip("Third-person framing height while crouched, as a share of the standing one")]
    [Range(0.4f, 1f)] [SerializeField] float crouchFramingRatio = 0.72f;
    [Tooltip("Time (s) to crouch / stand up")]
    [Min(0.01f)] [SerializeField] float transitionTime = 0.25f;
    [Tooltip("Ground speed (m/s) at which the crouch walk clip plays at its authored rate")]
    [Min(0.1f)] [SerializeField] float crouchWalkReferenceSpeed = 0.48f; // Crouch_Fwd_HeadUp on the player body: planted-foot speed measured in game (2026-12-14; 0.7 slid the feet by a third)
    [SerializeField] Vector2 crouchWalkAnimSpeedRange = new Vector2(0.6f, 3.2f); // up to ~1.5 m/s without foot sliding
    [Tooltip("Layers that block standing up")]
    [SerializeField] LayerMask headroomMask = (1 << 0) | (1 << 3) | (1 << 6);

    static readonly int CrouchId = Animator.StringToHash("Crouch");
    static readonly int CrouchAnimSpeedId = Animator.StringToHash("CrouchAnimSpeed");
    static readonly Collider[] Overlaps = new Collider[16];

    static PlayerCrouch instance;

    PlayerControllerCC player;
    CharacterController cc;
    CameraFollow cameraFollow;
    float standHeight;
    float standCenterY;
    float bottomY;
    float standFraming;
    bool framingCaptured;
    bool hasCrouchParam;
    bool hasSpeedParam;
    Animator paramsCheckedFor;

    /// <summary>True while the player is crouched (or still under a low ceiling).</summary>
    public static bool IsCrouched => instance != null && instance.crouched;
    /// <summary>0 = standing, 1 = fully crouched (smoothed).</summary>
    public static float Amount => instance != null ? instance.amount : 0f;
    /// <summary>How much lower the body currently is (m): used to lower carried props.</summary>
    public static float HeightDrop => instance != null ? instance.amount * instance.standHeight * (1f - instance.crouchHeightRatio) : 0f;

    bool crouched;
    float amount;
    float appliedAmount = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryInstall();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryInstall();

    static void TryInstall()
    {
        var p = FindFirstObjectByType<PlayerControllerCC>();
        if (p == null || p.GetComponent<PlayerCrouch>() != null) return;
        p.gameObject.AddComponent<PlayerCrouch>();
    }

    void Awake()
    {
        instance = this;
        player = GetComponent<PlayerControllerCC>();
        cc = GetComponent<CharacterController>();
        if (cc != null)
        {
            standHeight = cc.height;
            standCenterY = cc.center.y;
            bottomY = cc.center.y - cc.height * 0.5f;
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        ApplyAmount(0f);
    }

    void Update()
    {
        if (cc == null) return;

        bool want = StealthMode.IsActive;
        if (want) crouched = true;
        else if (crouched && HasHeadroom()) crouched = false;

        amount = Mathf.MoveTowards(amount, crouched ? 1f : 0f, Time.deltaTime / transitionTime);
        ApplyAmount(amount);
        UpdateAnimator();
    }

    void ApplyAmount(float a)
    {
        if (Mathf.Approximately(a, appliedAmount)) return; // only while crouching / standing up
        appliedAmount = a;
        if (cc != null && standHeight > 0f)
        {
            float h = Mathf.Lerp(standHeight, standHeight * crouchHeightRatio, a);
            if (!Mathf.Approximately(cc.height, h))
            {
                cc.height = h;
                cc.center = new Vector3(cc.center.x, a <= 0f ? standCenterY : bottomY + h * 0.5f, cc.center.z);
            }
        }

        if (cameraFollow == null) cameraFollow = FindFirstObjectByType<CameraFollow>();
        if (cameraFollow != null)
        {
            // Read when the crouch starts (may be tuned in the inspector), restored exactly at 0.
            if (!framingCaptured)
            {
                if (a <= 0f) return;
                standFraming = cameraFollow.framingHeight;
                framingCaptured = true;
            }
            if (a <= 0f)
            {
                cameraFollow.framingHeight = standFraming;
                framingCaptured = false;
            }
            else cameraFollow.framingHeight = Mathf.Lerp(standFraming, standFraming * crouchFramingRatio, a);
        }
    }

    /// <summary>Room above the crouched body to stand up (own colliders and triggers ignored).</summary>
    bool HasHeadroom()
    {
        float r = cc.radius * 0.9f;
        Vector3 basePos = transform.position;
        Vector3 low = basePos + Vector3.up * (bottomY + standHeight * crouchHeightRatio - r);
        Vector3 high = basePos + Vector3.up * (bottomY + standHeight - r);
        int n = Physics.OverlapCapsuleNonAlloc(low, high, r, Overlaps, headroomMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (!Overlaps[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    void UpdateAnimator()
    {
        Animator animator = player != null ? player.animator : null;
        if (animator == null || animator.runtimeAnimatorController == null) return;
        if (paramsCheckedFor != animator)
        {
            paramsCheckedFor = animator;
            hasCrouchParam = hasSpeedParam = false;
            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.nameHash == CrouchId && p.type == AnimatorControllerParameterType.Bool) hasCrouchParam = true;
                if (p.nameHash == CrouchAnimSpeedId && p.type == AnimatorControllerParameterType.Float) hasSpeedParam = true;
            }
        }
        if (hasCrouchParam) animator.SetBool(CrouchId, crouched);
        if (hasSpeedParam)
        {
            float speed = player.GetHorizontalSpeed();
            animator.SetFloat(CrouchAnimSpeedId, Mathf.Clamp(speed / crouchWalkReferenceSpeed, crouchWalkAnimSpeedRange.x, crouchWalkAnimSpeedRange.y));
        }
    }
}

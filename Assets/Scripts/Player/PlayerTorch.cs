using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// Medieval torch carried by the player, lit / put out with a key (T by default).
/// The torch prefab (Resources/Player/PlayerTorch, see <see cref="HandTorch"/>)
/// is held in the player's hand: the humanoid hand bone if the rig has one,
/// otherwise a bone found by name, otherwise a point at shoulder height.
/// The prop is only shown while lit (and while it dies out).
///
/// Installs itself on the player in any scene that has one: nothing to place.
/// Ignored while a UI panel is open and while typing in a text field.
/// </summary>
public class PlayerTorch : MonoBehaviour
{
    /// <summary>The torch prefab in Resources (also the network avatar's, <see cref="NetworkAvatarGear"/>).</summary>
    public const string PrefabResource = "Player/PlayerTorch";
    /// <summary>Defaults of <see cref="gripOffset"/> and <see cref="forwardTilt"/> (the network avatar's torch).</summary>
    public static readonly Vector3 DefaultGripOffset = new Vector3(-0.02f, 0f, 0.03f);
    public const float DefaultForwardTilt = 15f;

    [SerializeField] KeyCode toggleKey = KeyCode.T;
    [Tooltip("Hand holding the torch. The weapon or tool is in the right hand: the left one is free.")]
    [SerializeField] bool leftHand = true;
    [Tooltip("Grip point relative to the hand bone, in meters, in the player's space (x right, y up, z forward).")]
    [SerializeField] Vector3 gripOffset = DefaultGripOffset;
    [Tooltip("The torch is kept upright (the fire rises whatever the animation does), leaning forward by this angle.")]
    [SerializeField] float forwardTilt = DefaultForwardTilt;
    [Tooltip("Used when no hand bone is found: grip point in the player's space.")]
    [SerializeField] Vector3 fallbackOffset = new Vector3(-0.35f, 1.1f, 0.35f);
    [Tooltip("Toast shown when trying to light the torch while swimming (empty = none).")]
    [SerializeField] string swimmingHint = "Impossible d'allumer la torche en nageant.";

    HandTorch torch;
    PlayerSwimming swimming;
    PlayerControllerCC body;
    Transform hand;
    TorchHoldIK holdIK;
    Animator bodyAnimator;
    int torchLayer = -1;
    bool wantLit;

    public bool IsOn => wantLit;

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
        var player = PlayerRegistry.Local;
        if (player == null || player.GetComponent<PlayerTorch>() != null) return;
        player.gameObject.AddComponent<PlayerTorch>();
    }

    void Start()
    {
        var prefab = Resources.Load<HandTorch>(PrefabResource);
        if (prefab == null)
        {
            Debug.LogWarning($"[Torch] Prefab Resources/{PrefabResource} not found (Tools/Claudius/Player/Rebuild Torch Prefab).");
            return;
        }

        swimming = GetComponent<PlayerSwimming>();
        body = GetComponent<PlayerControllerCC>();
        hand = FindHand(out bool isBone);
        torch = Instantiate(prefab, hand, false);
        torch.name = "PlayerTorch";
        // The rig may be scaled (the space man's bones are x4): keep the torch at its authored world size.
        Vector3 s = hand.lossyScale;
        torch.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
        if (!isBone) gripOffset = fallbackOffset - transform.InverseTransformPoint(hand.position);
        torch.SetImmediate(false);

        // Raise the hand to a carry pose while the torch is shown (humanoid rigs only).
        Animator animator = GetComponentInChildren<Animator>();
        if (isBone && animator != null && animator.isHuman)
        {
            holdIK = animator.GetComponent<TorchHoldIK>();
            if (holdIK == null) holdIK = animator.gameObject.AddComponent<TorchHoldIK>();
            holdIK.LeftHand = leftHand;
            // UAL controller: the TorchArm layer (Idle_Torch_Loop, left arm) raises the arm;
            // the IK stays the fallback for controllers without it (or a right-hand torch).
            bodyAnimator = animator;
            torchLayer = leftHand ? animator.GetLayerIndex(UALLocomotion.TorchLayer) : -1;
        }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Torch] Held by '{hand.name}' (bone: {isBone}).");
    }

    Transform FindHand(out bool isBone)
    {
        isBone = true;
        Animator animator = GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman)
        {
            Transform t = animator.GetBoneTransform(leftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (t != null) return t;
        }
        string[] names = leftHand
            ? new[] { "lefthand", "hand_l", "l_hand", "l hand", "hand.l", "handl", "bip001 l hand" }
            : new[] { "righthand", "hand_r", "r_hand", "r hand", "hand.r", "handr", "bip001 r hand" };
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            string n = t.name.ToLowerInvariant();
            foreach (string candidate in names)
                if (n.EndsWith(candidate)) return t;
        }
        isBone = false;
        return transform;
    }

    void Update()
    {
        if (torch == null) return;

        if (!GameInput.Down(GameAction.Torch, toggleKey) || !CanToggle()) return;
        if (!wantLit && body != null && body.IsClimbing)
        {
            // Both hands on the rungs (BUG-20261215-234307): lit again at the top or the foot.
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo("Impossible sur une échelle.", 2f);
            return;
        }
        if (!wantLit && swimming != null && swimming.IsSwimming)
        {
            // No fire in deep water.
            if (!string.IsNullOrEmpty(swimmingHint) && NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo(swimmingHint, 2f);
            return;
        }
        wantLit = !wantLit;
        torch.SetLit(wantLit);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log($"[Torch] {(wantLit ? "Lit" : "Out")}");
    }

    /// <summary>
    /// Puts the torch out (fade) and keeps it out, e.g. when the player starts
    /// swimming. Returns true if it was lit.
    /// </summary>
    /// <summary>Lights the torch again after a <see cref="Douse"/> (end of a ladder climb).</summary>
    public void Relight()
    {
        if (wantLit || torch == null) return;
        wantLit = true;
        torch.SetLit(true);
    }

    public bool Douse()
    {
        if (!wantLit) return false;
        wantLit = false;
        if (torch != null) torch.SetLit(false);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Torch] Doused");
        return true;
    }

    /// <summary>After the Animator: follow the hand, but stay upright.</summary>
    void LateUpdate()
    {
        bool holding = torch != null && torch.IsVisible;
        if (holdIK != null) holdIK.Holding = holding && torchLayer < 0;
        UALLocomotion.FadeLayer(bodyAnimator, torchLayer, holding);
        if (torch == null || !torch.IsVisible) return;
        PoseInHand(torch.transform, hand, transform, gripOffset, forwardTilt);
    }

    /// <summary>Follows the hand but stays upright, leaning forward along the heading of <paramref name="body"/>.</summary>
    public static void PoseInHand(Transform torch, Transform hand, Transform body, Vector3 gripOffset, float forwardTilt)
    {
        Vector3 forward = Vector3.ProjectOnPlane(body.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        Quaternion yaw = Quaternion.LookRotation(forward.normalized, Vector3.up);
        torch.SetPositionAndRotation(hand.position + yaw * gripOffset, yaw * Quaternion.Euler(forwardTilt, 0f, 0f));
    }

    static bool CanToggle()
    {
        if (UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay()) return false;
        return !UIInputUtils.IsTypingInInputField();
    }
}

using UnityEngine;

/// <summary>
/// First-person view: places the held torch at a fixed point of the view
/// (lower left), instead of on the animated hand that sits right under the
/// eyes. The hand itself is out of the first-person frame, so the change does
/// not show; in third person nothing is touched (PlayerTorch keeps the torch
/// on the hand). Runs after PlayerTorch's LateUpdate.
/// The weapon in the right hand (<see cref="PlayerHeldWeapon"/>: knife, spear) gets the same
/// treatment, lower right (BUG-20261214-200039).
/// Added on the player by <see cref="CameraFollow"/> with <see cref="FirstPersonBody"/>.
/// </summary>
[DefaultExecutionOrder(100)]
public class FirstPersonHeldItem : MonoBehaviour
{
    [Tooltip("Torch base position in camera space (x right, y up, z forward), in meters.")]
    public Vector3 torchViewPosition = new Vector3(-0.62f, -0.6f, 0.75f);
    [Tooltip("Forward tilt of the torch (degrees), like PlayerTorch.")]
    public float torchTilt = 15f;
    [Tooltip("Knife grip position in camera space (x right, y up, z forward), in meters.")]
    public Vector3 knifeViewPosition = new Vector3(0.32f, -0.30f, 0.55f);
    [Tooltip("Knife rotation relative to the view (degrees): the blade points along its +Z.")]
    public Vector3 knifeViewEuler = new Vector3(-15f, -20f, -70f); // rolled: the flat of the blade shows
    [Tooltip("Spear grip position in camera space, in meters.")]
    public Vector3 spearViewPosition = new Vector3(0.42f, -0.55f, 0.55f);
    [Tooltip("Spear rotation relative to the view (degrees).")]
    public Vector3 spearViewEuler = new Vector3(-45f, -8f, 0f);
    [Tooltip("Bow grip position in camera space, in meters (left hand; mirrored in x when it is in the right hand).")]
    public Vector3 bowViewPosition = new Vector3(-0.26f, -0.16f, 0.85f);
    [Tooltip("Bow rotation relative to the view (degrees): limbs upright, string toward the eye.")]
    public Vector3 bowViewEuler = new Vector3(-80f, 140f, 0f);   // turned so the curve and the string show

    FirstPersonBody body;
    HandTorch torch;
    Camera cam;

    void Awake() => body = GetComponent<FirstPersonBody>();

    void LateUpdate()
    {
        if (body == null || !body.HeadHidden) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        Transform view = cam.transform;

        PlaceWeapon(view);

        if (torch == null) torch = GetComponentInChildren<HandTorch>(true);
        if (torch == null || !torch.IsVisible) return;
        Vector3 flatForward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (flatForward.sqrMagnitude < 1e-4f) flatForward = transform.forward;
        Quaternion yaw = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
        // Position follows the view (pitch included); the flame stays upright.
        torch.transform.SetPositionAndRotation(view.TransformPoint(torchViewPosition),
                                               yaw * Quaternion.Euler(torchTilt, 0f, 0f));
    }

    void PlaceWeapon(Transform view)
    {
        Transform weapon = PlayerHeldWeapon.Shown;
        if (weapon == null) return;
        WeaponKind kind = PlayerHeldWeapon.ShownKind;
        if (kind == WeaponKind.Bow)
        {
            Vector3 p = bowViewPosition;
            if (PlayerHeldWeapon.ShownHand == HumanBodyBones.RightHand) p.x = -p.x;
            weapon.SetPositionAndRotation(view.TransformPoint(p), view.rotation * Quaternion.Euler(bowViewEuler));
            return;
        }
        bool spear = kind == WeaponKind.Spear;
        weapon.SetPositionAndRotation(view.TransformPoint(spear ? spearViewPosition : knifeViewPosition),
                                      view.rotation * Quaternion.Euler(spear ? spearViewEuler : knifeViewEuler));
    }
}

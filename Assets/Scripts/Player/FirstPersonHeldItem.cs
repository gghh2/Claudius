using UnityEngine;

/// <summary>
/// First-person view: places the held torch at a fixed point of the view
/// (lower left), instead of on the animated hand that sits right under the
/// eyes. The hand itself is out of the first-person frame, so the change does
/// not show; in third person nothing is touched (PlayerTorch keeps the torch
/// on the hand). Runs after PlayerTorch's LateUpdate.
/// Added on the player by <see cref="CameraFollow"/> with <see cref="FirstPersonBody"/>.
/// </summary>
[DefaultExecutionOrder(100)]
public class FirstPersonHeldItem : MonoBehaviour
{
    [Tooltip("Torch base position in camera space (x right, y up, z forward), in meters.")]
    public Vector3 torchViewPosition = new Vector3(-0.62f, -0.6f, 0.75f);
    [Tooltip("Forward tilt of the torch (degrees), like PlayerTorch.")]
    public float torchTilt = 15f;

    FirstPersonBody body;
    HandTorch torch;
    Camera cam;

    void Awake() => body = GetComponent<FirstPersonBody>();

    void LateUpdate()
    {
        if (body == null || !body.HeadHidden) return;
        if (torch == null) torch = GetComponentInChildren<HandTorch>(true);
        if (torch == null || !torch.IsVisible) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        Transform view = cam.transform;
        Vector3 flatForward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (flatForward.sqrMagnitude < 1e-4f) flatForward = transform.forward;
        Quaternion yaw = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
        // Position follows the view (pitch included); the flame stays upright.
        torch.transform.SetPositionAndRotation(view.TransformPoint(torchViewPosition),
                                               yaw * Quaternion.Euler(torchTilt, 0f, 0f));
    }
}

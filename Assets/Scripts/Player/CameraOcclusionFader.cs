using UnityEngine;

/// <summary>
/// Feeds the foliage shader (Claudius/FoliageURP) with the camera-to-player
/// segment: leaves and grass inside a tapered cylinder around that segment
/// are dithered out, so vegetation between the camera and the player turns
/// see-through instead of hiding the character.
///
/// Cost: two global vectors per frame on the CPU; on the GPU a few ALU per
/// foliage pixel (distance to a segment, behind a uniform branch), no extra
/// pass, texture or draw call. Disabled (strength 0) in first person and when
/// the follow camera is off.
/// Added on the main camera at runtime by <see cref="CameraFollow"/>.
/// </summary>
[DefaultExecutionOrder(500)] // after CameraFollow placed the camera
public class CameraOcclusionFader : MonoBehaviour
{
    static readonly int SegmentStartId = Shader.PropertyToID("_ClaudiusOcclusionStart");
    static readonly int SegmentEndId = Shader.PropertyToID("_ClaudiusOcclusionEnd");
    static readonly int StrengthId = Shader.PropertyToID("_ClaudiusOcclusionStrength");

    [Tooltip("Radius of the see-through zone around the player (m).")]
    public float radiusAtPlayer = 1.3f;
    [Tooltip("Radius of the see-through zone at the camera (m).")]
    public float radiusAtCamera = 0.5f;
    [Tooltip("Share of the foliage pixels removed at the centre of the zone (1 = fully see-through).")]
    [Range(0f, 1f)] public float strength = 0.8f;
    [Tooltip("Where the zone ends relative to the player's body centre (m): positive = in front " +
             "of it, negative = beyond it. Slightly beyond, so leaves right in front of the legs " +
             "fade too (the shader tapers the last part of the zone); foliage behind stays solid.")]
    public float stopBeforePlayer = -0.3f;
    [Tooltip("Height above the player's feet the zone aims at: middle of the body (m).")]
    public float bodyCenterHeight = 1f;
    [Tooltip("Turns off when the camera is closer than this to its pivot (m).")]
    public float minCameraDistance = 0.3f;

    CameraFollow follow;

    void Awake() => follow = GetComponent<CameraFollow>();

    void LateUpdate()
    {
        if (follow == null || !follow.isActiveAndEnabled || follow.target == null || follow.IsFirstPerson)
        {
            Disable();
            return;
        }

        Vector3 cameraPosition = transform.position;
        Vector3 pivot = follow.target.position + Vector3.up * bodyCenterHeight;
        Vector3 toPivot = pivot - cameraPosition;
        float length = toPivot.magnitude;
        if (length < minCameraDistance + Mathf.Max(stopBeforePlayer, 0f))
        {
            Disable();
            return;
        }

        // Segment from the camera to just in front of the player.
        Vector3 end = cameraPosition + toPivot * ((length - stopBeforePlayer) / length);
        Shader.SetGlobalVector(SegmentStartId, new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, radiusAtCamera));
        Shader.SetGlobalVector(SegmentEndId, new Vector4(end.x, end.y, end.z, radiusAtPlayer));
        Shader.SetGlobalFloat(StrengthId, strength);
    }

    void OnDisable() => Disable();

    static void Disable() => Shader.SetGlobalFloat(StrengthId, 0f);
}

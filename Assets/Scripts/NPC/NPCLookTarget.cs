using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The NPC the local player is looking at (BUG-20261217-222403): of the NPCs with a name label, the one
/// nearest the aim point of the screen (<see cref="InteractionAim.AimRay"/>: the centre in first person, just
/// above it in third person), within a small cone (<see cref="ConeAngle"/>), within <see cref="Range"/> m of
/// the player and in plain view (nothing solid between the camera and the NPC). Only that NPC shows its name
/// (<see cref="NPCNameDisplay"/>), unless an NPC is the interaction focus (<see cref="NPCInteractionFocus"/>):
/// then that one does, so the name on screen is always the one E talks to.
///
/// Per screen: it reasons on the camera and the player that camera follows (<see cref="CameraFollow.target"/>),
/// not on a global player. Computed once per frame, with a little hysteresis so the name does not flicker
/// between two NPCs side by side.
/// </summary>
public static class NPCLookTarget
{
    /// <summary>Farthest an NPC can be looked at from the player (m).</summary>
    public const float Range = 12f;
    /// <summary>How far off the aim ray an NPC still counts as looked at (degrees).</summary>
    public const float ConeAngle = 7f;
    /// <summary>... or how far off the ray (m), whichever is wider: up close a body is wider than the angle.</summary>
    const float CloseRadius = 0.35f;
    /// <summary>The current NPC is kept while within this factor of the cone (no flicker at the edge).</summary>
    const float KeepFactor = 1.4f;
    /// <summary>Another NPC must be this much nearer the aim (degrees) to take over.</summary>
    const float SwitchMargin = 1.5f;
    /// <summary>A lost NPC keeps its name this long (s, real time): a body crossing the view does not blink it.</summary>
    const float GraceSeconds = 0.3f;
    /// <summary>NPCs hugging the lens (between the third-person camera and the player) are skipped (m of depth).</summary>
    const float LensClearance = 1.5f;
    /// <summary>Feet to body sample: the lowest point tested above the pivot (m).</summary>
    const float BodyBottom = 0.5f;

    static NPCNameDisplay current;
    static float currentAngle;
    static float lostAt = -1f;
    static int frame = -1;
    static Camera cachedCam;
    static CameraFollow cachedFollow;
    static readonly RaycastHit[] Hits = new RaycastHit[16];

    /// <summary>The label of the NPC looked at this frame, or null.</summary>
    public static NPCNameDisplay Looked
    {
        get { Refresh(); return current; }
    }

    /// <summary>The NPC looked at this frame, or null.</summary>
    public static NPC LookedNpc
    {
        get { Refresh(); return current != null ? current.Npc : null; }
    }

    /// <summary>The player this screen's camera follows (the local viewer), or null.</summary>
    public static Transform Viewer(Camera cam)
    {
        if (cam == null) return null;
        if (cam != cachedCam)
        {
            cachedCam = cam;
            cachedFollow = cam.GetComponent<CameraFollow>();
        }
        return cachedFollow != null ? cachedFollow.target : null;
    }

    static void Refresh()
    {
        if (frame == Time.frameCount) return;
        frame = Time.frameCount;
        Camera cam = Camera.main;
        if (cam == null) { current = null; return; }
        Transform viewer = Viewer(cam);
        Vector3 from = viewer != null ? viewer.position : cam.transform.position;
        Ray aim = InteractionAim.AimRay(cam);

        NPCNameDisplay best = null;
        float bestAngle = float.MaxValue;
        float keptAngle = -1f;
        IReadOnlyList<NPCNameDisplay> labels = NPCNameDisplay.ActiveLabels;
        for (int i = 0; i < labels.Count; i++)
        {
            NPCNameDisplay label = labels[i];
            if (label == null || !label.CanBeLooked) continue;
            Vector3 flat = label.transform.position - from;
            flat.y = 0f;
            if (flat.sqrMagnitude > Range * Range) continue;
            float angle = AimAngle(aim, label, out float allowed, out Vector3 point);
            if (angle < 0f) continue;
            if (label == current && angle <= allowed * KeepFactor && InView(aim.origin, point, label.transform, viewer))
                keptAngle = angle;
            if (angle > allowed || angle >= bestAngle) continue;
            if (!InView(aim.origin, point, label.transform, viewer)) continue;
            best = label;
            bestAngle = angle;
        }

        float now = Time.unscaledTime;
        if (keptAngle >= 0f)
        {
            // Still looked at: kept unless another one is clearly nearer the aim.
            lostAt = -1f;
            if (best != null && best != current && bestAngle < keptAngle - SwitchMargin) { current = best; currentAngle = bestAngle; }
            else currentAngle = keptAngle;
            return;
        }
        if (best != null) { current = best; currentAngle = bestAngle; lostAt = -1f; return; }
        if (current == null) return;
        if (lostAt < 0f) lostAt = now;
        if (now - lostAt > GraceSeconds || !current.CanBeLooked) { current = null; lostAt = -1f; }
    }

    /// <summary>
    /// Smallest angle (degrees) between the aim ray and the NPC's body (feet to head, a few samples), or −1
    /// when it is behind or hugging the lens. <paramref name="allowed"/>: the cone at that distance.
    /// </summary>
    static float AimAngle(Ray aim, NPCNameDisplay label, out float allowed, out Vector3 point)
    {
        allowed = ConeAngle;
        point = label.transform.position;
        Vector3 bottom = label.transform.position + Vector3.up * BodyBottom;
        Vector3 top = label.HeadPoint;
        if (top.y < bottom.y) top = bottom;
        float best = float.MaxValue;
        const int Samples = 5;
        for (int s = 0; s < Samples; s++)
        {
            Vector3 p = Vector3.Lerp(bottom, top, s / (float)(Samples - 1));
            Vector3 to = p - aim.origin;
            float depth = Vector3.Dot(to, aim.direction);
            if (depth < LensClearance) continue;
            float a = Vector3.Angle(aim.direction, to);
            if (a < best)
            {
                best = a;
                point = p;
                allowed = Mathf.Max(ConeAngle, Mathf.Atan2(CloseRadius, to.magnitude) * Mathf.Rad2Deg);
            }
        }
        return best < float.MaxValue ? best : -1f;
    }

    /// <summary>Nothing solid between the eye and <paramref name="point"/> but the NPC itself or the viewer.</summary>
    static bool InView(Vector3 eye, Vector3 point, Transform npc, Transform viewer)
    {
        Vector3 to = point - eye;
        float len = to.magnitude;
        if (len < 0.2f) return true;
        int n = Physics.RaycastNonAlloc(eye, to / len, Hits, len - 0.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Transform t = Hits[i].transform;
            if (t == null || t.IsChildOf(npc)) continue;
            if (viewer != null && t.IsChildOf(viewer)) continue;
            return false;
        }
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        current = null;
        lostAt = -1f;
        frame = -1;
        cachedCam = null;
        cachedFollow = null;
    }
}

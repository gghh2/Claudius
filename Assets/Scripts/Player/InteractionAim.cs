using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// First-person interaction targeting. In first person, of every interactable
/// within its own range, only the one under the reticle (screen centre) is the
/// target: it alone shows a prompt (on screen, under the reticle) and answers E.
/// In third person nothing changes: each system keeps its proximity rule and its
/// own prompt.
///
/// Interactables offer themselves each frame they are usable (<see cref="Offer"/>)
/// with the prompt line to show, or null when they show their own prompt (hunting
/// actions with a progress text). The target is picked among this frame's and last
/// frame's offers, so the Update order of the offering scripts does not matter.
/// </summary>
public static class InteractionAim
{
    /// <summary>Reach from the eye (metres).</summary>
    public const float Range = 4f;
    /// <summary>How far off the centre ray an object still counts as aimed (metres).</summary>
    const float Tolerance = 0.3f;

    class Candidate
    {
        public Component owner;
        public string label;
        public int frame;
        public Collider collider;
        public Renderer renderer;
    }

    static readonly Dictionary<Component, Candidate> candidates = new Dictionary<Component, Candidate>();
    static readonly List<Component> stale = new List<Component>();
    static Candidate focus;
    static int focusFrame = -1;
    static Camera followCam;
    static CameraFollow follow;

    /// <summary>The game camera is in first person.</summary>
    public static bool FirstPerson
    {
        get
        {
            Camera cam = Camera.main;
            if (cam == null) return false;
            if (cam != followCam)
            {
                followCam = cam;
                follow = cam.GetComponent<CameraFollow>();
            }
            return follow != null && follow.IsFirstPerson;
        }
    }

    /// <summary>
    /// Offers an interactable for this frame. <paramref name="label"/>: the prompt shown
    /// under the reticle when it is the target (« Parler à Hector (E) »); null when the
    /// owner shows its own prompt.
    /// </summary>
    public static void Offer(Component owner, string label)
    {
        if (owner == null || !FirstPerson) return; // third person: proximity rules only
        Candidate c;
        if (!candidates.TryGetValue(owner, out c))
        {
            c = new Candidate { owner = owner };
            c.collider = SolidCollider(owner.transform);
            if (c.collider == null) c.renderer = owner.GetComponentInChildren<Renderer>();
            candidates[owner] = c;
        }
        c.label = label;
        c.frame = Time.frameCount;
    }

    /// <summary>The aimed interactable this frame (first person only), or null.</summary>
    public static Component Target
    {
        get
        {
            Refresh();
            return focus != null ? focus.owner : null;
        }
    }

    /// <summary>Prompt line of the target, or null (no target, or it shows its own prompt).</summary>
    public static string TargetLabel
    {
        get
        {
            Refresh();
            return focus != null ? focus.label : null;
        }
    }

    /// <summary>Something is aimed (first person): proximity-only actions (drinking) give way.</summary>
    public static bool HasTarget => Target != null;

    /// <summary>Third person: how far off the view an interaction still counts as looked at (degrees, flat).</summary>
    public const float FacingAngle = 70f;

    /// <summary>
    /// Third person: is <paramref name="point"/> roughly in front of where the player looks
    /// (camera heading, flat, within <see cref="FacingAngle"/>; right at the feet always counts)?
    /// Proximity interactions (water, fire, carcass, dig site, seat) show their prompt and take E
    /// only then. First person: always true, the reticle decides (<see cref="IsTarget"/>, <see cref="TryAimWater"/>).
    /// </summary>
    public static bool IsFacing(Vector3 point)
    {
        if (FirstPerson) return true;
        Camera cam = Camera.main;
        if (cam == null) return true;
        Vector3 from = PlayerPosition(cam);
        Vector3 to = point - from;
        to.y = 0f;
        if (to.sqrMagnitude < 0.36f) return true;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) return true; // looking straight down
        return Vector3.Angle(fwd, to) <= FacingAngle;
    }

    /// <summary>
    /// First person: the water surface under the reticle within <see cref="Range"/>, where the view
    /// ray meets the water before the ground. <paramref name="minDepth"/>: shallower than this is
    /// a puddle, not drinkable.
    /// </summary>
    public static bool TryAimWater(LayerMask groundLayers, Transform ignoreRoot, float minDepth, out Vector3 point)
    {
        point = Vector3.zero;
        Camera cam = Camera.main;
        if (cam == null || !WaterLevel.IsAvailable) return false;
        Vector3 eye = cam.transform.position;
        Vector3 fwd = cam.transform.forward;
        if (fwd.y > -0.02f) return false; // the surface is only seen looking down
        float water = WaterLevel.Height;
        // Distance along the ray to the water plane; beyond reach, nothing.
        float t = (water - eye.y) / fwd.y;
        if (t < 0f || t > Range) return false;
        Vector3 surface = eye + fwd * t;
        if (WaterLevel.DepthAt(surface, groundLayers, ignoreRoot) <= minDepth) return false;
        // Something solid in front of the water (a bank, a rock, a hut): not the water.
        RaycastHit hit;
        if (Physics.Raycast(eye, fwd, out hit, t, groundLayers, QueryTriggerInteraction.Ignore)
            && (ignoreRoot == null || !hit.transform.IsChildOf(ignoreRoot)))
            return false;
        point = surface;
        return true;
    }

    static Vector3 PlayerPosition(Camera cam)
    {
        if (player == null) player = Object.FindFirstObjectByType<PlayerControllerCC>();
        return player != null ? player.transform.position : cam.transform.position;
    }

    static PlayerControllerCC player;

    /// <summary>
    /// May <paramref name="owner"/> take E? Always in third person; in first person only
    /// when aimed. Components on the same object share the aim (an NPC that is also a
    /// delivery target).
    /// </summary>
    public static bool IsTarget(Component owner)
    {
        if (!FirstPerson) return true;
        Component t = Target;
        return t != null && owner != null && t.gameObject == owner.gameObject;
    }

    static void Refresh()
    {
        if (focusFrame == Time.frameCount) return;
        focusFrame = Time.frameCount;
        focus = null;
        Camera cam = Camera.main;
        if (cam == null || !FirstPerson) return;

        int minFrame = Time.frameCount - 1;
        float best = float.MaxValue;
        stale.Clear();
        foreach (KeyValuePair<Component, Candidate> kv in candidates)
        {
            Candidate c = kv.Value;
            if (c.owner == null || c.frame < minFrame) { stale.Add(kv.Key); continue; }
            Behaviour b = c.owner as Behaviour;
            if (b != null ? !b.isActiveAndEnabled : !c.owner.gameObject.activeInHierarchy) continue;
            float score;
            if (Score(cam, c, out score) && score < best)
            {
                best = score;
                focus = c;
            }
        }
        for (int i = 0; i < stale.Count; i++) candidates.Remove(stale[i]);
    }

    // Distance of the object (its solid collider, else its renderer) to the centre ray,
    // within reach and in view (nothing solid in between). Lower is better.
    static bool Score(Camera cam, Candidate c, out float score)
    {
        score = 0f;
        Transform t = c.owner.transform;
        Bounds bounds = c.collider != null && c.collider.enabled ? c.collider.bounds
                      : c.renderer != null ? c.renderer.bounds
                      : new Bounds(t.position + Vector3.up * 0.5f, Vector3.one * 0.6f);

        Vector3 eye = cam.transform.position;
        Vector3 fwd = cam.transform.forward;
        float off, dist;
        float hitDist;
        if (bounds.IntersectRay(new Ray(eye, fwd), out hitDist))
        {
            off = 0f;
            dist = hitDist;
        }
        else
        {
            float along = Vector3.Dot(bounds.center - eye, fwd);
            if (along <= 0f) return false;
            Vector3 nearest = bounds.ClosestPoint(eye + fwd * along);
            float nearestAlong = Vector3.Dot(nearest - eye, fwd);
            if (nearestAlong <= 0f) return false;
            off = Vector3.Distance(nearest, eye + fwd * nearestAlong);
            dist = Vector3.Distance(eye, nearest);
        }
        if (dist > Range || off > Tolerance) return false;

        // Not through a wall: the first solid thing toward the object must be the object itself.
        Vector3 aimPoint = off <= 0f ? eye + fwd * dist : bounds.ClosestPoint(eye + fwd * dist);
        Vector3 to = aimPoint - eye;
        float len = to.magnitude;
        RaycastHit hit;
        if (len > 0.1f && Physics.Raycast(eye, to / len, out hit, len - 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(t) && hit.transform.GetComponentInParent<PlayerControllerCC>() == null)
            return false;

        score = off + dist * 0.05f; // centred first, then the nearer
        return true;
    }

    static Collider SolidCollider(Transform root)
    {
        Collider[] all = root.GetComponentsInChildren<Collider>();
        for (int i = 0; i < all.Length; i++)
            if (!all[i].isTrigger) return all[i];
        return null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        candidates.Clear();
        focus = null;
        focusFrame = -1;
        followCam = null;
        follow = null;
        player = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CreatePromptDriver()
    {
        var go = new GameObject("InteractionAimPrompt");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<InteractionAimPrompt>();
    }
}

/// <summary>Shows the first-person target's prompt line (<see cref="InteractionAim.TargetLabel"/>).</summary>
public class InteractionAimPrompt : MonoBehaviour
{
    string shown;

    void LateUpdate()
    {
        string label = InteractionAim.TargetLabel;
        if (label == shown) return;
        shown = label;
        if (label == null) InteractionPrompt.HideIfCaller(transform);
        else InteractionPrompt.Show(label, transform);
    }
}

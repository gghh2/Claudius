using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Interaction targeting, in first AND third person (BUG-20261217-222842: « the interactions offered must match
/// where my reticle points, FPS or TPS »). Of every interactable within its own range, only the one under the
/// aim point (<see cref="AimRay"/>: the screen centre in first person, the dot just above the character in third
/// person) is the target: it alone shows its prompt and answers E. Each system keeps its own range rule; the
/// reticle picks among them, so a seat looked at is no longer beaten by the fire next to it.
///
/// Interactables offer themselves each frame they are usable (<see cref="Offer"/>)
/// with the prompt line to show under the reticle in first person, or null when they show their own prompt
/// (hunting actions with a progress text, the NPC name label). The target is picked among this frame's and last
/// frame's offers, so the Update order of the offering scripts does not matter: the first one the aim ray
/// meets, else the nearest to the ray within a small tolerance (a thin cone in third person), within reach of
/// the player (<see cref="Range"/> from the eye in first person, <see cref="ThirdPersonReach"/> from the body in
/// third person, the camera being behind).
/// The offers and the target live on the player the camera follows (<see cref="PlayerAimTarget"/>, rules
/// « prêt pour le multi »); this static class is the access point.
/// Actions with no target (H to pass the time, O to observe, the water, the rain) keep their own rules; the
/// water and the rain give way to a target (<see cref="HasTarget"/>).
/// </summary>
/// <summary>
/// An interactable with no collider or renderer of its own that stands for something it does not own (a gather
/// node on a terrain tree's trunk, on a rock): its shape is what the first-person reticle is tested against,
/// and whatever the occlusion ray meets inside that shape (the tree's or the rock's own collider) does not hide it
/// (BUG-20261215-215003).
/// </summary>
public interface IAimShape
{
    bool TryGetAimShape(out Bounds shape);
}

public static class InteractionAim
{
    /// <summary>Reach from the eye (metres).</summary>
    public const float Range = 4f;
    /// <summary>How far off the centre ray an object still counts as aimed (metres).</summary>
    const float Tolerance = 0.3f;
    /// <summary>Third person: reach from the player's body to the aimed point (m).</summary>
    public const float ThirdPersonReach = 3.2f;
    /// <summary>Third person: the tolerance grows with the camera distance, a thin cone (degrees).</summary>
    const float ThirdPersonCone = 4f;
    /// <summary>Height of the body point the third-person reach is measured from (m above the feet).</summary>
    const float BodyHeight = 1f;

    internal class Candidate
    {
        public Component owner;
        public string label;
        public int frame;
        public Collider collider;
        public Renderer renderer;
    }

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
        if (owner == null) return;
        PlayerAimTarget local = Local;
        if (local != null) local.Offer(owner, label);
    }

    /// <summary>A candidate for <paramref name="owner"/> (its solid collider, else its renderer).</summary>
    internal static Candidate NewCandidate(Component owner)
    {
        var c = new Candidate { owner = owner };
        c.collider = SolidCollider(owner.transform);
        if (c.collider == null) c.renderer = owner.GetComponentInChildren<Renderer>();
        return c;
    }

    /// <summary>
    /// Would <paramref name="owner"/> be aimed if it were offered (under the aim point, within reach, in view)?
    /// For the probes that pick one thing among several kinds (<see cref="HuntInteraction"/>): the fire is
    /// only proposed when it is the thing looked at.
    /// </summary>
    public static bool CouldTarget(Component owner)
    {
        if (owner == null) return false;
        Camera cam = Camera.main;
        if (cam == null) return true;
        return Score(cam, NewCandidate(owner), out _);
    }

    /// <summary>The aimed interactable this frame, or null.</summary>
    public static Component Target
    {
        get
        {
            PlayerAimTarget local = Local;
            return local != null ? local.Target : null;
        }
    }

    /// <summary>The offers and target of the player this screen's camera follows (added to it on first use).</summary>
    static PlayerAimTarget Local
    {
        get
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            if (local != null && localCam == cam) return local;
            CameraFollow f = cam.GetComponent<CameraFollow>();
            Transform t = f != null ? f.target : null;
            if (t == null) return null;
            PlayerControllerCC pc = t.GetComponentInParent<PlayerControllerCC>();
            GameObject go = pc != null ? pc.gameObject : t.gameObject;
            local = go.GetComponent<PlayerAimTarget>();
            if (local == null) local = go.AddComponent<PlayerAimTarget>();
            localCam = cam;
            return local;
        }
    }

    static PlayerAimTarget local;
    static Camera localCam;

    /// <summary>Prompt line of the target, or null (no target, or it shows its own prompt).</summary>
    public static string TargetLabel
    {
        get
        {
            PlayerAimTarget l = Local;
            return l != null ? l.TargetLabel : null;
        }
    }

    /// <summary>Something is aimed: proximity-only actions (drinking, the rain) give way.</summary>
    public static bool HasTarget => Target != null;

    // ===== Aim point (single source: the centre dot, the weapon reticle and every aim test) =====

    /// <summary>
    /// Third person: height of the aim point on screen (viewport). Above the centre, over the
    /// character's head where the view goes, not on its back (BUG-20261215-230442, user feedback).
    /// </summary>
    public const float ThirdPersonAimViewportY = 0.58f;

    /// <summary>Where the player aims on screen (viewport): the centre in first person, above it in third person.</summary>
    public static Vector2 AimViewport => FirstPerson ? new Vector2(0.5f, 0.5f) : new Vector2(0.5f, ThirdPersonAimViewportY);

    /// <summary>The aim ray of <paramref name="cam"/> through <see cref="AimViewport"/> (origin on the near plane).</summary>
    public static Ray AimRay(Camera cam)
    {
        Vector2 v = AimViewport;
        return cam.ViewportPointToRay(new Vector3(v.x, v.y, 0f));
    }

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
        Vector3 fwd = AimRay(cam).direction;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) return true; // looking straight down
        return Vector3.Angle(fwd, to) <= FacingAngle;
    }

    /// <summary>Small things on the ground (gather nodes): how far off the view centre they still count as aimed (degrees).</summary>
    public const float GroundAimAngle = 9f;
    /// <summary>... or how far off the centre ray (metres), whichever is wider: close up, a node is wider than the angle.</summary>
    const float GroundAimRadius = 0.45f;

    /// <summary>
    /// How far <paramref name="point"/> is from the view centre (degrees), or −1 when it is not aimed:
    /// beyond <see cref="GroundAimAngle"/> (or <see cref="GroundAimRadius"/> off the centre ray). For small
    /// things on the ground (BUG-20261215-204959): standing on a pile of branches while looking at the
    /// horizon is not looking at it, in third person (camera behind) as in first person.
    /// </summary>
    public static float AimAngle(Vector3 point)
    {
        Camera cam = Camera.main;
        if (cam == null) return 0f;
        Ray aim = AimRay(cam);
        Vector3 to = point - aim.origin;
        float dist = to.magnitude;
        if (dist < 0.05f) return 0f;
        float angle = Vector3.Angle(aim.direction, to);
        float allowed = Mathf.Max(GroundAimAngle, Mathf.Atan2(GroundAimRadius, dist) * Mathf.Rad2Deg);
        return angle <= allowed ? angle : -1f;
    }

    /// <summary>Is <paramref name="point"/> aimed by the view (<see cref="AimAngle"/>)?</summary>
    public static bool IsAimedAt(Vector3 point) => AimAngle(point) >= 0f;

    /// <summary>
    /// Is <paramref name="owner"/> aimed by the view: its renderers' bounds crossed by the view centre ray,
    /// or their point nearest that ray within <see cref="AimAngle"/>? Without a renderer, its position.
    /// For things lying on the ground (an arrow or a spear stuck in, a carcass, a quest object).
    /// </summary>
    public static bool IsAimedAt(Component owner)
    {
        if (owner == null) return false;
        Camera cam = Camera.main;
        if (cam == null) return true;
        Renderer[] rs = owner.GetComponentsInChildren<Renderer>();
        bool any = false;
        Bounds b = default(Bounds);
        foreach (Renderer r in rs)
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any) return IsAimedAt(owner.transform.position);
        Ray aim = AimRay(cam);
        Vector3 eye = aim.origin, fwd = aim.direction;
        if (b.IntersectRay(new Ray(eye, fwd))) return true;
        float along = Mathf.Max(0f, Vector3.Dot(b.center - eye, fwd));
        return IsAimedAt(b.ClosestPoint(eye + fwd * along));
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
        Ray aim = AimRay(cam);
        Vector3 eye = aim.origin;
        Vector3 fwd = aim.direction;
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
        PlayerAimTarget l = Local;
        return l != null ? l.transform.position : cam.transform.position;
    }

    /// <summary>
    /// May <paramref name="owner"/> take E? Only when it is the aimed target, in both views.
    /// Components on the same object share the aim (an NPC that is also a delivery target).
    /// </summary>
    public static bool IsTarget(Component owner)
    {
        Component t = Target;
        return t != null && owner != null && t.gameObject == owner.gameObject;
    }

    // Distance of the object (its solid collider, else its renderer) to the aim ray,
    // within reach and in view (nothing solid in between). Lower is better.
    internal static bool Score(Camera cam, Candidate c, out float score)
    {
        score = 0f;
        Transform t = c.owner.transform;
        IAimShape shaped = c.owner as IAimShape;
        Bounds shape = default(Bounds);
        bool hasShape = shaped != null && shaped.TryGetAimShape(out shape);
        Bounds bounds = hasShape ? shape
                      : c.collider != null && c.collider.enabled ? c.collider.bounds
                      : c.renderer != null ? c.renderer.bounds
                      : new Bounds(t.position + Vector3.up * 0.5f, Vector3.one * 0.6f);

        Ray aim = AimRay(cam);
        Vector3 eye = aim.origin;
        Vector3 fwd = aim.direction;
        bool firstPerson = FirstPerson;
        float off, dist;
        float hitDist;
        float tolerance = Tolerance;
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
            // Third person: the camera is several metres behind, the tolerance is a thin cone.
            if (!firstPerson) tolerance = Mathf.Max(Tolerance, nearestAlong * Mathf.Tan(ThirdPersonCone * Mathf.Deg2Rad));
        }
        if (off > tolerance) return false;
        if (firstPerson && dist > Range) return false;

        // Not through a wall: the first solid thing toward the object must be the object itself. A shaped
        // target (a trunk, a rock) is hidden by nothing met inside its shape: that is the thing's own collider
        // (a terrain tree's capsule is the terrain's, and wider than the trunk's aim shape).
        Vector3 aimPoint = off <= 0f ? eye + fwd * dist : bounds.ClosestPoint(eye + fwd * dist);
        // Third person: the reach is the player's, not the camera's.
        if (!firstPerson && Vector3.Distance(PlayerPosition(cam) + Vector3.up * BodyHeight, aimPoint) > ThirdPersonReach) return false;
        Vector3 to = aimPoint - eye;
        float len = to.magnitude;
        RaycastHit hit;
        if (len > 0.1f && Physics.Raycast(eye, to / len, out hit, len - 0.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(t) && hit.transform.GetComponentInParent<PlayerControllerCC>() == null
            && !(hasShape && Grown(shape, ShapeOcclusionMargin).Contains(hit.point)))
            return false;

        score = off + dist * 0.05f; // centred first, then the nearer
        return true;
    }

    /// <summary>How far around an <see cref="IAimShape"/> a hit still counts as the thing itself (metres).</summary>
    const float ShapeOcclusionMargin = 0.8f;

    static Bounds Grown(Bounds b, float margin)
    {
        b.Expand(2f * margin);
        return b;
    }

    internal static Collider SolidCollider(Transform root)
    {
        Collider[] all = root.GetComponentsInChildren<Collider>();
        for (int i = 0; i < all.Length; i++)
            if (!all[i].isTrigger) return all[i];
        return null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        followCam = null;
        follow = null;
        local = null;
        localCam = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CreatePromptDriver()
    {
        var go = new GameObject("InteractionAimPrompt");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<InteractionAimPrompt>();
    }
}

/// <summary>
/// The offers and the aimed target of one player (<see cref="InteractionAim"/>), on the player's GameObject
/// (rules « prêt pour le multi »: no player state in a global singleton). Added on first use.
/// </summary>
public class PlayerAimTarget : MonoBehaviour
{
    readonly Dictionary<Component, InteractionAim.Candidate> candidates = new Dictionary<Component, InteractionAim.Candidate>();
    readonly List<Component> stale = new List<Component>();
    InteractionAim.Candidate focus;
    int focusFrame = -1;

    public void Offer(Component owner, string label)
    {
        if (owner == null) return;
        if (!candidates.TryGetValue(owner, out InteractionAim.Candidate c))
        {
            c = InteractionAim.NewCandidate(owner);
            candidates[owner] = c;
        }
        c.label = label;
        c.frame = Time.frameCount;
    }

    public Component Target
    {
        get { Refresh(); return focus != null ? focus.owner : null; }
    }

    public string TargetLabel
    {
        get { Refresh(); return focus != null ? focus.label : null; }
    }

    void Refresh()
    {
        if (focusFrame == Time.frameCount) return;
        focusFrame = Time.frameCount;
        focus = null;
        Camera cam = Camera.main;
        if (cam == null) return;

        int minFrame = Time.frameCount - 1;
        float best = float.MaxValue;
        stale.Clear();
        foreach (KeyValuePair<Component, InteractionAim.Candidate> kv in candidates)
        {
            InteractionAim.Candidate c = kv.Value;
            if (c.owner == null || c.frame < minFrame) { stale.Add(kv.Key); continue; }
            Behaviour b = c.owner as Behaviour;
            if (b != null ? !b.isActiveAndEnabled : !c.owner.gameObject.activeInHierarchy) continue;
            if (InteractionAim.Score(cam, c, out float score) && score < best)
            {
                best = score;
                focus = c;
            }
        }
        for (int i = 0; i < stale.Count; i++) candidates.Remove(stale[i]);
    }
}

/// <summary>Shows the first-person target's prompt line (<see cref="InteractionAim.TargetLabel"/>) under the reticle.</summary>
public class InteractionAimPrompt : MonoBehaviour
{
    string shown;

    void LateUpdate()
    {
        // Third person: each target shows its own prompt over itself (the NPC name label, the seat, the fire).
        string label = InteractionAim.FirstPerson ? InteractionAim.TargetLabel : null;
        if (label == shown) return;
        shown = label;
        if (label == null) InteractionPrompt.HideIfCaller(transform);
        else InteractionPrompt.Show(label, transform);
    }
}

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Leaves footprints where the creature's feet touch down.
///
/// Listens to <see cref="CharacterFootsteps.Stepped"/> (footfalls already
/// detected from the animated foot bones) — no foot detection of its own.
/// On each footfall: distance check to the camera, one ground raycast, then a
/// print (quad or URP decal, see <see cref="FootprintRenderMode"/>) from the
/// shared <see cref="FootprintPool"/>.
///
/// - Terrain only (no prints on buildings, rocks, props) and above the water
///   level (no prints under the lake).
/// - Left / right: the texture is a LEFT foot, mirrored for the right one
///   (side read from the foot bone's position relative to the body).
/// - Size follows the body scale; toes point along the creature's heading.
/// - Long-lived (~5 min) so a trail can be followed; bounded by
///   <see cref="maxTrackPrints"/> per creature, plus the pool's global cap and
///   distance culling (<see cref="FootprintPool"/>).
/// - Field names changed (maxPrints / lifetime / fadeDuration -> track*) on
///   purpose: the old short prefab values (90 s) are no longer read.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterFootsteps))]
public class CreatureFootprints : MonoBehaviour
{
    [Header("Look")]
    [Tooltip("Quad (default): works on any terrain shader. Decal: hugs the relief, but URP terrain decals " +
             "only show on the first 4 terrain layers (needs the Decal renderer feature)")]
    public FootprintRenderMode renderMode = FootprintRenderMode.Quad;
    [Tooltip("Quad mode: transparent URP Lit material whose texture is a LEFT footprint, toes up")]
    public Material quadMaterial;
    [Tooltip("Decal mode: URP 'Shader Graphs/Decal' material, same texture")]
    public Material decalMaterial;
    [Tooltip("Footprint width x length (m) at body scale 1")]
    public Vector2 printSize = new Vector2(0.3f, 0.4f);
    [Tooltip("Decal mode: projection box depth (m) at body scale 1. Small = the print doesn't climb on nearby rocks / legs")]
    [Min(0.05f)] public float projectionDepth = 0.4f;
    [Tooltip("Random size variation (fraction)")]
    [Range(0f, 0.3f)] public float sizeJitter = 0.06f;
    [Tooltip("Random yaw variation (degrees)")]
    [Range(0f, 30f)] public float yawJitter = 8f;

    [Header("Trackway")]
    [Tooltip("Fraction of the foot's sideways offset from the body midline kept by the print. 1 = right under the foot. " +
             "Theropods ~0.35: real trackways are narrow (prints near the midline) while the rigs walk with splayed feet")]
    [Range(0f, 1f)] public float trackwayGauge = 1f;

    [Header("Front Feet (quadrupeds)")]
    [Tooltip("Front-foot (manus) bones: their prints use the manus material and size (sauropod crescent). Empty = all feet alike")]
    public Transform[] manusFeet;
    [Tooltip("Quad mode material of the manus print (empty = same print as the hind feet)")]
    public Material manusQuadMaterial;
    [Tooltip("Decal mode material of the manus print")]
    public Material manusDecalMaterial;
    [Tooltip("Manus print width x length (m) at body scale 1")]
    public Vector2 manusPrintSize = new Vector2(0.7f, 0.7f);

    [Header("Lifetime (tracking)")]
    [Tooltip("Max footprints alive for this creature (oldest removed first)")]
    [Range(2, 400)] public int maxTrackPrints = 160;
    [Tooltip("Total life of a footprint (s). ~5 min: long enough to follow the trail")]
    [Min(1f)] public float trackLifetime = 300f;
    [Tooltip("Fade-out duration at the end of the life (s); before that the print only pales slowly")]
    [Min(0f)] public float trackFadeDuration = 120f;

    [Header("Where")]
    [Tooltip("No footprints when the creature is farther than this from the camera (m)")]
    [Min(1f)] public float maxDistanceFromCamera = 120f;
    [Tooltip("World height of the water surface: no footprints on ground below it")]
    public float waterLevel = 1.5f;
    [Tooltip("Extra margin above the water (m): the shore stays clean")]
    [Min(0f)] public float waterMargin = 0.05f;
    [Tooltip("Only on Terrain colliders (no prints on buildings, rocks, props)")]
    public bool terrainOnly = true;
    [Tooltip("No footprint on ground steeper than this (degrees)")]
    [Range(0f, 90f)] public float maxSlope = 45f;
    public LayerMask groundLayers = -1;

    [Header("Ground Probe (scale 1)")]
    [Tooltip("Ray start above the foot (m)")]
    [Min(0.1f)] public float rayStartHeight = 1f;
    [Tooltip("Ray length (m)")]
    [Min(0.1f)] public float rayLength = 2.5f;
    [Tooltip("Half distance between left and right feet (m), used for steps without a known foot (off-screen fallback)")]
    [Min(0f)] public float fallbackHalfGauge = 0.2f;

    const int RaycastBufferSize = 8;
    static readonly RaycastHit[] raycastBuffer = new RaycastHit[RaycastBufferSize];

    readonly Queue<FootprintPool.Handle> prints = new Queue<FootprintPool.Handle>();
    FootprintPool activePool;
    CharacterFootsteps footsteps;
    bool nextFallbackIsLeft;
    bool speciesKnown;
    CreatureSpeciesId species;
    bool predator;

    void Awake()
    {
        footsteps = GetComponent<CharacterFootsteps>();
    }

    void OnEnable()
    {
        if (footsteps == null) footsteps = GetComponent<CharacterFootsteps>();
        if (footsteps != null) footsteps.Stepped += OnStepped;
    }

    void OnDisable()
    {
        if (footsteps != null) footsteps.Stepped -= OnStepped;
    }

    void OnDestroy()
    {
        // Prints left behind keep fading on their own (the pool owns them).
        prints.Clear();
    }

    void OnStepped(Transform foot, Vector3 at)
    {
        bool manus = IsManus(foot);
        if (MaterialFor(manus) == null) return;
        if (!IsNearCamera()) return;

        float scale = CreatureRig.BodyScale(transform);
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) return;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        bool isLeft;
        if (foot != null)
        {
            float side = Vector3.Dot(foot.position - transform.position, right);
            isLeft = side < 0f;
            at -= right * side * (1f - trackwayGauge);
        }
        else
        {
            isLeft = nextFallbackIsLeft;
            nextFallbackIsLeft = !nextFallbackIsLeft;
            at += right * (isLeft ? -fallbackHalfGauge : fallbackHalfGauge) * scale;
        }

        if (!FindGround(at, scale, out RaycastHit ground)) return;
        if (ground.point.y < waterLevel + waterMargin) return;
        if (Vector3.Angle(ground.normal, Vector3.up) > maxSlope) return;

        Place(ground, forward, isLeft, scale, manus);
    }

    void Place(RaycastHit ground, Vector3 forward, bool isLeft, float scale, bool manus)
    {
        Vector3 toes = Vector3.ProjectOnPlane(forward, ground.normal);
        if (toes.sqrMagnitude < 1e-4f) return;
        Quaternion rotation = Quaternion.LookRotation(-ground.normal, toes.normalized)
                            * Quaternion.Euler(0f, 0f, Random.Range(-yawJitter, yawJitter));

        float sizeFactor = scale * (1f + Random.Range(-sizeJitter, sizeJitter));
        FootprintPool pool = FootprintPool.Get(renderMode);
        if (pool != activePool)
        {
            // Render mode switched at runtime: the old prints belong to the other pool.
            prints.Clear();
            activePool = pool;
        }

        while (prints.Count >= maxTrackPrints)
            pool.Release(prints.Dequeue());

        IdentifySpecies();
        prints.Enqueue(pool.Spawn(MaterialFor(manus), ground.point, rotation, (manus ? manusPrintSize : printSize) * sizeFactor,
                                  projectionDepth * scale, mirror: !isLeft, trackLifetime, trackFadeDuration, species, predator));

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log($"[Creature] {name}: footprint {(isLeft ? "L" : "R")} at {ground.point} (pool {pool.ActiveCount}/{FootprintPool.GlobalCap})");
    }

    /// <summary>Species and diet of the track maker, read once (stealth highlight colour, tracking label).</summary>
    void IdentifySpecies()
    {
        if (speciesKnown) return;
        CreatureBrain brain = GetComponent<CreatureBrain>();
        if (brain == null) return;
        species = FaunaNotebook.SpeciesOf(brain);
        if (species == CreatureSpeciesId.Unknown) return;
        predator = FaunaSpeciesRegistry.IsPredator(species);
        speciesKnown = true;
    }

    Material CurrentMaterial => renderMode == FootprintRenderMode.Decal ? decalMaterial : quadMaterial;

    Material ManusMaterial => renderMode == FootprintRenderMode.Decal ? manusDecalMaterial : manusQuadMaterial;

    /// <summary>A front foot with its own manus print (false if no manus material is set).</summary>
    bool IsManus(Transform foot)
    {
        if (foot == null || manusFeet == null || ManusMaterial == null) return false;
        foreach (Transform f in manusFeet) if (f == foot) return true;
        return false;
    }

    Material MaterialFor(bool manus) => manus ? ManusMaterial : CurrentMaterial;

    bool IsNearCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return false;
        return (cam.transform.position - transform.position).sqrMagnitude <= maxDistanceFromCamera * maxDistanceFromCamera;
    }

    /// <summary>Closest ground hit under <paramref name="at"/>, ignoring the creature's own colliders.</summary>
    bool FindGround(Vector3 at, float scale, out RaycastHit ground)
    {
        Vector3 origin = new Vector3(at.x, at.y + rayStartHeight * scale, at.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, raycastBuffer, rayLength * scale,
                                            groundLayers, QueryTriggerInteraction.Ignore);
        ground = default(RaycastHit);
        float closest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = raycastBuffer[i];
            if (hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.distance < closest)
            {
                closest = hit.distance;
                ground = hit;
            }
        }
        if (closest == float.MaxValue) return false;
        // Closest surface must be the terrain: a print never goes on a roof or a rock.
        return !terrainOnly || ground.collider is TerrainCollider;
    }
}

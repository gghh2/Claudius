using UnityEngine;

/// <summary>
/// Evitement d'obstacles par « antennes » (sans NavMesh) : un SphereCast dans
/// la direction voulue, puis des directions de plus en plus ecartees, en
/// essayant d'abord le cote choisi la fois precedente (evite d'hesiter
/// gauche/droite devant un obstacle).
///
/// Partage par <see cref="CreatureLocomotion"/> et <see cref="NPCThreatResponse"/>.
/// Une instance par utilisateur (tampon de resultats + cote prefere) : aucune
/// allocation par appel.
/// </summary>
public class ObstacleFeelers
{
    readonly Transform self;
    readonly RaycastHit[] hits = new RaycastHit[16];
    int preferredSide = 1;

    /// <summary>Couches qui bloquent le passage.</summary>
    public LayerMask ObstacleMask { get; set; }
    /// <summary>Une surface dont la normale a un Y superieur est une pente praticable.</summary>
    public float WalkableNormalY { get; set; } = 0.6f;
    /// <summary>Objet a ne pas considerer comme un obstacle (ex. la proie poursuivie).</summary>
    public Transform Ignored { get; set; }
    /// <summary>
    /// Ignore the terrain trees (tree colliders of a TerrainCollider): a large
    /// body (sauropod) would otherwise be boxed in by a dense forest. Terrain
    /// slopes still block. Default off (NPCs, small creatures).
    /// </summary>
    public bool IgnoreTerrainTrees { get; set; }
    /// <summary>
    /// A character (CharacterController : the players) standing still is an obstacle, like a post: an NPC
    /// steps around it or waits, instead of walking into it. A moving one stays see-through (it will move on).
    /// Default off (creatures, threat response).
    /// </summary>
    public bool StillCharactersBlock { get; set; }
    /// <summary>True when the last <see cref="FindClearDirection"/> / <see cref="IsDirectionClear"/> was blocked by a still character.</summary>
    public bool BlockedByStillCharacter { get; private set; }
    const float StillSpeed = 0.3f;   // m/s, horizontal

    public ObstacleFeelers(Transform self, LayerMask obstacleMask)
    {
        this.self = self;
        ObstacleMask = obstacleMask;
    }

    /// <summary>
    /// Direction libre la plus proche de <paramref name="desired"/> (horizontale,
    /// normalisee), ou Vector3.zero si tout est bouche.
    /// </summary>
    public Vector3 FindClearDirection(Vector3 origin, float radius, Vector3 desired, float distance,
        float angleStep, int steps)
    {
        BlockedByStillCharacter = false;
        if (IsDirectionClear(origin, radius, desired, distance)) return desired;
        bool byCharacter = BlockedByStillCharacter;

        for (int i = 1; i <= steps; i++)
        {
            for (int s = 0; s < 2; s++)
            {
                int side = s == 0 ? preferredSide : -preferredSide;
                Vector3 candidate = Quaternion.AngleAxis(side * i * angleStep, Vector3.up) * desired;
                if (!IsDirectionClear(origin, radius, candidate, distance)) continue;
                preferredSide = side;
                BlockedByStillCharacter = false;
                return candidate;
            }
        }
        BlockedByStillCharacter = byCharacter;
        return Vector3.zero;
    }

    public bool IsDirectionClear(Vector3 origin, float radius, Vector3 direction, float distance)
    {
        int count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, distance,
            ObstacleMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            // distance 0 = collider qui chevauche deja le depart : l'ignorer,
            // sinon un corps pose contre un rocher serait bloque a vie.
            if (hit.distance <= 0f) continue;
            Transform t = hit.collider.transform;
            if (t.IsChildOf(self)) continue;
            if (Ignored != null && t.IsChildOf(Ignored)) continue;
            if (hit.normal.y >= WalkableNormalY) continue;           // pente praticable
            CharacterController character = hit.collider as CharacterController;
            if (character == null && t.root.CompareTag("Player")) character = t.root.GetComponentInChildren<CharacterController>();
            if (character != null || t.root.CompareTag("Player"))
            {
                // Le joueur n'est pas un mur... sauf, pour les PNJ, quand il est arrêté sur le chemin.
                if (!StillCharactersBlock || character == null) continue;
                Vector3 v = character.velocity;
                if (v.x * v.x + v.z * v.z > StillSpeed * StillSpeed) continue;
                BlockedByStillCharacter = true;
                return false;
            }
            if (IgnoreTerrainTrees && IsTerrainTree(hit)) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// A TerrainCollider hit well above the terrain surface (a tree, not the
    /// ground), or a buttress-root proxy put on a terrain tree near the player.
    /// </summary>
    static bool IsTerrainTree(RaycastHit hit)
    {
        if (hit.collider.GetComponentInParent<TreeColliderProxy>() != null) return true;
        if (!(hit.collider is TerrainCollider)) return false;
        Terrain terrain = hit.collider.GetComponent<Terrain>();
        if (terrain == null) return false;
        float ground = terrain.SampleHeight(hit.point) + terrain.transform.position.y;
        return hit.point.y > ground + 0.5f;
    }
}

using UnityEngine;

/// <summary>
/// Un PNJ en tant que proie des creatures chasseuses : « poursuite seulement ».
/// La morsure ne lui fait rien (les PNJ portent quetes et boutiques), elle le
/// fait juste detaler (<see cref="NPCThreatResponse"/>).
///
/// Ignore pendant un dialogue (le PNJ est fige ; le jeu est de toute facon en
/// pause). Present sur NPC_Template ; ajoute par <see cref="NPC"/> s'il manque.
/// </summary>
public class NPCHuntTarget : HuntTarget
{
    [Tooltip("Priorite face aux autres cibles (joueur = 10).")]
    [SerializeField] int priority = 0;

    Collider body;
    NPCMovement movement;
    NPCThreatResponse threatResponse;

    public override int Priority => priority;
    public override bool IsPlayer => false;

    public override bool IsHuntable =>
        Time.timeScale > 0f && (movement == null || !movement.IsInDialogue);

    /// <summary>Pieds (bas du collider) : meme reference que les creatures.</summary>
    public override Vector3 Position
    {
        get
        {
            if (body == null) return transform.position;
            Bounds b = body.bounds;
            return new Vector3(b.center.x, b.min.y, b.center.z);
        }
    }

    public override Vector3 AimPoint => body != null ? body.bounds.center : transform.position + Vector3.up;

    public override float BodyRadius
    {
        get
        {
            if (body == null) return 0.5f;
            Vector3 e = body.bounds.extents;
            return Mathf.Max(e.x, e.z);
        }
    }

    void Awake()
    {
        body = FindSolidCollider(transform);
        movement = GetComponent<NPCMovement>();
        threatResponse = GetComponent<NPCThreatResponse>();
    }

    public override bool OnBitten(CreatureBrain biter)
    {
        if (threatResponse != null && biter != null) threatResponse.Scare(biter.transform.position);
        return false; // aucun effet sur le PNJ
    }

    /// <summary>Premier collider non-trigger de l'objet (le corps ; le trigger d'interaction est ignore).</summary>
    public static Collider FindSolidCollider(Transform root)
    {
        foreach (Collider c in root.GetComponentsInChildren<Collider>())
            if (!c.isTrigger) return c;
        return null;
    }
}

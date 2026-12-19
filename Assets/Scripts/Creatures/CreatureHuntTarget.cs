using UnityEngine;

/// <summary>
/// An animal of the ecosystem as a prey of the predators (rabbit, young
/// brachiosaurus, raptor for the T-rex...). Seen through the same perception
/// as the player and the NPCs; only the predators whose diet includes it and
/// that are hungry target it (<see cref="CreatureLife.WantsToHunt"/>). A bite
/// hurts it and may kill it (<see cref="CreatureLife.TakeBite"/>).
/// Added by <see cref="EcosystemManager"/> with <see cref="CreatureLife"/>.
/// </summary>
public class CreatureHuntTarget : HuntTarget
{
    CreatureLife life;
    Collider body;

    public CreatureLife Life => life;

    /// <summary>Above the NPCs (0), below the player (10).</summary>
    public override int Priority => 1;
    public override bool IsPlayer => false;
    public override bool IsFood => true;
    public override bool IsHuntable => !GamePause.IsPaused && life != null && life.IsBound && !life.IsDead;
    public override Vector3 AimPoint => body != null ? body.bounds.center : transform.position + Vector3.up * 0.5f;

    public override float BodyRadius
    {
        get
        {
            if (body == null) return 0.4f;
            Vector3 e = body.bounds.extents;
            return Mathf.Min(e.x, e.z);
        }
    }

    void Awake()
    {
        life = GetComponent<CreatureLife>();
        body = NPCHuntTarget.FindSolidCollider(transform);
    }

    public override bool OnBitten(CreatureBrain biter)
    {
        return life != null && life.TakeBite(biter);
    }
}

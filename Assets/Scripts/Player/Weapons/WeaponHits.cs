using System.Collections.Generic;
using UnityEngine;

public enum StrikeResult { NotAnimal, Immune, Hurt, Killed }

/// <summary>
/// Shared resolution of a weapon blow (bullet, arrow, spear, knife) on whatever was hit:
/// finds the live animal behind the collider, doubles the damage near the head for the
/// weapons that allow it, applies <see cref="CreatureLife.TakeDamage"/> and reports the kill
/// (toast, fauna notebook « abattu », <see cref="PlayerWeapon.Hit"/>).
/// </summary>
public static class WeaponHits
{
    /// <summary>The live animal owning <paramref name="col"/>, or null (dead, decorative, not an animal).</summary>
    public static CreatureLife AnimalOf(Collider col)
    {
        if (col == null) return null;
        CreatureLife life = col.GetComponentInParent<CreatureLife>();
        return life != null && life.IsBound && !life.IsDead ? life : null;
    }

    /// <summary>Near the head bone (the perception's eye), scaled with the body.</summary>
    public static bool IsHeadshot(CreatureLife life, Vector3 point)
    {
        if (life == null) return false;
        var perception = life.GetComponent<CreaturePerception>();
        if (perception == null) return false;
        float radius = Mathf.Max(0.3f, 0.35f * CreatureRig.BodyScale(life.transform));
        return (point - perception.EyePosition).sqrMagnitude <= radius * radius;
    }

    public static StrikeResult Strike(CreatureLife life, Vector3 point, Vector3 origin, float damage, bool headshotBonus, HuntTarget attacker)
    {
        if (life == null) return StrikeResult.NotAnimal;
        if (WeaponCatalog.IsHumanProof(life.Species)) return StrikeResult.Immune;
        // Network client: the animal is the host's copy, the blow is sent there (lot mp_faune).
        if (life.NetPuppet) return NetCreatureSync.ClientStrike(life, point, origin, damage, headshotBonus);

        var hit = new DamageInfo(damage, DamageSourceKind.Player, attacker, point, origin);
        if (headshotBonus && IsHeadshot(life, point)) { hit.headshot = true; hit.amount *= 2f; }

        CreatureSpeciesId species = life.Species;
        bool killed = life.TakeDamage(hit);
        PlayerWeapon byWeapon = PlayerIdentity.WeaponOf(attacker) ?? PlayerRegistry.LocalWeapon;   // the striker's weapon
        if (byWeapon != null) byWeapon.RaiseHit(hit, life);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Creature))
            Debug.Log("[Hunt] " + species + " touché (" + hit.amount.ToString("0.00") + (hit.headshot ? ", tête" : "") + ")"
                      + (killed ? " : abattu" : " : santé " + (life.Record != null ? life.Record.health.ToString("0.00") : "?")));
        if (!killed) return StrikeResult.Hurt;

        OnKilled(life, species);
        return StrikeResult.Killed;
    }

    internal static void OnKilled(CreatureLife life, CreatureSpeciesId species)
    {
        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess("Vous avez abattu " + CreatureSpecies.WithArticle(species) + ". Dépecez-le (" + GameInput.Label(GameAction.Interact, "E") + ").");

        FaunaNotebook notebook = FaunaNotebook.Instance;
        if (notebook == null) return;
        var obs = new FaunaObservation
        {
            Creature = null, // dead body: no sketch from it
            Species = species,
            Position = life.transform.position,
            Distance = 0f,
            Range = 0f,
            Noticed = true,
            Behaviours = new List<string> { FaunaBehaviourReader.Killed },
            Measured = false
        };
        notebook.Record(obs);
    }
}

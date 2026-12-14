using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What one NPC knows of where the creatures are (Lot 3): the territories around its home hamlet,
/// the species it met itself (<see cref="NPCCreatureMemory"/>) and the sightings it heard of
/// (<see cref="NPCFactBook"/>). Hunters roam farther; travelling merchants hear of everything on
/// the roads. Used by <see cref="FaunaLore.BuildPromptBlock(GameObject)"/>.
/// </summary>
public class FaunaKnowledge
{
    /// <summary>Territories within this distance of the NPC's home are « known » (m).</summary>
    public const float HomeRadius = 350f;
    /// <summary>Hunters: this many times farther.</summary>
    public const float HunterRadiusFactor = 3f;

    readonly bool everywhere;
    readonly Vector3 center;
    readonly float radius;

    /// <summary>Sightings it lived or heard of (« un T-rex rôde dans le secteur « Gué » »), from its news.</summary>
    public readonly List<string> HeardSightings = new List<string>();

    FaunaKnowledge(bool everywhere, Vector3 center, float radius)
    {
        this.everywhere = everywhere;
        this.center = center;
        this.radius = radius;
    }

    /// <summary>Everything (no NPC given: the old common knowledge).</summary>
    public static readonly FaunaKnowledge Omniscient = new FaunaKnowledge(true, Vector3.zero, 0f);

    /// <summary>Knowledge of <paramref name="npcObject"/> (omniscient for null).</summary>
    public static FaunaKnowledge For(GameObject npcObject)
    {
        if (npcObject == null) return Omniscient;
        if (npcObject.GetComponent<TravellingMerchant>() != null) return Omniscient;

        NPC npc = npcObject.GetComponent<NPC>();
        NPCRoutine routine = npcObject.GetComponent<NPCRoutine>();
        NPCHamlet hamlet = routine != null && routine.IsReady ? routine.HomeHamlet : null;
        Vector3 home = hamlet != null ? hamlet.GatheringPoint : npcObject.transform.position;
        float r = HunterRoster.IsHunter(npcObject) ? HomeRadius * HunterRadiusFactor : HomeRadius;   // by trade or by the hamlet's roster
        var k = new FaunaKnowledge(false, home, r);

        string name = npc != null ? npc.npcName : npcObject.name;
        // Creatures it met itself are Sighting facts too (NPCFactSeeder, from NPCCreatureMemory).
        foreach (NPCFact f in NPCFactBook.Of(name))
            if (f.kind == NPCFactKind.Sighting && !string.IsNullOrEmpty(f.text)) k.HeardSightings.Add(f.text);
        return k;
    }

    /// <summary>Is this territory / creature position known to the NPC?</summary>
    public bool Knows(Vector3 position, float territoryRadius = 0f)
    {
        if (everywhere) return true;
        Vector3 d = position - center;
        d.y = 0f;
        return d.magnitude - territoryRadius <= radius;
    }

    public bool IsOmniscient => everywhere;
}

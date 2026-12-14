using UnityEngine;

/// <summary>
/// Ecoute <see cref="CreatureEvents"/> et en fait des souvenirs de PNJ
/// (<see cref="NPCCreatureMemory"/>) :
///   - incident d'un PNJ (fuite, poursuite, morsure) : souvenir vecu ;
///   - poursuite / morsure du joueur : souvenir de temoin pour les PNJ assez
///     proches qui ont la scene en ligne de vue (verifie a l'evenement seulement).
/// Aucun composant a placer : s'abonne au lancement du jeu.
/// </summary>
public static class CreatureIncidentRecorder
{
    const float WitnessRadius = 25f;
    /// <summary>Couches qui coupent la vue (terrain, rochers, batiments) — comme NPCThreatResponse.</summary>
    const int SightBlockingMask = (1 << 0) | (1 << 3) | (1 << 6);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Subscribe()
    {
        CreatureEvents.IncidentOccurred -= OnIncident;
        CreatureEvents.IncidentOccurred += OnIncident;
    }

    static void OnIncident(CreatureIncident incident)
    {
        CreatureSpeciesId species = CreatureSpecies.Identify(incident.Creature);
        string location = FaunaLore.DescribeLocation(incident.Position);

        if (!incident.VictimIsPlayer)
        {
            NPC npc = incident.Victim.GetComponentInParent<NPC>();
            if (npc != null)
                NPCCreatureMemory.Record(npc.npcName, species, false, incident.Kind, location);
            return;
        }

        // Le joueur : seuls la poursuite et la morsure meritent des temoins.
        if (incident.Kind == CreatureIncidentKind.Spotted) return;
        RecordWitnesses(incident, species, location);
    }

    static void RecordWitnesses(CreatureIncident incident, CreatureSpeciesId species, string location)
    {
        Vector3 scene = incident.Position + Vector3.up * 1.2f;
        float radiusSq = WitnessRadius * WitnessRadius;

        foreach (NPC npc in Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            Vector3 eye = npc.transform.position + Vector3.up * 1.6f;
            if ((eye - scene).sqrMagnitude > radiusSq) continue;
            if (!HasLineOfSight(eye, scene, npc.transform, incident)) continue;
            NPCCreatureMemory.Record(npc.npcName, species, true, incident.Kind, location);
        }
    }

    static bool HasLineOfSight(Vector3 from, Vector3 to, Transform witness, CreatureIncident incident)
    {
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.01f) return true;

        RaycastHit[] hits = Physics.RaycastAll(from, delta / distance, distance, SightBlockingMask, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            if (t.IsChildOf(witness) || t.IsChildOf(incident.Victim) || t.IsChildOf(incident.Creature.transform)) continue;
            if (t.GetComponentInParent<HuntTarget>() != null) continue; // un autre PNJ ne cache pas la scene
            return false;
        }
        return true;
    }
}

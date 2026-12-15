using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Chat-prompt block « what you can really do » (dialogue actions, BUG-20261215-144405): the game
/// carries out a « suivez-moi » to a near seat, an « asseyez-vous », and one small gift from the NPC's
/// real stock (<see cref="NPCGifts"/>). Everything else is named as impossible, so the NPC never
/// promises what nothing will do. Built from the live world at each conversation start.
/// </summary>
public static class NPCActionPrompt
{
    public static string Build(NPCData npcData)
    {
        NPC npc = FindNpc(npcData != null ? npcData.name : null);
        if (npc == null) return string.Empty;
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();

        var sb = new StringBuilder("CE QUE VOUS POUVEZ VRAIMENT FAIRE (le jeu le fait dès que vous le dites) :\n");
        if (routine != null && routine.TryDescribeHostSpot(out string spot, out float distance))
            sb.Append("- inviter le voyageur à vous suivre jusqu'").Append(spot)
              .Append(" (à ").Append(Mathf.Max(1, Mathf.RoundToInt(distance))).Append(" m) pour vous y asseoir avec lui ;\n");
        if (routine != null && routine.CanHostNow) sb.Append("- vous asseoir là où vous êtes pour parler ;\n");

        List<NPCGifts.Offer> offers = NPCGifts.Available(npc);
        if (offers.Count > 0)
        {
            sb.Append("- lui offrir UN petit cadeau (un seul par jour), seulement parmi : ");
            for (int i = 0; i < offers.Count; i++) sb.Append(i > 0 ? ", " : "").Append(offers[i].label);
            sb.Append(" ;\n");
        }
        else sb.Append("- vous n'avez rien à donner aujourd'hui ;\n");
        if (npcData.hasShop) sb.Append("- lui vendre vos marchandises (votre boutique).\n");

        sb.Append("Rien d'autre. Ne promettez JAMAIS de l'accompagner loin ou en voyage, de partir vous-même chercher " +
                  "quelque chose, de préparer à manger ou à boire sur place, de soigner vous-même ses blessures, de lui " +
                  "prêter un objet ni de lui donner autre chose que la liste. Si on vous le demande, dites que vous ne " +
                  "pouvez pas et proposez ce que vous pouvez faire.");
        return sb.ToString();
    }

    static NPC FindNpc(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        NPCRoutine r = NPCRoutine.Find(name);
        if (r != null) return r.GetComponent<NPC>();
        GameObject go = QuestManagerHelper.FindExistingNPCByName(name);
        return go != null ? go.GetComponent<NPC>() : null;
    }
}

using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Chat-prompt block « what you can really do » (dialogue actions, BUG-20261215-144405): the game
/// carries out a « suivez-moi » to a near seat, an « asseyez-vous », and one small gift from the NPC's
/// real stock (<see cref="NPCGifts"/>), and an artisan's teaching of its station recipes the traveller does
/// not know yet (<see cref="PlayerRecipes"/>, BACKLOG 1044), and a pen keeper's sale of a beast of burden
/// (<see cref="DomesticPen.SaleLine"/>, decision of 2026-12-16). Everything else is named as impossible, so the NPC never
/// promises what nothing will do. Built from the live world at each conversation start; what changes
/// during the talk (a gift made, a seat taken) reaches the NPC as a system note (<see cref="NPCDialogueActions"/>).
/// Limits (BACKLOG « Actions de dialogue ») : no invitation already seated together, none from an NPC who
/// distrusts the traveller, never in the greeting, the only place is the one named here, no care, no price.
/// </summary>
public static class NPCActionPrompt
{
    public static string Build(NPCData npcData)
    {
        NPC npc = FindNpc(npcData != null ? npcData.name : null);
        if (npc == null) return string.Empty;
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        bool wary = NPCGifts.Distrusts(npc.npcName);
        bool seatedWithHim = routine != null && routine.SeatedWithTraveller;
        bool seated = routine != null && routine.IsSeated;

        var sb = new StringBuilder("CE QUE VOUS POUVEZ VRAIMENT FAIRE (le jeu le fait dès que vous le dites) :\n");
        if (seatedWithHim)
            sb.Append("- vous êtes DÉJÀ assis avec le voyageur : ne lui proposez plus ni de s'asseoir ni de vous suivre ;\n");
        else if (wary)
            sb.Append("- vous vous méfiez de ce voyageur : vous ne l'invitez ni à s'asseoir ni à vous suivre ;\n");
        else
        {
            if (routine != null && routine.TryDescribeHostSpot(out string spot, out float distance))
                sb.Append("- inviter le voyageur à vous suivre jusqu'").Append(spot)
                  .Append(" (à ").Append(Mathf.Max(1, Mathf.RoundToInt(distance))).Append(" m) pour vous y asseoir avec lui : ")
                  .Append("c'est le SEUL endroit où vous pouvez l'emmener, nommez-le ainsi (pas de taverne, de maison ni d'autre lieu) ;\n");
            // Already seated (day seat, vigil): no « asseyez-vous » that would stand it up to sit again.
            if (!seated && routine != null && routine.CanHostNow) sb.Append("- vous asseoir là où vous êtes pour parler ;\n");
        }

        List<NPCGifts.Offer> offers = NPCGifts.Available(npc);
        if (offers.Count > 0)
        {
            sb.Append("- lui offrir UN petit cadeau (un seul par jour), seulement parmi : ");
            for (int i = 0; i < offers.Count; i++) sb.Append(i > 0 ? ", " : "").Append(offers[i].label);
            sb.Append(" ;\n");
        }
        else sb.Append("- vous n'avez rien à donner aujourd'hui ;\n");
        AppendTeaching(sb, npc);
        AppendBeastSale(sb, npc);
        if (npcData.hasShop) sb.Append("- lui vendre vos marchandises (votre boutique), aux prix de votre catalogue, sans en citer d'autres.\n");
        if (npcData.buysGoods) sb.Append("- lui racheter, s'il le propose, ce que vous rachetez (voir « RACHAT AU VOYAGEUR ») : le panneau de vente s'ouvre de lui-même.\n");

        sb.Append("Ne proposez rien de cela dans votre salutation : attendez que le voyageur le demande ou que la conversation y mène.\n");
        // F7 BUG-20261218-115303: « Suivez-moi jusqu'au feu, on y parlera plus tranquillement », then nothing more.
        sb.Append("Vous suivre ou vous asseoir n'est qu'une politesse : ne vous en servez JAMAIS pour remettre à plus tard ce que " +
                  "vous avez à dire (pas de « on en parlera là-bas ») ; dites-le tout de suite, dans la même réplique.\n");
        sb.Append("Rien d'autre. Ne promettez JAMAIS de l'accompagner loin ou en voyage, de partir vous-même chercher " +
                  "quelque chose, de préparer à manger ou à boire sur place, de soigner vous-même ses blessures (ni panser, " +
                  "ni bander, ni préparer un remède pour lui), de lui préparer un sac ou un panier de provisions, de lui " +
                  "prêter un objet ni de lui donner autre chose que la liste. Si on vous le demande, dites que vous ne " +
                  "pouvez pas et proposez ce que vous pouvez faire.");
        return sb.ToString();
    }

    /// <summary>« - apprendre au voyageur, s'il le demande, à faire : … » (an artisan of a station recipe only).</summary>
    static void AppendTeaching(StringBuilder sb, NPC npc)
    {
        bool artisan = false;
        foreach (CraftRecipe r in CraftingCatalog.All)
            if (CraftingCatalog.Teaches(npc.npcRole, r)) { artisan = true; break; }
        if (!artisan) return;
        PlayerRecipes learner = PlayerRecipes.Local;
        if (learner == null) return;
        if (NPCGifts.Distrusts(npc.npcName))
        {
            sb.Append("- vous vous méfiez de ce voyageur : vous ne lui apprenez pas votre savoir-faire ;\n");
            return;
        }
        List<CraftRecipe> teach = learner.Teachable(npc);
        if (teach.Count == 0)
        {
            sb.Append("- le voyageur sait déjà faire tout ce que votre métier peut lui apprendre ;\n");
            return;
        }
        sb.Append("- apprendre au voyageur, s'il le demande, à faire : ");
        for (int i = 0; i < teach.Count; i++)
        {
            int price = PlayerRecipes.TeachPrice(npc, teach[i]);
            sb.Append(i > 0 ? ", " : "").Append(teach[i].displayName.ToLowerInvariant())
              .Append(price > 0 ? $" ({price} crédits)" : " (gratuitement, il est des vôtres)");
        }
        sb.Append(" : dites-lui en une ou deux phrases comment on s'y prend et que vous la lui apprenez maintenant ; " +
                  "le jeu la lui ajoute et prend les crédits. Seulement ces recettes-là, à ces prix-là ;\n");
    }

    /// <summary>A pen keeper: the beast he can sell the traveller (price, or why not) and the ones the traveller owns.</summary>
    static void AppendBeastSale(StringBuilder sb, NPC npc)
    {
        DomesticPen pen = DomesticPen.OfKeeper(npc);
        if (pen == null) return;
        PlayerBeasts buyer = PlayerBeasts.Local;
        sb.Append(pen.SaleLine(npc, buyer != null ? buyer.OwnerId : null));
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

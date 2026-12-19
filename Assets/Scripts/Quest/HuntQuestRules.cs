using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Rules of HUNT quests (« abattre la bête qui rôde », user decision of 2026-12-18): a guard or a hunter of a
/// hamlet a dangerous beast prowls around (<see cref="NPCErrandBoard"/>) asks the traveller to kill it and to
/// bring back a proof. Token: <c>[QUEST:HUNT:species_id:hamlet_zone_id]</c>.
/// Token data: objectName = species id (<see cref="FaunaSpeciesRegistry.Id"/>), zoneName = key of the hamlet it
/// prowls around (may be empty), targetName = id of the beast's ecosystem territory (chosen here, saved with the
/// quest), quantity = 1.
///
/// One beast: any animal of that territory (the solitary bear or T-rex itself, one raptor of the pack). Its death
/// by a human blow (<see cref="CreatureLife.KilledByHuman"/>) sets the objective, whoever struck (the player, or a
/// hunter of the hamlet: its carcass gives the trophy all the same). The hand-in then takes the proof, the
/// species' trophy (<see cref="HuntYield.trophyId"/>: claw, hide, tooth), from the inventory.
/// Death otherwise (eaten, old age, an abstract hunt far away) or a territory left empty: the quest is cancelled
/// cleanly with a toast (<see cref="QuestManager"/>), never left impossible.
/// Only dangerous species (raptor, bear, T-rex) with a trophy; the brachiosaur never (human-proof).
/// </summary>
public static class HuntQuestRules
{
    /// <summary>Species, then the hamlet; a trailing « :anything » from the model is dropped.</summary>
    public const string TokenPattern = @"\[QUEST:HUNT:([^:\]]+):?([^:\]]*)(?::[^\]]*)?\]";

    /// <summary>A territory of the species this far at most from the hamlet (m, flat): the raids' reach.</summary>
    public const float MaxThreatMeters = HamletThreatConfig.ProximityZeroMeters;
    /// <summary>The giver's hamlet when the token names none: the hamlet whose centre is this close (m).</summary>
    const float GiverHamletMeters = 200f;

    static readonly CreatureSpeciesId[] DangerousSpecies =
    {
        CreatureSpeciesId.Velociraptor, CreatureSpeciesId.Bear, CreatureSpeciesId.TRex
    };

    public static IReadOnlyList<CreatureSpeciesId> Dangerous => DangerousSpecies;

    /// <summary>A beast a hamlet may want killed: dangerous, vulnerable to humans, with a trophy to bring back.</summary>
    public static bool IsHuntable(CreatureSpeciesId species)
    {
        return System.Array.IndexOf(DangerousSpecies, species) >= 0 && !WeaponCatalog.IsHumanProof(species)
               && !string.IsNullOrEmpty(ProofItem(species));
    }

    /// <summary>Trophy item proving the kill (« griffe_raptor », « peau_ours », « dent_trex »), or null.</summary>
    public static string ProofItem(CreatureSpeciesId species)
    {
        HuntYield y = WeaponCatalog.YieldOf(species);
        return y != null ? y.trophyId : null;
    }

    /// <summary>« une griffe de raptor » (every trophy is feminine: griffe, peau, dent, corne, plaque).</summary>
    public static string ProofPhrase(CreatureSpeciesId species)
    {
        string id = ProofItem(species);
        if (string.IsNullOrEmpty(id)) return "une preuve";
        string name = ConsumableCatalog.DisplayName(id);
        if (string.IsNullOrEmpty(name)) return "une preuve";
        return "une " + char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    /// <summary>The token the analysis must write for this beast near this hamlet.</summary>
    public static string Token(CreatureSpeciesId species, string hamletZoneId) =>
        $"[QUEST:HUNT:{FaunaSpeciesRegistry.Id(species)}:{hamletZoneId}]";

    // ───────────────────────── Token ─────────────────────────

    /// <summary>Fills a token from the regex match (raw values, resolved by <see cref="Resolve"/>).</summary>
    public static void Parse(QuestToken token, System.Text.RegularExpressions.Match match)
    {
        token.objectName = match.Groups[1].Value.Trim();
        token.zoneName = match.Groups[2].Success ? match.Groups[2].Value.Trim() : "";
        token.targetName = null;
        token.quantity = 1;
        token.objectType = null;
        token.zoneType = null;
    }

    /// <summary>
    /// Makes the token concrete: a huntable species, the hamlet (named, else the giver's), the territory of
    /// that species nearest to it within <see cref="MaxThreatMeters"/>. False (token rejected) when there is
    /// no such beast: the analysis can never send the player after an imaginary one.
    /// </summary>
    public static bool Resolve(QuestToken token, Vector3? giverPosition)
    {
        if (!FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species) || !IsHuntable(species))
        {
            Log($"Token HUNT rejeté — espèce non chassable ici : '{token.objectName}'");
            return false;
        }
        if (!TryHamlet(token.zoneName, giverPosition, out string hamletKey, out Vector3 center))
        {
            Log($"Token HUNT rejeté — ni hameau '{token.zoneName}' ni position du donneur");
            return false;
        }
        EcosystemTerritory territory = FindThreat(center, species);
        if (territory == null)
        {
            Log($"Token HUNT rejeté — aucun(e) {species} à moins de {MaxThreatMeters:F0} m de {(hamletKey ?? "ce lieu")}");
            return false;
        }

        token.objectName = FaunaSpeciesRegistry.Id(species);
        token.zoneName = hamletKey;
        token.zoneType = null;
        token.targetName = territory.id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        token.quantity = 1;
        token.description = QuestTokenDetector.BuildDescription(token);
        Log($"HUNT résolu : {species}, territoire #{territory.id} ({Flat(territory.center - center):F0} m de {hamletKey ?? "ce lieu"})");
        return true;
    }

    /// <summary>The hamlet named by <paramref name="zoneId"/>, else the one around the giver; false if neither.</summary>
    static bool TryHamlet(string zoneId, Vector3? giverPosition, out string key, out Vector3 center)
    {
        key = null;
        center = Vector3.zero;
        string wanted = QuestTokenDetector.NormalizeForMatch(zoneId);
        NPCHamlet best = null;
        float bestDistance = float.MaxValue;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null) continue;
            string k = HamletStores.KeyOf(h);
            if (wanted.Length > 0 && QuestTokenDetector.NormalizeForMatch(k) == wanted) { best = h; break; }
            if (!giverPosition.HasValue) continue;
            float d = Flat(HamletThreats.Center(h) - giverPosition.Value);
            if (d <= GiverHamletMeters && d < bestDistance) { best = h; bestDistance = d; }
        }
        if (best != null)
        {
            key = HamletStores.KeyOf(best);
            center = HamletThreats.Center(best);
            return true;
        }
        if (!giverPosition.HasValue) return false;
        center = giverPosition.Value;
        return true;
    }

    // ───────────────────────── The beast ─────────────────────────

    /// <summary>Territory of <paramref name="species"/> with a living animal, nearest to <paramref name="center"/> within reach; null if none.</summary>
    public static EcosystemTerritory FindThreat(Vector3 center, CreatureSpeciesId species)
    {
        EcosystemModel model = EcosystemManager.Instance != null ? EcosystemManager.Instance.Model : null;
        if (model == null || !IsHuntable(species)) return null;
        EcosystemTerritory best = null;
        float bestDistance = MaxThreatMeters;
        foreach (EcosystemTerritory t in model.Territories)
        {
            if (t == null || t.species != species || Living(t) == 0) continue;
            float d = Flat(t.center - center);
            if (d <= bestDistance) { best = t; bestDistance = d; }
        }
        return best;
    }

    /// <summary>Animals of the territory still alive.</summary>
    public static int Living(EcosystemTerritory t)
    {
        if (t == null) return 0;
        int n = 0;
        foreach (AnimalRecord a in t.members) if (a != null && !a.dead && a.health > 0f) n++;
        return n;
    }

    /// <summary>Territory id the quest targets (-1 if none).</summary>
    public static int TerritoryId(QuestToken token)
    {
        return token != null && int.TryParse(token.targetName, System.Globalization.NumberStyles.Integer,
                   System.Globalization.CultureInfo.InvariantCulture, out int id) ? id : -1;
    }

    static EcosystemTerritory TerritoryOf(QuestToken token)
    {
        int id = TerritoryId(token);
        EcosystemModel model = EcosystemManager.Instance != null ? EcosystemManager.Instance.Model : null;
        return id >= 0 && model != null ? model.Territory(id) : null;
    }

    /// <summary>Is <paramref name="victim"/> the beast (an animal of the territory) of this HUNT quest?</summary>
    public static bool IsTarget(QuestToken token, CreatureLife victim)
    {
        if (token == null || token.questType != QuestType.HUNT || victim == null || !victim.IsBound || victim.IsDomestic) return false;
        if (!FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species) || victim.Species != species) return false;
        return victim.Record != null && victim.Record.territoryId == TerritoryId(token);
    }

    /// <summary>
    /// The beast can no longer be killed: its territory is gone or has nobody left alive (eaten, old age, an
    /// abstract hunt). False while the ecosystem is not ready (a load in progress): nothing is decided then.
    /// </summary>
    public static bool TargetGone(QuestToken token)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized || m.Model == null || RestoreScope.Active) return false;
        EcosystemTerritory t = TerritoryOf(token);
        return t == null || Living(t) == 0;
    }

    /// <summary>
    /// Where the quest marker and the map point while the beast lives: the centre of its territory (where it
    /// roams, never the animal itself: « zone approximative »). False once killed (the giver is the goal then).
    /// </summary>
    public static bool TryGetArea(ActiveQuest quest, out Vector3 position, out string label)
    {
        position = Vector3.zero;
        label = null;
        if (quest == null || quest.isCompleted || quest.questData == null || quest.questData.questType != QuestType.HUNT) return false;
        if (quest.currentProgress >= quest.questData.quantity) return false;
        EcosystemTerritory t = TerritoryOf(quest.questData);
        if (t == null) return false;
        position = t.center;
        string name = FaunaSpeciesRegistry.TryParse(quest.questData.objectName, out CreatureSpeciesId s)
            ? FaunaSpeciesRegistry.DisplayName(s) : TextFormatter.FormatName(quest.questData.objectName);
        label = $"Abattre : {name} (secteur approximatif)";
        return true;
    }

    // ───────────────────────── Proof ─────────────────────────

    static string ProofOf(string speciesId) =>
        FaunaSpeciesRegistry.TryParse(speciesId, out CreatureSpeciesId s) ? ProofItem(s) : null;

    /// <summary>The player carries the proof of this HUNT quest (any trophy of the species, not a quest item).</summary>
    public static bool HasProof(JournalQuest quest)
    {
        string item = quest != null ? ProofOf(quest.objectName) : null;
        return !string.IsNullOrEmpty(item) && PlayerRegistry.LocalInventory != null && PlayerRegistry.LocalInventory.GetItemQuantity(item) >= 1;
    }

    /// <summary>Takes the proof from the inventory (hand-in); false and nothing taken if the player has none.</summary>
    public static bool TryTakeProof(JournalQuest quest)
    {
        if (!HasProof(quest)) return false;
        return PlayerRegistry.LocalInventory.RemoveItem(ProofOf(quest.objectName), 1, "");
    }

    /// <summary>« une griffe de raptor » for a journal quest (its objectName is the species id).</summary>
    public static string ProofPhrase(string speciesId) =>
        FaunaSpeciesRegistry.TryParse(speciesId, out CreatureSpeciesId s) ? ProofPhrase(s) : "une preuve";

    // ───────────────────────── Text ─────────────────────────

    /// <summary>« l'ours qui rôde », « un des vélociraptors qui rôdent », « le T-rex qui rôde ».</summary>
    public static string BeastPhrase(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor: return "un des vélociraptors qui rôdent";
            case CreatureSpeciesId.Bear: return "l'ours qui rôde";
            case CreatureSpeciesId.TRex: return "le T-rex qui rôde";
            default: return CreatureSpecies.WithArticle(species) + " qui rôde";
        }
    }

    /// <summary>« Abattez l'ours qui rôde près de « La Grange » et rapportez une peau d'ours en preuve ».</summary>
    public static string Sentence(QuestToken token)
    {
        if (!FaunaSpeciesRegistry.TryParse(token.objectName, out CreatureSpeciesId species))
            return $"Abattez la bête qui rôde ({token.objectName})";
        string place = string.IsNullOrEmpty(token.zoneName) ? null : HamletLabel.Of(token.zoneName);
        return $"Abattez {BeastPhrase(species)}" + (place != null ? $" près de « {place} »" : " dans les environs")
               + $" et rapportez {ProofPhrase(species)} en preuve";
    }

    /// <summary>Toast once the beast is dead: what is left to do.</summary>
    public static string KilledNotice(JournalQuest quest)
    {
        string giver = quest != null && !string.IsNullOrEmpty(quest.giverNPCName) ? TextFormatter.FormatName(quest.giverNPCName) : "votre commanditaire";
        string proof = quest != null ? ProofPhrase(quest.objectName) : "une preuve";
        return HasProof(quest)
            ? $"Bête abattue — rapportez {proof} à {giver}"
            : $"Bête abattue — dépecez-la et rapportez {proof} à {giver}";
    }

    /// <summary>Toast when the quest is cancelled because the beast is gone.</summary>
    public static string GoneNotice(ActiveQuest quest)
    {
        string what = FaunaSpeciesRegistry.TryParse(quest.questData.objectName, out CreatureSpeciesId s)
            ? (s == CreatureSpeciesId.Velociraptor ? "Les vélociraptors" : "La bête") : "La bête";
        string giver = string.IsNullOrEmpty(quest.giverNPCName) ? "" : $" ({TextFormatter.FormatName(quest.giverNPCName)})";
        return $"Mission sans objet{giver} : {what} ne rôde{(what == "Les vélociraptors" ? "nt" : "")} plus, quelqu'un ou quelque chose s'en est chargé.";
    }

    /// <summary>Giver's thanks at turn-in.</summary>
    public static string CompletionMessage(string giverDisplayName, string speciesId)
    {
        string proof = ProofPhrase(speciesId);
        return $"{giverDisplayName}: C'est bien {proof}, pas de doute. Vous avez eu la bête... on dormira mieux, au hameau. " +
               "Prenez ceci, vous l'avez gagné.";
    }

    /// <summary>What the player did, in the giver's words (QuestTurnInPrompt).</summary>
    public const string Accomplished = "il a abattu la bête qui rôdait près du hameau et vous en rapporte la preuve";

    /// <summary>Fact injected in the giver's AI memory at turn-in.</summary>
    public static string GiverMemoryFact(string description) =>
        $"Le voyageur a abattu la bête qui rôdait près de votre hameau ({description}) et vous en a remis la preuve. " +
        "Le danger est écarté pour l'instant. Mission CLOSE.";

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    static void Log(string message)
    {
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest)) Debug.Log("[QUEST] " + message);
    }
}

using System.Text;
using UnityEngine;

/// <summary>
/// Console (F11) of the hunts (Lot 5):
///   chasse            hunters of each hamlet, their state, the game around, the quotas left;
///   chasse &lt;hameau&gt;  sends that hamlet's hunters now (any hour of the day, any food level).
/// </summary>
public static class HuntConsole
{
    public static string Run(string[] args)
    {
        if (args == null || args.Length == 0) return List();
        string wanted = QuestTokenDetector.NormalizeForMatch(string.Join(" ", args));
        foreach (NPCHamlet hamlet in NPCHamlet.All)
        {
            string zone = HamletStores.KeyOf(hamlet);
            if (zone == null) continue;
            string label = HamletLabel.Of(zone);
            if (!QuestTokenDetector.NormalizeForMatch(zone).Contains(wanted)
                && (label == null || !QuestTokenDetector.NormalizeForMatch(label).Contains(wanted))) continue;
            HuntParty p = HamletHunts.Force(hamlet, out string why);
            if (p == null) return $"{label} : pas de chasse ({why}).";
            return $"{label} : {p.Members.Count} chasseur(s) partent vers {CreatureSpecies.PluralName(p.Species)} " +
                   $"(territoire #{p.TerritoryId}), retour vers {Hour(p.ReturnMinute)}.";
        }
        return $"Hameau introuvable : {string.Join(" ", args)}";
    }

    static string List()
    {
        var sb = new StringBuilder();
        foreach (NPCHamlet hamlet in NPCHamlet.All)
        {
            string zone = HamletStores.KeyOf(hamlet);
            if (zone == null) continue;
            HamletStores store = HamletStores.Get(zone);
            float game = HamletCapacity.SmoothedGame(hamlet);
            sb.Append($"{HamletLabel.Of(zone)} : gibier {game:F0}, {HamletCapacity.HunterSlots(hamlet)} place(s), " +
                      $"vivres {(store != null ? Mathf.RoundToInt(store.Level01(HamletResource.Food) * 100f) : 0)} %");
            HuntParty party = HamletHunts.PartyOf(zone);
            if (party != null) sb.Append($", chasse en cours ({CreatureSpecies.PluralName(party.Species)}, retour {Hour(party.ReturnMinute)})");
            sb.AppendLine();
            foreach (NPCRoutine r in HunterRoster.Of(zone))
                sb.AppendLine($"  - {r.NpcName} : {State(r)}");
        }
        sb.Append("Quotas du jour : ");
        foreach (NPCHuntConfig.Game g in NPCHuntConfig.All)
            sb.Append($"{CreatureSpecies.PluralName(g.species)} {HamletHunts.QuotaLeft(g.species):F1}  ");
        return sb.ToString().TrimEnd();
    }

    static string State(NPCRoutine r)
    {
        if (r.Current == NPCRoutine.State.Away) return $"à la chasse, hors de vue (retour {Hour(r.HuntReturnMinute)})";
        if (r.IsHunting) return "part à la chasse";
        if (r.CarriesGame(out float food, out float hides)) return $"rentre de la chasse ({food:F1} vivres, {hides:F1} peaux)";
        return r.Current + " / " + r.CurrentErrand;
    }

    static string Hour(float minute)
    {
        float h = (minute % 1440f) / 60f;
        int hh = Mathf.FloorToInt(h);
        return $"{hh:00}h{Mathf.FloorToInt((h - hh) * 60f):00}";
    }
}

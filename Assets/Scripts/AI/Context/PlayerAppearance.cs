using System.Collections.Generic;

/// <summary>
/// What an NPC can SEE of the player (Lot 3, SPEC_survie §1.7): wounded, starving, parched,
/// exhausted, a weapon in hand. Never the exact gauges. Chat prompt only.
/// </summary>
public static class PlayerAppearance
{
    /// <summary>Health below this: « blessé ».</summary>
    public const float WoundedHealth = 40f;
    /// <summary>A gauge below this shows (SPEC_survie §1.7).</summary>
    public const float VisibleNeed = 25f;

    /// <summary>« Le voyageur paraît blessé et assoiffé ; il tient une lance à la main. » or null if nothing shows.</summary>
    public static string Describe()
    {
        var looks = new List<string>();
        PlayerVitals vitals = PlayerVitals.Instance;
        if (vitals != null && !vitals.IsDead)
        {
            if (vitals.Health < WoundedHealth) looks.Add("blessé");
            NeedsState n = vitals.Needs;
            if (n.satiety < VisibleNeed) looks.Add("affamé");
            if (n.hydration < VisibleNeed) looks.Add("assoiffé");
            if (n.energy < VisibleNeed) looks.Add("épuisé");
        }
        string weapon = WeaponInHand();
        if (looks.Count == 0 && weapon == null) return null;

        string text = "Le voyageur";
        if (looks.Count > 0) text += " paraît " + JoinFrench(looks);
        if (weapon != null) text += (looks.Count > 0 ? " ; il tient " : " tient ") + weapon + " à la main";
        return text + ".";
    }

    /// <summary>« une lance », « un fusil de chasse »... or null (hands free).</summary>
    static string WeaponInHand()
    {
        PlayerWeapon w = PlayerWeapon.Instance;
        if (w == null || w.Equipped == null) return null;
        if (w.Equipped.kind == WeaponKind.Spear && w.SpearThrown) return null;
        string name = w.Equipped.displayName;
        if (string.IsNullOrEmpty(name)) return "une arme";
        bool feminine = w.Equipped.kind == WeaponKind.Spear;
        return (feminine ? "une " : "un ") + name.ToLowerInvariant();
    }

    static string JoinFrench(List<string> words)
    {
        if (words.Count == 1) return words[0];
        return string.Join(", ", words.GetRange(0, words.Count - 1)) + " et " + words[words.Count - 1];
    }
}

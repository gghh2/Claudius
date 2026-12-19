using System.Collections.Generic;

/// <summary>
/// What an NPC can SEE of the player (Lot 3, SPEC_survie §1.7): wounded, starving, parched,
/// exhausted, a weapon in hand. Never the exact gauges. Chat prompt only.
/// Since lot mp_perso, also the character's name (as the traveller introduces himself) and look
/// (bald, beard, settler's clothes) chosen in the character creator (<see cref="PlayerLook"/>); since lot perso_femme,
/// man or woman (« Le voyageur » / « La voyageuse »), always said.
/// </summary>
public static class PlayerAppearance
{
    /// <summary>Health below this: « blessé ».</summary>
    public const float WoundedHealth = 40f;
    /// <summary>A gauge below this shows (SPEC_survie §1.7).</summary>
    public const float VisibleNeed = 25f;

    /// <summary>
    /// Set by the host while it builds a network client's prompt (lot mp_dialogue): what that player shows
    /// ("" = nothing), as the client packed it (<see cref="PackForNetwork"/>: its name, look, state, gender, the same
    /// lines as for the host's own player, lot mp_requetes_3). Null: the local player (solo, the host's own talks).
    /// </summary>
    public static string SpeakerOverride;

    /// <summary>Separates the packed variants (never typed in a name).</summary>
    const char PackSeparator = '\u001f';

    /// <summary>
    /// Network client: every line of <see cref="DescribeVariants"/> (name, look, state, gender), packed in one string
    /// for the host, which builds this player's prompt with them exactly as for its own player (lot mp_requetes_3).
    /// </summary>
    public static string PackForNetwork()
    {
        string[] variants = DescribeVariants();
        var parts = new string[variants.Length];
        for (int i = 0; i < variants.Length; i++) parts[i] = variants[i] ?? "";
        return string.Join(PackSeparator.ToString(), parts);
    }

    /// <summary>The lines packed by <see cref="PackForNetwork"/> (an empty line: null); a single line stays as it is.</summary>
    static string[] Unpack(string packed)
    {
        if (string.IsNullOrEmpty(packed)) return new string[] { null };
        string[] parts = packed.Split(PackSeparator);
        for (int i = 0; i < parts.Length; i++) if (parts[i].Length == 0) parts[i] = null;
        return parts;
    }

    /// <summary>
    /// « Le voyageur paraît blessé et assoiffé ; il tient une lance à la main. », « La voyageuse paraît blessée… » for a
    /// woman (lot perso_femme), or « La voyageuse est une femme. » when nothing else shows: the NPCs always know whom
    /// they talk to, for the French agreements. A network client's talk (<see cref="SpeakerOverride"/>) keeps what it sent.
    /// </summary>
    public static string Describe()
    {
        if (SpeakerOverride != null)
        {
            // Packed variants: the state line, else the gender line (the short form, as for the local player).
            string[] v = Unpack(SpeakerOverride);
            string state = v.Length >= 5 ? v[2] : v[0];
            return state ?? (v.Length > 1 ? v[v.Length - 1] : null);
        }
        bool female = LocalIsFemale();
        string tail = StateTail(female);
        return tail != null ? Subject(female) + " " + tail + "." : GenderLine(female);
    }

    /// <summary>« paraît blessé et assoiffé ; il tient une lance à la main » (no subject), or null if nothing shows.</summary>
    static string StateTail(bool female)
    {
        var looks = new List<string>();
        PlayerVitals vitals = PlayerRegistry.LocalVitals;
        if (vitals != null && !vitals.IsDead)
        {
            if (vitals.Health < WoundedHealth) looks.Add(female ? "blessée" : "blessé");
            NeedsState n = vitals.Needs;
            if (n.satiety < VisibleNeed) looks.Add(female ? "affamée" : "affamé");
            if (n.hydration < VisibleNeed) looks.Add(female ? "assoiffée" : "assoiffé");
            if (n.energy < VisibleNeed) looks.Add(female ? "épuisée" : "épuisé");
        }
        string weapon = WeaponInHand();
        if (looks.Count == 0 && weapon == null) return null;

        string text = "";
        if (looks.Count > 0) text += "paraît " + JoinFrench(looks);
        if (weapon != null) text += (looks.Count > 0 ? " ; " + (female ? "elle" : "il") + " tient " : "tient ") + weapon + " à la main";
        return text;
    }

    static string Subject(bool female) => female ? "La voyageuse" : "Le voyageur";

    /// <summary>« La voyageuse est une femme. » / « Le voyageur est un homme. »</summary>
    static string GenderLine(bool female) => female ? "La voyageuse est une femme." : "Le voyageur est un homme.";

    /// <summary>The character of this machine's player is a woman (lot perso_femme).</summary>
    static bool LocalIsFemale()
    {
        PlayerControllerCC player = PlayerRegistry.Local;
        PlayerLook look = player != null ? player.GetComponent<PlayerLook>() : null;
        return look != null && look.Current != null && look.Current.IsFemale;
    }

    /// <summary>
    /// Lines for the chat prompt, longest first (the prompt keeps the first that fits its budget):
    /// name + look + state, name + state, state, name, gender. Null entries are skipped by the caller.
    /// A network client's talk (<see cref="SpeakerOverride"/>) keeps what the client sent.
    /// </summary>
    public static string[] DescribeVariants()
    {
        if (SpeakerOverride != null) return Unpack(SpeakerOverride);   // a network client's own lines (lot mp_requetes_3)
        PlayerControllerCC player = PlayerRegistry.Local;
        PlayerLook look = player != null ? player.GetComponent<PlayerLook>() : null;
        bool female = look != null && look.Current != null && look.Current.IsFemale;
        string stateTail = StateTail(female);
        string state = stateTail != null ? Subject(female) + " " + stateTail + "." : null;
        string gender = GenderLine(female);
        string name = look != null ? look.CharacterName.Trim() : "";
        string body = look != null ? LookWords(look.Current) : null;
        if (name.Length == 0 && body == null) return new[] { state, gender };

        string pronoun = female ? "elle" : "il";
        string intro = name.Length > 0 ? $"{Subject(female)} se présente sous le nom de {name}" : Subject(female);
        string full = intro + (body != null ? " ; " + body : "") + (stateTail != null ? " ; " + pronoun + " " + stateTail : "") + ".";
        string medium = name.Length > 0 ? intro + " ; " + (female ? "une femme" : "un homme") + (stateTail != null ? " ; " + pronoun + " " + stateTail : "") + "." : null;
        string shortName = name.Length > 0 ? intro + " (" + (female ? "une femme" : "un homme") + ")." : null;
        return new[] { full, medium, state, shortName, gender };
    }

    /// <summary>« une femme aux cheveux longs, en tenue de colon », « un homme barbu, chauve… »: what shows of the creator's choices.</summary>
    static string LookWords(CharacterAppearance a)
    {
        if (a == null || !a.IsValid) return null;
        var words = new List<string>();
        if (a.IsFemale)
        {
            words.Add(a.hair == CharacterAppearance.HairLongBraid ? "une femme aux cheveux tressés"
                    : a.hair == CharacterAppearance.HairLongLoose ? "une femme aux cheveux longs"
                    : a.hair == 0 ? "une femme au crâne rasé" : "une femme aux cheveux courts");
        }
        else
        {
            words.Add(a.beard > 0 ? "un homme barbu" : "un homme rasé de près");
            if (a.hair == 0) words.Add("chauve");
            else if (CharacterAppearance.IsLongHair(a.hair)) words.Add("aux cheveux longs");
        }
        words.Add("en tenue de colon");
        return string.Join(", ", words);
    }

    /// <summary>« une lance », « un arc de chasse »... or null (hands free).</summary>
    static string WeaponInHand()
    {
        PlayerWeapon w = PlayerRegistry.LocalWeapon;
        if (w == null || w.Equipped == null) return null;
        if (w.Equipped.kind == WeaponKind.Spear && w.SpearThrown) return null;
        string name = w.Equipped.displayName;
        if (string.IsNullOrEmpty(name)) return "une arme";
        bool feminine = w.Equipped.kind == WeaponKind.Spear || w.Equipped.kind == WeaponKind.Rod;   // une lance, une canne
        return (feminine ? "une " : "un ") + name.ToLowerInvariant();
    }

    static string JoinFrench(List<string> words)
    {
        if (words.Count == 1) return words[0];
        return string.Join(", ", words.GetRange(0, words.Count - 1)) + " et " + words[words.Count - 1];
    }
}

using System;
using System.Globalization;
using System.Text;

/// <summary>Body slots a player chooses in the character creator (GanzSe modular character categories).</summary>
public enum CharacterSlot { Hair, Beard, Eyebrows, Eyes, Nose, Ears, Chest, Arms, Belt, Legs, Feet, Helmet }

/// <summary>
/// Look of a player character (lot mp_perso): name + one part type per slot of the GanzSe modular character
/// + colours. Character side of the save (<see cref="CharacterSaveData.appearanceData"/>), remembered on this
/// machine by <see cref="CharacterStore"/>, sent to the other players as a short code (<see cref="ToCode"/>).
/// Type 0 = no part (bald, shaved). Colours: hair 1-5 (hair, beard and eyebrows), eyes 1-5, outfit 1-3 per piece.
/// Helmet optional, none by default and never drawn at random (realistic settlers); no skin choice.
/// The helmet takes the outfit tint. Body: man or woman (lot perso_femme), the same skeleton and parts, the woman's
/// shape is a « Female » blend shape on every mesh of the pack (<see cref="CharacterBodyShape"/>); a woman wears no beard.
/// </summary>
[Serializable]
public class CharacterAppearance
{
    public const int MaxNameLength = 20;
    public const string DefaultName = "Voyageur";
    const int CodeVersion = 3; // 2: + helmet, 3: + body (version 1 and 2 codes still read: a man)

    /// <summary>Values of <see cref="body"/>.</summary>
    public const int BodyMan = 0, BodyWoman = 1;

    /// <summary>Long hair types added to the pack (« Hair Type 6 / 7 », built by Tools/Claudius/Characters/Corps féminin).</summary>
    public const int HairLongLoose = 6, HairLongBraid = 7;

    public string name = "";

    /// <summary><see cref="BodyMan"/> (default: older saves and codes) or <see cref="BodyWoman"/>.</summary>
    public int body;

    public int hair;
    public int hairColour = 1;
    public int beard;
    public int eyebrows = 1;
    public int eyes = 1;
    public int eyeColour = 1;
    public int nose = 1;
    public int ears = 1;

    public int chest = 1, chestColour = 1;
    public int arms = 1, armsColour = 1;
    public int belt = 1, beltColour = 1;
    public int legs = 1, legsColour = 1;
    public int feet = 1, feetColour = 1;
    public int helmet;

    /// <summary>Category folder of each slot in the GanzSe prefab (index = <see cref="CharacterSlot"/>).</summary>
    public static readonly string[] Categories =
        { "HAIRS", "FACE HAIRS", "EYEBROWS", "EYES", "NOSES", "EARS", "CHESTS", "ARMS", "BELTS", "LEGS", "FEET", "HEADS" };

    public static readonly CharacterSlot[] AllSlots =
    {
        CharacterSlot.Hair, CharacterSlot.Beard, CharacterSlot.Eyebrows, CharacterSlot.Eyes, CharacterSlot.Nose,
        CharacterSlot.Ears, CharacterSlot.Chest, CharacterSlot.Arms, CharacterSlot.Belt, CharacterSlot.Legs, CharacterSlot.Feet,
        CharacterSlot.Helmet
    };

    /// <summary>
    /// Part types offered in the character creator, per slot (index = <see cref="CharacterSlot"/>; null = every
    /// part of the pack). Chosen by the user on the numbered sheet (18 Dec. 2026). The other parts stay in the
    /// pack for the NPCs (guards) and for later (bought, crafted): <see cref="CharacterAppearanceApplier"/> still
    /// applies any of them.
    /// </summary>
    static readonly int[][] CreatorChoices =
    {
        null, null, null, null, null, null,         // hair, beard, eyebrows, eyes, nose, ears
        new[] { 3, 4, 5 },                          // chest
        new[] { 3, 4, 5 },                          // arms
        new[] { 3, 4, 5 },                          // belt
        new[] { 3, 4, 5, 6 },                       // legs
        null,                                       // feet
        new[] { 5 },                                // helmet (the brimmed hat)
    };

    /// <summary>The creator offers this part (type 0 = « none » is decided by <see cref="Optional"/>).</summary>
    public static bool OfferedInCreator(CharacterSlot slot, int type)
    {
        int[] allowed = CreatorChoices[(int)slot];
        return allowed == null || Array.IndexOf(allowed, type) >= 0;
    }

    /// <summary>A woman's character.</summary>
    public bool IsFemale => body == BodyWoman;

    /// <summary>Long hair (shoulder length or braid), not in the GanzSe pack itself.</summary>
    public static bool IsLongHair(int hairType) => hairType == HairLongLoose || hairType == HairLongBraid;

    /// <summary>The slot is offered for this body (a woman has no beard row).</summary>
    public bool SlotAllowed(CharacterSlot slot) => !(IsFemale && slot == CharacterSlot.Beard);

    /// <summary>Changes the body; a woman loses the beard.</summary>
    public void SetBody(int value)
    {
        body = value == BodyWoman ? BodyWoman : BodyMan;
        if (IsFemale) beard = 0;
    }

    /// <summary>A part no longer offered (older character) becomes the first offered one, or none if optional.</summary>
    public void KeepCreatorChoices(CharacterPartCatalog catalog)
    {
        if (body != BodyWoman) body = BodyMan;
        if (IsFemale) beard = 0;
        if (catalog == null) return;
        foreach (CharacterSlot slot in AllSlots)
        {
            int t = TypeOf(slot);
            if (t == 0 || OfferedInCreator(slot, t)) continue;
            int[] offered = catalog.CreatorTypes(slot);
            SetType(slot, Optional(slot) || offered.Length == 0 ? 0 : offered[0]);
        }
    }

    public static string CategoryOf(CharacterSlot slot) => Categories[(int)slot];

    /// <summary>Slots that may be empty (no part).</summary>
    public static bool Optional(CharacterSlot slot) => slot == CharacterSlot.Hair || slot == CharacterSlot.Beard || slot == CharacterSlot.Helmet;

    /// <summary>Outfit pieces (their colour is the outfit tint).</summary>
    public static bool IsOutfit(CharacterSlot slot) => slot >= CharacterSlot.Chest;

    /// <summary>Face slots (the creator zooms on the face for them).</summary>
    public static bool IsFace(CharacterSlot slot) => slot <= CharacterSlot.Ears;

    /// <summary>Name shown and given to the NPCs: « Voyageur » when none (older saves).</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();

    /// <summary>A real look (older saves may give an empty object: every type at 0).</summary>
    public bool IsValid => chest > 0 && legs > 0 && feet > 0;

    // ───────── Per slot ─────────

    public int TypeOf(CharacterSlot slot)
    {
        switch (slot)
        {
            case CharacterSlot.Hair: return hair;
            case CharacterSlot.Beard: return beard;
            case CharacterSlot.Eyebrows: return eyebrows;
            case CharacterSlot.Eyes: return eyes;
            case CharacterSlot.Nose: return nose;
            case CharacterSlot.Ears: return ears;
            case CharacterSlot.Chest: return chest;
            case CharacterSlot.Arms: return arms;
            case CharacterSlot.Belt: return belt;
            case CharacterSlot.Legs: return legs;
            case CharacterSlot.Helmet: return helmet;
            default: return feet;
        }
    }

    public void SetType(CharacterSlot slot, int type)
    {
        switch (slot)
        {
            case CharacterSlot.Hair: hair = type; break;
            case CharacterSlot.Beard: beard = type; break;
            case CharacterSlot.Eyebrows: eyebrows = type; break;
            case CharacterSlot.Eyes: eyes = type; break;
            case CharacterSlot.Nose: nose = type; break;
            case CharacterSlot.Ears: ears = type; break;
            case CharacterSlot.Chest: chest = type; break;
            case CharacterSlot.Arms: arms = type; break;
            case CharacterSlot.Belt: belt = type; break;
            case CharacterSlot.Legs: legs = type; break;
            case CharacterSlot.Helmet: helmet = type; break;
            default: feet = type; break;
        }
    }

    /// <summary>Colour variant of the slot's part (0 = the part has no colour variants: nose, ears).</summary>
    public int ColourOf(CharacterSlot slot)
    {
        switch (slot)
        {
            case CharacterSlot.Hair:
            case CharacterSlot.Beard:
            case CharacterSlot.Eyebrows: return hairColour;
            case CharacterSlot.Eyes: return eyeColour;
            case CharacterSlot.Chest: return chestColour;
            case CharacterSlot.Arms: return armsColour;
            case CharacterSlot.Belt: return beltColour;
            case CharacterSlot.Legs: return legsColour;
            case CharacterSlot.Feet: return feetColour;
            case CharacterSlot.Helmet: return chestColour; // outfit tint
            default: return 0;
        }
    }

    public void SetColour(CharacterSlot slot, int colour)
    {
        switch (slot)
        {
            case CharacterSlot.Hair:
            case CharacterSlot.Beard:
            case CharacterSlot.Eyebrows: hairColour = colour; break;
            case CharacterSlot.Eyes: eyeColour = colour; break;
            case CharacterSlot.Chest: chestColour = colour; break;
            case CharacterSlot.Arms: armsColour = colour; break;
            case CharacterSlot.Belt: beltColour = colour; break;
            case CharacterSlot.Legs: legsColour = colour; break;
            case CharacterSlot.Feet: feetColour = colour; break;
        }
    }

    /// <summary>One tint for the whole outfit (the creator's « Teinte de la tenue »).</summary>
    public int OutfitColour
    {
        get => chestColour;
        set { chestColour = armsColour = beltColour = legsColour = feetColour = value; }
    }

    public CharacterAppearance Clone()
    {
        var c = (CharacterAppearance)MemberwiseClone();
        c.name = name ?? "";
        return c;
    }

    /// <summary>Trims and caps a typed name (empty stays empty: the creator asks for one).</summary>
    public static string CleanName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        text = text.Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        return text.Length > MaxNameLength ? text.Substring(0, MaxNameLength).TrimEnd() : text;
    }

    // ───────── Network code (name left out: the roster carries it) ─────────

    /// <summary>« 3.h.hc.b.eb.e.ec.n.ea.c.cc.a.ac.be.bec.l.lc.f.fc.hm.bo »: short enough for a FixedString64Bytes.</summary>
    public string ToCode()
    {
        var sb = new StringBuilder(48);
        sb.Append(CodeVersion);
        foreach (int v in new[] { hair, hairColour, beard, eyebrows, eyes, eyeColour, nose, ears,
                                  chest, chestColour, arms, armsColour, belt, beltColour, legs, legsColour, feet, feetColour, helmet, body })
            sb.Append('.').Append(v.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static bool TryParseCode(string code, out CharacterAppearance look)
    {
        look = null;
        if (string.IsNullOrEmpty(code)) return false;
        string[] p = code.Split('.');
        int count;
        if (p[0] == "1" && p.Length >= 19) count = 18;
        else if (p[0] == "2" && p.Length >= 20) count = 19;
        else if (p[0] == CodeVersion.ToString(CultureInfo.InvariantCulture) && p.Length >= 21) count = 20;
        else return false;
        var v = new int[20];
        for (int i = 0; i < count; i++)
            if (!int.TryParse(p[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i]) || v[i] < 0 || v[i] > 99) return false;
        look = new CharacterAppearance
        {
            hair = v[0], hairColour = v[1], beard = v[2], eyebrows = v[3], eyes = v[4], eyeColour = v[5], nose = v[6], ears = v[7],
            chest = v[8], chestColour = v[9], arms = v[10], armsColour = v[11], belt = v[12], beltColour = v[13],
            legs = v[14], legsColour = v[15], feet = v[16], feetColour = v[17], helmet = v[18]
        };
        look.SetBody(v[19]);
        return look.IsValid;
    }

    // ───────── Random ─────────

    static readonly string[] MaleNames =
    {
        "Aubin", "Bastien", "Clément", "Firmin", "Hector", "Jules", "Mathis", "Noé", "Quentin", "Siméon",
        "Thibault", "Victor", "Anselme", "Corentin", "Eudes", "Gaspard", "Lucien"
    };

    static readonly string[] FemaleNames =
    {
        "Élise", "Garance", "Isaure", "Léonie", "Odile", "Pernelle", "Rose", "Ursule", "Blanche", "Daphné",
        "Flore", "Hortense", "Margot", "Aliénor", "Clémence", "Maëlle", "Solène"
    };

    /// <summary>A first name for a man (<paramref name="female"/> false) or a woman.</summary>
    public static string RandomName(System.Random rng, bool female)
    {
        string[] pool = female ? FemaleNames : MaleNames;
        return pool[rng.Next(pool.Length)];
    }

    public static string RandomName(System.Random rng) => RandomName(rng, rng.Next(2) == 1);

    /// <summary>
    /// A plausible settler: one tint for the whole outfit, the same colour for hair, beard and eyebrows,
    /// bald / bearded with the NPCs' odds. <paramref name="catalog"/> gives the types the pack really has.
    /// <paramref name="body"/>: <see cref="BodyMan"/>, <see cref="BodyWoman"/>, or -1 = either. A woman is never
    /// bald nor bearded; long hair stays a woman's draw (a man may still pick it in the creator).
    /// </summary>
    public static CharacterAppearance CreateRandom(System.Random rng, CharacterPartCatalog catalog, float baldChance = 0.1f, float beardChance = 0.4f, int body = -1)
    {
        var a = new CharacterAppearance();
        a.body = body == BodyWoman || (body < 0 && rng.Next(2) == 1) ? BodyWoman : BodyMan;
        foreach (CharacterSlot slot in AllSlots)
        {
            int[] types = catalog != null ? catalog.CreatorTypes(slot) : null;
            int type = types != null && types.Length > 0 ? types[rng.Next(types.Length)] : 1;
            a.SetType(slot, type);
        }
        a.helmet = 0; // never at random: a settler, not a soldier
        int[] hairs = catalog != null ? catalog.CreatorTypes(CharacterSlot.Hair) : null;
        if (hairs != null && hairs.Length > 0)
        {
            int[] wanted = Array.FindAll(hairs, t => a.IsFemale ? IsLongHair(t) : !IsLongHair(t));
            bool longHair = a.IsFemale && rng.NextDouble() < 0.5;
            if (!a.IsFemale || longHair)
            {
                if (wanted.Length > 0) a.hair = wanted[rng.Next(wanted.Length)];
            }
            else if (IsLongHair(a.hair))
            {
                int[] shortHairs = Array.FindAll(hairs, t => !IsLongHair(t));
                if (shortHairs.Length > 0) a.hair = shortHairs[rng.Next(shortHairs.Length)];
            }
        }
        if (!a.IsFemale && rng.NextDouble() < baldChance) a.hair = 0;
        if (a.IsFemale || rng.NextDouble() >= beardChance) a.beard = 0;
        a.hairColour = Pick(rng, catalog?.Colours(CharacterSlot.Hair), 5);
        a.eyeColour = Pick(rng, catalog?.Colours(CharacterSlot.Eyes), 5);
        a.OutfitColour = Pick(rng, catalog?.Colours(CharacterSlot.Chest), 3);
        return a;
    }

    static int Pick(System.Random rng, int[] values, int fallbackMax)
    {
        if (values == null || values.Length == 0) return rng.Next(1, fallbackMax + 1);
        return values[rng.Next(values.Length)];
    }
}

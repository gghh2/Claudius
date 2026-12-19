using System.Collections.Generic;

/// <summary>
/// Is an NPC a woman (lot perso_femme)? NPCs are named by the AI (WorldNPCPopulator) and saved by name, without a
/// gender: it is read, in this order, from the first name (pools of <see cref="NPCNames"/> and a list of common
/// first names), then from the role and description (« elle », « herboriste », « fermière »…, <see cref="NPCNames.GuessGender"/>),
/// then from the ending of the first name (« -a », « -ette », « -ine »…). Same answer on every machine and after a load.
/// Used for the body (<see cref="NPCAppearance"/>) and for the prompts (« une femme » / « un homme »).
/// </summary>
public static class NPCGender
{
    static readonly Dictionary<string, bool> cache = new Dictionary<string, bool>();

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => cache.Clear();

    // Common first names the AI gives (keys of NPCNames.Key: lower case, no accents).
    static readonly HashSet<string> Women = new HashSet<string>
    {
        "ana", "anna", "oriane", "elise", "elisa", "marie", "maria", "sofia", "sophie", "lucia", "lucie", "camille", "claire",
        "chloe", "emma", "lea", "ines", "nadia", "amina", "fatima", "yasmine", "leila", "layla", "aiko", "yuki", "hana", "mei",
        "lin", "ngozi", "adaeze", "chioma", "sigrid", "astrid", "freya", "helga", "ingrid", "karin", "maja", "zofia", "agnieszka",
        "katarzyna", "beatriz", "fernanda", "luana", "camila", "isabela", "gabriela", "mariana", "paola", "giulia", "chiara",
        "francesca", "elena", "irina", "olga", "tatiana", "svetlana", "tamari", "aroha", "malia", "noelani", "leilani",
        "siobhan", "aoife", "niamh", "maeve", "fiona", "eilidh", "morag", "isla", "ailsa", "rose", "rosa", "garance", "isaure",
        "leonie", "odile", "pernelle", "ursule", "blanche", "daphne", "flore", "hortense", "margot", "alienor", "clemence",
        "maelle", "solene", "jeanne", "louise", "alice", "julie", "manon", "pauline", "helene", "agathe", "berthe", "mathilde",
        "adele", "celeste", "colette", "josephine", "marguerite", "simone", "yvonne", "zoe", "lola", "nora", "sara", "sarah",
        "esther", "ruth", "miriam", "rachel", "hawa", "aminata", "awa", "fatou", "mariam", "zainab", "amara", "efua", "akosua",
        "abena", "ama", "esi", "adwoa", "wanjiru", "achieng", "njeri", "selam", "tsion", "hiwot", "meron", "saba", "priya",
        "anjali", "kavya", "lakshmi", "meera", "sunita", "nilufar", "shirin", "parisa", "roya", "mahsa", "elif", "ayse", "zeynep",
        "defne", "esra", "thuy", "linh", "lan", "mai", "huong", "kalani", "nalani", "itziar", "amaia", "nerea", "ainhoa",
        "ximena", "guadalupe", "lupita", "dolores", "carmen", "pilar", "consuelo", "inga", "liv", "solveig", "kaisa", "aino",
        "helmi", "tuuli", "katerina", "eleni", "despina", "athena", "dimitra", "maryam", "salma", "nour", "rania", "dalia"
    };

    static readonly HashSet<string> Men = new HashSet<string>
    {
        "luca", "nikola", "nicola", "andrea", "joshua", "ilya", "mustafa", "musa", "issa", "kostya", "sasha", "misha",
        "elia", "jonah", "noa", "jean", "pierre", "antoine", "jerome", "philippe", "maxime", "baptiste", "theophile", "aurele",
        "gaspard", "lucien", "jules", "aubin", "bastien", "clement", "firmin", "hector", "mathis", "noe", "quentin", "simeon",
        "thibault", "victor", "anselme", "corentin", "eudes", "kenji", "hiroshi", "takeshi", "emeka", "chidi", "kwame", "kofi",
        "kojo", "yaw", "jose", "joao", "tiago", "mateus", "pedro", "diego", "pablo", "javier", "iker", "mikel", "aitor", "andre",
        "rene", "dominique", "gabriel", "raphael", "michel", "ange", "jesse", "seydou", "moussa", "oumar", "ali",
        "hamza", "omar", "karim", "youssef", "mehdi", "dara", "reza", "ahmad", "ivan", "dmitri", "piotr", "pawel", "jakub",
        "tomasz", "lars", "erik", "olaf", "bjorn", "sven", "einar", "gunnar", "ragnar", "aleksi", "mikko", "juha", "eero"
    };

    /// <summary>True when the NPC is a woman.</summary>
    public static bool IsFemale(NPC npc)
    {
        if (npc == null) return false;
        return IsFemale(npc.npcName, (npc.npcRole ?? "") + " " + (npc.npcDescription ?? ""));
    }

    /// <summary>True when <paramref name="fullName"/> (with <paramref name="roleAndDescription"/>) names a woman.</summary>
    public static bool IsFemale(string fullName, string roleAndDescription)
    {
        string key = (fullName ?? "") + "|" + (roleAndDescription ?? "");
        if (cache.TryGetValue(key, out bool known)) return known;
        bool female = Guess(fullName, roleAndDescription);
        if (cache.Count > 2000) cache.Clear();
        cache[key] = female;
        return female;
    }

    /// <summary>« une femme » or « un homme ».</summary>
    public static string Label(NPC npc) => IsFemale(npc) ? "une femme" : "un homme";

    /// <summary>The description given to the chat prompt, opened by the gender (« Une femme. Herboriste… »).</summary>
    public static string DescribeForPrompt(NPC npc)
    {
        if (npc == null) return "";
        string d = (npc.npcDescription ?? "").Trim();
        string g = IsFemale(npc) ? "Une femme." : "Un homme.";
        return d.Length > 0 ? g + " " + d : g;
    }

    static bool Guess(string fullName, string hint)
    {
        char byPool = NPCNames.GenderOfFirstName(fullName);
        if (byPool != 'n') return byPool == 'f';
        string first = NPCNames.FirstNameKey(fullName);
        if (Women.Contains(first)) return true;
        if (Men.Contains(first)) return false;
        char byText = NPCNames.GuessGender(hint);
        if (byText != 'n') return byText == 'f';
        return FeminineEnding(first);
    }

    static bool FeminineEnding(string first)
    {
        if (first.Length < 3) return false;
        string[] endings = { "a", "ette", "ine", "elle", "ie", "ise", "ia", "ya", "anne", "enne" };
        foreach (string e in endings)
            if (first.EndsWith(e)) return true;
        return false;
    }
}

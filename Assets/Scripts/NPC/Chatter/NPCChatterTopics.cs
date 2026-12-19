using System.Collections.Generic;

/// <summary>
/// What two NPCs can really talk about when no news changes hands: what they lived today (day log:
/// chores, hunt, a beast seen, a raid), and the state of their hamlet's stores. Every subject is a
/// true fact of the world, so the AI lines and the templates never need to invent one (ADR 0002).
/// The weather is a subject too when it is worth a word (storm, downpour, heat, the rains late: <see cref="WeatherSystem.ChatterTopic"/>),
/// and the AI prompt always gets the sky and its trend (<see cref="WeatherSystem.ChatterFact"/>).
/// </summary>
public static class NPCChatterTopics
{
    public enum Kind { None, StoresShort, StoresFull, Lived, Weather }

    public struct Topic
    {
        public Kind kind;
        /// <summary>Third person fact (« le bois manque à La Grange », « a chassé un lapin »).</summary>
        public string text;
        /// <summary>Who lived it (Lived), else null.</summary>
        public string who;
        public bool Any => kind != Kind.None && !string.IsNullOrEmpty(text);
    }

    const float FullLevel = 0.8f;

    /// <summary>A real subject for <paramref name="speaker"/> and <paramref name="listener"/>, or a topic with <see cref="Topic.Any"/> false.</summary>
    public static Topic Pick(NPCRoutine speaker, NPCRoutine listener)
    {
        var options = new List<Topic>(4);
        AddLived(options, speaker);
        AddLived(options, listener);
        AddStores(options, speaker);
        AddWeather(options);
        if (options.Count == 0) return default;
        return options[UnityEngine.Random.Range(0, options.Count)];
    }

    /// <summary>Every true fact the two share, one per line, for the AI prompt (never empty-handed: may return null).</summary>
    public static string Facts(NPCRoutine a, NPCRoutine b)
    {
        var lines = new List<string>();
        string la = Lived(a), lb = Lived(b);
        if (la != null) lines.Add($"aujourd'hui, A {la}");
        if (lb != null) lines.Add($"aujourd'hui, B {lb}");
        string stores = StoresNote(a);
        if (stores != null) lines.Add(stores);
        string weather = WeatherSystem.ChatterFact();
        if (weather != null) lines.Add(weather);
        return lines.Count > 0 ? string.Join(" ; ", lines) : null;
    }

    static void AddLived(List<Topic> options, NPCRoutine r)
    {
        string lived = Lived(r);
        if (lived != null) options.Add(new Topic { kind = Kind.Lived, text = lived, who = r.NpcName });
    }

    static void AddWeather(List<Topic> options)
    {
        string w = WeatherSystem.ChatterTopic();
        if (w != null) options.Add(new Topic { kind = Kind.Weather, text = w });
    }

    static void AddStores(List<Topic> options, NPCRoutine r)
    {
        if (r == null) return;
        HamletStores store = HamletStores.Get(r.HamletZoneId);
        if (store == null) return;
        string hamlet = HamletLabel.Of(store.ZoneId);
        string shortage = store.Describe();
        if (shortage != null)
        {
            // « le bois manque, les vivres sont bas » → the first one only.
            string first = shortage.Split(',')[0].Trim();
            options.Add(new Topic { kind = Kind.StoresShort, text = hamlet != null ? $"{first} à {hamlet}" : first });
            return;
        }
        bool full = true;
        foreach (HamletResource res in HamletStores.Resources)
            if (res != HamletResource.Hides && store.Level01(res) < FullLevel) { full = false; break; }
        if (full)
            options.Add(new Topic { kind = Kind.StoresFull, text = hamlet != null ? $"les réserves sont pleines à {hamlet}" : "les réserves sont pleines" });
    }

    static string StoresNote(NPCRoutine r)
    {
        var options = new List<Topic>(1);
        AddStores(options, r);
        return options.Count > 0 ? options[0].text : null;
    }

    /// <summary>The most telling line of today's log (notable first), not the chats themselves.</summary>
    static string Lived(NPCRoutine r)
    {
        if (r == null) return null;
        NPCDayLog log = NPCDayLogs.Get(r.NpcName);
        if (log == null) return null;
        foreach (string line in log.Highlights(NPCDayLogs.Now, 4))
        {
            if (string.IsNullOrEmpty(line) || line.StartsWith("a discuté") || line.StartsWith("a bavardé") || line.StartsWith("a bu")) continue;
            return line;
        }
        return null;
    }
}

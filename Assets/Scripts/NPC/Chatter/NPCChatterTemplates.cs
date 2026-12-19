using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Short French lines for NPCs chatting near the player, built from the news they swap
/// (<see cref="NPCFact"/>), else from what they really lived today or their hamlet's stores
/// (<see cref="NPCChatterTopics"/>), else small talk. Up to four lines that follow each other
/// (A, B, A, B). No AI: always available, and the fallback of <see cref="NPCChatterAI"/>.
/// Familiar register (tutoiement), rustic, never sci-fi.
/// </summary>
public static class NPCChatterTemplates
{
    /// <summary>Lines said in turn: speaker, listener, speaker, listener (third and fourth may be null).</summary>
    public struct Exchange
    {
        public string first, reply, third, fourth;

        public int Count => third == null ? 2 : fourth == null ? 3 : 4;

        public string Line(int i) => i == 0 ? first : i == 1 ? reply : i == 2 ? third : fourth;

        /// <summary>Keeps <paramref name="lines"/> lines at most (2 to 4).</summary>
        public Exchange Trim(int lines)
        {
            if (lines < 4) fourth = null;
            if (lines < 3) third = null;
            return this;
        }
    }

    // {0} = the fact text, its first letter lowered (« le bois manque à « La Grange » »).
    static readonly string[] ShortageOpeners =
    {
        "Tu as entendu ? {0}.", "Il paraît que {0}.", "Mauvaise nouvelle : {0}.", "On me l'a dit ce matin : {0}.",
    };
    static readonly string[] ShortageReplies =
    {
        "Ah ? Je passerai voir.", "Ça n'arrange personne.", "On devrait leur porter un coup de main.",
        "Faudra s'organiser, alors.", "Espérons que ça ne dure pas.",
    };
    static readonly string[] ShortageFollowUps =
    {
        "Si chacun en rapporte un peu, ça ira.", "Faudrait que quelqu'un s'y mette avant ce soir.",
        "Je dirai aux autres de garder l'œil dessus.", "On a connu pire, mais quand même.",
    };
    static readonly string[] ShortageClosings =
    {
        "Je m'en occupe demain matin.", "Compte sur moi.", "Bon, j'y retourne.", "On en reparle au feu.",
    };
    // Weather (SPEC_meteo §4.3): {0} = « l'orage qui gronde », « la pluie qui ne s'arrête pas », « cette chaleur écrasante »...
    static readonly string[] WeatherOpeners =
    {
        "Tu as vu {0} ?", "Eh ben, {0}...", "Je n'aime pas trop {0}.", "Tu entends ? {0}.",
    };
    static readonly string[] WeatherReplies =
    {
        "Ça, on peut le dire.", "Faut faire avec.", "Les anciens disent que ça ne dure jamais.", "Mieux vaut rester à l'abri.",
    };
    static readonly string[] WeatherFollowUps =
    {
        "Pense à rentrer le bois.", "Les bêtes aussi se terrent, va.", "Les pêcheurs ne sortiront pas de sitôt.", "On verra demain.",
    };
    static readonly string[] WeatherClosings =
    {
        "Allez, je rentre.", "Couvre-toi bien.", "On en reparle au feu.", "Bon, à plus tard.",
    };
    static readonly string[] SurplusOpeners =
    {
        "Bonne nouvelle : {0}.", "Tu savais ? {0}.", "Au moins, {0}.",
    };
    static readonly string[] SurplusReplies =
    {
        "Tant mieux, ça pourra servir.", "On pourrait leur en demander.", "Voilà qui fait plaisir.",
    };
    static readonly string[] SurplusFollowUps =
    {
        "Faut en profiter tant que ça dure.", "Ça nous fera passer quelques jours tranquilles.", "Pour une fois que ça sourit.",
    };
    static readonly string[] SurplusClosings =
    {
        "Ouais. Profitons-en.", "Faudra pas gaspiller, quand même.", "Ça mérite un bon repas ce soir.",
    };
    static readonly string[] SightingOpeners =
    {
        "Fais attention : {0}.", "J'aime pas ça : {0}.", "Tu as vu ? {0}.", "Méfie-toi, {0}.",
    };
    static readonly string[] SightingReplies =
    {
        "Je garderai l'œil ouvert.", "Brr... Je ferai le détour.", "Merci de prévenir.", "On ne sort plus seul, alors.",
    };
    static readonly string[] SightingFollowUps =
    {
        "Garde ta lance pas loin.", "Les gardes devraient être prévenus.", "Pas la peine de traîner dehors à la nuit.",
    };
    static readonly string[] SightingClosings =
    {
        "Toi aussi, fais attention.", "Je le dirai aux miens.", "On fera des tours de garde, s'il le faut.",
    };
    static readonly string[] EventOpeners =
    {
        "Tu connais la dernière ? {0}.", "On raconte que {0}.", "Figure-toi que {0}.",
    };
    static readonly string[] EventReplies =
    {
        "Sans blague ?", "Il a eu de la chance.", "Pas étonnant, il traîne partout.",
    };
    static readonly string[] EventFollowUps =
    {
        "C'est ce qu'on m'a dit, en tout cas.", "Je te raconte comme on me l'a raconté.", "Ça fera de quoi parler ce soir.",
    };
    static readonly string[] EventClosings =
    {
        "Faudra que je voie ça.", "Ah, ce monde...", "Tu me raconteras la suite.",
    };

    // Lived today (« j'ai travaillé au potager »): the speaker tells, the listener reacts.
    static readonly string[] LivedOpeners = { "Quelle journée... {0}.", "Ouf. {0}.", "Tu sais quoi ? {0}.", "Pas chômé, moi : {0}." };
    static readonly string[] LivedReplies = { "Ça se voit, tu as l'air crevé.", "Pas mal, dis donc.", "Et ça a donné quoi ?", "Bien joué." };
    static readonly string[] LivedFollowUps = { "Demain, rebelote.", "Au moins c'est fait.", "Ça sert le hameau, c'est l'essentiel." };
    static readonly string[] LivedClosingsWithOwn = { "Moi, {0}.", "De mon côté, {0}.", "Et moi, {0}." };
    static readonly string[] LivedClosings = { "Repose-toi un peu, alors.", "Tu l'as bien mérité.", "On se voit au feu." };

    // Small talk when no news changes hands, by moment of the day.
    static readonly string[] MorningTalk = { "Bien dormi ?", "Belle matinée, hein ?", "Déjà debout ?" };
    static readonly string[] DayTalk = { "Ça avance, ton travail ?", "Il fait bon aujourd'hui.", "Tu as mangé ?" };
    static readonly string[] EveningTalk = { "Le feu prend bien, ce soir.", "Longue journée, hein ?", "On veille encore un peu ?" };
    static readonly string[] NightTalk = { "Tu entends ce bruit, là-bas ?", "Il se fait tard.", "Encore une nuit fraîche." };
    static readonly string[] SmallTalkReplies =
    {
        "Ça va, ça va.", "Pas trop mal.", "Comme tous les jours.", "On fait aller.", "Oui, on n'est pas mal ici.",
    };
    static readonly string[] SmallTalkFollowUps = { "Et les tiens, ça va ?", "Tu restes au hameau, demain ?", "Pas de souci de ton côté ?" };
    static readonly string[] SmallTalkClosings = { "Rien à signaler.", "Ça va, on tient le coup.", "On fait avec, comme toujours." };

    /// <summary>
    /// Lines for <paramref name="speakerTold"/> (what the speaker passed on) and
    /// <paramref name="listenerTold"/> (what the listener passed back). Uses the speaker's news first,
    /// then <paramref name="topic"/>, then small talk (with the listener's real day when there is one).
    /// </summary>
    public static Exchange Build(IReadOnlyList<NPCFact> speakerTold, IReadOnlyList<NPCFact> listenerTold,
                                 string listenerDayHighlight, NPCChatterTopics.Topic topic = default, string speakerName = null)
    {
        NPCFact fact = First(speakerTold) ?? First(listenerTold);
        if (fact != null) return FromFact(fact, First(listenerTold) != fact ? First(listenerTold) : null);
        if (topic.Any) return FromTopic(topic, speakerName, listenerDayHighlight);

        float hour = HourOfDay();
        var talk = new Exchange
        {
            first = Pick(SmallTalkFor(hour)), reply = Pick(SmallTalkReplies),
            third = Pick(SmallTalkFollowUps), fourth = Pick(SmallTalkClosings),
        };
        // « Ça avance, ton travail ? » → the listener's real day when there is one.
        string lived = FirstPerson(listenerDayHighlight);
        if (lived != null && hour >= 10f && hour < 23f && Random.value < 0.6f)
            talk.reply = "Oh, " + lived + ".";
        return talk;
    }

    static Exchange FromFact(NPCFact fact, NPCFact listenerFact)
    {
        string body = LowerFirst(fact.text);
        Exchange e;
        switch (fact.kind)
        {
            case NPCFactKind.Shortage: e = Lines(ShortageOpeners, ShortageReplies, ShortageFollowUps, ShortageClosings, body); break;
            case NPCFactKind.Surplus: e = Lines(SurplusOpeners, SurplusReplies, SurplusFollowUps, SurplusClosings, body); break;
            case NPCFactKind.Sighting: e = Lines(SightingOpeners, SightingReplies, SightingFollowUps, SightingClosings, body); break;
            default: e = Lines(EventOpeners, EventReplies, EventFollowUps, EventClosings, body); break;
        }
        // The listener had news too: it ends with it.
        if (listenerFact != null) e.fourth = UpperFirst("Et moi, j'ai entendu dire que " + LowerFirst(listenerFact.text) + ".");
        return e;
    }

    static Exchange FromTopic(NPCChatterTopics.Topic topic, string speakerName, string listenerDayHighlight)
    {
        string body = LowerFirst(topic.text);
        switch (topic.kind)
        {
            case NPCChatterTopics.Kind.StoresShort:
                return Lines(ShortageOpeners, ShortageReplies, ShortageFollowUps, ShortageClosings, body);
            case NPCChatterTopics.Kind.StoresFull:
                return Lines(SurplusOpeners, SurplusReplies, SurplusFollowUps, SurplusClosings, body);
            case NPCChatterTopics.Kind.Weather:
                return Lines(WeatherOpeners, WeatherReplies, WeatherFollowUps, WeatherClosings, body);
        }
        // Lived: said by whoever lived it; when the listener lived it, the speaker asks.
        string mine = FirstPerson(topic.text);
        if (mine == null) return Build(null, null, listenerDayHighlight);
        bool speakerLived = speakerName == null || topic.who == speakerName;
        var e = new Exchange();
        if (speakerLived)
        {
            e.first = Format(Pick(LivedOpeners), mine);
            e.reply = Pick(LivedReplies);
            e.third = Pick(LivedFollowUps);
            string theirs = FirstPerson(listenerDayHighlight);
            e.fourth = theirs != null && theirs != mine ? UpperFirst(Format(Pick(LivedClosingsWithOwn), theirs)) : Pick(LivedClosings);
        }
        else
        {
            e.first = Pick(new[] { "Alors, ta journée ?", "Tu as fait quoi, aujourd'hui ?", "Ça a été, aujourd'hui ?" });
            e.reply = UpperFirst(mine) + ".";
            e.third = Pick(new[] { "Pas mal, dis donc.", "Eh ben, tu n'as pas chômé.", "Bien. Ça sert le hameau." });
            e.fourth = Pick(LivedFollowUps);
        }
        return e;
    }

    static Exchange Lines(string[] openers, string[] replies, string[] followUps, string[] closings, string body)
    {
        string line = Format(Pick(openers), body);
        return new Exchange { first = UpperFirst(line), reply = Pick(replies), third = Pick(followUps), fourth = Pick(closings) };
    }

    /// <summary>« Tu as vu ? {0}. » with a capital after « ? » and « ... » (not after « : »).</summary>
    static string Format(string pattern, string body)
    {
        string line = string.Format(pattern, body);
        return QuestionThenLower.Replace(line, m => m.Groups[1].Value + char.ToUpperInvariant(m.Groups[2].Value[0]));
    }

    static readonly System.Text.RegularExpressions.Regex QuestionThenLower =
        new System.Text.RegularExpressions.Regex(@"([?.] )(\p{Ll})");

    /// <summary>
    /// Day-log line (« a travaillé au potager (environ 3 h) ») said by the NPC itself:
    /// « j'ai travaillé au potager ». Null when it does not start with a known verb.
    /// </summary>
    public static string FirstPerson(string logLine)
    {
        if (string.IsNullOrEmpty(logLine)) return null;
        string s = System.Text.RegularExpressions.Regex.Replace(logLine, @"\s*\([^)]*\)", "").Trim().TrimEnd('.');
        if (s.StartsWith("a ")) s = "j'ai " + s.Substring(2);
        else if (s.StartsWith("est ")) s = "je suis " + s.Substring(4);
        else if (s.StartsWith("n'a ")) s = "je n'ai " + s.Substring(4);
        else return null;
        string padded = " " + s + " ";
        padded = padded.Replace(" son ", " mon ").Replace(" sa ", " ma ").Replace(" ses ", " mes ")
                       .Replace(" chez lui", " chez moi").Replace(" chez elle", " chez moi");
        return padded.Trim();
    }

    static string[] SmallTalkFor(float hour)
    {
        if (hour >= 5f && hour < 10f) return MorningTalk;
        if (hour >= 10f && hour < 18f) return DayTalk;
        if (hour >= 18f && hour < 23f) return EveningTalk;
        return NightTalk;
    }

    static float HourOfDay() => GameClock.Instance != null ? GameClock.Instance.HourOfDay : 12f;

    static NPCFact First(IReadOnlyList<NPCFact> facts) => facts != null && facts.Count > 0 ? facts[0] : null;

    static string Pick(string[] options) => options[Random.Range(0, options.Length)];

    static string LowerFirst(string s) =>
        string.IsNullOrEmpty(s) || s[0] == '«' ? s ?? "" : char.ToLowerInvariant(s[0]) + s.Substring(1);

    static string UpperFirst(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
}

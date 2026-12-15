using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Two short French lines for NPCs chatting near the player, built from the news they swap
/// (<see cref="NPCFact"/>), or small talk when they have none. No AI: always available, and the
/// fallback of <see cref="NPCChatterAI"/>. Familiar register (tutoiement), rustic, never sci-fi.
/// </summary>
public static class NPCChatterTemplates
{
    /// <summary>Line said by the speaker, then the listener's reply.</summary>
    public struct Exchange
    {
        public string first, reply;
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
    static readonly string[] SurplusOpeners =
    {
        "Bonne nouvelle : {0}.", "Tu savais ? {0}.", "Au moins, {0}.",
    };
    static readonly string[] SurplusReplies =
    {
        "Tant mieux, ça pourra servir.", "On pourrait leur en demander.", "Voilà qui fait plaisir.",
    };
    static readonly string[] SightingOpeners =
    {
        "Fais attention : {0}.", "J'aime pas ça : {0}.", "Tu as vu ? {0}.", "Méfie-toi, {0}.",
    };
    static readonly string[] SightingReplies =
    {
        "Je garderai l'œil ouvert.", "Brr... Je ferai le détour.", "Merci de prévenir.", "On ne sort plus seul, alors.",
    };
    static readonly string[] EventOpeners =
    {
        "Tu connais la dernière ? {0}.", "On raconte que {0}.", "Figure-toi que {0}.",
    };
    static readonly string[] EventReplies =
    {
        "Sans blague ?", "Il a eu de la chance.", "Pas étonnant, il traîne partout.",
    };

    // Small talk when no news changes hands, by moment of the day.
    static readonly string[] MorningTalk = { "Bien dormi ?", "Belle matinée, hein ?", "Déjà debout ?" };
    static readonly string[] DayTalk = { "Ça avance, ton travail ?", "Il fait bon aujourd'hui.", "Tu as mangé ?" };
    static readonly string[] EveningTalk = { "Le feu prend bien, ce soir.", "Longue journée, hein ?", "On veille encore un peu ?" };
    static readonly string[] NightTalk = { "Tu entends ce bruit, là-bas ?", "Il se fait tard.", "Encore une nuit fraîche." };
    static readonly string[] SmallTalkReplies =
    {
        "Ça va, ça va.", "Pas trop mal.", "Comme tous les jours.", "On fait aller.", "Oui, on n'est pas mal ici.",
    };

    /// <summary>
    /// Lines for <paramref name="speakerTold"/> (what the speaker passed on) and
    /// <paramref name="listenerTold"/> (what the listener passed back). Uses the speaker's news first.
    /// </summary>
    public static Exchange Build(IReadOnlyList<NPCFact> speakerTold, IReadOnlyList<NPCFact> listenerTold, string listenerDayHighlight)
    {
        NPCFact fact = First(speakerTold) ?? First(listenerTold);
        if (fact != null) return FromFact(fact);

        var talk = new Exchange { first = Pick(SmallTalkFor(HourOfDay())), reply = Pick(SmallTalkReplies) };
        // « Ça avance, ton travail ? » → the listener's real day when there is one.
        string lived = FirstPerson(listenerDayHighlight);
        float hour = HourOfDay();
        if (lived != null && hour >= 10f && hour < 23f && Random.value < 0.6f)
            talk.reply = "Oh, " + lived + ".";
        return talk;
    }

    static Exchange FromFact(NPCFact fact)
    {
        string body = LowerFirst(fact.text);
        switch (fact.kind)
        {
            case NPCFactKind.Shortage: return Pair(ShortageOpeners, ShortageReplies, body);
            case NPCFactKind.Surplus: return Pair(SurplusOpeners, SurplusReplies, body);
            case NPCFactKind.Sighting: return Pair(SightingOpeners, SightingReplies, body);
            default: return Pair(EventOpeners, EventReplies, body);
        }
    }

    static Exchange Pair(string[] openers, string[] replies, string body)
    {
        string line = string.Format(Pick(openers), body);
        // A capital after « ? » (« Tu as vu ? Un vélociraptor... »), not after « : ».
        line = QuestionThenLower.Replace(line, m => m.Groups[1].Value + char.ToUpperInvariant(m.Groups[2].Value[0]));
        return new Exchange { first = UpperFirst(line), reply = Pick(replies) };
    }

    static readonly System.Text.RegularExpressions.Regex QuestionThenLower =
        new System.Text.RegularExpressions.Regex(@"(\? )(\p{Ll})");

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

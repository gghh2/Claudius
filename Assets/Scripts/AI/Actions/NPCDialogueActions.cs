using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Dialogue actions (BUG-20261215-144405): when the NPC's chat reply invites the traveller to follow,
/// to sit, or hands him something, the game does it. Architecture B2: the chat never acts; this
/// separate, single-task call reads the reply and answers three fixed lines (SUIVRE / ASSEOIR / DONNER).
/// Robust with a small local model: the call only runs when the reply holds an action word, and every
/// « oui » must be backed by the words of the reply itself (a gift must name the item, which must be a
/// real offer of <see cref="NPCGifts"/>). Execution: <see cref="NPCRoutine.StartHostWalk"/>,
/// <see cref="NPCRoutine.StartHostSitHere"/>, <see cref="NPCGifts.TryGive"/>.
/// </summary>
public static class NPCDialogueActions
{
    const float Temperature = 0.1f;
    const int MaxTokens = 30;
    // Seconds to read the reply (typing included) before a « suivez-moi » closes the dialogue.
    const float CloseDelayBase = 2.5f, CloseDelayPerChar = 0.03f, CloseDelayMax = 9f;
    /// <summary>A food gift from the quest analysis within this many seconds is the same gift (no second one).</summary>
    const float SameTurnGiftSeconds = 15f;

    // Matched on the normalised reply (lower case, no accents).
    static readonly Regex FollowWords = new Regex(@"\b(suivez|suis moi|suivre|venez avec|viens avec|accompagnez moi|par ici|venez par|allons|je vous emmene|je vous conduis|je vous montre le chemin|viens par|je t emmene|je te conduis|je te montre le chemin)\b");
    static readonly Regex SitWords = new Regex(@"\b(asseyez|assoyez|asseyons|assoyons|assieds|assois|asseoir|assis|assise|installez vous|installons nous|prenez place|prenons place)\b");
    static readonly Regex GiveWords = new Regex(@"\b(tenez|tiens|voici|voila|prenez|prends|je vous (donne|offre|donnerai|offrirai)|je te (donne|donnerai)|je t (offre|offrirai|en offre|en donne)|offrir|offert|cadeau|pour vous|pour toi|goutez|goute|gouter|essayez|essayer|essaie|essaye|buvez|mangez|mange|gardez)\b");
    // « Asseyons-nous près du feu » said away from the fire: a walk to it.
    static readonly Regex ByTheFire = new Regex(@"\b(pres|autour|aupres) du feu\b|\bau coin du feu\b");
    static readonly Regex Line = new Regex(@"(SUIVRE|ASSEOIR|DONNER)\s*[:=]\s*([^\r\n]*)", RegexOptions.IgnoreCase);

    public struct Plan
    {
        public bool follow;
        public bool sit;
        public string giftId;   // null: none
        public bool Any => follow || sit || giftId != null;
    }

    /// <summary>Cheap gate before any call: does the reply hold an action word at all?</summary>
    public static bool MayAct(string reply)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        return FollowWords.IsMatch(r) || SitWords.IsMatch(r) || GiveWords.IsMatch(r);
    }

    /// <summary>
    /// Reads the reply of <paramref name="npcData"/> (after <paramref name="playerMessage"/>) and carries out
    /// the actions it really announces. Runs on <paramref name="host"/> (AIDialogueManager).
    /// </summary>
    public static IEnumerator Analyze(MonoBehaviour host, NPCData npcData, string playerMessage, string reply)
    {
        if (npcData == null || string.IsNullOrWhiteSpace(reply) || !MayAct(reply)) yield break;
        if (AIService.Provider == null || !AIService.Provider.IsConfigured) yield break;
        NPCRoutine routine = NPCRoutine.Find(npcData.name);
        NPC npc = routine != null ? routine.GetComponent<NPC>() : FindNpc(npcData.name);
        if (npc == null) yield break;
        List<NPCGifts.Offer> offers = NPCGifts.Available(npc);

        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system", SystemPrompt(offers)),
            new OpenAIMessage("user", $"Message du voyageur : « {playerMessage ?? "(il s'approche)"} »\nRéplique du PNJ : « {reply} »"),
        };
        string raw = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        yield return host.StartCoroutine(AIService.Provider.Complete(new AIRequest(messages, Temperature, MaxTokens), r =>
        {
            if (r != null && r.success) raw = r.text;
        }));
        if (raw == null) yield break;

        Plan plan = Validate(Parse(raw, offers), reply, offers);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[NPCAction] {npcData.name} ({watch.Elapsed.TotalSeconds:N1} s) : « {raw.Replace('\n', ' ')} » -> " +
                      $"suivre={plan.follow} asseoir={plan.sit} donner={plan.giftId ?? "non"}");
        if (plan.Any) Execute(host, npc, routine, plan, reply);
    }

    static string SystemPrompt(List<NPCGifts.Offer> offers)
    {
        var sb = new StringBuilder(
            "Tu analyses la dernière réplique d'un PNJ dans un jeu. Dans CETTE réplique, le PNJ fait-il maintenant une de ces actions envers le voyageur ?\n" +
            "- SUIVRE : il lui demande de le suivre ou de venir avec lui jusqu'à un endroit proche (« suivez-moi », « venez par ici »).\n" +
            "- ASSEOIR : il s'assoit ou l'invite à s'asseoir avec lui (« asseyez-vous », « installons-nous »).\n" +
            "- DONNER : il lui donne ou lui offre maintenant un objet (« tenez », « voici », « goûtez cette… »). Vendre, refuser ou en parler sans l'offrir : non.\n");
        if (offers.Count > 0)
        {
            sb.Append("Objets que le PNJ peut donner (identifiant = nom) : ");
            for (int i = 0; i < offers.Count; i++)
                sb.Append(i > 0 ? " ; " : "").Append(offers[i].itemId).Append(" = ").Append(offers[i].label);
            sb.Append(".\n");
        }
        else sb.Append("Le PNJ n'a rien à donner : DONNER est toujours non.\n");
        sb.Append("Une phrase au futur lointain, une condition ou un refus : non.\n" +
                  "Réponds EXACTEMENT sur trois lignes, sans rien d'autre :\nSUIVRE: oui ou non\nASSEOIR: oui ou non\nDONNER: identifiant de la liste, ou non");
        return sb.ToString();
    }

    /// <summary>The three lines of the model (lenient: any order, accents, a name instead of the id).</summary>
    public static Plan Parse(string raw, List<NPCGifts.Offer> offers)
    {
        var plan = new Plan();
        if (string.IsNullOrEmpty(raw)) return plan;
        foreach (Match m in Line.Matches(raw))
        {
            string key = m.Groups[1].Value.ToUpperInvariant();
            string value = QuestTokenDetector.NormalizeForMatch(m.Groups[2].Value);
            bool yes = value.StartsWith("oui") || value.StartsWith("yes");
            if (key == "SUIVRE") plan.follow = yes;
            else if (key == "ASSEOIR") plan.sit = yes;
            else if (key == "DONNER" && value.Length > 0 && !value.StartsWith("non") && !value.StartsWith("aucun") && !value.StartsWith("rien"))
                plan.giftId = MatchOffer(value, offers);
        }
        return plan;
    }

    static string MatchOffer(string normalizedValue, List<NPCGifts.Offer> offers)
    {
        foreach (NPCGifts.Offer o in offers)
        {
            string id = QuestTokenDetector.NormalizeForMatch(o.itemId.Replace('_', ' '));
            string label = QuestTokenDetector.NormalizeForMatch(o.label);
            if (normalizedValue.Contains(id) || normalizedValue.Contains(label)) return o.itemId;
        }
        return null;
    }

    /// <summary>Keeps only what the reply itself says: action words, and the gift named in it.</summary>
    public static Plan Validate(Plan plan, string reply, List<NPCGifts.Offer> offers)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        if (plan.follow && !FollowWords.IsMatch(r)) plan.follow = false;
        if (plan.sit && !SitWords.IsMatch(r)) plan.sit = false;
        if (plan.giftId != null)
        {
            NPCGifts.Offer offer = offers.Find(o => o.itemId == plan.giftId);
            if (offer.itemId == null || !GiveWords.IsMatch(r) || !Mentions(r, offer)) plan.giftId = null;
        }
        return plan;
    }

    /// <summary>The reply names the item: a word of 4+ letters of its name or id (« infusion », « provisions »).</summary>
    static bool Mentions(string normalizedReply, NPCGifts.Offer offer)
    {
        string words = QuestTokenDetector.NormalizeForMatch(offer.label + " " + offer.itemId.Replace('_', ' '));
        foreach (string w in words.Split(' '))
            if (w.Length >= 4 && Regex.IsMatch(normalizedReply, @"\b" + Regex.Escape(w))) return true;
        return false;
    }

    static void Execute(MonoBehaviour host, NPC npc, NPCRoutine routine, Plan plan, string reply)
    {
        string name = npc.npcName;
        if (plan.sit && !plan.follow && ByTheFire.IsMatch(QuestTokenDetector.NormalizeForMatch(reply))) plan.follow = true;
        var notes = new List<string>();
        string toast = null;
        bool closeDialogue = false;

        if (plan.follow && routine != null && routine.StartHostWalk(plan.giftId))
        {
            notes.Add("Vous emmenez le voyageur s'asseoir avec vous tout près" +
                      (plan.giftId != null ? $" ; vous lui donnerez {NPCGifts.Label(plan.giftId)} une fois assis." : "."));
            toast = $"Suivez {name}.";
            closeDialogue = true;
        }
        else
        {
            if (plan.follow) notes.Add("Il n'y a pas d'endroit où s'asseoir près d'ici : restez où vous êtes.");
            if ((plan.sit || plan.follow) && routine != null && routine.StartHostSitHere())
                notes.Add("Vous vous êtes assis là où vous étiez pour parler avec le voyageur.");
            if (plan.giftId != null) GiveNow(npc, plan.giftId, notes, ref toast);
        }

        if (AIDialogueManager.Instance != null)
            foreach (string note in notes) AIDialogueManager.Instance.AddSystemNote(name, note);
        if (!string.IsNullOrEmpty(toast) && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo(toast);
        if (closeDialogue) host.StartCoroutine(CloseAfterReading(reply));
    }

    static void GiveNow(NPC npc, string giftId, List<string> notes, ref string toast)
    {
        // The quest analysis may have handed a food portion for the same request a moment ago.
        if (NPCFoodGift.SecondsSinceGift(npc.npcName) < SameTurnGiftSeconds) return;
        NPCGifts.TryGive(npc, giftId, out string note, out string giftToast);
        if (!string.IsNullOrEmpty(note)) notes.Add(note);
        if (!string.IsNullOrEmpty(giftToast) && NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(giftToast);
    }

    /// <summary>« Suivez-moi » : closes the dialogue once the reply is read, unless the player is typing.</summary>
    static IEnumerator CloseAfterReading(string reply)
    {
        float wait = Mathf.Min(CloseDelayMax, CloseDelayBase + CloseDelayPerChar * (reply != null ? reply.Length : 0));
        yield return new WaitForSecondsRealtime(wait);
        DialogueUI ui = DialogueUI.Instance;
        if (ui == null || !ui.IsDialogueOpen()) yield break;
        if (ui.playerInputField != null && !string.IsNullOrEmpty(ui.playerInputField.text)) yield break;
        ui.CloseDialogue();
    }

    static NPC FindNpc(string name)
    {
        GameObject go = QuestManagerHelper.FindExistingNPCByName(name);
        return go != null ? go.GetComponent<NPC>() : null;
    }
}

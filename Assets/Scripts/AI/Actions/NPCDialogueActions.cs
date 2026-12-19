using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Dialogue actions (BUG-20261215-144405): when the NPC's chat reply invites the traveller to follow,
/// to sit, or hands him something, the game does it. Architecture B2: the chat never acts; this
/// separate, single-task call reads the reply and answers fixed lines (SUIVRE / ASSEOIR / DONNER / ENSEIGNER:
/// an artisan teaching one of its station recipes, <see cref="PlayerRecipes.TryLearnFrom"/>, BACKLOG 1044 /
/// VENDRE: a pen keeper selling a beast of burden, <see cref="DomesticPen.TryBuyBeast"/>, decision of 2026-12-16).
/// Robust with a small local model: the call only runs when the reply holds an action word, and every
/// « oui » must be backed by the words of the reply itself (a gift must name the item, which must be a
/// real offer of <see cref="NPCGifts"/>). Execution: <see cref="NPCRoutine.StartHostWalk"/>,
/// <see cref="NPCRoutine.StartHostSitHere"/>, <see cref="NPCGifts.TryGive"/>.
/// Network client (lot mp_requetes_3): the walk and the seat are asked to the host (request « npc.host »), whose NPC
/// hosts the client's avatar; gift, recipe and beast go through their own request methods.
/// </summary>
public static class NPCDialogueActions
{
    const float Temperature = 0.1f;
    const int MaxTokens = 45;
    // Seconds to read the reply (typing included) before a « suivez-moi » closes the dialogue.
    const float CloseDelayBase = 2.5f, CloseDelayPerChar = 0.03f, CloseDelayMax = 9f;
    /// <summary>A food gift from the quest analysis within this many seconds is the same gift (no second one).</summary>
    const float SameTurnGiftSeconds = 15f;

    // Matched on the normalised reply (lower case, no accents).
    static readonly Regex FollowWords = new Regex(@"\b(suivez|suis moi|suivre|venez avec|viens avec|accompagnez moi|par ici|venez par|allons|je vous emmene|je vous conduis|je vous montre le chemin|viens par|je t emmene|je te conduis|je te montre le chemin)\b");
    static readonly Regex SitWords = new Regex(@"\b(asseyez|assoyez|asseyons|assoyons|assieds|assois|asseoir|assis|assise|installez vous|installons nous|prenez place|prenons place)\b");
    static readonly Regex GiveWords = new Regex(@"\b(tenez|tiens|voici|voila|prenez|prends|je vous (donne|offre|donnerai|offrirai)|je te (donne|donnerai)|je t (offre|offrirai|en offre|en donne)|offrir|offert|cadeau|pour vous|pour toi|goutez|goute|gouter|essayez|essayer|essaie|essaye|buvez|mangez|mange|gardez)\b");
    static readonly Regex TeachWords = new Regex(@"\b(je vais vous (apprendre|montrer|enseigner)|je vous (apprends|apprendrai|montre|montrerai|enseigne|enseignerai)|je vais t (apprendre|enseigner|montrer)|je t (apprends|apprendrai|enseigne|enseignerai)|je te (montre|montrerai)|voici comment|voila comment|regardez bien|regarde bien|retenez bien|on s y prend|il faut d abord)\b");
    // « Asseyons-nous près du feu » said away from the fire: a walk to it.
    static readonly Regex ByTheFire = new Regex(@"\b(pres|autour|aupres) du feu\b|\bau coin du feu\b");
    // A sale, not a gift (« Voici l'herbe de lune, 50 crédits ») unless it says it is free.
    static readonly Regex SaleWords = new Regex(@"\b(\d+\s*credits?|credits?|prix|vend\w*|achet\w*|coute\w*|payer|paye|payez|tarif)\b");
    static readonly Regex FreeWords = new Regex(@"\b(gratuit\w*|cadeau|offert\w*|pour rien|je vous l offre|je te l offre|c est offert)\b");
    // Promises nothing in the game carries out (BACKLOG 1127): care, a bag of food prepared on the spot.
    static readonly Regex CarePromise = new Regex(@"\b(je vais|je vous|je peux|laissez moi|laisse moi|je m en vais|je m occupe de)\b[^.!?]{0,30}?\b(soigner|soigne|panser|panse|bander|bande|recoudre|guerir|desinfecter|nettoyer (votre|ta|cette) (blessure|plaie)|preparer un (remede|cataplasme|onguent)|prepare un (remede|cataplasme|onguent))\b");
    static readonly Regex FoodPromise = new Regex(@"\b(je vais|je vous|je peux|laissez moi|laisse moi)\b[^.!?]{0,30}?\b(prepar\w*|remplir|faire)\b[^.!?]{0,20}?\b(un sac|un panier|une besace|un repas|a manger|des provisions)\b");
    static readonly Regex Negated = new Regex(@"\b(ne|n)\b[^.!?]{0,20}\b(pas|plus|jamais)\b");
    // A pen keeper selling a beast: the deal is closed in the reply, about a beast, and the traveller asked to buy one.
    static readonly Regex BeastSaleWords = new Regex(@"\b(marche conclu|affaire conclue|affaire faite|c est conclu|(elle|il) est (a vous|a toi|votre|la votre|le votre|tienne|tien)|je vous la (vends|cede|laisse)|je te la (vends|cede|laisse)|je vous le (vends|cede|laisse)|je te le (vends|cede|laisse)|vendue|topez la|tope la)\b");
    static readonly Regex BeastWords = new Regex(@"\b(bete|betes|proto\w*|monture|animal|bestiau\w*|bat)\b");
    static readonly Regex BuyIntent = new Regex(@"\b(achet\w*|acquer\w*|vend\w*|cede\w*|cedez|prix|combien|cout\w*|marche|affaire)\b");
    static readonly Regex Line = new Regex(@"(SUIVRE|ASSEOIR|DONNER|ENSEIGNER|VENDRE)\s*[:=]\s*([^\r\n]*)", RegexOptions.IgnoreCase);

    public struct Plan
    {
        public bool follow;
        public bool sit;
        public string giftId;   // null: none
        public string teachId;  // recipe taught now (null: none)
        public bool sellBeast;  // a pen keeper sells a beast of burden now
        public bool Any => follow || sit || giftId != null || teachId != null || sellBeast;
    }

    /// <summary>Cheap gate before any call: does the reply hold an action word at all?</summary>
    public static bool MayAct(string reply)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        return FollowWords.IsMatch(r) || SitWords.IsMatch(r) || GiveWords.IsMatch(r) || TeachWords.IsMatch(r) || BeastSaleWords.IsMatch(r);
    }

    /// <summary>
    /// Reads the reply of <paramref name="npcData"/> (after <paramref name="playerMessage"/>) and carries out
    /// the actions it really announces. Runs on <paramref name="host"/> (AIDialogueManager).
    /// </summary>
    public static IEnumerator Analyze(MonoBehaviour host, NPCData npcData, string playerMessage, string reply)
    {
        // The greeting never acts (BACKLOG 1126): the traveller has asked nothing yet.
        if (npcData == null || playerMessage == null || string.IsNullOrWhiteSpace(reply)) yield break;
        NoteBrokenPromise(npcData.name, reply);
        if (!MayAct(reply)) yield break;
        if (AIService.Provider == null || !AIService.Provider.IsConfigured) yield break;
        NPCRoutine routine = NPCRoutine.Find(npcData.name);
        NPC npc = routine != null ? routine.GetComponent<NPC>() : FindNpc(npcData.name);
        if (npc == null) yield break;
        // Already seated with him, or wary of him: no walk, no sitting down (BACKLOG 1125, 1128).
        bool mayHost = routine == null || (!routine.SeatedWithTraveller && !NPCGifts.Distrusts(npc.npcName));
        List<NPCGifts.Offer> offers = NPCGifts.Available(npc);
        PlayerRecipes learner = PlayerRecipes.Local;
        List<CraftRecipe> teach = learner != null ? learner.Teachable(npc) : new List<CraftRecipe>();
        // A pen keeper with a beast to sell, at his price (-1: none). The buyer: the local player, who is talking.
        DomesticPen pen = DomesticPen.OfKeeper(npc);
        int salePrice = pen != null && pen.ForSale > 0 ? DomesticPen.BeastPrice(npc) : -1;

        var messages = new List<OpenAIMessage>
        {
            new OpenAIMessage("system", SystemPrompt(offers, teach, salePrice)),
            new OpenAIMessage("user", $"Message du voyageur : « {playerMessage ?? "(il s'approche)"} »\nRéplique du PNJ : « {reply} »"),
        };
        string raw = null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        yield return host.StartCoroutine(AIService.Provider.Complete(new AIRequest(messages, Temperature, MaxTokens), r =>
        {
            if (r != null && r.success) raw = r.text;
        }));
        if (raw == null) yield break;

        Plan plan = Validate(Parse(raw, offers, teach), reply, offers, teach);
        if (plan.sellBeast && (salePrice < 0 || !SellsBeastNow(reply, playerMessage))) plan.sellBeast = false;
        if (!mayHost) { plan.follow = false; plan.sit = false; }
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[NPCAction] {npcData.name} ({watch.Elapsed.TotalSeconds:N1} s) : « {raw.Replace('\n', ' ')} » -> " +
                      $"suivre={plan.follow} asseoir={plan.sit} donner={plan.giftId ?? "non"} enseigner={plan.teachId ?? "non"} vendre={plan.sellBeast}");
        if (plan.teachId != null) Teach(learner, npc, plan.teachId);
        plan.teachId = null;
        if (plan.sellBeast) SellBeast(pen, npc);
        plan.sellBeast = false;
        if (plan.Any) Execute(host, npc, routine, plan, reply);
    }

    static string SystemPrompt(List<NPCGifts.Offer> offers) => SystemPrompt(offers, null);

    static string SystemPrompt(List<NPCGifts.Offer> offers, List<CraftRecipe> teach) => SystemPrompt(offers, teach, -1);

    /// <summary><paramref name="salePrice"/>: a pen keeper's price for a beast of burden (-1: no VENDRE line).</summary>
    static string SystemPrompt(List<NPCGifts.Offer> offers, List<CraftRecipe> teach, int salePrice)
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
        bool teaches = teach != null && teach.Count > 0;
        if (teaches)
        {
            sb.Append("- ENSEIGNER : il apprend maintenant au voyageur à faire une de ces recettes (« je vais vous montrer comment… », « voici comment on fait… »). " +
                      "En parler, la refuser ou demander d'abord des crédits sans l'apprendre : non. Recettes (identifiant = nom) : ");
            for (int i = 0; i < teach.Count; i++) sb.Append(i > 0 ? " ; " : "").Append(teach[i].id).Append(" = ").Append(teach[i].displayName);
            sb.Append(".\n");
        }
        bool sells = salePrice >= 0;
        if (sells)
            sb.Append("- VENDRE : il conclut maintenant la vente d'une de ses bêtes de bât au voyageur, pour ").Append(salePrice)
              .Append(" crédits (« marché conclu, elle est à vous »). En parler, en discuter le prix, la refuser ou la remettre à plus tard : non.\n");
        int lines = 3 + (teaches ? 1 : 0) + (sells ? 1 : 0);
        sb.Append("Une phrase au futur lointain, une condition ou un refus : non.\n" +
                  "Réponds EXACTEMENT sur " + (lines == 5 ? "cinq" : lines == 4 ? "quatre" : "trois") + " lignes, sans rien d'autre :\n" +
                  "SUIVRE: oui ou non\nASSEOIR: oui ou non\nDONNER: identifiant de la liste, ou non" +
                  (teaches ? "\nENSEIGNER: identifiant de recette de la liste, ou non" : "") +
                  (sells ? "\nVENDRE: oui ou non" : ""));
        return sb.ToString();
    }

    /// <summary>The three lines of the model (lenient: any order, accents, a name instead of the id).</summary>
    public static Plan Parse(string raw, List<NPCGifts.Offer> offers) => Parse(raw, offers, null);

    public static Plan Parse(string raw, List<NPCGifts.Offer> offers, List<CraftRecipe> teach)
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
            else if (key == "ENSEIGNER" && value.Length > 0 && !value.StartsWith("non") && !value.StartsWith("aucun") && !value.StartsWith("rien"))
                plan.teachId = MatchRecipe(value, teach);
            else if (key == "VENDRE") plan.sellBeast = yes;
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

    static string MatchRecipe(string normalizedValue, List<CraftRecipe> teach)
    {
        if (teach == null) return null;
        foreach (CraftRecipe r in teach)
        {
            string id = QuestTokenDetector.NormalizeForMatch(r.id.Replace('_', ' '));
            string label = QuestTokenDetector.NormalizeForMatch(r.displayName);
            if (normalizedValue.Contains(id) || normalizedValue.Contains(label)) return r.id;
        }
        return null;
    }

    public static Plan Validate(Plan plan, string reply, List<NPCGifts.Offer> offers) => Validate(plan, reply, offers, null);

    /// <summary>Keeps only what the reply itself says: action words, and the gift (or the recipe taught) named in it.</summary>
    public static Plan Validate(Plan plan, string reply, List<NPCGifts.Offer> offers, List<CraftRecipe> teach)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        if (plan.follow && !FollowWords.IsMatch(r)) plan.follow = false;
        if (plan.sit && !SitWords.IsMatch(r)) plan.sit = false;
        if (plan.giftId != null)
        {
            NPCGifts.Offer offer = offers.Find(o => o.itemId == plan.giftId);
            if (offer.itemId == null || !GiveWords.IsMatch(r) || !Mentions(r, offer)) plan.giftId = null;
            else if (IsSale(r)) plan.giftId = null;
        }
        if (plan.teachId != null)
        {
            CraftRecipe recipe = teach != null ? teach.Find(x => x.id == plan.teachId) : null;
            if (recipe == null || !TeachesNow(r) || !MentionsWords(r, recipe.displayName + " " + recipe.id.Replace('_', ' ')))
                plan.teachId = null;
        }
        return plan;
    }

    /// <summary>« Voici l'herbe de lune, 50 crédits » : a sale, unless the reply says it is free (BACKLOG 1129).</summary>
    public static bool IsSale(string normalizedReply) =>
        SaleWords.IsMatch(normalizedReply) && !FreeWords.IsMatch(normalizedReply);

    const string FoodPromiseText = "de lui préparer des provisions ou un repas";

    /// <summary>
    /// What the reply promises that the game cannot do (care, a bag of food), or null. Negated
    /// promises (« je ne peux pas vous soigner ») are not promises.
    /// </summary>
    public static string BrokenPromise(string reply)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        Match m = CarePromise.Match(r);
        if (m.Success && !Negated.IsMatch(m.Value)) return "de soigner vous-même ses blessures";
        m = FoodPromise.Match(r);
        if (m.Success && !Negated.IsMatch(m.Value)) return FoodPromiseText;
        return null;
    }

    /// <summary>A broken promise: the next reply owns up to it (the game never carries it out).</summary>
    static void NoteBrokenPromise(string npcName, string reply)
    {
        string what = BrokenPromise(reply);
        if (what == null || AIDialogueManager.Instance == null) return;
        // Trail rations are a real gift when the hamlet can spare them: that is no lie.
        if (what == FoodPromiseText)
        {
            NPC npc = FindNpc(npcName);
            if (npc != null && NPCGifts.Available(npc).Exists(o => o.itemId == ConsumableCatalog.TrailRations)) return;
        }
        AIDialogueManager.Instance.AddSystemNote(npcName,
            $"Vous venez de promettre au voyageur {what}, mais vous ne pouvez pas le faire. Dans votre prochaine réplique, " +
            "reconnaissez-le en une phrase, sans vous excuser longuement, et proposez ce que vous pouvez vraiment faire.");
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.AI))
            Debug.Log($"[NPCAction] {npcName} promet {what} : note de rectification pour la prochaine réplique.");
    }

    /// <summary>A teaching phrase not under a negation (« je ne vais pas vous apprendre » : no).</summary>
    static bool TeachesNow(string normalizedReply)
    {
        foreach (Match m in TeachWords.Matches(normalizedReply))
        {
            int from = Mathf.Max(0, m.Index - 25);
            if (!Negated.IsMatch(normalizedReply.Substring(from, m.Index + m.Length - from))) return true;
        }
        return false;
    }

    /// <summary>
    /// The reply closes the sale of a beast (« marché conclu, elle est à vous », not under a negation), names a beast
    /// (the reply or the traveller's message), and the traveller asked to buy (his message).
    /// </summary>
    public static bool SellsBeastNow(string reply, string playerMessage)
    {
        string r = QuestTokenDetector.NormalizeForMatch(reply);
        string p = QuestTokenDetector.NormalizeForMatch(playerMessage ?? "");
        if (!BuyIntent.IsMatch(p) || !(BeastWords.IsMatch(r) || BeastWords.IsMatch(p))) return false;
        foreach (Match m in BeastSaleWords.Matches(r))
        {
            int from = Mathf.Max(0, m.Index - 25);
            if (!Negated.IsMatch(r.Substring(from, m.Index + m.Length - from))) return true;
        }
        return false;
    }

    /// <summary>A beast sold (one world request: <see cref="DomesticPen.TryBuyBeast"/>); its note and toast. Buyer: the local player.</summary>
    static void SellBeast(DomesticPen pen, NPC npc)
    {
        GameObject buyer = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.gameObject : null;
        if (pen == null || npc == null || buyer == null) return;
        pen.TryBuyBeast(buyer, npc, out _, out string note, out string toast);
        if (!string.IsNullOrEmpty(note) && AIDialogueManager.Instance != null) AIDialogueManager.Instance.AddSystemNote(npc.npcName, note);
        if (!string.IsNullOrEmpty(toast) && NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(toast);
    }

    /// <summary>A recipe taught (one request method: <see cref="PlayerRecipes.TryLearnFrom"/>); its note and toast.</summary>
    static void Teach(PlayerRecipes learner, NPC npc, string recipeId)
    {
        if (learner == null || npc == null) return;
        learner.TryLearnFrom(npc, recipeId, out string note, out string toast);
        if (!string.IsNullOrEmpty(note) && AIDialogueManager.Instance != null) AIDialogueManager.Instance.AddSystemNote(npc.npcName, note);
        if (!string.IsNullOrEmpty(toast) && NotificationManager.Instance != null) NotificationManager.Instance.ShowSuccess(toast);
    }

    /// <summary>The reply names the item: a word of 4+ letters of its name or id (« infusion », « provisions »).</summary>
    static bool Mentions(string normalizedReply, NPCGifts.Offer offer) =>
        MentionsWords(normalizedReply, offer.label + " " + offer.itemId.Replace('_', ' '));

    static bool MentionsWords(string normalizedReply, string text)
    {
        string words = QuestTokenDetector.NormalizeForMatch(text);
        foreach (string w in words.Split(' '))
            if (w.Length >= 4 && Regex.IsMatch(normalizedReply, @"\b" + Regex.Escape(w))) return true;
        return false;
    }

    static void Execute(MonoBehaviour host, NPC npc, NPCRoutine routine, Plan plan, string reply)
    {
        string name = npc.npcName;
        if (plan.sit && !plan.follow && ByTheFire.IsMatch(QuestTokenDetector.NormalizeForMatch(reply))) plan.follow = true;
        // A network client: the walk and the seat are the host's NPC's (lot mp_requetes_3), asked through the request channel.
        if ((plan.follow || plan.sit) && WorldRequests.Routes(PlayerRegistry.LocalIdentity))
        {
            SendHosting(host, npc, plan, reply);
            return;
        }
        var notes = new List<string>();
        string toast = null;

        // The guest: the traveller who is talking (the local player; a client's avatar on the host, HostFromClient).
        Transform guest = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.transform : null;
        bool closeDialogue = HostWorld(npc, routine, plan.follow, plan.sit, plan.giftId, guest, notes, ref toast);
        if (!closeDialogue && plan.giftId != null) GiveNow(npc, plan.giftId, notes, ref toast);

        if (AIDialogueManager.Instance != null)
            foreach (string note in notes) AIDialogueManager.Instance.AddSystemNote(name, note);
        if (!string.IsNullOrEmpty(toast) && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowInfo(toast);
        if (closeDialogue) host.StartCoroutine(CloseAfterReading(reply));
    }

    /// <summary>
    /// World half of « suivez-moi » / « asseyez-vous » on the NPC of this machine (solo, host): walks
    /// <paramref name="guest"/> to a seat, or sits down here. Its notes for the NPC go to <paramref name="notes"/>, the
    /// toast for the guest to <paramref name="toast"/>. True when the walk started (the dialogue closes for it).
    /// </summary>
    static bool HostWorld(NPC npc, NPCRoutine routine, bool follow, bool sit, string giftId, Transform guest,
                          List<string> notes, ref string toast)
    {
        string name = npc.npcName;
        // Already seated with him where it led him (the resumed talk, F7 BUG-20261218-115303): no new walk, no re-sit.
        if ((follow || sit) && routine != null && routine.IsSeatedWithGuest)
        {
            follow = false;
            sit = false;
            notes.Add("Vous êtes déjà assis avec le voyageur : restez là et parlez-lui, sans lui proposer d'aller ailleurs.");
        }

        // The real place, named before the walk claims it (« allons à la taverne » leads to a fire seat: say so).
        string spot = null;
        if (follow && routine != null && !routine.TryDescribeHostSpot(out spot, out _)) spot = null;
        if (follow && routine != null && routine.StartHostWalk(giftId, guest))
        {
            string where = string.IsNullOrEmpty(spot) ? "tout près" : spot;
            notes.Add($"Vous emmenez le voyageur s'asseoir avec vous {where} (c'est là que vous allez, pas ailleurs)" +
                      (giftId != null ? $" ; vous lui donnerez {NPCGifts.Label(giftId)} une fois assis." : ".") +
                      " Une fois assis, ne lui proposez plus de s'asseoir ni de vous suivre, et dites-lui sans attendre ce que vous aviez à lui dire.");
            toast = string.IsNullOrEmpty(spot) ? $"Suivez {name}." : $"Suivez {name} {spot}.";
            return true;
        }
        if (follow) notes.Add("Il n'y a pas d'endroit où s'asseoir près d'ici : restez où vous êtes.");
        if ((sit || follow) && routine != null && routine.StartHostSitHere(guest))
            notes.Add("Vous vous êtes assis là où vous étiez pour parler avec le voyageur : ne lui proposez plus de s'asseoir ni de vous suivre.");
        return false;
    }

    // ───────────────────────── Network client (lot mp_requetes_3) ─────────────────────────

    const string HostRequest = "npc.host";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(HostRequest, HostFromClient);

    /// <summary>
    /// Client: « suivez-moi » / « asseyez-vous » asked to the host, whose NPC walks or sits with this player's avatar
    /// (the client's copy follows by the NPC replication). Its notes go into the conversation on the host. The gift is
    /// handed now (<see cref="NPCGifts.TryGive"/>, itself a request): the host's NPC cannot put it in a client's bag at
    /// the seat. A walk closes the dialogue once read, as in solo; the talk reopens at the seat (<see cref="NetNpcHosting"/>).
    /// </summary>
    static void SendHosting(MonoBehaviour host, NPC npc, Plan plan, string reply)
    {
        string giftId = plan.giftId;
        var args = new RequestArgs().S(npc.npcName).I(plan.follow ? 1 : 0).I(plan.sit ? 1 : 0);
        WorldRequests.Send(HostRequest, args, answer =>
        {
            WorldRequests.Show(answer);
            bool walked = answer.Ok && answer.Result.Int(0) == 1;
            if (giftId != null && npc != null)
            {
                var notes = new List<string>();
                string toast = null;
                GiveNow(npc, giftId, notes, ref toast);
                if (AIDialogueManager.Instance != null)
                    foreach (string note in notes) AIDialogueManager.Instance.AddSystemNote(npc.npcName, note);
            }
            if (walked && host != null) host.StartCoroutine(CloseAfterReading(reply));
        });
    }

    /// <summary>
    /// Host: the world half of a client's « suivez-moi » / « asseyez-vous » (« npc.host »: NPC name, follow, sit). The NPC
    /// hosts the client's avatar; the notes go into that client's conversation (it lives here). Result: 1 when the walk
    /// started.
    /// </summary>
    static void HostFromClient(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        NPC npc = WorldRequests.FindNpc(args.Str(0));
        Transform guest = NetNpcHosting.GuestOf(actor);
        if (npc == null || guest == null || !actor.Within(npc.transform.position, WorldRequests.NpcReach))
        {
            reply.Refuse(null);
            return;
        }
        NPCRoutine routine = npc.GetComponent<NPCRoutine>();
        // Already seated with a traveller, or wary of the group: no walk, no sitting down (BACKLOG 1125, 1128).
        bool mayHost = routine == null || (!routine.SeatedWithTraveller && !NPCGifts.Distrusts(npc.npcName));
        var notes = new List<string>();
        string toast = null;
        bool walked = mayHost && HostWorld(npc, routine, args.Int(0) == 1, args.Int(1) == 1, null, guest, notes, ref toast);
        if (AIDialogueManager.Instance != null)
            foreach (string note in notes) AIDialogueManager.Instance.AddSystemNote(npc.npcName, note);
        reply.Done(toast, NotificationType.Info);
        reply.Result.I(walked ? 1 : 0);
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
        // A mission is on the table (F7 BUG-20261218-115303): closing would drop it; the walk starts once he closes.
        if (ui.HasPendingQuests) yield break;
        ui.CloseDialogue();
    }

    static NPC FindNpc(string name)
    {
        GameObject go = QuestManagerHelper.FindExistingNPCByName(name);
        return go != null ? go.GetComponent<NPC>() : null;
    }
}

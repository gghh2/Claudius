using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Guided-start state, in the save (SPEC §5). Null in older saves = no thread.</summary>
[Serializable]
public class GuidedStartSaveData
{
    public bool active;
    public bool finished;
    public int step;
    public string mentorName;
    public string hamletZoneId;
    public string currentQuestId;
    public int doneFlags;
}

/// <summary>
/// Guided start of a NEW game (SPEC_debut_de_partie, lots T3 + T4 + T5, user decisions of 2026-12-15):
/// arrival on foot at the most didactic hamlet, a fixed mentor, scripted missions of type GUIDED
/// (proposed in her dialogue, handed in with the usual turn-in), validated by events, also when the
/// action was done before the step (anticipation). Loading a save never starts it: only
/// <see cref="ApplySaveData"/> restores it. External systems: <see cref="GuidedStartAdapters"/> only.
/// Created by itself in the Game scene.
/// </summary>
public class GuidedStartDirector : MonoBehaviour
{
    public static GuidedStartDirector Instance { get; private set; }

    [Flags]
    enum Done
    {
        None = 0, Arrows = 1, Meal = 2, Fish = 4, Purchase = 8, Defense = 16, Slept = 32,
    }

    const float ProposalDelay = 1.5f;       // s after the mentor's dialogue opens (her welcome first)
    const float SleepHamletMeters = 120f;
    const float RaidNearMeters = 100f;
    const float StaleMentorMeters = 80f;
    const float ArrivalDriftMeters = 25f;       // farther than a sprint in the first seconds: moved by something else     // a mentor found farther from the hamlet is a stale one
    const int MaxRaidAttempts = 3;

    static GuidedStartSaveData pendingLoad;
    static bool hasPendingLoad;

    GuidedStartSaveData state = new GuidedStartSaveData();
    readonly GuidedStartAdapters.Signals signals = new GuidedStartAdapters.Signals();
    bool startPending;
    NPC mentor;
    bool proposedThisDialogue;
    float dialogueOpenedAt = -1f;
    string acceptedHandledId;
    float nextEvaluation;
    float raidRetryAt = -1f;
    int raidAttempts;

    public bool IsActive => state.active;
    public string MentorName => state.mentorName;
    GuidedStep Step => (GuidedStep)state.step;
    static bool Debugging => GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest);

    // ───────────────────────── Lifecycle ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        pendingLoad = null;
        hasPendingLoad = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Name only (like WorldNPCPopulator): the first scene of an editor Play is not reported as Single.
        if (scene.name != SceneNames.Game) return;
        bool newGame = GuidedStartAdapters.ConsumeNewGameFlag();
        if (Instance == null) new GameObject("GuidedStartDirector").AddComponent<GuidedStartDirector>();
        if (newGame && GuidedStartAdapters.GuidedEnabled) Instance.BeginNewGame();
        else if (newGame) Debug.Log("[GuidedStart] Nouvelle partie sans début guidé (réglage désactivé).");
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        QuestJournal.QuestCompleted += OnQuestCompleted;
        signals.ArrowsCrafted += () => Mark(Done.Arrows);
        signals.MealEaten += () => Mark(Done.Meal);
        signals.FishCaught += () => Mark(Done.Fish);
        signals.PurchaseMade += () => Mark(Done.Purchase);
        signals.HamletDefended += zone => Mark(Done.Defense);
        signals.Slept += OnSlept;
        if (hasPendingLoad) { hasPendingLoad = false; Apply(pendingLoad); pendingLoad = null; }
    }

    void OnDestroy()
    {
        QuestJournal.QuestCompleted -= OnQuestCompleted;
        signals.Detach();
        if (Instance == this) Instance = null;
    }

    /// <summary>New game: arrival, kit, then the mentor once the world population is done.</summary>
    public void BeginNewGame()
    {
        StopAllCoroutines();
        state = new GuidedStartSaveData { active = true, step = (int)GuidedStep.Talk, mentorName = GuidedStartSteps.MentorName };
        acceptedHandledId = null;
        startPending = true;
        StartCoroutine(Arrival());
    }

    IEnumerator Arrival()
    {
        yield return null;
        float until = Time.realtimeSinceStartup + 3f;
        while ((EcosystemManager.Instance == null || !EcosystemManager.Instance.Initialized) && Time.realtimeSinceStartup < until)
            yield return null;

        Vector3 start = GuidedStartAdapters.PlayerStart();
        NPCHamlet hamlet = GuidedStartAdapters.PickArrivalHamlet(start);   // fixed hamlet (decision 2026-12-16), score as fallback
        if (hamlet == null)
        {
            Debug.LogWarning("[GuidedStart] Aucun hameau utilisable : début guidé annulé.");
            state.active = false; startPending = false;
            yield break;
        }
        state.hamletZoneId = HamletStores.KeyOf(hamlet);
        NPCHamlet from = GuidedStartAdapters.NearestOtherHamlet(hamlet);
        Vector3? arrival = GuidedStartAdapters.PlaceArrival(hamlet, from);
        // Always logged: the one line that tells where a new game put the player.
        Debug.Log($"[GuidedStart] Arrivée : {HamletLabel.Of(state.hamletZoneId)} (depuis {(from != null ? HamletLabel.Of(HamletStores.KeyOf(from)) : "-")}), " +
                  $"joueur {start} -> {(arrival.HasValue ? arrival.Value.ToString() : "introuvable")}");
        if (arrival.HasValue) StartCoroutine(HoldArrival(arrival.Value, hamlet, from));
        GuidedStartAdapters.GiveStarterKit();
        GuidedStartAdapters.ShowArrivalLine(GuidedStartSteps.ArrivalLine(
            from != null ? HamletLabel.Of(HamletStores.KeyOf(from)) : null, HamletLabel.Of(state.hamletZoneId)));
        GuidedStartAdapters.OfferHint("move");

        // The populator skips generation as soon as an NPC exists: the mentor comes after it.
        float popUntil = Time.realtimeSinceStartup + 180f;
        while (!WorldNPCPopulator.HasFinished && Time.realtimeSinceStartup < popUntil) yield return null;

        mentor = GuidedStartAdapters.FindNpc(state.mentorName);
        // Editor dev cache: a mentor of an earlier Play may come back in another hamlet. A new one here.
        if (mentor != null && GuidedStartAdapters.FlatDistance(mentor.transform.position, hamlet.GatheringPoint) > StaleMentorMeters)
        {
            GuidedStartAdapters.DiscardNpc(mentor);
            mentor = null;
        }
        if (mentor == null) mentor = GuidedStartAdapters.SpawnMentor(hamlet);
        if (mentor == null) { state.active = false; startPending = false; yield break; }
        AttachMentorContext();
        startPending = false;
        GuidedStartAdapters.Toast(GuidedStartSteps.BeckonToast);
        if (Debugging) Debug.Log($"[GuidedStart] Mentor {state.mentorName} au hameau {state.hamletZoneId}");
    }

    /// <summary>
    /// Something in the scene start-up may still put the player back (a late spawn, a controller): checked twice in
    /// the first seconds; moved away by more than the player can walk meanwhile -> placed again, with a warning.
    /// </summary>
    IEnumerator HoldArrival(Vector3 point, NPCHamlet hamlet, NPCHamlet from)
    {
        foreach (float wait in new[] { 0.5f, 2f })
        {
            yield return new WaitForSecondsRealtime(wait);
            if (GuidedStartAdapters.PlayerNear(point, ArrivalDriftMeters)) continue;
            Debug.LogWarning($"[GuidedStart] Joueur déplacé après l'arrivée ({GuidedStartAdapters.PlayerPosition()}, attendu {point}) : replacé.");
            GuidedStartAdapters.PlaceArrival(hamlet, from);
        }
    }

    void Update()
    {
        if (!state.active || startPending) return;
        signals.Tick();
        if (mentor == null)
        {
            mentor = GuidedStartAdapters.FindNpc(state.mentorName);
            if (mentor == null) return;
            AttachMentorContext();
        }
        HandleDialogue();
        if (Time.unscaledTime >= nextEvaluation)
        {
            nextEvaluation = Time.unscaledTime + 0.5f;
            GuidedStartAdapters.KeepMentorInHamlet(mentor);
            EvaluateLiveQuest();
        }
    }

    // ───────────────────────── Dialogue and proposals ─────────────────────────

    void HandleDialogue()
    {
        if (GuidedStartAdapters.CurrentDialogueNpcName() != state.mentorName)
        {
            proposedThisDialogue = false;
            dialogueOpenedAt = -1f;
            return;
        }
        if (dialogueOpenedAt < 0f)
        {
            dialogueOpenedAt = Time.unscaledTime;
            if (Step == GuidedStep.Talk) AdvanceFrom(GuidedStep.Talk);
        }
        if (proposedThisDialogue || Time.unscaledTime - dialogueOpenedAt < ProposalDelay) return;
        if (!GuidedStartAdapters.DialogueReadyForProposal()) return;
        ProposeCurrentStep();
    }

    /// <summary>Puts the current step's mission under the mentor's reply (A / R), once per dialogue.
    /// A refusal or an abandon: proposed again at the next conversation, without penalty (SPEC §3.3).</summary>
    void ProposeCurrentStep()
    {
        proposedThisDialogue = true;
        if (Step == GuidedStep.Talk || Step >= GuidedStep.Done || LiveQuest() != null) return;
        if (DialogueUI.Instance == null) return;
        var token = new QuestToken(QuestType.GUIDED, Guid.NewGuid().ToString())
        {
            objectName = GuidedStartSteps.IdOf(Step),
            quantity = GuidedStartSteps.Quantity(Step),
            description = GuidedStartSteps.Mission(Step),
        };
        state.currentQuestId = token.questId;
        DialogueUI.Instance.SetPendingQuests(new List<QuestToken> { token }, state.mentorName);
        GuidedStartAdapters.OfferHint("quest_accept");
    }

    ActiveQuest LiveQuest()
    {
        if (string.IsNullOrEmpty(state.currentQuestId) || QuestManager.Instance == null) return null;
        return QuestManager.Instance.GetActiveQuestPublic(state.currentQuestId);
    }

    // ───────────────────────── Progress ─────────────────────────

    void EvaluateLiveQuest()
    {
        ActiveQuest q = LiveQuest();
        if (q == null || q.isCompleted) return;
        if (acceptedHandledId != q.questId)
        {
            acceptedHandledId = q.questId;
            OnStepAccepted();
        }
        if (Step == GuidedStep.Defense) DriveTrainingRaid();
        int progress = Progress(Step);
        if (progress != q.currentProgress) QuestManager.Instance.SetGuidedProgress(q.questId, progress);
    }

    void OnStepAccepted()
    {
        GuidedStartAdapters.OfferHint("journal");
        switch (Step)
        {
            case GuidedStep.Gather: GuidedStartAdapters.OfferHint("gather"); break;
            case GuidedStep.Arrows: GuidedStartAdapters.OfferHint("craft"); break;
            case GuidedStep.Hide:
                if (GuidedStartAdapters.LendBow())
                    GuidedStartAdapters.Toast($"{TextFormatter.FormatName(state.mentorName)} vous prête son vieil arc");
                NPCHamlet h = GuidedStartAdapters.HamletOf(state.hamletZoneId);
                if (h != null) GuidedStartAdapters.EnsureRabbitsNear(h.GatheringPoint);
                GuidedStartAdapters.OfferHint("weapon");
                break;
            case GuidedStep.Meal: GuidedStartAdapters.OfferHint("cook"); break;
            case GuidedStep.Fishing:
                if (GuidedStartAdapters.LendFishingLine())
                    GuidedStartAdapters.Toast($"{TextFormatter.FormatName(state.mentorName)} vous donne une ligne de pêche ({GameInput.Label(GameAction.WeaponSlots, "touche 4")} pour la prendre en main)");
                GuidedStartAdapters.OfferHint("fish");
                break;
            case GuidedStep.Shop: GuidedStartAdapters.OfferHint("shop"); break;
            case GuidedStep.Defense: raidAttempts = 0; raidRetryAt = Time.unscaledTime + 20f; break;
            case GuidedStep.Sleep: GuidedStartAdapters.OfferHint("sleep"); break;
        }
    }

    int Progress(GuidedStep step)
    {
        switch (step)
        {
            case GuidedStep.Gather:
                return Mathf.Min(Count(MaterialCatalog.Branch), GuidedStartSteps.GatherBranches)
                     + Mathf.Min(Count(MaterialCatalog.Fibre), GuidedStartSteps.GatherFibres)
                     + Mathf.Min(Count(MaterialCatalog.Flint), GuidedStartSteps.GatherFlints);
            case GuidedStep.Arrows:  return Has(Done.Arrows) ? 1 : 0;
            case GuidedStep.Hide:    return FindHide() != null ? 1 : 0;
            case GuidedStep.Meal:    return Has(Done.Meal) ? 1 : 0;
            case GuidedStep.Fishing: return Has(Done.Fish) ? 1 : 0;
            case GuidedStep.Shop:    return Has(Done.Purchase) ? 1 : 0;
            case GuidedStep.Defense: return Has(Done.Defense) ? 1 : 0;
            case GuidedStep.Sleep:   return Has(Done.Slept) ? 1 : 0;
            default: return 0;
        }
    }

    static int Count(string item) => PlayerRegistry.LocalInventory != null ? PlayerRegistry.LocalInventory.GetItemQuantity(item) : 0;

    static string FindHide()
    {
        PlayerInventory inv = PlayerRegistry.LocalInventory;
        if (inv == null) return null;
        if (inv.GetItemQuantity("peau_lapin") > 0) return "peau_lapin";
        foreach (InventoryItem it in inv.items)
            if (it != null && it.quantity > 0 && string.IsNullOrEmpty(it.questId)
                && it.itemName != null && it.itemName.StartsWith("peau_")) return it.itemName;
        return null;
    }

    bool Has(Done flag) => (state.doneFlags & (int)flag) != 0;

    /// <summary>Recorded at any time during the thread: a step done in advance is checked at once (SPEC §3.3).</summary>
    void Mark(Done flag)
    {
        if (!state.active || Has(flag)) return;
        state.doneFlags |= (int)flag;
        if (Debugging) Debug.Log($"[GuidedStart] Fait : {flag}");
    }

    void OnSlept()
    {
        NPCHamlet h = GuidedStartAdapters.HamletOf(state.hamletZoneId);
        if (h == null || GuidedStartAdapters.FlatDistance(GuidedStartAdapters.PlayerPosition(), h.GatheringPoint) <= SleepHamletMeters)
            Mark(Done.Slept);
    }

    /// <summary>Defence step: a live raid on the mentor's hamlet while the player is there (fauna M3).
    /// After <see cref="MaxRaidAttempts"/> impossible raids, the step is granted (nothing to defend against).</summary>
    void DriveTrainingRaid()
    {
        if (Has(Done.Defense) || raidRetryAt < 0f || Time.unscaledTime < raidRetryAt) return;
        if (GuidedStartAdapters.RaidRunningAt(state.hamletZoneId)) { raidRetryAt = Time.unscaledTime + 30f; return; }
        NPCHamlet h = GuidedStartAdapters.HamletOf(state.hamletZoneId);
        if (h == null) { Mark(Done.Defense); return; }
        if (GuidedStartAdapters.FlatDistance(GuidedStartAdapters.PlayerPosition(), h.GatheringPoint) > RaidNearMeters)
        {
            raidRetryAt = Time.unscaledTime + 10f;
            return;
        }
        if (GuidedStartAdapters.RequestTrainingRaid(state.hamletZoneId, out string why))
        {
            raidAttempts = 0;
            raidRetryAt = Time.unscaledTime + 120f;   // a raid left undefended: another one later
            GuidedStartAdapters.OfferHint("defend");
            return;
        }
        raidAttempts++;
        raidRetryAt = Time.unscaledTime + 60f;
        if (Debugging) Debug.Log($"[GuidedStart] Raid d'apprentissage impossible ({why}), essai {raidAttempts}/{MaxRaidAttempts}");
        if (raidAttempts >= MaxRaidAttempts) Mark(Done.Defense);
    }

    // ───────────────────────── Hand-in and steps ─────────────────────────

    void OnQuestCompleted(JournalQuest quest)
    {
        if (!state.active || quest == null || quest.questType != QuestType.GUIDED || quest.giverNPCName != state.mentorName) return;
        if (!GuidedStartSteps.TryParse(quest.objectName, out GuidedStep step)) return;
        if (step == GuidedStep.Hide)
        {
            string hide = FindHide();
            if (hide != null) PlayerRegistry.LocalInventory.RemoveItem(hide, 1);
        }
        state.currentQuestId = null;
        AdvanceFrom(step);
        proposedThisDialogue = false;            // next step proposed in the same dialogue, after the reply
        dialogueOpenedAt = Time.unscaledTime;
    }

    void AdvanceFrom(GuidedStep done)
    {
        if (Step != done) return;
        GuidedStep next = NextAvailable(done);
        if (Debugging && next != done + 1) Debug.Log($"[GuidedStart] Étape(s) sautée(s) entre {done} et {next} (système absent)");
        state.step = (int)next;
        if (Debugging) Debug.Log($"[GuidedStart] Étape suivante : {next}");
        if (next >= GuidedStep.Done) Finish();
    }

    /// <summary>The step that really follows <paramref name="done"/> (unavailable ones skipped), Done at the end.</summary>
    static GuidedStep NextAvailable(GuidedStep done)
    {
        GuidedStep next = done + 1;
        while (next < GuidedStep.Done && !IsAvailable(next)) next++;
        return next;
    }

    static bool IsAvailable(GuidedStep step) => step != GuidedStep.Fishing || GuidedStartAdapters.FishingAvailable;

    /// <summary>End of the thread: gift (user decision 8), adventure journal, the mentor becomes a hunter again.</summary>
    void Finish()
    {
        bool spear = GuidedStartAdapters.GiveFinalGift();
        string name = TextFormatter.FormatName(state.mentorName);
        GuidedStartAdapters.Toast(spear ? $"{name} vous offre sa lance" : $"{name} vous offre des flèches");
        if (AdventureJournalUI.Instance != null)
            AdventureJournalUI.Instance.LogGameEvent(GuidedStartSteps.JournalEntry(name, HamletLabel.Of(state.hamletZoneId)));
        if (AIDialogueManager.Instance != null)
            AIDialogueManager.Instance.InjectContextForNPC(state.mentorName, GuidedStartSteps.ReleaseFact(spear));
        DetachMentorContext();
        state.active = false;
        state.finished = true;
        state.step = (int)GuidedStep.Done;
        signals.Detach();
        GuidedStartAdapters.OfferHint("save");
    }

    void AttachMentorContext()
    {
        if (mentor != null && mentor.GetComponent<MentorDialogueContext>() == null)
            mentor.gameObject.AddComponent<MentorDialogueContext>();
    }

    void DetachMentorContext()
    {
        NPC m = mentor != null ? mentor : GuidedStartAdapters.FindNpc(state.mentorName);
        MentorDialogueContext c = m != null ? m.GetComponent<MentorDialogueContext>() : null;
        if (c != null) Destroy(c);
    }

    // ───────────────────────── AI context ─────────────────────────

    /// <summary>Chat block of the mentor: the step and its goal, what is already done, places. No key.</summary>
    public string BuildMentorChatBlock()
    {
        if (!state.active) return string.Empty;
        var sb = new StringBuilder();
        sb.Append("RÔLE DU MOMENT : vous accueillez un nouvel arrivant, venu à pied d'un autre hameau, et vous lui apprenez à survivre ici. ");
        sb.Append("Étape en cours : ").Append(GuidedStartSteps.MentorBrief(Step)).Append(' ');
        ActiveQuest q = LiveQuest();
        if (q != null && q.currentProgress >= q.questData.quantity)
            AppendStepDone(sb);   // BUG-20261217-215047: what he did, nothing to bring, the real next lesson
        else if (q == null && Step > GuidedStep.Talk && Step < GuidedStep.Done)
            sb.Append("Il n'a pas encore accepté cette leçon : proposez-la sans insister, une phrase au plus. ");
        if (Step == GuidedStep.Hide || Step == GuidedStep.Meal)
        {
            NPCHamlet h = GuidedStartAdapters.HamletOf(state.hamletZoneId);
            string rabbits = h != null ? GuidedStartAdapters.DescribeRabbitsNear(h.GatheringPoint) : null;
            if (rabbits != null) sb.Append("Des lapins vivent ").Append(rabbits).Append(". ");
        }
        if (Step == GuidedStep.Shop)
        {
            string merchant = GuidedStartAdapters.MerchantNear(GuidedStartAdapters.PlayerPosition());
            if (merchant != null) sb.Append("Marchand le plus proche : ").Append(merchant).Append(". ");
        }
        NPCHamlet home = GuidedStartAdapters.HamletOf(state.hamletZoneId);
        string smith = home != null ? GuidedStartAdapters.SmithNear(home.GatheringPoint) : null;
        if (smith != null)
            sb.Append("Pour le fer (pointes ferrées, outils), c'est ").Append(TextFormatter.FormatName(smith))
              .Append(", le rétameur du hameau, qui tient la forge. ");
        sb.Append("Vous ne vendez rien tant que dure l'apprentissage : si on vous demande d'acheter, dites que ce sera pour plus tard " +
                  "et renvoyez vers un marchand du hameau. ");
        sb.Append("Expliquez avec vos mots, en une ou deux phrases. Ne citez JAMAIS une touche, un bouton, un menu ni une commande, " +
                  "ne promettez aucune récompense et ne proposez pas d'autre mission.");
        return sb.ToString();
    }

    /// <summary>
    /// Step done, before the hand-in (BUG-20261217-215047): the mentor speaks of what he actually did, asks for an
    /// item only if the step takes one (the hide), and may announce the next lesson only as it really is.
    /// </summary>
    void AppendStepDone(StringBuilder sb)
    {
        sb.Append("Il vient d'accomplir cette leçon : ").Append(GuidedStartSteps.Accomplished(Step))
          .Append(". Félicitez-le pour cela, avec vos mots. ");
        sb.Append(GuidedStartSteps.HandInTakesItem(Step)
            ? "Il vous rapporte la peau : invitez-le à vous la remettre. "
            : "Il n'a RIEN à vous remettre ni à vous montrer : ne lui demandez aucun objet, aucun matériau. ");
        GuidedStep next = NextAvailable(Step);
        if (next >= GuidedStep.Done)
            sb.Append("C'était la dernière leçon : ensuite, il saura se débrouiller seul. ");
        else
            sb.Append("Leçon suivante, que vous pouvez annoncer en une phrase sans rien exiger d'autre : « ")
              .Append(GuidedStartSteps.Mission(next)).Append(" ». ");
    }

    /// <summary>NPCQuestTurnIn: scripted line when a GUIDED step is handed in.</summary>
    public static string CompletionLine(string formattedMentor, JournalQuest quest)
    {
        GuidedStep step = quest != null && GuidedStartSteps.TryParse(quest.objectName, out GuidedStep s) ? s : GuidedStep.Done;
        return GuidedStartSteps.CompletionLine(step, formattedMentor);
    }

    /// <summary>QuestManager: the mentor gives no other quest while the thread runs (SPEC §7).</summary>
    public static bool BlocksQuestFrom(string giverNPCName, QuestToken token)
    {
        GuidedStartDirector d = Instance;
        return d != null && d.state.active && token != null && token.questType != QuestType.GUIDED
               && !string.IsNullOrEmpty(giverNPCName) && giverNPCName == d.state.mentorName;
    }

    /// <summary>
    /// The ONE decision on the mentor's shop (user decision of 2026-12-16): no shop while the guided start runs
    /// ([B], « Boutique » tab, prompts, AI [SHOP] intent), her normal shop once it is over (or stopped).
    /// Read through <see cref="Shop.IsLocked"/> / <see cref="Shop.IsTrading"/> by the shop code.
    /// A save still waiting for the director counts too.
    /// </summary>
    public static bool IsMentorShopLocked(NPC npc)
    {
        if (npc == null || string.IsNullOrEmpty(npc.npcName)) return false;
        GuidedStartSaveData s = Instance != null ? Instance.state : (hasPendingLoad ? pendingLoad : null);
        return s != null && s.active && s.mentorName == npc.npcName;
    }

    // ───────────────────────── Save ─────────────────────────

    /// <summary>Null when no thread ever ran in this game (older saves stay identical).</summary>
    public static GuidedStartSaveData GetSaveData()
    {
        GuidedStartDirector d = Instance;
        if (d == null || (!d.state.active && !d.state.finished)) return null;
        GuidedStartSaveData s = d.state;
        return new GuidedStartSaveData
        {
            active = s.active, finished = s.finished, step = s.step, mentorName = s.mentorName,
            hamletZoneId = s.hamletZoneId, currentQuestId = s.currentQuestId, doneFlags = s.doneFlags,
        };
    }

    /// <summary>Restores the thread of a save; null (older save, unguided game) = no thread.</summary>
    public static void ApplySaveData(GuidedStartSaveData data)
    {
        if (Instance == null) { pendingLoad = data; hasPendingLoad = true; return; }
        Instance.Apply(data);
    }

    void Apply(GuidedStartSaveData data)
    {
        StopAllCoroutines();
        startPending = false;
        signals.Detach();
        DetachMentorContext();
        mentor = null;
        state = data != null
            ? new GuidedStartSaveData
            {
                active = data.active, finished = data.finished, step = data.step, mentorName = data.mentorName,
                hamletZoneId = data.hamletZoneId, currentQuestId = data.currentQuestId, doneFlags = data.doneFlags,
            }
            : new GuidedStartSaveData();
        acceptedHandledId = state.currentQuestId;   // a restored step is not "accepted" again (no second bow, no raid at once)
        if (state.active && Step == GuidedStep.Defense) { raidAttempts = 0; raidRetryAt = Time.unscaledTime + 20f; }
        proposedThisDialogue = false;
        dialogueOpenedAt = -1f;
    }

    // ───────────────────────── Dev console « mentor » ─────────────────────────

    /// <summary>mentor | mentor start | mentor stop | mentor fin | mentor &lt;étape 0-8&gt;</summary>
    public static string ConsoleRun(string[] args)
    {
        GuidedStartDirector d = Instance;
        if (d == null) return "Début guidé absent (scène Game uniquement).";
        string a = args != null && args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (a)
        {
            case "":
                return d.Describe();
            case "start":
                d.BeginNewGame();
                return "Début guidé lancé (arrivée, kit, mentor).";
            case "stop":
                d.CancelLiveQuest();
                d.DetachMentorContext();
                d.state.active = false;
                d.signals.Detach();
                return "Début guidé arrêté.";
            case "fin":
                if (!d.state.active) return "Aucun début guidé en cours.";
                d.CancelLiveQuest();
                d.Finish();
                return "Fil terminé (cadeau donné).";
        }
        if (int.TryParse(a, out int n) && n >= 0 && n < (int)GuidedStep.Done)
        {
            if (!d.state.active) return "Aucun début guidé en cours (mentor start).";
            d.CancelLiveQuest();
            d.state.step = n;
            d.proposedThisDialogue = false;
            return $"Étape {(GuidedStep)n} : proposée à la prochaine conversation avec {d.state.mentorName}.";
        }
        return "Usage : mentor | mentor start | mentor stop | mentor fin | mentor <étape 0-8>";
    }

    void CancelLiveQuest()
    {
        if (LiveQuest() != null && QuestJournal.Instance != null) QuestJournal.Instance.CancelQuest(state.currentQuestId);
        state.currentQuestId = null;
    }

    string Describe()
    {
        if (!state.active) return state.finished ? $"Fil terminé ({state.mentorName})." : "Aucun début guidé.";
        ActiveQuest q = LiveQuest();
        return $"Étape {Step} ({(int)Step}), mentor {state.mentorName} ({(mentor != null ? "présente" : "absente")}), " +
               $"hameau {HamletLabel.Of(state.hamletZoneId)}, mission {(q != null ? $"{q.currentProgress}/{q.questData.quantity}" : "non acceptée")}, " +
               $"faits {(Done)state.doneFlags}, pêche {(GuidedStartAdapters.FishingAvailable ? "oui" : "non branchée")}.";
    }

    /// <summary>F7 report context (lot T6): step of the thread.</summary>
    public static string DescribeForBugReport() => Instance != null ? Instance.Describe() : "Début guidé absent.";
}

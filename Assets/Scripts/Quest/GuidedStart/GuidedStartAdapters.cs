using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Every dependency of the guided start (SPEC_debut_de_partie) on systems owned by other lots, in ONE
/// place. The director only talks to this file: when a lot exposes its real API, only this file changes.
///
/// Pending APIs (interim behaviour in brackets):
///   - UI (T1 / T6): Hints.Offer(id) [debug log only]; black-screen arrival line [toast];
///     DialogueUI current NPC + "pending proposal" [reflection on private fields];
///     Options toggle « Début de partie guidé » / menu checkbox writing <see cref="EnabledPrefKey"/> [default on].
///   - Survival (fishing lot P, posed before this one): Fishing.FishCaughtItem, Fishing.HasRod,
///     PlayerVitals.Consumed, PlayerVitals.SetFlaskCharges [used as is].
///   - Fauna (M3, staged in menace34): HamletThreats.StartLiveRaid + RaidEvents.RaidEnded / RepelledByPlayer /
///     PredatorKilledByPlayer [used as is]; a proper "ensure local game" call [EcosystemManager.DebugSpawn].
/// </summary>
public static class GuidedStartAdapters
{
    /// <summary>PlayerPrefs key of the « Début de partie guidé » setting (1 = on, default).</summary>
    public const string EnabledPrefKey = "GuidedStart.Enabled";
    const string PreviousSceneKey = "PreviousScene"; // written by MainMenuManager.LoadGameScene, read nowhere else

    static bool Debugging => GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest);

    // ───────────────────────── New game ─────────────────────────

    /// <summary>
    /// True once per Game scene load started from the main menu WITHOUT a save to load (= a new game).
    /// Consumes the menu marker, so a direct Play of Game.unity in the editor never starts the thread.
    /// </summary>
    public static bool ConsumeNewGameFlag()
    {
        bool fromMenu = PlayerPrefs.GetString(PreviousSceneKey, "") == SceneNames.MainMenu;
        if (fromMenu) { PlayerPrefs.DeleteKey(PreviousSceneKey); PlayerPrefs.Save(); }
        return fromMenu && !GameLoadingManager.IsLoadingSave;
    }

    public static bool GuidedEnabled => PlayerPrefs.GetInt(EnabledPrefKey, 1) != 0;

    // ───────────────────────── UI (T1 / T6) ─────────────────────────

    /// <summary>Black screen + one line (UI lot). Interim: a long toast.</summary>
    public static void ShowArrivalLine(string line)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(line, 7f);
    }

    public static void Toast(string line)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(line);
    }

    /// <summary>Contextual key hint (SPEC §4, service Hints of lot T1). Interim: nothing on screen.</summary>
    public static void OfferHint(string id)
    {
        if (Debugging) Debug.Log($"[GuidedStart] Hint « {id} » (service Hints à brancher, lot T1)");
    }

    static FieldInfo currentNpcField, pendingField;

    /// <summary>Name of the NPC the dialogue panel is open with, else null.</summary>
    public static string CurrentDialogueNpcName()
    {
        DialogueUI ui = DialogueUI.Instance;
        if (ui == null || !ui.IsDialogueOpen()) return null;
        if (currentNpcField == null)
            currentNpcField = typeof(DialogueUI).GetField("currentNPC", BindingFlags.Instance | BindingFlags.NonPublic);
        NPCData data = currentNpcField != null ? currentNpcField.GetValue(ui) as NPCData : null;
        return data != null ? data.name : null;
    }

    /// <summary>The panel waits for nothing: no AI call running, no proposal already on screen.</summary>
    public static bool DialogueReadyForProposal()
    {
        DialogueUI ui = DialogueUI.Instance;
        if (ui == null || !ui.IsDialogueOpen()) return false;
        if (ui.loadingIndicator != null && ui.loadingIndicator.activeInHierarchy) return false;
        if (pendingField == null)
            pendingField = typeof(DialogueUI).GetField("pendingQuests", BindingFlags.Instance | BindingFlags.NonPublic);
        var pending = pendingField != null ? pendingField.GetValue(ui) as List<QuestToken> : null;
        return pending == null || pending.Count == 0;
    }

    // ───────────────────────── Places ─────────────────────────

    const float RackSearchMeters = 40f;
    const float GameSearchMeters = 80f;

    /// <summary>
    /// Most didactic hamlet (user decision 2): a campfire, a hide rack, rabbits close, some houses.
    /// The ecosystem model is used when initialised (rabbit territories), else ignored.
    /// </summary>
    public static NPCHamlet PickTeachingHamlet()
    {
        List<Vector3> racks = HideRacks();
        NPCHamlet best = null;
        float bestScore = float.MinValue;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || HamletStores.KeyOf(h) == null) continue;
            Vector3 c = h.GatheringPoint;
            float score = 0f;
            if (h.Campfire != null) score += 3f;
            foreach (Vector3 r in racks) if (FlatDistance(r, c) <= RackSearchMeters) { score += 2f; break; }
            score += Mathf.Min(2, RabbitTerritoriesNear(c, GameSearchMeters)) * 1.5f;
            score += Mathf.Min(6, h.Homes.Count) * 0.1f;
            if (score > bestScore) { bestScore = score; best = h; }
        }
        if (best != null && Debugging) Debug.Log($"[GuidedStart] Hameau d'arrivée : {HamletLabel.Of(HamletStores.KeyOf(best))} (score {bestScore:F1})");
        return best;
    }

    public static NPCHamlet NearestOtherHamlet(NPCHamlet of)
    {
        NPCHamlet best = null;
        float bd = float.MaxValue;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || h == of || HamletStores.KeyOf(h) == null) continue;
            float d = FlatDistance(h.GatheringPoint, of.GatheringPoint);
            if (d < bd) { bd = d; best = h; }
        }
        return best;
    }

    /// <summary>Puts the player on the edge of <paramref name="hamlet"/>, on the side of <paramref name="from"/>,
    /// facing the fire; the respawn point follows.</summary>
    public static void PlaceArrival(NPCHamlet hamlet, NPCHamlet from)
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null || hamlet == null) return;
        Vector3 c = hamlet.GatheringPoint;
        Vector3 dir = from != null ? from.GatheringPoint - c : Vector3.back;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
        dir.Normalize();
        Vector3 p = Ground(c + dir * 35f) + Vector3.up * 0.2f;
        Quaternion facing = Quaternion.LookRotation(-dir, Vector3.up);
        PlayerRespawn.TeleportTo(player, p, facing);
        PlayerSpawnPoint.Set(p, facing);
    }

    /// <summary>Starter kit (SPEC §3.1): the knife is granted by PlayerWeapon; flint and tinder, a flask.</summary>
    public static void GiveStarterKit()
    {
        PlayerEquipment eq = PlayerEquipment.Instance;
        if (eq == null) return;
        eq.Grant(EquipmentCatalog.FlintAndTinder);
        if (eq.Grant(EquipmentCatalog.Flask) && PlayerVitals.Instance != null)
            PlayerVitals.Instance.SetFlaskCharges(0);   // an empty flask (SPEC §3.1): fill it at the water
    }

    /// <summary>Lends a fishing line for the fishing step if the player has none (false if not needed).</summary>
    public static bool LendFishingLine()
    {
        if (Fishing.HasRod() || PlayerEquipment.Instance == null) return false;
        return PlayerEquipment.Instance.Grant(FishCatalog.Line);
    }

    /// <summary>Lends the mentor's bow for the hunting step (false if the player already has one).</summary>
    public static bool LendBow() => PlayerEquipment.Instance != null && PlayerEquipment.Instance.Grant(EquipmentCatalog.HuntingBow);

    /// <summary>Final gift (user decision 8): the spear, else arrows if a spear is already owned. True = spear.</summary>
    public static bool GiveFinalGift()
    {
        if (PlayerEquipment.Instance != null && PlayerEquipment.Instance.Grant(EquipmentCatalog.Spear)) return true;
        if (PlayerInventory.Instance != null) PlayerInventory.Instance.AddItem(WeaponCatalog.Arrow, 8);
        return false;
    }

    public static Vector3 PlayerPosition()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform.position : Vector3.zero;
    }

    public static bool IsNearBurningFire(Vector3 p) => CampfireCooking.FindFire(p) != null;

    public static NPCHamlet HamletOf(string zoneId) => string.IsNullOrEmpty(zoneId) ? null : HamletHunts.HamletOf(zoneId);

    // ───────────────────────── Mentor ─────────────────────────

    public static NPC FindNpc(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (NPC n in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            if (n.npcName == name) return n;
        return null;
    }

    /// <summary>The fixed mentor (user decision 3), spawned from NPC_Template by the fire, like a populated NPC.
    /// Her routine picks her home in the hamlet; an open quest keeps her there (NPCRoutine.IsQuestBound).</summary>
    public static NPC SpawnMentor(NPCHamlet hamlet)
    {
        GameObject prefab = Resources.Load<GameObject>("NPC_Template");
        if (prefab == null || hamlet == null) { Debug.LogWarning("[GuidedStart] NPC_Template introuvable : pas de mentor."); return null; }
        Vector3 p = Ground(hamlet.GatheringPoint + new Vector3(3f, 0f, 2f));
        GameObject go = UnityEngine.Object.Instantiate(prefab, p, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
        Transform parent = GameObject.Find("NPC")?.transform;
        if (parent != null) go.transform.SetParent(parent, true);
        go.name = GuidedStartSteps.MentorName;
        NPC npc = go.GetComponent<NPC>();
        if (npc == null) { UnityEngine.Object.Destroy(go); return null; }
        npc.npcName = GuidedStartSteps.MentorName;
        npc.npcRole = GuidedStartSteps.MentorRole;
        npc.npcDescription = GuidedStartSteps.MentorDescription;
        npc.npcColor = GuidedStartSteps.MentorColor;
        return npc;
    }

    /// <summary>Removes an NPC at once: renamed first so <see cref="FindNpc"/> no longer sees it this frame.</summary>
    public static void DiscardNpc(NPC npc)
    {
        if (npc == null) return;
        Debug.Log($"[GuidedStart] Mentor périmée retirée ({npc.transform.position}).");
        npc.npcName = "";
        npc.gameObject.name += " (retirée)";
        UnityEngine.Object.Destroy(npc.gameObject);
    }

    /// <summary>The mentor is a hunter by trade: while the thread runs she must not leave with a hunting party
    /// (out of sight while away), so a hunt she joined is cancelled and the routine places her again.</summary>
    public static void KeepMentorInHamlet(NPC mentor)
    {
        NPCRoutine routine = mentor != null ? mentor.GetComponent<NPCRoutine>() : null;
        if (routine == null || !routine.IsHunting) return;
        routine.EndHuntForSkip(false);
        Debug.Log("[GuidedStart] La mentore reste au hameau : chasse annulée.");
    }

    /// <summary>Name of the smith of the hamlet (the rétameur plays the smith), else null.</summary>
    public static string SmithNear(Vector3 p, float radius = 120f)
    {
        foreach (NPC n in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (n == null || string.IsNullOrEmpty(n.npcRole) || FlatDistance(n.transform.position, p) > radius) continue;
            string role = QuestTokenDetector.NormalizeForMatch(n.npcRole);
            if (role.Contains("retameu") || role.Contains("forgeron") || role.Contains("forgeu")) return n.npcName;
        }
        return null;
    }

    /// <summary>Nearest NPC with a shop: « Nom (rôle), à environ N m », else null.</summary>
    public static string MerchantNear(Vector3 p)
    {
        Shop best = null;
        float bd = float.MaxValue;
        foreach (Shop s in UnityEngine.Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
        {
            if (s == null || s.GetComponent<NPC>() == null) continue;
            float d = FlatDistance(s.transform.position, p);
            if (d < bd) { bd = d; best = s; }
        }
        if (best == null) return null;
        NPC npc = best.GetComponent<NPC>();
        return $"{TextFormatter.FormatName(npc.npcName)} ({npc.npcRole}), à environ {Mathf.RoundToInt(bd / 10f) * 10} m";
    }

    // ───────────────────────── Game (fauna) ─────────────────────────

    /// <summary>« à environ 70 m au nord-est du feu » for the nearest rabbit territory, else null.</summary>
    public static string DescribeRabbitsNear(Vector3 from)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized || m.Model == null) return null;
        EcosystemTerritory best = null;
        float bd = float.MaxValue;
        foreach (EcosystemTerritory t in m.Model.Territories)
        {
            if (t.species != CreatureSpeciesId.Rabbit || t.members.Count == 0) continue;
            float d = FlatDistance(t.center, from);
            if (d < bd) { bd = d; best = t; }
        }
        if (best == null) return null;
        return $"à environ {Mathf.RoundToInt(bd / 10f) * 10} m {Compass(best.center - from)} du feu";
    }

    /// <summary>SPEC §7: no rabbit within <paramref name="radius"/> of <paramref name="center"/> → two appear
    /// 60-90 m away. Interim through EcosystemManager.DebugSpawn (fauna lot: a real "ensure local game" call).</summary>
    public static int EnsureRabbitsNear(Vector3 center, float radius = 150f, int count = 2)
    {
        foreach (CreatureLife c in CreatureLife.Active)
            if (c != null && c.Species == CreatureSpeciesId.Rabbit && FlatDistance(c.transform.position, center) <= radius) return 0;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized) return 0;
        int made = 0;
        float a = UnityEngine.Random.Range(0f, 360f);
        for (int i = 0; i < count; i++)
        {
            Vector3 p = center + Quaternion.Euler(0f, a + i * 25f, 0f) * Vector3.forward * UnityEngine.Random.Range(60f, 90f);
            if (m.DebugSpawn(CreatureSpeciesId.Rabbit, Ground(p)) != null) made++;
        }
        if (made > 0 && Debugging) Debug.Log($"[GuidedStart] {made} lapin(s) ajouté(s) près du hameau (aucun à moins de {radius:F0} m)");
        return made;
    }

    /// <summary>Training raid for the defence step (fauna M3): raptors first, else a bear. They go for the stores.</summary>
    public static bool RequestTrainingRaid(string zoneId, out string why)
    {
        why = null;
        NPCHamlet h = HamletOf(zoneId);
        if (h == null) { why = "hameau introuvable"; return false; }
        if (HamletThreats.StartLiveRaid(h, ThreatKind.Raptor, true, out why)) return true;
        return HamletThreats.StartLiveRaid(h, ThreatKind.Bear, true, out why);
    }

    public static bool RaidRunningAt(string zoneId)
    {
        LiveRaid r = HamletThreats.ActiveRaid;
        return r != null && r.ZoneId == zoneId;
    }

    /// <summary>Fishing exists (survival lot P): the fishing step is played.</summary>
    public static bool FishingAvailable => true;

    // ───────────────────────── Signals ─────────────────────────

    /// <summary>
    /// Player actions the steps listen to, whatever the system that reports them. Plain C# object ticked by
    /// the director; attaches lazily (instances appear at various times after the scene load).
    /// </summary>
    public sealed class Signals
    {
        public event Action ArrowsCrafted;
        public event Action MealEaten;
        public event Action FishCaught;
        public event Action PurchaseMade;
        public event Action<string> HamletDefended;     // zoneId
        public event Action Slept;

        bool staticHooked;
        PlayerWallet wallet;
        TimeSkipDirector skip;
        int credits;

        public void Tick()
        {
            if (!staticHooked)
            {
                staticHooked = true;
                CraftService.OnCrafted += OnCrafted;
                RaidEvents.RepelledByPlayer += OnRepelled;
                RaidEvents.PredatorKilledByPlayer += OnPredatorKilled;
                RaidEvents.RaidEnded += OnRaidEnded;
                Fishing.FishCaughtItem += OnFishCaught;
                PlayerVitals.Consumed += OnConsumed;
            }
            if (wallet == null && PlayerWallet.Instance != null)
            {
                wallet = PlayerWallet.Instance;
                credits = wallet.Credits;
                wallet.OnCreditsChanged += OnCreditsChanged;
            }
            if (skip == null && TimeSkipDirector.Instance != null)
            {
                skip = TimeSkipDirector.Instance;
                skip.Completed += OnSkipCompleted;
            }
        }

        public void Detach()
        {
            if (staticHooked)
            {
                CraftService.OnCrafted -= OnCrafted;
                RaidEvents.RepelledByPlayer -= OnRepelled;
                RaidEvents.PredatorKilledByPlayer -= OnPredatorKilled;
                RaidEvents.RaidEnded -= OnRaidEnded;
                Fishing.FishCaughtItem -= OnFishCaught;
                PlayerVitals.Consumed -= OnConsumed;
                staticHooked = false;
            }
            if (wallet != null) wallet.OnCreditsChanged -= OnCreditsChanged;
            if (skip != null) skip.Completed -= OnSkipCompleted;
            wallet = null; skip = null;
        }

        void OnCrafted(CraftRecipe r)
        {
            if (r != null && r.outputId == WeaponCatalog.Arrow) ArrowsCrafted?.Invoke();
        }

        void OnRepelled(string zoneId, CreatureSpeciesId species) => HamletDefended?.Invoke(zoneId);
        void OnPredatorKilled(string zoneId, CreatureSpeciesId species) => HamletDefended?.Invoke(zoneId);
        void OnRaidEnded(string zoneId, CreatureSpeciesId species, RaidResult result, bool byPlayer, int food)
        {
            if (byPlayer) HamletDefended?.Invoke(zoneId);
        }

        void OnSkipCompleted(TimeSkip s)
        {
            if (s.Kind == TimeSkipKind.Sleep) Slept?.Invoke();
        }

        static bool ShopOpen => ShopUI.Instance != null && ShopUI.Instance.IsOpen;

        void OnCreditsChanged(int now)
        {
            bool spent = now < credits;
            credits = now;
            if (spent && ShopOpen && (wallet == null || !wallet.LastChangeWasLoad)) PurchaseMade?.Invoke();
        }

        void OnFishCaught(string itemId) => FishCaught?.Invoke();

        /// <summary>A grilled meat or fish eaten by a burning fire = the shared meal.</summary>
        void OnConsumed(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return;
            bool grilled = itemId.StartsWith(ConsumableCatalog.CookedMeatPrefix) || itemId.StartsWith("poisson_grille_");
            if (grilled && IsNearBurningFire(PlayerPosition())) MealEaten?.Invoke();
        }
    }

    // ───────────────────────── Helpers ─────────────────────────

    public static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    static Vector3 Ground(Vector3 p)
    {
        Terrain t = Terrain.activeTerrain;
        if (t != null) p.y = t.SampleHeight(p) + t.transform.position.y;
        return p;
    }

    static string Compass(Vector3 d)
    {
        float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        if (a < 0f) a += 360f;
        string[] names = { "au nord", "au nord-est", "à l'est", "au sud-est", "au sud", "au sud-ouest", "à l'ouest", "au nord-ouest" };
        return names[Mathf.RoundToInt(a / 45f) % 8];
    }

    static int RabbitTerritoriesNear(Vector3 c, float meters)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized || m.Model == null) return 0;
        int n = 0;
        foreach (EcosystemTerritory t in m.Model.Territories)
            if (t.species == CreatureSpeciesId.Rabbit && FlatDistance(t.center, c) <= meters + t.radius) n++;
        return n;
    }

    /// <summary>Hide racks of the path dressing (same source as CraftStations).</summary>
    static List<Vector3> HideRacks()
    {
        var racks = new List<Vector3>();
        foreach (PathPropRenderer r in UnityEngine.Object.FindObjectsByType<PathPropRenderer>(FindObjectsSortMode.None))
        {
            PathPropSet set = r != null ? r.set : null;
            if (set == null) continue;
            var ids = new HashSet<int>();
            for (int p = 0; p < set.prefabs.Count; p++)
                if (set.prefabs[p] != null && set.prefabs[p].name == "Hamlet_HideRack") ids.Add(p);
            if (ids.Count == 0) continue;
            for (int i = 0; i < set.InstanceCount; i++)
            {
                PathPropSet.Instance inst = set.Get(i);
                if (ids.Contains(inst.prefab)) racks.Add(inst.position);
            }
        }
        return racks;
    }
}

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
        if (NetSession.IsClientOnly) return false; // network client: joins the host, no mentor (lot mp_session)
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
    /// <summary>The arrival is a journey: hamlets this close to where the scene starts the player are skipped.</summary>
    public const float MinArrivalFromStartMeters = 150f;

    /// <summary>Another hamlet closer than this is a neighbour, not the start of « days of walking ».</summary>
    const float MinJourneyOriginMeters = 60f;

    /// <summary>
    /// Arrival hamlet of the guided start (user decision of 2026-12-16: fixed): the hamlet of
    /// <see cref="GuidedStartSteps.ArrivalHamletZoneId"/>, else (renamed, removed) the most didactic one.
    /// </summary>
    public static NPCHamlet PickArrivalHamlet(Vector3 start)
    {
        NPCHamlet fixedHamlet = FindHamlet(GuidedStartSteps.ArrivalHamletZoneId);
        if (fixedHamlet != null)
        {
            if (FlatDistance(fixedHamlet.GatheringPoint, start) < MinArrivalFromStartMeters)
                Debug.LogWarning($"[GuidedStart] Hameau d'arrivée fixe à moins de {MinArrivalFromStartMeters:F0} m du départ de la scène : l'arrivée se verra peu.");
            return fixedHamlet;
        }
        Debug.LogWarning($"[GuidedStart] Hameau d'arrivée fixe « {GuidedStartSteps.ArrivalHamletZoneId} » introuvable : choix au score.");
        return PickTeachingHamlet(start);
    }

    /// <summary>Hamlet by zone id (or display name), case and accents ignored; null if none.</summary>
    public static NPCHamlet FindHamlet(string zoneId)
    {
        if (string.IsNullOrEmpty(zoneId)) return null;
        string wanted = QuestTokenDetector.NormalizeForMatch(zoneId);
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            string key = HamletStores.KeyOf(h);
            if (key == null) continue;
            if (QuestTokenDetector.NormalizeForMatch(key) == wanted
                || QuestTokenDetector.NormalizeForMatch(HamletLabel.Of(key) ?? "") == wanted) return h;
        }
        return null;
    }

    /// <summary>
    /// Most didactic hamlet (user decision 2): a campfire, a hide rack, rabbits close, some houses.
    /// The ecosystem model is used when initialised (rabbit territories), else ignored.
    /// Fallback of <see cref="PickArrivalHamlet"/>.
    /// </summary>
    public static NPCHamlet PickTeachingHamlet(Vector3 start)
    {
        NPCHamlet far = PickTeachingHamlet(start, MinArrivalFromStartMeters);
        return far != null ? far : PickTeachingHamlet(start, 0f);   // no hamlet far enough: the best one anyway
    }

    static NPCHamlet PickTeachingHamlet(Vector3 start, float minFromStart)
    {
        List<Vector3> racks = HideRacks();
        NPCHamlet best = null;
        float bestScore = float.MinValue;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || HamletStores.KeyOf(h) == null) continue;
            Vector3 c = h.GatheringPoint;
            if (FlatDistance(c, start) < minFromStart) continue;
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

    /// <summary>Where the newcomer walked from: the nearest other hamlet at least <see cref="MinJourneyOriginMeters"/> m away
    /// (l'Herboristerie and la Maison du charpentier are 11 m apart), else the nearest one.</summary>
    public static NPCHamlet NearestOtherHamlet(NPCHamlet of)
    {
        NPCHamlet best = null, nearest = null;
        float bd = float.MaxValue, nd = float.MaxValue;
        foreach (NPCHamlet h in NPCHamlet.All)
        {
            if (h == null || h == of || HamletStores.KeyOf(h) == null) continue;
            float d = FlatDistance(h.GatheringPoint, of.GatheringPoint);
            if (d < nd) { nd = d; nearest = h; }
            if (d >= MinJourneyOriginMeters && d < bd) { bd = d; best = h; }
        }
        return best != null ? best : nearest;
    }

    /// <summary>Where the player stands now (the scene's start before the arrival), else the origin.</summary>
    public static Vector3 PlayerStart()
    {
        GameObject player = PlayerRegistry.LocalObject;
        return player != null ? player.transform.position : Vector3.zero;
    }

    /// <summary>Puts the player on the edge of <paramref name="hamlet"/>, on the side of <paramref name="from"/>,
    /// facing the fire; the respawn point follows. Returns the point, or null without a player.</summary>
    public static Vector3? PlaceArrival(NPCHamlet hamlet, NPCHamlet from)
    {
        GameObject player = PlayerRegistry.LocalObject;
        if (player == null || hamlet == null) return null;
        Vector3 c = hamlet.GatheringPoint;
        Vector3 dir = from != null ? from.GatheringPoint - c : Vector3.back;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
        dir.Normalize();
        Vector3 p = ClearArrivalPoint(c, dir, player.transform) + Vector3.up * 0.2f;
        Vector3 toFire = c - p;
        toFire.y = 0f;
        Quaternion facing = Quaternion.LookRotation(toFire.sqrMagnitude > 0.01f ? toFire : -dir, Vector3.up);
        PlayerRespawn.TeleportTo(player, p, facing);
        PlayerSpawnPoint.Set(p, facing);
        // The view looks where the player faces: the fire and the mentor, not a hut wall (BACKLOG 1298).
        Camera main = Camera.main;
        CameraFollow follow = main != null ? main.GetComponent<CameraFollow>() : null;
        if (follow != null && follow.enabled) follow.LookAlong(facing * Vector3.forward);
        return p;
    }

    // ───────────────────────── Clear arrival point (BACKLOG 1097 / 1298) ─────────────────────────

    /// <summary>Nothing solid (hut, fence, rock, tree) closer than this to the arrival point, in metres.</summary>
    const float ArrivalClearance = 2f;
    /// <summary>Free room behind the player for the third-person camera, in metres.</summary>
    const float ArrivalCameraRoom = 6f;
    /// <summary>Terrain trees within this radius count as dense vegetation.</summary>
    const float ArrivalTreeRadius = 4f;
    const int ArrivalMaxTrees = 1;
    static readonly float[] ArrivalDistances = { 35f, 30f, 40f, 25f, 45f };
    static readonly float[] ArrivalAngles = { 0f, 20f, -20f, 40f, -40f, 60f, -60f, 90f, -90f };

    /// <summary>
    /// The ground point on the edge of the hamlet (35 m from the fire, on the side of the journey) when it is clear:
    /// no collider within <see cref="ArrivalClearance"/> m, room behind for the camera, no thicket of trees, no water
    /// between it and the fire. Otherwise the nearest clear variant (other distance, then a turn around the fire);
    /// the plain 35 m point if none is clear.
    /// </summary>
    static Vector3 ClearArrivalPoint(Vector3 fire, Vector3 dir, Transform ignore)
    {
        foreach (float angle in ArrivalAngles)
        {
            Vector3 d = Quaternion.Euler(0f, angle, 0f) * dir;
            foreach (float distance in ArrivalDistances)
            {
                Vector3 p = Ground(fire + d * distance);
                if (IsClearArrival(p, fire, d, ignore))
                {
                    if (Debugging && (angle != 0f || distance != 35f))
                        Debug.Log($"[GuidedStart] Point d'arrivée dégagé : {distance:F0} m, {angle:F0}° ({p}).");
                    return p;
                }
            }
        }
        if (Debugging) Debug.LogWarning("[GuidedStart] Aucun point d'arrivée dégagé : point à 35 m gardé.");
        return Ground(fire + dir * 35f);
    }

    static bool IsClearArrival(Vector3 p, Vector3 fire, Vector3 away, Transform ignore)
    {
        if (CreatureTrips.CrossesWater(p, fire)) return false;
        Collider[] hits = Physics.OverlapCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.8f,
                                                 ArrivalClearance, ~0, QueryTriggerInteraction.Ignore);
        foreach (Collider h in hits)
            if (IsObstacle(h, ignore, p.y)) return false;
        // The camera sits behind the player (on the side the player came from), a little above.
        Vector3 head = p + Vector3.up * 1.6f;
        Vector3 back = (away + Vector3.up * 0.4f).normalized;
        foreach (RaycastHit h in Physics.SphereCastAll(head, 0.3f, back, ArrivalCameraRoom, ~0, QueryTriggerInteraction.Ignore))
            if (IsObstacle(h.collider, ignore, p.y)) return false;
        return CountTerrainTrees(p, ArrivalTreeRadius) <= ArrivalMaxTrees;
    }

    /// <summary>Solid and above the ankles: a flat path or a ground plate under the point does not count.</summary>
    static bool IsObstacle(Collider c, Transform ignore, float groundY)
    {
        if (c == null || c is TerrainCollider) return false;
        if (ignore != null && c.transform.IsChildOf(ignore)) return false;
        return c.bounds.max.y > groundY + 0.4f;
    }

    static int CountTerrainTrees(Vector3 p, float radius)
    {
        int count = 0;
        foreach (Terrain t in Terrain.activeTerrains)
        {
            TerrainData data = t.terrainData;
            if (data == null) continue;
            Vector3 o = t.transform.position, s = data.size;
            if (p.x < o.x - radius || p.x > o.x + s.x + radius || p.z < o.z - radius || p.z > o.z + s.z + radius) continue;
            float r2 = radius * radius;
            foreach (TreeInstance tree in data.treeInstances)
            {
                float dx = o.x + tree.position.x * s.x - p.x, dz = o.z + tree.position.z * s.z - p.z;
                if (dx * dx + dz * dz <= r2) count++;
            }
        }
        return count;
    }

    /// <summary>The player is still where the arrival put them (within <paramref name="tolerance"/> m, flat).</summary>
    public static bool PlayerNear(Vector3 point, float tolerance)
    {
        GameObject player = PlayerRegistry.LocalObject;
        return player == null || FlatDistance(player.transform.position, point) <= tolerance;
    }

    /// <summary>
    /// Starter kit (SPEC §3.1): the knife is granted by PlayerWeapon; flint and tinder, a flask, and the
    /// « carnet du naturaliste » (fauna notebook K + identification N, merged 2026-12-18).
    /// </summary>
    public static void GiveStarterKit()
    {
        PlayerEquipment eq = PlayerRegistry.LocalEquipment;
        if (eq == null) return;
        eq.Grant(EquipmentCatalog.NaturalistGuide);
        eq.Grant(EquipmentCatalog.FlintAndTinder);
        if (eq.Grant(EquipmentCatalog.Flask) && PlayerRegistry.LocalVitals != null)
            PlayerRegistry.LocalVitals.SetFlaskCharges(0);   // an empty flask (SPEC §3.1): fill it at the water
    }

    /// <summary>Lends a fishing line for the fishing step if the player has none (false if not needed).</summary>
    public static bool LendFishingLine()
    {
        if (Fishing.HasRod() || PlayerRegistry.LocalEquipment == null) return false;
        return PlayerRegistry.LocalEquipment.Grant(FishCatalog.Line);
    }

    /// <summary>Lends the mentor's bow for the hunting step (false if the player already has one).</summary>
    public static bool LendBow() => PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Grant(EquipmentCatalog.HuntingBow);

    /// <summary>Final gift (user decision 8): the spear, else arrows if a spear is already owned. True = spear.</summary>
    public static bool GiveFinalGift()
    {
        if (PlayerRegistry.LocalEquipment != null && PlayerRegistry.LocalEquipment.Grant(EquipmentCatalog.Spear)) return true;
        if (PlayerRegistry.LocalInventory != null) PlayerRegistry.LocalInventory.AddItem(WeaponCatalog.Arrow, 8);
        return false;
    }

    public static Vector3 PlayerPosition()
    {
        GameObject player = PlayerRegistry.LocalObject;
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
        // Inactive at once: a population capture this frame (dev cache, save) must not see it.
        npc.gameObject.SetActive(false);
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
            if (s == null || s.GetComponent<NPC>() == null || !s.IsTrading) continue;   // not the mentor herself, nor an empty stall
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
            if (wallet == null && PlayerRegistry.LocalWallet != null)
            {
                wallet = PlayerRegistry.LocalWallet;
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
        // The world is tiled: sample the tile under the point (Terrain.activeTerrain is just one of them).
        foreach (Terrain t in Terrain.activeTerrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x < o.x || p.x > o.x + s.x || p.z < o.z || p.z > o.z + s.z) continue;
            p.y = t.SampleHeight(p) + o.y;
            return p;
        }
        Terrain any = Terrain.activeTerrain;
        if (any != null) p.y = any.SampleHeight(p) + any.transform.position.y;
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

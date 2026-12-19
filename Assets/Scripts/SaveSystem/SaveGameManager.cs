using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System;
using System.Collections;
using System.Linq;

/// <summary>
/// Main save game system - handles saving and loading game state
/// </summary>
public class SaveGameManager : MonoBehaviour
{
    public static SaveGameManager Instance { get; private set; }
    
    [Header("Save Settings")]
    [Tooltip("Name of the save file")]
    public string saveFileName = "savegame";

    [Header("Debug")]
    public bool debugMode = false;
    
    // Events
    public static event Action OnGameSaved;
    public static event Action OnGameLoaded;
    
    // private float autoSaveTimer; // Removed
    private string savePath;
    
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            
            // Placed under the scene's "Manager" parent: detach so DontDestroyOnLoad applies
            // (expected in both scenes, see CLAUDE.md, hence no warning).
            if (transform.parent != null)
                transform.SetParent(null);
            
            DontDestroyOnLoad(gameObject);
            InitializeSavePath();
        }
        else
        {
            Destroy(gameObject);
        }
    }
    
    void InitializeSavePath()
    {
        savePath = Path.Combine(Application.persistentDataPath, "saves");
        
        if (!Directory.Exists(savePath))
        {
            Directory.CreateDirectory(savePath);
            Debug.Log($"[SaveGame] Created save directory: {savePath}");
        }
    }
    
    void Update()
    {
        if (!NetSession.AllowsLocalSave) return; // network client: no quick save / load (lot mp_session)
        // Quick save / quick load (F5 / F9). Désactivés si un panneau modal
        // est ouvert pour éviter les sauvegardes pendant un dialogue ou un menu.
        // Silent lookup: this manager also runs in the MainMenu, which has no UnifiedUIManager.
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui != null && ui.IsInputBlocked())
            return;
        // No quick save / load while time passes (the world is between two states).
        if (TimeSkipDirector.IsBusy)
            return;

        if (GameInput.Down(GameAction.QuickSave, KeyCode.F5))
        {
            SaveGame("quicksave");
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowSuccess("Sauvegarde rapide");
        }
        else if (Input.GetKeyDown(KeyCode.F9))
        {
            string quickPath = Path.Combine(savePath, "quicksave.json");
            if (File.Exists(quickPath))
            {
                LoadGame("quicksave");
                RestoreScope.ShowSummary("Sauvegarde rapide chargée", NotificationType.Info);
            }
            else if (NotificationManager.Instance != null)
            {
                NotificationManager.Instance.ShowWarning("Aucune sauvegarde rapide");
            }
        }
    }

    /// <summary>
    /// Save the current game state
    /// </summary>
    public void SaveGame(string saveName = null)
    {
        if (!NetSession.AllowsLocalSave)
        {
            Debug.LogWarning("[SaveGame] Client reseau : seul l'hote sauvegarde.");
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning("Partie en réseau : seul l'hôte sauvegarde.");
            return;
        }

        if (string.IsNullOrEmpty(saveName))
            saveName = saveFileName;

        if (TimeSkipDirector.IsBusy)
        {
            Debug.LogWarning("[SaveGame] Sauvegarde refusee pendant un saut de temps.");
            return;
        }
        
        try
        {
            SaveData saveData = CollectSaveData();
            // Overwriting a slot keeps the name the player gave it.
            SaveData previous = ReadSaveData(saveName);
            if (previous != null) saveData.displayName = previous.displayName;
            
            // Format 2: shared world + one character per player (SaveFileFormat); solo writes one.
            SaveFile saveFile = SaveFileFormat.BuildForSave(saveData);
            string json = SaveFileFormat.ToJson(saveFile);
            string filePath = Path.Combine(savePath, saveName + ".json");
            
            File.WriteAllText(filePath, json);
            SaveSession.SetLoadedGame(saveFile); // an absent player's character stays in the next saves
            
            // IMPORTANT: Update last loaded save for Continue button
            PlayerPrefs.SetString("LastLoadedSave", saveName);
            PlayerPrefs.Save();
            
            if (debugMode)
            {
                Debug.Log($"[SaveGame] Game saved to: {filePath}");
                Debug.Log($"[SaveGame] Updated LastLoadedSave to: {saveName}");
            }
            
            OnGameSaved?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveGame] Failed to save game: {e.Message}");
        }
    }
    
    /// <summary>
    /// Load a saved game
    /// </summary>
    public void LoadGame(string saveName = null)
    {
        if (!NetSession.AllowsLocalSave)
        {
            Debug.LogWarning("[SaveGame] Client reseau : seul l'hote sauvegarde.");
            if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning("Partie en réseau : seul l'hôte sauvegarde.");
            return;
        }

        if (string.IsNullOrEmpty(saveName))
            saveName = saveFileName;
        
        try
        {
            string filePath = Path.Combine(savePath, saveName + ".json");
            
            if (!File.Exists(filePath))
            {
                Debug.LogWarning($"[SaveGame] Save file not found: {filePath}");
                return;
            }
            
            string json = File.ReadAllText(filePath);
            // Any format (1 = flat, migrated); the world plus this machine's character.
            SaveFile saveFile = SaveFileFormat.Parse(json);
            SaveData saveData = SaveFileFormat.ToSaveData(saveFile);
            SaveSession.SetLoadedGame(saveFile);
            
            // Restored quests, items and places would each post their toast and sound.
            RestoreScope.Begin();
            try { ApplySaveData(saveData); }
            finally { StartCoroutine(EndRestoreWhenSettled()); }
            
            // IMPORTANT: Update last loaded save for Continue button
            PlayerPrefs.SetString("LastLoadedSave", saveName);
            PlayerPrefs.Save();
            
            if (debugMode)
            {
                Debug.Log($"[SaveGame] Game loaded from: {filePath}");
                Debug.Log($"[SaveGame] Updated LastLoadedSave to: {saveName}");
            }
            
            OnGameLoaded?.Invoke();
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveGame] Failed to load game: {e.Message}");
        }
    }
    
    /// <summary>
    /// Collect all game data to save
    /// </summary>
    SaveData CollectSaveData()
    {
        SaveData data = new SaveData();
        data.saveTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        data.playTime = Time.time;
        
        // Player data
        PlayerControllerCC player = PlayerRegistry.Local;
        if (player != null)
        {
            data.playerData = new PlayerSaveData
            {
                position = PlayerRiding.SavePositionOf(player.gameObject),   // in the saddle: the ground beside the beast
                rotation = player.transform.rotation.eulerAngles,
                currentStamina = player.currentStamina,
                health = PlayerRegistry.LocalVitals != null ? PlayerRegistry.LocalVitals.Health : 100f // mirror; the truth is vitalsData
            };
            
            Debug.Log($"[SaveGame] Saving player position: {data.playerData.position}");
            Debug.Log($"[SaveGame] Saving player rotation: {data.playerData.rotation}");
            
            // Save camera zoom
            Camera mainCamera = Camera.main;
            if (mainCamera != null && mainCamera.orthographic)
            {
                data.playerData.cameraZoom = mainCamera.orthographicSize;
            }
            else if (mainCamera != null)
            {
                // For perspective camera, you might want to save field of view
                data.playerData.cameraZoom = mainCamera.fieldOfView;
            }
        }
        else
        {
            Debug.LogError("[SaveGame] PlayerControllerCC not found!");
        }
        
        // Companion data
        CompanionController companion = FindFirstObjectByType<CompanionController>();
        if (companion != null && companion.gameObject.activeSelf)
        {
            data.companionData = new CompanionSaveData
            {
                hasCompanion = true,
                companionType = companion.gameObject.name,
                position = companion.transform.position,
                rotation = companion.transform.rotation.eulerAngles
            };
        }
        
        // Quest data
        if (QuestJournal.Instance != null)
        {
            data.questData = new QuestSaveData
            {
                activeQuests = new List<QuestSaveInfo>(),
                completedQuests = new List<string>()
            };
            
            Debug.Log($"[SaveGame] Saving quests - Journal has {QuestJournal.Instance.allQuests.Count} total quests");
            
            // Active quests
            foreach (var quest in QuestJournal.Instance.GetActiveQuests())
            {
                Debug.Log($"[SaveGame] Processing active quest: {quest.questTitle} (ID: {quest.questId})");
                
                // Get the original quest from QuestManager to get full details
                var questManager = QuestManager.Instance;
                string objectName = "";
                string targetName = "";
                
                // Get quest details from QuestManager if available
                ActiveQuest activeQuest = null;
                string exactZoneName = quest.zoneName; // Start with journal zone name
                
                if (questManager != null)
                {
                    activeQuest = questManager.GetActiveQuestPublic(quest.questId);
                    if (activeQuest != null && activeQuest.questData != null)
                    {
                        // Get details directly from the quest token
                        objectName = activeQuest.questData.objectName ?? "";
                        targetName = activeQuest.questData.targetName ?? "";
                        
                        // IMPORTANT: Get the exact zone name from the quest token
                        if (!string.IsNullOrEmpty(activeQuest.questData.zoneName))
                        {
                            exactZoneName = activeQuest.questData.zoneName;
                        }
                        
                        Debug.Log($"[SaveGame] Got quest details from QuestManager - objectName: {objectName}, targetName: {targetName}, zoneName: {exactZoneName}");
                        
                        // Also try to get the actual zone from the quest
                        var targetZone = activeQuest.GetTargetZone();
                        if (targetZone != null)
                        {
                            exactZoneName = targetZone.zoneName;
                            Debug.Log($"[SaveGame] Got exact zone name from target zone: {exactZoneName}");
                        }
                    }
                }
                
                // Fallback: Try to extract object/target names from description if not found
                if (string.IsNullOrEmpty(objectName) && string.IsNullOrEmpty(targetName))
                {
                    if (quest.questType == QuestType.FETCH || quest.questType == QuestType.INTERACT)
                    {
                        // Extract from description like "Trouvez 3 cristal_energie dans laboratory"
                        var match = System.Text.RegularExpressions.Regex.Match(quest.description, @"\d+\s+(\w+)");
                        if (match.Success) objectName = match.Groups[1].Value;
                    }
                    else if (quest.questType == QuestType.TALK || quest.questType == QuestType.DELIVERY)
                    {
                        // Extract from description like "Parlez à scientist dans laboratory"
                        var match = System.Text.RegularExpressions.Regex.Match(quest.description, @"à\s+(\w+)");
                        if (match.Success) targetName = match.Groups[1].Value;
                    }
                    Debug.Log($"[SaveGame] Extracted from description - objectName: {objectName}, targetName: {targetName}");
                }
                
                // Get spawned objects from QuestManager
                var spawnedObjects = new List<QuestObjectSaveInfo>();
                if (QuestManager.Instance != null && activeQuest != null)
                {
                    if (activeQuest.spawnedObjects != null)
                    {
                        Debug.Log($"[SaveGame] Quest has {activeQuest.spawnedObjects.Count} spawned objects");
                        foreach (var obj in activeQuest.spawnedObjects)
                        {
                            if (obj != null)
                            {
                                string objType = "item";
                                if (obj.GetComponent<NPC>() != null) objType = "npc";
                                else if (obj.GetComponent<QuestObject>() != null) objType = "quest_object";
                                else if (obj.name.Contains("terminal") || obj.name.Contains("Terminal")) objType = "terminal";
                                
                                spawnedObjects.Add(new QuestObjectSaveInfo
                                {
                                    objectName = obj.name,
                                    position = obj.transform.position,
                                    rotation = obj.transform.rotation.eulerAngles,
                                    isActive = obj.activeSelf,
                                    objectType = objType
                                });
                                
                                Debug.Log($"[SaveGame] Saved object: {obj.name} at {obj.transform.position}");
                            }
                        }
                    }
                }
                else if (activeQuest == null)
                {
                    Debug.LogWarning($"[SaveGame] No active quest found in QuestManager for ID: {quest.questId}");
                }
                
                var questSaveInfo = new QuestSaveInfo
                {
                    questId = quest.questId,
                    questTitle = quest.questTitle,
                    description = quest.description,
                    questType = quest.questType,
                    status = quest.status,
                    currentProgress = quest.currentProgress,
                    maxProgress = quest.maxProgress,
                    giverNPCName = quest.giverNPCName,
                    isTracked = QuestJournal.Instance.IsQuestTracked(quest.questId),
                    objectName = objectName,
                    zoneName = exactZoneName,  // Use the exact zone name
                    targetName = targetName,
                    spawnedObjects = spawnedObjects
                };
                
                data.questData.activeQuests.Add(questSaveInfo);
                Debug.Log($"[SaveGame] Added quest to save data: {quest.questTitle} with {spawnedObjects.Count} objects");
            }
            
            // Completed quests - save full info instead of just IDs
            foreach (var quest in QuestJournal.Instance.GetCompletedQuests())
            {
                // Save completed quest as a full QuestSaveInfo for potential restoration
                var completedQuestInfo = new QuestSaveInfo
                {
                    questId = quest.questId,
                    questTitle = quest.questTitle,
                    description = quest.description,
                    questType = quest.questType,
                    status = quest.status,
                    currentProgress = quest.currentProgress,
                    maxProgress = quest.maxProgress,
                    giverNPCName = quest.giverNPCName,
                    isTracked = false,
                    objectName = "",
                    zoneName = quest.zoneName,
                    targetName = "",
                    spawnedObjects = new List<QuestObjectSaveInfo>()
                };
                
                // Add to activeQuests list but with Completed status
                data.questData.activeQuests.Add(completedQuestInfo);
                data.questData.completedQuests.Add(quest.questId);
                Debug.Log($"[SaveGame] Added completed quest: {quest.questTitle}");
            }
            // Cancelled quests - save full info
            foreach (var quest in QuestJournal.Instance.GetCancelledQuests())
            {
                // Save cancelled quest as a full QuestSaveInfo
                var cancelledQuestInfo = new QuestSaveInfo
                {
                    questId = quest.questId,
                    questTitle = quest.questTitle,
                    description = quest.description,
                    questType = quest.questType,
                    status = quest.status,
                    currentProgress = quest.currentProgress,
                    maxProgress = quest.maxProgress,
                    giverNPCName = quest.giverNPCName,
                    isTracked = false,
                    objectName = "",
                    zoneName = quest.zoneName,
                    targetName = "",
                    spawnedObjects = new List<QuestObjectSaveInfo>()
                };
                
                // Add to activeQuests list but with Cancelled status
                data.questData.activeQuests.Add(cancelledQuestInfo);
                Debug.Log($"[SaveGame] Added cancelled quest: {quest.questTitle}");
            }
            
            Debug.Log($"[SaveGame] Total saved: {data.questData.activeQuests.Count} quests ({QuestJournal.Instance.GetActiveQuests().Count} active, {QuestJournal.Instance.GetCompletedQuests().Count} completed, {QuestJournal.Instance.GetCancelledQuests().Count} cancelled)");
        }
        else
        {
            Debug.LogError("[SaveGame] QuestJournal.Instance is NULL during save!");
        }
        
        // NPC data — incluant identite IA (role, description, couleur) et
        // catalogue Shop, pour recreer les NPC proceduraux au load sans
        // dependre du WorldNPCPopulator (qui regenererait des noms differents).
        data.npcData = CaptureNPCSaveData();

        // Marchands itinerants : circuit, etape, halte, nouvelles de la route
        // (l'identite et la position sont dans npcData ci-dessus).
        data.merchantData = TravellingMerchantManager.CaptureSaveData();

        // Inventory data
        if (PlayerRegistry.LocalInventory != null)
        {
            data.inventoryData = new InventorySaveData
            {
                items = new List<ItemSaveInfo>()
            };
            
            foreach (var item in PlayerRegistry.LocalInventory.GetAllItems())
            {
                data.inventoryData.items.Add(new ItemSaveInfo
                {
                    itemName = item.itemName,
                    quantity = item.quantity,
                    questId = item.questId,
                    readableContent = item.readableContent   // a note keeps its text (Lot C2 fix)
                });
            }
        }
        
        // Game settings
        data.gameSettings = new GameSettingsSaveData
        {
            masterVolume = AudioListener.volume,
            musicVolume = PlayerPrefs.GetFloat("MusicVolume", 1f),
            sfxVolume = PlayerPrefs.GetFloat("SFXVolume", 1f)
        };

        // Adventure Journal data
        if (AdventureJournalUI.Instance != null)
        {
            data.journalData = AdventureJournalUI.Instance.GetSaveData();
        }

        // Wallet data
        if (PlayerRegistry.LocalWallet != null)
        {
            data.walletData = new WalletSaveData { credits = PlayerRegistry.LocalWallet.Credits };
        }

        // Equipment (functional items bought in shops)
        if (PlayerRegistry.LocalEquipment != null)
        {
            data.equipmentData = PlayerRegistry.LocalEquipment.GetSaveData();
        }

        // Survival: health, needs, flask, rest point, camp, death bag (SPEC_survie §1.8)
        if (PlayerRegistry.LocalVitals != null)
        {
            data.vitalsData = PlayerRegistry.LocalVitals.GetSaveData();
        }

        // Weapon in hand (SPEC_survie P3); ammunition and trophies are inventory items
        if (PlayerRegistry.LocalWeapon != null)
        {
            data.weaponData = PlayerRegistry.LocalWeapon.GetSaveData();
        }

        // Guided start (null when no thread ever ran: older saves unchanged)
        data.guidedStartData = GuidedStartDirector.GetSaveData();

        // Recipes learnt from the artisans (character side, BACKLOG 1044)
        if (player != null) data.knownRecipesData = PlayerRecipes.Of(player.gameObject).GetSaveData();
        // Gathering goal of a recipe (character side, F7 BUG-20261217-221815)
        if (player != null) data.craftGoalData = PlayerCraftGoal.Of(player.gameObject).GetSaveData();
        // Look and name of the character (character side, lot mp_perso)
        if (player != null) data.appearanceData = PlayerLook.Of(player.gameObject).GetSaveData();

        // Conversations IA (mémoire cross-session)
        if (AIDialogueManager.Instance != null)
        {
            data.conversationsData = AIDialogueManager.Instance.GetSaveData();
        }

        // Horloge du jeu
        if (GameClock.Instance != null)
        {
            data.clockData = GameClock.Instance.GetSaveData();
        }

        // Bibliothèque des notes/indices trouvés
        if (LoreLibrary.Instance != null)
        {
            data.loreData = LoreLibrary.Instance.GetSaveData();
        }

        // Pool de rumeurs
        if (RumorPool.Instance != null)
        {
            data.rumorData = RumorPool.Instance.GetSaveData();
        }

        // Lore du monde (nom de planète, lieux nommés)
        if (WorldLore.Instance != null)
        {
            data.worldLoreData = WorldLore.Instance.GetSaveData();
        }

        // Lieux découverts (villages, sites majeurs)
        data.discoveryData = PlaceDiscovery.GetSaveData();

        // Brouillard de guerre des cartes (zones explorees)
        data.explorationData = MapExploration.GetSaveData();

        // Ecosysteme (territoires, animaux : age, faim, position)
        data.ecosystemData = EcosystemManager.CaptureSaveData();

        // Carnet de faune (especes observees, esquisses, notes)
        data.faunaNotebookData = FaunaNotebook.CaptureSaveData();

        // Reserves des hameaux (vivres, bois, peaux, herbes)
        data.hamletStoresData = HamletStoresSaveData.Capture();

        // Reputation du voyageur aupres des hameaux (SPEC_reputation)
        data.reputationData = ReputationSaveData.Capture();

        // Chasses en cours et parts de gibier rapportees (lot 5 PNJ)
        data.huntsData = HamletHunts.CaptureSaveData();

        // Menace nocturne : repit des hameaux, PNJ blesses (SPEC_menace_hameaux)
        data.threatsData = HamletThreats.CaptureSaveData();
        // PNJ qui veulent un mot (« ! ») : delais par PNJ, objet perdu en cours (cote monde)
        data.errandsData = NPCErrandBoard.CaptureSaveData();

        // Rayons des boutiques et chargement des marchands itinerants
        data.shopStockData = ShopStockSaveData.Capture();

        // Points de collecte vides et feux de camp du joueur (lots C1 / C2)
        data.gatherNodesData = GatherNodes.Capture();
        data.playerFiresData = PlayerCampfires.Capture();
        // Objets poses au sol (poids du sac, F7 230645) : cote monde
        data.groundItemsData = GroundItem.Capture();

        // Stocks de poissons par plan d'eau, hamecon perdu (SPEC_peche)
        data.fishStocksData = FishStocks.Capture();

        // Meteo : graine, forcage, sol mouille (cote monde, SPEC_meteo)
        data.weatherData = WeatherSystem.Capture();
        // Bucheronnage : arbres abattus, souches, repousse, billes au sol (SPEC_bucheronnage) : cote monde
        data.lumberData = LumberWorld.Capture();
        // Enclos des betes de bat : betes tuees, PV, position, naissances (cote monde)
        data.domesticPensData = DomesticPen.Capture();
        // Outils de travail laisses au sol par un PNJ interrompu (cote monde, outil_au_sol)
        data.worldToolsData = WorldTools.Capture();

        return data;
    }
    
    /// <summary>
    /// Apply loaded save data to the game
    /// </summary>
    void ApplySaveData(SaveData data)
    {
        HamletMerges.MigrateSave(data); // village_fusion: keys of merged hamlets -> their village (older saves)
        // Player position
        // CRITICAL: Find player in current scene, not old DontDestroyOnLoad instances
        GameObject playerObj = PlayerRegistry.LocalObject;
        PlayerControllerCC player = playerObj != null ? playerObj.GetComponent<PlayerControllerCC>() : null;
        
        Debug.Log($"[SaveGame] ApplySaveData - Found player: {(playerObj != null ? playerObj.name : "NULL")} (InstanceID: {(playerObj != null ? playerObj.GetInstanceID().ToString() : "N/A")})");
        
        if (player != null && data.playerData != null)
        {
            Debug.Log($"[SaveGame] Loading player position: {data.playerData.position}");
            Debug.Log($"[SaveGame] Loading player rotation: {data.playerData.rotation}");
            
            // Apply position
            player.transform.position = data.playerData.position;
            player.transform.rotation = Quaternion.Euler(data.playerData.rotation);
            player.currentStamina = data.playerData.currentStamina;
            
            // Force CharacterController to update its position
            CharacterController charController = player.GetComponent<CharacterController>();
            if (charController != null)
            {
                charController.enabled = false;
                player.transform.position = data.playerData.position;
                charController.enabled = true;
                Debug.Log($"[SaveGame] CharacterController updated, final position: {player.transform.position}");
            }
            // Restore camera zoom and position
            Camera mainCamera = Camera.main;
            Debug.Log($"[SaveGame] Found main camera: {(mainCamera != null ? mainCamera.name : "NULL")} (InstanceID: {(mainCamera != null ? mainCamera.GetInstanceID().ToString() : "N/A")})");
            
            if (mainCamera != null)
            {
                // Restore zoom if saved
                if (data.playerData.cameraZoom > 0)
                {
                    if (mainCamera.orthographic)
                    {
                        mainCamera.orthographicSize = data.playerData.cameraZoom;
                    }
                    else
                    {
                        mainCamera.fieldOfView = data.playerData.cameraZoom;
                    }
                }
                
                // Force camera to follow player position immediately
                // CRITICAL: Get CameraFollow from the main camera to avoid finding old instances
                CameraFollow cameraFollow = mainCamera.GetComponent<CameraFollow>();
                Debug.Log($"[SaveGame] Found CameraFollow: {(cameraFollow != null ? "YES" : "NO")}, Target: {(cameraFollow != null && cameraFollow.target != null ? cameraFollow.target.name : "NULL")} (Target InstanceID: {(cameraFollow != null && cameraFollow.target != null ? cameraFollow.target.GetInstanceID().ToString() : "N/A")})");
                
                // CRITICAL FIX: Reassign target if it's null (happens when returning from menu)
                if (cameraFollow != null && cameraFollow.target == null)
                {
                    cameraFollow.target = player.transform;
                    Debug.Log($"[SaveGame] CameraFollow target was NULL, reassigned to: {player.name} (InstanceID: {player.GetInstanceID()})");
                }
                
                if (cameraFollow != null && cameraFollow.target != null)
                {
                    // Update zoom if we have saved data
                    if (data.playerData.cameraZoom > 0)
                    {
                        cameraFollow.SetZoomInstant(data.playerData.cameraZoom);
                    }
                    
                    // Calculate correct camera position based on CameraFollow settings
                    Vector3 desiredCameraPosition;
                    if (cameraFollow.maintainConstantDistance)
                    {
                        Vector3 direction = cameraFollow.offset.normalized;
                        desiredCameraPosition = cameraFollow.target.position + direction * cameraFollow.fixedDistance;
                    }
                    else
                    {
                        desiredCameraPosition = cameraFollow.target.position + cameraFollow.offset;
                    }
                    
                    // Force camera to this position immediately (no lerp)
                    mainCamera.transform.position = desiredCameraPosition;
                    
                    Debug.Log($"[SaveGame] Camera repositioned to: {desiredCameraPosition} (CameraFollow instance: {cameraFollow.GetInstanceID()})");
                }
                else
                {
                    Debug.LogWarning($"[SaveGame] CameraFollow component not found on main camera or target is null!");
                }
            }
        }
        else
        {
            if (player == null)
                Debug.LogError("[SaveGame] PlayerControllerCC not found during load!");
            if (data.playerData == null)
                Debug.LogError("[SaveGame] No player data in save file!");
        }
        
        // Companion
        if (data.companionData != null && data.companionData.hasCompanion)
        {
            // Find or spawn companion
            CompanionController companion = FindFirstObjectByType<CompanionController>();
            if (companion != null)
            {
                companion.transform.position = data.companionData.position;
                companion.transform.rotation = Quaternion.Euler(data.companionData.rotation);
                companion.gameObject.SetActive(true);
            }
        }
        
        // Quests
        if (data.questData != null)
        {
            Debug.Log($"[SaveGame] Loading quest data: {data.questData.activeQuests.Count} active quests, {data.questData.completedQuests.Count} completed quests");
            
            if (QuestJournal.Instance != null)
            {
                // Clear current quests in both systems
                QuestJournal.Instance.ClearAllQuests();
                if (QuestManager.Instance != null)
                {
                    QuestManager.Instance.ClearAllQuests();
                }
                else
                {
                    Debug.LogError("[SaveGame] QuestManager.Instance is NULL during load!");
                }
                
                // Restore all quests to the journal first
                foreach (var questInfo in data.questData.activeQuests)
                {
                    // Handle completed and cancelled quests
                    if (questInfo.status == QuestStatus.Completed || questInfo.status == QuestStatus.Cancelled)
                    {
                        QuestToken token = new QuestToken(questInfo.questType, questInfo.questId);
                        token.description = questInfo.description;
                        
                        JournalQuest restoredQuest = new JournalQuest(token, questInfo.giverNPCName);
                        restoredQuest.status = questInfo.status;
                        restoredQuest.currentProgress = questInfo.currentProgress;
                        restoredQuest.maxProgress = questInfo.maxProgress;
                        
                        QuestJournal.Instance.allQuests.Add(restoredQuest);
                        Debug.Log($"[SaveGame] Restored {questInfo.status} quest to journal: {restoredQuest.questTitle}");
                    }
                }
                
                // Filter out only the truly active (InProgress) quests for recreation
                var activeQuestsToRecreate = data.questData.activeQuests
                    .Where(q => q.status == QuestStatus.InProgress)
                    .ToList();
                
                Debug.Log($"[SaveGame] Found {activeQuestsToRecreate.Count} in-progress quests to recreate in world");
                Debug.Log($"[SaveGame] Journal restored with {QuestJournal.Instance.allQuests.Count} total quests");
                
                // Then recreate active quests in the world (this will handle both QuestManager and QuestJournal)
                Debug.Log("[SaveGame] Starting coroutine to recreate active quest objects...");
                StartCoroutine(RunQuestRecreation(activeQuestsToRecreate));
            }
            else
            {
                Debug.LogError("[SaveGame] QuestJournal.Instance is NULL during load!");
            }
        }
        else
        {
            Debug.LogWarning("[SaveGame] No quest data in save file");
        }
        
        // NPCs — restaure ceux qui existent en scene ET recree les autres
        // depuis le prefab NPC_Template (cas des NPC proceduraux).
        if (data.npcData != null)
        {
            ApplyNPCSaveData(data.npcData);
        }

        // Marchands itinerants (apres les PNJ, retrouves par nom). Anciennes
        // saves : merchantData absent -> TravellingMerchantManager en spawnera.
        if (data.merchantData != null)
        {
            TravellingMerchantManager.ApplySaveData(data.merchantData);
        }

        // Shelves restored from a save made before equipment existed get it now
        // (idempotent for recent saves).
        EquipmentStock.StockAll();

        // Inventory
        if (data.inventoryData != null && PlayerRegistry.LocalInventory != null)
        {
            PlayerRegistry.LocalInventory.ClearInventory();
            
            // The saved bag comes back whole, whatever it weighs (the weight gate is for what is taken in play).
            PlayerRegistry.LocalInventory.SuspendWeightGate = true;
            try
            {
                foreach (var item in data.inventoryData.items)
                {
                    PlayerRegistry.LocalInventory.AddItem(ItemIdMigration.Resolve(item.itemName), item.quantity, item.questId ?? "", item.readableContent);
                }
            }
            finally { PlayerRegistry.LocalInventory.SuspendWeightGate = false; }
        }
        
        // Game settings
        if (data.gameSettings != null)
        {
            // masterVolume / musicVolume / sfxVolume are still read from the JSON (old saves stay valid)
            // but no longer restored: audio volumes are machine settings (options screen), not save state.
            // A save made during a time skip held a lowered listener volume: back to normal (1, as TimeSkipDirector).
            AudioListener.volume = 1f;
        }

        // Adventure Journal
        if (AdventureJournalUI.Instance != null && data.journalData != null)
        {
            AdventureJournalUI.Instance.LoadSaveData(data.journalData);
        }

        // Wallet
        if (PlayerRegistry.LocalWallet != null)
        {
            PlayerRegistry.LocalWallet.LoadCredits(data.walletData != null ? data.walletData.credits : 0);
        }

        // Equipment (old saves: null -> nothing owned)
        if (PlayerRegistry.LocalEquipment != null)
        {
            PlayerRegistry.LocalEquipment.LoadSaveData(data.equipmentData);
        }
        // Rifle and cartridges taken out of the game (2026-12-16): removed once (no refund since 2026-12-16), after the bag, purse and equipment.
        ItemIdMigration.SettleRetired(data.equipmentData);

        // Survival (old saves: null -> full health and needs, no camp, no bag)
        if (PlayerRegistry.LocalVitals != null)
        {
            PlayerRegistry.LocalVitals.LoadSaveData(data.vitalsData);
        }

        // Weapon in hand, after the equipment (old saves: null -> hands free; the knife is granted)
        if (PlayerRegistry.LocalWeapon != null)
        {
            PlayerRegistry.LocalWeapon.LoadSaveData(data.weaponData);
        }

        // Guided start (null: older save or unguided game -> no thread; a loaded game never starts one)
        GuidedStartDirector.ApplySaveData(data.guidedStartData);

        // Recipes learnt (older saves: null -> every station recipe known, as before the learning)
        if (player != null) PlayerRecipes.Of(player.gameObject).LoadSaveData(data.knownRecipesData);
        // Gathering goal (null: none, older saves too)
        if (player != null) PlayerCraftGoal.Of(player.gameObject).LoadSaveData(data.craftGoalData);
        // Character look and name (older saves: null -> the scene's model, « Voyageur »)
        if (player != null) PlayerLook.Of(player.gameObject).LoadSaveData(data.appearanceData);

        // Conversations IA
        if (AIDialogueManager.Instance != null && data.conversationsData != null)
        {
            AIDialogueManager.Instance.LoadSaveData(data.conversationsData);
        }

        // Horloge
        if (GameClock.Instance != null && data.clockData != null)
        {
            GameClock.Instance.LoadSaveData(data.clockData);
        }

        // Lore — the library does not exist yet on a fresh launch (it is created
        // on the first pickup): create it, or the picked notes are lost.
        if (data.loreData != null)
        {
            LoreLibrary.GetOrCreate().LoadSaveData(data.loreData);
        }

        // Rumeurs
        if (RumorPool.Instance != null && data.rumorData != null)
        {
            RumorPool.Instance.LoadSaveData(data.rumorData);
        }

        // Lore monde
        if (WorldLore.Instance != null && data.worldLoreData != null)
        {
            WorldLore.Instance.LoadSaveData(data.worldLoreData);
        }

        // Lieux découverts (null pour les anciennes sauvegardes : aucun)
        PlaceDiscovery.LoadSaveData(data.discoveryData);

        // Brouillard de guerre (vide pour les anciennes sauvegardes : revele autour du joueur)
        MapExploration.LoadSaveData(data.explorationData);

        // Ecosysteme (null pour les anciennes sauvegardes : population generee au chargement)
        EcosystemManager.ApplySaveData(data.ecosystemData);

        // Carnet de faune (null pour les anciennes sauvegardes : carnet vide)
        FaunaNotebook.ApplySaveData(data.faunaNotebookData);

        // Reserves des hameaux (null pour les anciennes sauvegardes : niveaux de nouvelle partie)
        HamletStoresSaveData.Apply(data.hamletStoresData);

        // Reputation aupres des hameaux (anciennes sauvegardes : inconnu partout, 0)
        ReputationSaveData.Apply(data.reputationData);

        // Chasses en cours a la sauvegarde : resolues et livrees une fois le monde revenu (null pour les anciennes saves)
        HamletHunts.ApplySaveData(data.huntsData);

        // Menace nocturne (null pour les anciennes sauvegardes : aucun repit, aucun blesse)
        HamletThreats.ApplySaveData(data.threatsData);
        // PNJ qui veulent un mot (null pour les anciennes sauvegardes : aucun delai, aucun objet perdu)
        NPCErrandBoard.ApplySaveData(data.errandsData);

        // Rayons des boutiques (null pour les anciennes sauvegardes : premier reassort a l'ouverture)
        ShopStockSaveData.Apply(data.shopStockData);

        // Points de collecte vides et feux du joueur (null pour les anciennes sauvegardes : tout plein, aucun feu)
        GatherNodes.Apply(data.gatherNodesData);
        PlayerCampfires.Apply(data.playerFiresData);
        // Objets au sol (null pour les anciennes sauvegardes : rien au sol)
        GroundItem.Apply(data.groundItemsData);

        // Stocks de poissons (null pour les anciennes sauvegardes : tous les plans d'eau pleins)
        FishStocks.Apply(data.fishStocksData);

        // Meteo (null pour les anciennes sauvegardes : la meteo tiree pour cette session)
        WeatherSystem.Apply(data.weatherData);
        // Bucheronnage (null pour les anciennes sauvegardes : tous les arbres debout, aucune bille)
        LumberWorld.Apply(data.lumberData);
        // Enclos des betes de bat (null pour les anciennes sauvegardes : enclos tel que pose dans la scene)
        DomesticPen.Apply(data.domesticPensData);
        // Outils au sol (null pour les anciennes sauvegardes : tous les outils a leur place)
        WorldTools.Apply(data.worldToolsData);
    }
    
    /// <summary>
    /// Check if a save file exists
    /// </summary>
    public bool SaveExists(string saveName = null)
    {
        if (string.IsNullOrEmpty(saveName))
            saveName = saveFileName;
        
        string filePath = Path.Combine(savePath, saveName + ".json");
        return File.Exists(filePath);
    }
    
    /// <summary>
    /// Delete a save file
    /// </summary>
    public void DeleteSave(string saveName = null)
    {
        if (string.IsNullOrEmpty(saveName))
            saveName = saveFileName;
        
        string filePath = Path.Combine(savePath, saveName + ".json");
        
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
            Debug.Log($"[SaveGame] Deleted save: {filePath}");
        }
    }
    
    /// <summary>
    /// Get list of all save files
    /// </summary>
    public string[] GetAllSaves()
    {
        string[] files = Directory.GetFiles(savePath, "*.json");
        for (int i = 0; i < files.Length; i++)
        {
            files[i] = Path.GetFileNameWithoutExtension(files[i]);
        }
        return files;
    }
    
    /// <summary>
    /// Coroutine to recreate quest objects after load
    /// </summary>
    bool questRecreationRunning;

    IEnumerator RunQuestRecreation(List<QuestSaveInfo> questInfos)
    {
        questRecreationRunning = true;
        try { yield return RecreateQuestObjectsAfterLoad(questInfos); }
        finally { questRecreationRunning = false; }
    }

    // Closes the silent restoration once the quests are rebuilt (a few frames after the load).
    IEnumerator EndRestoreWhenSettled()
    {
        yield return null;
        float deadline = Time.realtimeSinceStartup + 15f;
        while (questRecreationRunning && Time.realtimeSinceStartup < deadline) yield return null;
        RestoreScope.End();
    }

    IEnumerator RecreateQuestObjectsAfterLoad(List<QuestSaveInfo> questInfos)
    {
        // Wait a frame to ensure everything is initialized
        yield return null;
        
        if (QuestManager.Instance == null)
        {
            Debug.LogError("[SaveGame] QuestManager.Instance is null, cannot recreate quest objects");
            yield break;
        }
        
        // Clear any existing quests first
        QuestManager.Instance.ClearAllQuests();
        
        foreach (var questInfo in questInfos)
        {
            if (questInfo.status == QuestStatus.InProgress)
            {
                Debug.Log($"[SaveGame] Recreating quest: {questInfo.questTitle} (ID: {questInfo.questId})");
                Debug.Log($"[SaveGame] Quest details - Type: {questInfo.questType}, Zone: {questInfo.zoneName}, Object: {questInfo.objectName}, Target: {questInfo.targetName}");
                
                // Create the quest in QuestManager
                QuestToken token = new QuestToken(questInfo.questType, questInfo.questId);
                token.description = questInfo.description;
                token.objectName = questInfo.objectName;
                token.zoneName = questInfo.zoneName;
                token.targetName = questInfo.targetName;
                token.quantity = questInfo.maxProgress;
                
                // Try to determine the zone type from the zone name
                if (!string.IsNullOrEmpty(questInfo.zoneName))
                {
                    // First try to find the actual zone in the world
                    QuestZone[] allZones = FindObjectsByType<QuestZone>(FindObjectsSortMode.None);
                    foreach (var zone in allZones)
                    {
                        if (zone.MatchesId(questInfo.zoneName))
                        {
                            token.zoneName = zone.zoneName; // canonical id (the save may hold another spelling)
                            token.zoneType = zone.zoneType;
                            Debug.Log($"[SaveGame] Found matching zone: {zone.zoneName} of type {zone.zoneType}");
                            break;
                        }
                    }
                    
                    // If we didn't find the exact zone, try to parse the zone type
                    if (!token.zoneType.HasValue)
                    {
                        token.zoneType = QuestTokenDetector.Instance?.ParseZoneType(questInfo.zoneName);
                        Debug.Log($"[SaveGame] Parsed zone type from name: {token.zoneType}");
                    }
                }
                
                // Remove the quest from journal temporarily to avoid duplication
                var journalQuest = QuestJournal.Instance.allQuests.FirstOrDefault(q => q.questId == questInfo.questId);
                if (journalQuest != null)
                {
                    QuestJournal.Instance.allQuests.Remove(journalQuest);
                }
                
                // This will create the quest and spawn only remaining objects
                bool created = QuestManager.Instance.CreateQuestFromToken(token, questInfo.giverNPCName, questInfo.currentProgress);
                
                if (!created)
                {
                    Debug.LogError($"[SaveGame] Failed to recreate quest: {questInfo.questTitle}");
                    Debug.LogError($"[SaveGame] Make sure zone '{questInfo.zoneName}' supports object type required for {questInfo.questType} quests");
                    
                    // Re-add to journal if creation failed
                    if (journalQuest != null)
                    {
                        QuestJournal.Instance.allQuests.Add(journalQuest);
                    }
                    continue;
                }
                
                // Wait a frame for objects to be created
                yield return null;
                
                // Update progress in journal
                var activeQuest = QuestManager.Instance.GetActiveQuestPublic(questInfo.questId);
                if (activeQuest != null)
                {
                    Debug.Log($"[SaveGame] Quest recreated with progress: {questInfo.currentProgress}/{questInfo.maxProgress}");
                    
                    // Update progress in journal too
                    var newJournalQuest = QuestJournal.Instance.allQuests.FirstOrDefault(q => q.questId == questInfo.questId);
                    if (newJournalQuest != null)
                    {
                        newJournalQuest.currentProgress = questInfo.currentProgress;
                        newJournalQuest.status = questInfo.status;
                    }
                    
                    // If we have saved object positions, restore them
                    if (questInfo.spawnedObjects != null && questInfo.spawnedObjects.Count > 0)
                    {
                        Debug.Log($"[SaveGame] Quest {questInfo.questTitle} had {questInfo.spawnedObjects.Count} spawned objects saved");

                        // Only restore positions for ACTIVE objects (not collected)
                        var activeObjects = questInfo.spawnedObjects.Where(obj => obj.isActive).ToList();
                        Debug.Log($"[SaveGame] {activeObjects.Count} objects are still active (not collected)");

                        // Restore positions for items qui sont encore actifs.
                        for (int i = 0; i < activeQuest.spawnedObjects.Count && i < activeObjects.Count; i++)
                        {
                            var spawnedObj = activeQuest.spawnedObjects[i];
                            var savedObj = activeObjects[i];

                            if (spawnedObj != null)
                            {
                                spawnedObj.transform.position = savedObj.position;
                                spawnedObj.transform.rotation = Quaternion.Euler(savedObj.rotation);
                                spawnedObj.SetActive(true);
                                Debug.Log($"[SaveGame] Restored position for {savedObj.objectName} at {savedObj.position}");
                            }
                        }

                        // Désactive + détruit les items en surplus : la quête vient
                        // d'être recréée à plein (ex. 5 items), mais seuls activeObjects
                        // restaient avant le save (ex. 2). Les autres ont déjà été ramassés.
                        for (int i = activeObjects.Count; i < activeQuest.spawnedObjects.Count; i++)
                        {
                            var extra = activeQuest.spawnedObjects[i];
                            if (extra != null)
                            {
                                Debug.Log($"[SaveGame] Destroying already-collected spawn: {extra.name}");
                                Destroy(extra);
                            }
                        }
                        if (activeQuest.spawnedObjects.Count > activeObjects.Count)
                        {
                            activeQuest.spawnedObjects.RemoveRange(activeObjects.Count,
                                activeQuest.spawnedObjects.Count - activeObjects.Count);
                        }

                        // TREASURE: the HUD target follows the restored dig spot.
                        QuestManager.Instance.AnchorTreasureZoneOnDigSpot(activeQuest);
                    }
                }
                else
                {
                    Debug.LogError($"[SaveGame] Could not find active quest after creation: {questInfo.questId}");
                }
            }
        }
        
        // Restore tracked quest
        var trackedQuest = questInfos.FirstOrDefault(q => q.isTracked);
        if (trackedQuest != null)
        {
            QuestJournal.Instance.SetTrackedQuest(trackedQuest.questId);
            Debug.Log($"[SaveGame] Restored tracked quest: {trackedQuest.questTitle}");
        }
        
        // Final refresh of markers
        yield return null;
        if (QuestMarkerSystem.Instance != null)
        {
            QuestMarkerSystem.Instance.RefreshMarkers();
            Debug.Log("[SaveGame] Final marker refresh after recreating quest objects");
        }
    }
    
    /// <summary>
    /// Read-only peek at a save file (slot lists, loading screen): the parsed
    /// data, or null if missing / unreadable. Applies nothing.
    /// </summary>
    public SaveData ReadSaveData(string saveName)
    {
        string fullPath = Path.Combine(savePath, saveName + ".json");
        if (!File.Exists(fullPath)) return null;
        try { return SaveFileFormat.ToSaveData(SaveFileFormat.Parse(File.ReadAllText(fullPath))); }
        catch { return null; }
    }

    /// <summary>
    /// Read-only peek at a save file in the current format (world + every character, multiplayer
    /// metadata); older files are migrated in memory. Null if missing / unreadable.
    /// </summary>
    public SaveFile ReadSaveFile(string saveName)
    {
        string fullPath = Path.Combine(savePath, saveName + ".json");
        if (!File.Exists(fullPath)) return null;
        try { return SaveFileFormat.Parse(File.ReadAllText(fullPath)); }
        catch { return null; }
    }

    /// <summary>
    /// Sets the player-given name of an existing save (empty = back to the slot
    /// name). Only that field changes: the file is read, patched and written back.
    /// </summary>
    public bool RenameSave(string saveName, string displayName)
    {
        string fullPath = Path.Combine(savePath, saveName + ".json");
        SaveFile data = ReadSaveFile(saveName);
        if (data == null) return false;
        data.displayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();
        data.formatVersion = SaveFileFormat.CurrentVersion; // every character is kept
        try
        {
            File.WriteAllText(fullPath, SaveFileFormat.ToJson(data));
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SaveGame] Failed to rename save '{saveName}': {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Get the save date/time for a specific save
    /// </summary>
    public System.DateTime GetSaveDateTime(string saveName)
    {
        string fullPath = Path.Combine(savePath, saveName + ".json");
        
        if (File.Exists(fullPath))
        {
            try
            {
                // Try to read the save time from the file
                string jsonData = File.ReadAllText(fullPath);
                SaveFile data = SaveFileFormat.Parse(jsonData);
                
                if (!string.IsNullOrEmpty(data.saveTime))
                {
                    if (System.DateTime.TryParse(data.saveTime, out System.DateTime saveTime))
                    {
                        return saveTime;
                    }
                }
                
                // Fallback to file modification time
                return File.GetLastWriteTime(fullPath);
            }
            catch
            {
                // If we can't read the file, use file modification time
                return File.GetLastWriteTime(fullPath);
            }
        }
        
        return System.DateTime.MinValue;
    }

    // ───────────────────────── NPC population (shared) ─────────────────────────
    // Used by the save and by the editor-only DevPopulationCache.

    /// <summary>
    /// Captures every NPC in the scene: AI identity (role, description, colour),
    /// transform, home and shop catalogue.
    /// </summary>
    public static List<NPCSaveData> CaptureNPCSaveData()
    {
        var result = new List<NPCSaveData>();
        NPC[] allNPCs = FindObjectsByType<NPC>(FindObjectsSortMode.None);
        foreach (NPC npc in allNPCs)
        {
            if (IsUnnamedNpc(npc.npcName)) continue;   // never named: not a villager (BUG-20261217-221720)
            var shop = npc.GetComponent<Shop>();
            var catalog = new List<NPCShopItemSaveData>();
            if (shop != null && shop.catalog != null)
            {
                foreach (var it in shop.catalog)
                {
                    catalog.Add(new NPCShopItemSaveData
                    {
                        itemName = it.itemName,
                        price = it.price,
                        description = it.description
                    });
                }
            }
            result.Add(new NPCSaveData
            {
                npcName = npc.npcName,
                position = NPCRoutine.SavePosition(npc.gameObject), // a lookout up its tower: the foot of the ladder
                rotation = npc.transform.rotation.eulerAngles,
                isActive = npc.gameObject.activeSelf,
                npcRole = npc.npcRole,
                npcDescription = npc.npcDescription,
                npcColorRGB = new Vector3(npc.npcColor.r, npc.npcColor.g, npc.npcColor.b),
                shopCatalog = catalog,
                hasHome = NPCRoutine.TryGetHome(npc.gameObject, out Vector3 npcHome),
                homePosition = npcHome,
                hasHouse = NPCRoutine.TryGetHouse(npc.gameObject, out Vector3 houseDoor),
                houseDoor = houseDoor,
                hasNeeds = NPCNeeds.TryCapture(npc.gameObject, out NeedsState npcNeeds),
                needs = npcNeeds,
                life = NPCLifeSave.Capture(npc.gameObject)
            });
        }
        return result;
    }

    /// <summary>
    /// Restores the NPCs found in the scene (by name) and recreates the others
    /// from the NPC_Template prefab (procedural NPCs).
    /// </summary>
    /// <summary>Default name of NPC_Template / <see cref="NPC.npcName"/>: an NPC still called so was never named.</summary>
    const string TemplateNpcName = "Alien Trader";

    static bool IsUnnamedNpc(string name) => string.IsNullOrWhiteSpace(name) || name == TemplateNpcName;

    public static void ApplyNPCSaveData(List<NPCSaveData> npcDataList)
    {
        if (npcDataList == null) return;

        NPC[] allNPCs = FindObjectsByType<NPC>(FindObjectsSortMode.None);
        GameObject npcPrefab = Resources.Load<GameObject>("NPC_Template");
        Transform npcParent = GameObject.Find("NPC")?.transform;

        foreach (var npcData in npcDataList)
        {
            // An entry never named (empty, or the template's « Alien Trader ») made a ghost from NPC_Template
            // at each load: a copy of the guided-start mentor named « Alien Trader » (BUG-20261217-221720).
            if (IsUnnamedNpc(npcData.npcName))
            {
                Debug.Log($"[SaveGame] PNJ sans nom propre ignoré : '{npcData.npcName}' ({npcData.npcRole}).");
                continue;
            }
            NPC npc = System.Array.Find(allNPCs, n => n.npcName == npcData.npcName);

            // PNJ introuvable : recree via le prefab Resources.
            if (npc == null)
            {
                if (npcPrefab == null)
                {
                    Debug.LogWarning($"[SaveGame] NPC '{npcData.npcName}' absent et prefab NPC_Template introuvable — skip.");
                    continue;
                }
                var go = Instantiate(npcPrefab, npcData.position, Quaternion.Euler(npcData.rotation));
                if (npcParent != null) go.transform.SetParent(npcParent, true);
                go.name = npcData.npcName;
                npc = go.GetComponent<NPC>();
            }

            npc.transform.position = npcData.position;
            npc.transform.rotation = Quaternion.Euler(npcData.rotation);
            npc.gameObject.SetActive(npcData.isActive);

            // Champs IA (compatibles avec les anciennes saves : on
            // n'ecrase pas si les champs serialises sont vides).
            if (!string.IsNullOrEmpty(npcData.npcName)) npc.npcName = npcData.npcName;
            if (!string.IsNullOrEmpty(npcData.npcRole)) npc.npcRole = npcData.npcRole;
            if (!string.IsNullOrEmpty(npcData.npcDescription)) npc.npcDescription = npcData.npcDescription;
            if (npcData.npcColorRGB != Vector3.zero)
                npc.npcColor = new Color(npcData.npcColorRGB.x, npcData.npcColorRGB.y, npcData.npcColorRGB.z);
            // Domicile (saves recentes) : un PNJ sauve en chemin ne demenage pas.
            if (npcData.hasHome) NPCRoutine.RestoreHome(npc.gameObject, npcData.homePosition);
            // Maison et besoins (lot 2 PNJ ; absents des anciennes saves : maison a l'apparition, besoins tires 60-100).
            if (npcData.hasHouse) NPCRoutine.RestoreHouse(npc.gameObject, npcData.houseDoor);
            if (npcData.hasNeeds) NPCNeeds.Restore(npc.gameObject, npcData.needs);

            // Catalogue Shop : restaure les items pour eviter la
            // regeneration IA au prochain Play.
            if (npcData.shopCatalog != null && npcData.shopCatalog.Count > 0)
            {
                var shop = npc.GetComponent<Shop>();
                if (shop != null)
                {
                    shop.catalog.Clear();
                    foreach (var it in npcData.shopCatalog)
                    {
                        // Renamed equipment ids (lanterne_a_plasma -> lanterne_a_huile...):
                        // the item takes the new id and the catalogue's current text.
                        string itemId = EquipmentCatalog.ResolveId(it.itemName);
                        EquipmentDefinition renamed = itemId != it.itemName ? EquipmentCatalog.Get(itemId) : null;
                        shop.catalog.Add(new ShopItem
                        {
                            itemName = itemId,
                            price = it.price,
                            description = renamed != null ? renamed.description : it.description
                        });
                    }
                }
            }
        }

        // Day logs, news and acquaintances (lot 3 PNJ) once every NPC exists; absent from older saves.
        NPCLifeSave.RestoreAll(npcDataList);
    }
}

// Save data structures
/// <summary>
/// Flat view of a save used by capture / apply: the world plus ONE character. On disk the save is a
/// <see cref="SaveFile"/> (world + characters, SaveFileFormat.cs): a new field here must also be placed
/// in WorldSaveData or CharacterSaveData.
/// </summary>
[System.Serializable]
public class SaveData
{
    /// <summary>Name given by the player in the save menu (null = slot name).</summary>
    public string displayName;
    public string saveTime;
    public float playTime;
    public PlayerSaveData playerData;
    public CompanionSaveData companionData;
    public QuestSaveData questData;
    public List<NPCSaveData> npcData;
    public InventorySaveData inventoryData;
    public GameSettingsSaveData gameSettings;
    public AdventureJournalUI.JournalSaveData journalData;
    public WalletSaveData walletData;
    public EquipmentSaveData equipmentData;
    public ConversationsSaveData conversationsData;
    public GameClockSaveData clockData;
    public LoreSaveData loreData;
    public RumorSaveData rumorData;
    public WorldLoreSaveData worldLoreData;
    public PlaceDiscoverySaveData discoveryData;
    public MapExplorationSaveData explorationData;
    public TravellingMerchantSaveData merchantData;
    public EcosystemSaveData ecosystemData;
    public FaunaNotebookSaveData faunaNotebookData;
    public HamletStoresSaveData hamletStoresData;
    public ReputationSaveData reputationData;
    public HuntSaveData huntsData;
    public HamletThreatSaveData threatsData;
    /// <summary>NPCs who want a word: per-NPC delays in game minutes, lost tool in progress (world side); null for older saves.</summary>
    public NPCErrandSaveData errandsData;
    public ShopStockSaveData shopStockData;
    public GatherNodesSaveData gatherNodesData;
    public PlayerFiresSaveData playerFiresData;
    /// <summary>Items lying on the ground (world side, F7 230645); null for older saves.</summary>
    public GroundItemsSaveData groundItemsData;
    public FishStocksSaveData fishStocksData;
    /// <summary>Weather: seed, forced regime, ground wetness (world side, SPEC_meteo); null for older saves.</summary>
    public WeatherSaveData weatherData;
    /// <summary>Woodcutting (world side, SPEC_bucheronnage); null for older saves.</summary>
    public LumberSaveData lumberData;
    /// <summary>Hamlet beasts of burden per pen (world side): dead ones, health, position, births; null for older saves.</summary>
    public DomesticPensSaveData domesticPensData;
    /// <summary>Work tools left on the ground by an interrupted villager (world side, outil_au_sol); null for older saves.</summary>
    public WorldToolsSaveData worldToolsData;
    public PlayerVitalsSaveData vitalsData;
    public WeaponSaveData weaponData;
    /// <summary>Guided start (SPEC_debut_de_partie §5); null for older saves and unguided games.</summary>
    public GuidedStartSaveData guidedStartData;
    /// <summary>Station recipes learnt from the artisans (character side, BACKLOG 1044); null for older saves (all known).</summary>
    public KnownRecipesSaveData knownRecipesData;
    /// <summary>Gathering goal of a recipe (character side, PlayerCraftGoal); null when none and for older saves.</summary>
    public CraftGoalSaveData craftGoalData;
    /// <summary>Look and name from the character creator (character side, lot mp_perso); null / empty for older saves.</summary>
    public CharacterAppearance appearanceData;
}

[System.Serializable]
public class WalletSaveData
{
    public int credits;
}

[System.Serializable]
public class PlayerSaveData
{
    public Vector3 position;
    public Vector3 rotation;
    public float currentStamina;
    public float health;
    public float cameraZoom; // Added camera zoom/size
}

[System.Serializable]
public class CompanionSaveData
{
    public bool hasCompanion;
    public string companionType;
    public Vector3 position;
    public Vector3 rotation;
}

[System.Serializable]
public class QuestSaveData
{
    public List<QuestSaveInfo> activeQuests;
    public List<string> completedQuests;
}

[System.Serializable]
public class QuestSaveInfo
{
    public string questId;
    public string questTitle;
    public string description;
    public QuestType questType;
    public QuestStatus status;
    public int currentProgress;
    public int maxProgress;
    public string giverNPCName;
    public bool isTracked;
    // Additional fields for quest reconstruction
    public string objectName;
    public string zoneName;
    public string targetName;
    // Quest objects in world
    public List<QuestObjectSaveInfo> spawnedObjects;
}

[System.Serializable]
public class QuestObjectSaveInfo
{
    public string objectName;
    public Vector3 position;
    public Vector3 rotation;
    public bool isActive;
    public string objectType; // "item", "npc", "marker", "terminal"
}

[System.Serializable]
public class NPCSaveData
{
    public string npcName;
    public Vector3 position;
    public Vector3 rotation;
    public bool isActive;
    // Persisters l'identite IA pour recreer les NPC proceduraux au load
    // (sinon WorldNPCPopulator les regenererait differemment a chaque save).
    public string npcRole;
    public string npcDescription;
    public Vector3 npcColorRGB; // Color RGB
    public List<NPCShopItemSaveData> shopCatalog;
    // Domicile de NPCRoutine (absent des anciennes saves : hasHome false = point de chargement).
    public bool hasHome;
    public Vector3 homePosition;
    // Maison (porte de la NPCHome) et besoins (lot 2 PNJ ; false dans les anciennes saves).
    public bool hasHouse;
    public Vector3 houseDoor;
    public bool hasNeeds;
    public NeedsState needs;
    // Journal du jour, nouvelles connues, connaissances (lot 3 PNJ ; vide dans les anciennes saves).
    public NPCLifeSaveData life;
}

[System.Serializable]
public class NPCShopItemSaveData
{
    public string itemName;
    public int price;
    public string description;
}

[System.Serializable]
public class InventorySaveData
{
    public List<ItemSaveInfo> items;
}

[System.Serializable]
public class ItemSaveInfo
{
    public string itemName;
    public int quantity;
    public string questId;
    /// <summary>Text of a readable item (a note); null otherwise. Missing in saves before Lot C2.</summary>
    public string readableContent;
}

[System.Serializable]
public class GameSettingsSaveData
{
    public float masterVolume;
    public float musicVolume;
    public float sfxVolume;
}
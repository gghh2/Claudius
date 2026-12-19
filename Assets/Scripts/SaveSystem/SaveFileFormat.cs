using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// On-disk save, format 2 (ETUDE_MULTIJOUEUR §3.7, step 0 point 5): one shared world plus a list of
/// characters, each indexed by a stable player id. Solo writes one character (<see cref="SaveSession.SoloPlayerId"/>).
///
/// The game itself still works on the flat <see cref="SaveData"/> (capture / apply in SaveGameManager): it is
/// the view of the world plus ONE character. <see cref="SaveFileFormat"/> converts between the two, so solo
/// sees no change. Format 1 = the flat SaveData written as is (no « formatVersion » key): migrated on load.
///
/// Rule: a new block of the save goes into SaveData AND into exactly one of <see cref="WorldSaveData"/>
/// (shared, host side) or <see cref="CharacterSaveData"/> (per player), plus one line in each copy method
/// below. The editor check (Tools/Claudius/Save/Vérifier le format des sauvegardes) lists a field mapped nowhere.
/// </summary>
[Serializable]
public class SaveFile
{
    /// <summary>2 for this format; absent (0) in format-1 files.</summary>
    public int formatVersion;

    // ── Metadata (slot lists) ──
    /// <summary>Name given by the player in the save menu (null = slot name).</summary>
    public string displayName;
    public string saveTime;
    public float playTime;
    /// <summary>Saved during (or from) a multiplayer game: the slot lists say so. False in solo.</summary>
    public bool isMultiplayer;
    /// <summary>Name of the host who saved the game (multiplayer only, else empty).</summary>
    public string hostName;
    /// <summary>Player id of the host's character (the one solo takes when it has no own character).</summary>
    public string hostPlayerId;
    /// <summary>Number of characters in the file (1 in solo).</summary>
    public int playerCount;
    /// <summary>Names of the characters' players, in file order (empty names left out).</summary>
    public List<string> playerNames = new List<string>();

    // ── Content ──
    public WorldSaveData world;
    public List<CharacterSaveData> characters = new List<CharacterSaveData>();

    /// <summary>Version the file had on disk before migration (1 = flat SaveData). Not saved.</summary>
    [NonSerialized] public int loadedFromVersion;

    public CharacterSaveData FindCharacter(string playerId)
    {
        if (characters == null || string.IsNullOrEmpty(playerId)) return null;
        foreach (CharacterSaveData c in characters)
            if (c != null && c.playerId == playerId) return c;
        return null;
    }
}

/// <summary>
/// World side of the save: everything shared by the players, owned by the host in multiplayer.
/// Reputation is the group's (ETUDE §7.7), the quest journal is common (decision of 2026-12-18).
/// </summary>
[Serializable]
public class WorldSaveData
{
    public GameClockSaveData clockData;
    public WeatherSaveData weatherData;
    public QuestSaveData questData;
    public List<NPCSaveData> npcData;
    public TravellingMerchantSaveData merchantData;
    public ConversationsSaveData conversationsData;
    public RumorSaveData rumorData;
    public WorldLoreSaveData worldLoreData;
    public EcosystemSaveData ecosystemData;
    public HamletStoresSaveData hamletStoresData;
    public ReputationSaveData reputationData;
    public HuntSaveData huntsData;
    public HamletThreatSaveData threatsData;
    public NPCErrandSaveData errandsData;
    public ShopStockSaveData shopStockData;
    public GatherNodesSaveData gatherNodesData;
    public PlayerFiresSaveData playerFiresData;
    public GroundItemsSaveData groundItemsData;
    public FishStocksSaveData fishStocksData;
    public LumberSaveData lumberData;
    public DomesticPensSaveData domesticPensData;
    public WorldToolsSaveData worldToolsData;
}

/// <summary>
/// Character side of the save: one per player, found by <see cref="playerId"/> (solo: « local »;
/// multiplayer: the stable id of the session's authentication).
/// </summary>
[Serializable]
public class CharacterSaveData
{
    public string playerId;
    public string playerName;

    public PlayerSaveData playerData;
    public PlayerVitalsSaveData vitalsData;
    public InventorySaveData inventoryData;
    public EquipmentSaveData equipmentData;
    public WeaponSaveData weaponData;
    public WalletSaveData walletData;
    public CompanionSaveData companionData;
    public AdventureJournalUI.JournalSaveData journalData;
    public LoreSaveData loreData;
    public PlaceDiscoverySaveData discoveryData;
    public MapExplorationSaveData explorationData;
    public FaunaNotebookSaveData faunaNotebookData;
    public GuidedStartSaveData guidedStartData;
    public KnownRecipesSaveData knownRecipesData;
    public CraftGoalSaveData craftGoalData;
    /// <summary>Look and name chosen in the character creator (lot mp_perso); empty for older saves.</summary>
    public CharacterAppearance appearanceData;
    /// <summary>Kept for older files only (volumes are machine settings, never restored).</summary>
    public GameSettingsSaveData gameSettings;
}

/// <summary>
/// Who is saving: solo defaults. The network layer sets these when a session starts and calls
/// <see cref="Reset"/> when it ends. Only the host saves.
/// </summary>
public static class SaveSession
{
    /// <summary>Player id of the solo character.</summary>
    public const string SoloPlayerId = "local";

    /// <summary>True while a multiplayer session runs (the slot lists show it).</summary>
    public static bool IsMultiplayer;
    /// <summary>Host's display name, written in the file during a multiplayer session.</summary>
    public static string HostName;
    /// <summary>Stable id of this machine's player (solo: <see cref="SoloPlayerId"/>).</summary>
    public static string LocalPlayerId = SoloPlayerId;
    /// <summary>Name of this machine's player (may stay empty in solo).</summary>
    public static string LocalPlayerName;
    /// <summary>Characters of the other connected players, captured by the network layer (null in solo).</summary>
    public static Func<IEnumerable<CharacterSaveData>> RemoteCharacters;

    /// <summary>
    /// File of the game being played (set by a load, cleared by a new game): its characters that are
    /// neither local nor connected are written back, so an absent player keeps their character.
    /// </summary>
    public static SaveFile LoadedGame { get; private set; }

    public static void SetLoadedGame(SaveFile file) => LoadedGame = file;
    public static void ClearLoadedGame() => LoadedGame = null;

    public static void Reset()
    {
        IsMultiplayer = false;
        HostName = null;
        LocalPlayerId = SoloPlayerId;
        LocalPlayerName = null;
        RemoteCharacters = null;
    }
}

/// <summary>Reads, migrates and builds <see cref="SaveFile"/>s; converts to / from the flat <see cref="SaveData"/>.</summary>
public static class SaveFileFormat
{
    public const int CurrentVersion = 2;

    [Serializable] public sealed class VersionHeader { public int formatVersion; }

    /// <summary>Parses a save file of any version into the current format (null if empty or unreadable).</summary>
    public static SaveFile Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        VersionHeader header = JsonUtility.FromJson<VersionHeader>(json);
        int version = header != null ? header.formatVersion : 0;
        if (version >= 2)
        {
            if (version > CurrentVersion)
                Debug.LogWarning($"[SaveGame] Format de sauvegarde {version} plus récent que le jeu ({CurrentVersion}) : lecture au mieux.");
            SaveFile file = JsonUtility.FromJson<SaveFile>(json);
            if (file == null) return null;
            if (file.characters == null) file.characters = new List<CharacterSaveData>();
            if (file.playerNames == null) file.playerNames = new List<string>();
            file.loadedFromVersion = version;
            return file;
        }
        // Format 1: the flat SaveData, one character (the solo player).
        SaveData legacy = JsonUtility.FromJson<SaveData>(json);
        if (legacy == null) return null;
        SaveFile migrated = Build(legacy, SaveSession.SoloPlayerId, null, false, null, null, null);
        migrated.loadedFromVersion = 1;
        return migrated;
    }

    /// <summary>The character a machine plays in this file: its own id, else the host's, else the first one.</summary>
    public static CharacterSaveData PickCharacter(SaveFile file, string playerId)
    {
        if (file == null || file.characters == null || file.characters.Count == 0) return null;
        return file.FindCharacter(playerId) ?? file.FindCharacter(file.hostPlayerId) ?? file.characters[0];
    }

    /// <summary>Flat view of the file for one player: the world plus that player's character (see <see cref="PickCharacter"/>).</summary>
    public static SaveData ToSaveData(SaveFile file, string playerId)
    {
        if (file == null) return null;
        var data = new SaveData
        {
            displayName = file.displayName,
            saveTime = file.saveTime,
            playTime = file.playTime
        };
        CopyWorld(file.world, data);
        CopyCharacter(PickCharacter(file, playerId), data);
        return data;
    }

    /// <summary>Flat view for this machine's player.</summary>
    public static SaveData ToSaveData(SaveFile file) => ToSaveData(file, SaveSession.LocalPlayerId);

    /// <summary>
    /// File to write for the current game: the world and the local character from <paramref name="data"/>,
    /// the connected players' characters, then the other characters of the loaded game (absent players).
    /// </summary>
    public static SaveFile BuildForSave(SaveData data)
    {
        SaveFile loaded = SaveSession.LoadedGame;
        // Solo playing a multiplayer game without its own character takes the host's seat (no duplicate).
        string localId = SaveSession.LocalPlayerId;
        if (string.IsNullOrEmpty(localId)) localId = SaveSession.SoloPlayerId;
        if (!SaveSession.IsMultiplayer && loaded != null && loaded.FindCharacter(localId) == null)
        {
            CharacterSaveData seat = PickCharacter(loaded, localId);
            if (seat != null && !string.IsNullOrEmpty(seat.playerId)) localId = seat.playerId;
        }
        string localName = SaveSession.LocalPlayerName;
        if (string.IsNullOrEmpty(localName)) localName = loaded?.FindCharacter(localId)?.playerName;

        IEnumerable<CharacterSaveData> remote = null;
        if (SaveSession.IsMultiplayer && SaveSession.RemoteCharacters != null)
        {
            try { remote = SaveSession.RemoteCharacters(); }
            catch (Exception e) { Debug.LogError($"[SaveGame] Personnages des autres joueurs illisibles : {e.Message}"); }
        }

        bool multi = SaveSession.IsMultiplayer || (loaded != null && loaded.isMultiplayer);
        string hostName = SaveSession.IsMultiplayer ? SaveSession.HostName : loaded?.hostName;
        // Only the host saves: in a session the saver is the host; otherwise the loaded game keeps its host.
        string hostId = SaveSession.IsMultiplayer || loaded == null || string.IsNullOrEmpty(loaded.hostPlayerId)
            ? localId : loaded.hostPlayerId;
        return Build(data, localId, localName, multi, hostName, hostId, remote, loaded);
    }

    /// <summary>Assembles a file: world + local character, then the other characters (no id twice).</summary>
    public static SaveFile Build(SaveData data, string localId, string localName, bool multiplayer, string hostName,
        string hostPlayerId, IEnumerable<CharacterSaveData> remote, SaveFile keepOthersFrom = null)
    {
        var file = new SaveFile
        {
            formatVersion = CurrentVersion,
            displayName = data.displayName,
            saveTime = data.saveTime,
            playTime = data.playTime,
            world = new WorldSaveData()
        };
        CopyWorld(data, file.world);

        CharacterSaveData local = new CharacterSaveData { playerId = localId, playerName = localName ?? "" };
        CopyCharacter(data, local);
        file.characters.Add(local);

        if (remote != null)
            foreach (CharacterSaveData c in remote)
                if (c != null && !string.IsNullOrEmpty(c.playerId) && file.FindCharacter(c.playerId) == null)
                    file.characters.Add(c);
        if (keepOthersFrom != null && keepOthersFrom.characters != null)
            foreach (CharacterSaveData c in keepOthersFrom.characters)
                if (c != null && !string.IsNullOrEmpty(c.playerId) && file.FindCharacter(c.playerId) == null)
                    file.characters.Add(c);

        file.playerCount = file.characters.Count;
        foreach (CharacterSaveData c in file.characters)
            if (!string.IsNullOrWhiteSpace(c.playerName)) file.playerNames.Add(c.playerName.Trim());
        file.isMultiplayer = multiplayer || file.characters.Count > 1;
        file.hostName = file.isMultiplayer ? (hostName ?? "") : "";
        file.hostPlayerId = string.IsNullOrEmpty(hostPlayerId) ? localId : hostPlayerId;
        return file;
    }

    public static string ToJson(SaveFile file) => JsonUtility.ToJson(file, true);

    // ───────── Field by field (one line per block; keep both directions in step) ─────────

    static void CopyWorld(SaveData d, WorldSaveData w)
    {
        w.clockData = d.clockData;
        w.weatherData = d.weatherData;
        w.questData = d.questData;
        w.npcData = d.npcData;
        w.merchantData = d.merchantData;
        w.conversationsData = d.conversationsData;
        w.rumorData = d.rumorData;
        w.worldLoreData = d.worldLoreData;
        w.ecosystemData = d.ecosystemData;
        w.hamletStoresData = d.hamletStoresData;
        w.reputationData = d.reputationData;
        w.huntsData = d.huntsData;
        w.threatsData = d.threatsData;
        w.errandsData = d.errandsData;
        w.shopStockData = d.shopStockData;
        w.gatherNodesData = d.gatherNodesData;
        w.playerFiresData = d.playerFiresData;
        w.groundItemsData = d.groundItemsData;
        w.fishStocksData = d.fishStocksData;
        w.lumberData = d.lumberData;
        w.domesticPensData = d.domesticPensData;
        w.worldToolsData = d.worldToolsData;
    }

    static void CopyWorld(WorldSaveData w, SaveData d)
    {
        if (w == null) return;
        d.clockData = w.clockData;
        d.weatherData = w.weatherData;
        d.questData = w.questData;
        d.npcData = w.npcData;
        d.merchantData = w.merchantData;
        d.conversationsData = w.conversationsData;
        d.rumorData = w.rumorData;
        d.worldLoreData = w.worldLoreData;
        d.ecosystemData = w.ecosystemData;
        d.hamletStoresData = w.hamletStoresData;
        d.reputationData = w.reputationData;
        d.huntsData = w.huntsData;
        d.threatsData = w.threatsData;
        d.errandsData = w.errandsData;
        d.shopStockData = w.shopStockData;
        d.gatherNodesData = w.gatherNodesData;
        d.playerFiresData = w.playerFiresData;
        d.groundItemsData = w.groundItemsData;
        d.fishStocksData = w.fishStocksData;
        d.lumberData = w.lumberData;
        d.domesticPensData = w.domesticPensData;
        d.worldToolsData = w.worldToolsData;
    }

    static void CopyCharacter(SaveData d, CharacterSaveData c)
    {
        c.playerData = d.playerData;
        c.vitalsData = d.vitalsData;
        c.inventoryData = d.inventoryData;
        c.equipmentData = d.equipmentData;
        c.weaponData = d.weaponData;
        c.walletData = d.walletData;
        c.companionData = d.companionData;
        c.journalData = d.journalData;
        c.loreData = d.loreData;
        c.discoveryData = d.discoveryData;
        c.explorationData = d.explorationData;
        c.faunaNotebookData = d.faunaNotebookData;
        c.guidedStartData = d.guidedStartData;
        c.knownRecipesData = d.knownRecipesData;
        c.craftGoalData = d.craftGoalData;
        c.appearanceData = d.appearanceData;
        c.gameSettings = d.gameSettings;
    }

    static void CopyCharacter(CharacterSaveData c, SaveData d)
    {
        if (c == null) return;
        d.playerData = c.playerData;
        d.vitalsData = c.vitalsData;
        d.inventoryData = c.inventoryData;
        d.equipmentData = c.equipmentData;
        d.weaponData = c.weaponData;
        d.walletData = c.walletData;
        d.companionData = c.companionData;
        d.journalData = c.journalData;
        d.loreData = c.loreData;
        d.discoveryData = c.discoveryData;
        d.explorationData = c.explorationData;
        d.faunaNotebookData = c.faunaNotebookData;
        d.guidedStartData = c.guidedStartData;
        d.knownRecipesData = c.knownRecipesData;
        d.craftGoalData = c.craftGoalData;
        d.appearanceData = c.appearanceData;
        d.gameSettings = c.gameSettings;
    }

    /// <summary>
    /// Fields of <see cref="SaveData"/> found neither in the metadata, nor in <see cref="WorldSaveData"/>,
    /// nor in <see cref="CharacterSaveData"/> (they would be lost on save). Empty when the format is in step.
    /// </summary>
    public static List<string> UnmappedFields()
    {
        var known = new HashSet<string> { "displayName", "saveTime", "playTime" };
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        foreach (var f in typeof(WorldSaveData).GetFields(flags)) known.Add(f.Name);
        foreach (var f in typeof(CharacterSaveData).GetFields(flags)) known.Add(f.Name);
        var missing = new List<string>();
        foreach (var f in typeof(SaveData).GetFields(flags))
            if (!known.Contains(f.Name)) missing.Add(f.Name);
        return missing;
    }
}

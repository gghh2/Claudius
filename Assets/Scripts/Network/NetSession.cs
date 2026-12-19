using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>How a session is reached: Internet (Multiplayer Services session: Lobby + Relay, join code) or LAN (direct IP).</summary>
public enum NetMode { None, Relay, Lan }

/// <summary>Offline (solo), connecting, waiting room (main menu), in the game scene.</summary>
public enum NetPhase { Offline, Connecting, Lobby, InGame }

/// <summary>
/// Network session service (ETUDE_MULTIJOUEUR step 1 + lobby of step 5, ADR 0007 proposed).
/// No player logic here: it hosts / joins, starts Netcode for GameObjects, loads the game scene for everyone
/// (NetworkSceneManager, host side), spawns one <see cref="NetworkAvatar"/> per connected player once its
/// game scene is loaded, and turns disconnections and errors into French messages.
///
/// Solo makes no network call at all: nothing here runs (no Unity Services init, no NetworkManager) until
/// the player opens a session from the « Multijoueur » screen.
///
/// - Internet: a private Multiplayer Services session (Lobby + Relay), 2 to 4 players, join code; the
///   Multiplayer Services package starts the NetworkManager itself (host / client) on create / join.
/// - LAN: UnityTransport direct IP:port, no services.
/// Every connection goes through NGO connection approval (version check, 4 players max, player name in the payload).
/// </summary>
public static class NetSession
{
    public const int MaxPlayers = 4;
    public const ushort DefaultLanPort = 7777;

    const string NetworkManagerResource = "Network/ClaudiusNetworkManager";
    const string RosterResource = "Network/NetSessionState";
    const string AvatarResource = "Network/NetworkAvatar";
    const string PlayerNameKey = "Net.PlayerName";
    const string PlayerIdKey = "Net.PlayerId";
    const string PayloadTag = "claudius";
    const string LogTag = "[NET]";

    // ---------- State ----------

    public static NetPhase Phase { get; private set; }
    public static NetMode Mode { get; private set; }
    public static bool IsActive => Phase != NetPhase.Offline;

    /// <summary>This machine runs the session (host = server + local player).</summary>
    public static bool IsHost => IsActive && manager != null && manager.IsServer;

    /// <summary>This machine joined someone else's session: it must not save, restore a save, nor start the guided start.</summary>
    public static bool IsClientOnly => IsActive && manager != null && manager.IsClient && !manager.IsServer;

    /// <summary>Hook for the save system: only the host (or solo) saves and loads.</summary>
    public static bool AllowsLocalSave => !IsClientOnly;

    /// <summary>Connected players (1 in solo or alone in a session).</summary>
    public static int PlayerCount => NetRoster.Instance != null ? NetRoster.Instance.Count : (IsActive ? 1 : 0);

    /// <summary>Internet join code (null in LAN).</summary>
    public static string JoinCode { get; private set; }

    /// <summary>LAN address to give to the others (host), e.g. 192.168.1.20:7777.</summary>
    public static string HostAddress { get; private set; }

    /// <summary>Save the host will restore at launch (null = new game). Hook for the save lot (mp_save).</summary>
    public static string HostedSave { get; private set; }

    /// <summary>Last error of a host / join attempt, in French.</summary>
    public static string LastError { get; private set; }

    /// <summary>Message to show on the main menu after a session ended (host left, connection lost...). Read once.</summary>
    public static string PendingMessage { get; private set; }

    /// <summary>Phase, roster or error changed (UI refresh).</summary>
    public static event Action Changed;

    public static string LocalName
    {
        get
        {
            string n = PlayerPrefs.GetString(PlayerNameKey, "");
            return string.IsNullOrWhiteSpace(n) ? "Colon" : n;
        }
    }

    static NetworkManager manager;
    static ISession session;
    static bool hooked, leaving, servicesReady;
    static NetworkSceneManager hookedSceneManager;
    static readonly Dictionary<ulong, string> approvedNames = new Dictionary<ulong, string>();
    static readonly Dictionary<ulong, NetworkObject> avatars = new Dictionary<ulong, NetworkObject>();

    /// <summary>The client has been placed next to the host in the current game scene (see <see cref="NetworkAvatar"/>).</summary>
    public static bool ClientArrivalDone { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Phase = NetPhase.Offline; Mode = NetMode.None;
        manager = null; session = null; hooked = false; leaving = false; servicesReady = false;
        hookedSceneManager = null;
        JoinCode = null; HostAddress = null; HostedSave = null; LastError = null; PendingMessage = null;
        ClientArrivalDone = false;
        approvedNames.Clear(); avatars.Clear();
        Changed = null;
        SceneManager.sceneLoaded -= OnUnitySceneLoaded;
        SceneManager.sceneLoaded += OnUnitySceneLoaded;
    }

    static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.Player);

    internal static void NotifyChanged()
    {
        // A session with more than one player never freezes the world (GamePause, lot mp_pause).
        GamePause.WorldPauseBlocked = IsActive && PlayerCount > 1;
        SyncSaveSession();
        Changed?.Invoke();
    }

    /// <summary>
    /// Fills the save system's session info (lot mp_save): multiplayer flag, host name, this machine's stable
    /// player id (Unity Authentication id when signed in, else a per-machine id kept in PlayerPrefs).
    /// The other players' characters (<see cref="SaveSession.RemoteCharacters"/>) come with step 2.
    /// </summary>
    static void SyncSaveSession()
    {
        if (!IsActive) { if (SaveSession.IsMultiplayer) SaveSession.Reset(); return; }
        SaveSession.IsMultiplayer = true;
        SaveSession.HostName = NameOf(NetworkManager.ServerClientId);
        SaveSession.LocalPlayerName = LocalName;
        SaveSession.LocalPlayerId = LocalPlayerId();
    }

    static string LocalPlayerId()
    {
        if (Mode == NetMode.Relay && servicesReady && AuthenticationService.Instance.IsSignedIn
            && !string.IsNullOrEmpty(AuthenticationService.Instance.PlayerId))
            return AuthenticationService.Instance.PlayerId;
        string id = PlayerPrefs.GetString(PlayerIdKey, "");
        if (string.IsNullOrEmpty(id))
        {
            id = "lan-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            PlayerPrefs.SetString(PlayerIdKey, id);
            PlayerPrefs.Save();
        }
        return id;
    }

    public static string ConsumePendingMessage()
    {
        string m = PendingMessage;
        PendingMessage = null;
        return m;
    }

    public static void SetLocalName(string name)
    {
        name = CleanName(name);
        PlayerPrefs.SetString(PlayerNameKey, name);
        PlayerPrefs.Save();
    }

    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Colon";
        name = name.Replace("|", " ").Trim();
        return name.Length > 24 ? name.Substring(0, 24) : name;
    }

    /// <summary>Name of a connected player (roster), else « Joueur N ».</summary>
    public static string NameOf(ulong clientId)
    {
        string n = NetRoster.Instance != null ? NetRoster.Instance.NameOf(clientId) : null;
        return string.IsNullOrEmpty(n) ? $"Joueur {clientId + 1}" : n;
    }

    // ---------- Host / join ----------

    /// <summary>Opens a session. <paramref name="saveName"/>: save the host restores at launch (null = new game).</summary>
    public static async Task<bool> HostAsync(NetMode mode, string playerName, string saveName, ushort port = DefaultLanPort)
    {
        if (!BeginAttempt(mode, playerName)) return false;
        HostedSave = saveName;
        try
        {
            NetworkManager nm = EnsureManager();
            if (mode == NetMode.Relay)
            {
                await EnsureSignedInAsync();
                var options = new SessionOptions
                {
                    MaxPlayers = MaxPlayers,
                    Name = $"Partie de {LocalName}",
                    IsPrivate = true, // joined by code only, never listed
                    PlayerProperties = PlayerProperties(),
                }.WithRelayNetwork();
                IHostSession host = await MultiplayerService.Instance.CreateSessionAsync(options);
                session = host;
                JoinCode = host.Code;
                PlayerPrefs.SetString(MultiplayerMenu.LastCodeKey, JoinCode);   // still readable after the session (menu field)
                HookSession(host);
            }
            else
            {
                Transport(nm).SetConnectionData(true, "127.0.0.1", port, "0.0.0.0");
                if (!nm.StartHost()) throw new NetFailure($"Impossible d'ouvrir la partie sur le port {port} (déjà utilisé ?).");
                HostAddress = $"{LocalIPv4()}:{port}";
            }
            AfterStart();
            Phase = NetPhase.Lobby;
            Debug.Log($"{LogTag} Partie ouverte ({mode}) : {(mode == NetMode.Relay ? "code " + JoinCode : HostAddress)}.");
            NotifyChanged();
            return true;
        }
        catch (Exception e)
        {
            await FailAttempt(e);
            return false;
        }
    }

    /// <summary>Joins an Internet session by its code.</summary>
    public static async Task<bool> JoinByCodeAsync(string code, string playerName)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0) { LastError = "Entre le code de la partie."; NotifyChanged(); return false; }
        if (!BeginAttempt(NetMode.Relay, playerName)) return false;
        try
        {
            EnsureManager();
            PrepareClientPrefs();
            await EnsureSignedInAsync();
            var options = new JoinSessionOptions { PlayerProperties = PlayerProperties() };
            session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code, options);
            JoinCode = session.Code;
            HookSession(session);
            AfterStart();
            // Phase becomes Lobby once the host approved the connection (OnClientConnected).
            NotifyChanged();
            return true;
        }
        catch (Exception e)
        {
            await FailAttempt(e);
            return false;
        }
    }

    /// <summary>Joins a LAN host. <paramref name="address"/>: « ip » or « ip:port ».</summary>
    public static bool JoinLan(string address, string playerName)
    {
        if (!TryParseAddress(address, out string ip, out ushort port))
        {
            LastError = "Adresse invalide : écris par exemple 192.168.1.20 ou 192.168.1.20:7777.";
            NotifyChanged();
            return false;
        }
        if (!BeginAttempt(NetMode.Lan, playerName)) return false;
        try
        {
            NetworkManager nm = EnsureManager();
            PrepareClientPrefs();
            Transport(nm).SetConnectionData(true, ip, port);
            if (!nm.StartClient()) throw new NetFailure("Impossible de démarrer la connexion réseau.");
            HostAddress = $"{ip}:{port}";
            AfterStart();
            NotifyChanged();
            return true;
        }
        catch (Exception e)
        {
            _ = FailAttempt(e);
            return false;
        }
    }

    static bool BeginAttempt(NetMode mode, string playerName)
    {
        if (IsActive || leaving)
        {
            LastError = "Une session est déjà ouverte : quitte-la d'abord.";
            NotifyChanged();
            return false;
        }
        SetLocalName(playerName);
        LastError = null;
        Mode = mode;
        Phase = NetPhase.Connecting;
        JoinCode = null; HostAddress = null; HostedSave = null;
        approvedNames.Clear(); avatars.Clear();
        NotifyChanged();
        return true;
    }

    static async Task FailAttempt(Exception e)
    {
        LastError = NetErrors.Describe(e);
        Debug.LogWarning($"{LogTag} Échec : {LastError}\n{e}");
        string keep = LastError;
        await LeaveAsync(null);
        LastError = keep;
        NotifyChanged();
    }

    /// <summary>
    /// The client starts with no pending save to load and no guided start (the host's world is the one
    /// shared). The game-side guards also test <see cref="IsClientOnly"/>: in Multiplayer Play Mode the
    /// PlayerPrefs may be shared with the host.
    /// </summary>
    static void PrepareClientPrefs()
    {
        PlayerPrefs.DeleteKey("LoadOnStart");
        PlayerPrefs.DeleteKey("PreviousScene");
        PlayerPrefs.Save();
    }

    static Dictionary<string, PlayerProperty> PlayerProperties() => new Dictionary<string, PlayerProperty>
    {
        { "playerName", new PlayerProperty(LocalName, VisibilityPropertyOptions.Member) },
    };

    // ---------- Waiting room ----------

    /// <summary>Client: ready / not ready in the waiting room.</summary>
    public static void SetReady(bool ready)
    {
        if (NetRoster.Instance != null && IsActive) NetRoster.Instance.SetReadyRpc(ready);
    }

    public static bool LocalReady
    {
        get
        {
            if (NetRoster.Instance == null || manager == null) return false;
            return NetRoster.Instance.IsReady(manager.LocalClientId);
        }
    }

    /// <summary>Host: every joined player is ready (the host itself counts as ready).</summary>
    public static bool CanLaunch => IsHost && Phase == NetPhase.Lobby && NetRoster.Instance != null && NetRoster.Instance.AllClientsReady;

    /// <summary>Host: loads the game scene for everyone (the host restores <see cref="HostedSave"/> like in solo).</summary>
    public static void LaunchGame()
    {
        if (!CanLaunch) return;
        // Same markers as MainMenuManager.LoadGameScene: GameLoadingManager restores the save, the guided
        // start runs for a new game. Hook for mp_save: the host loads its save exactly as in solo.
        if (!string.IsNullOrEmpty(HostedSave)) PlayerPrefs.SetString("LoadOnStart", HostedSave);
        else PlayerPrefs.DeleteKey("LoadOnStart");
        PlayerPrefs.SetString("PreviousScene", SceneNames.MainMenu);
        PlayerPrefs.Save();

        string title = string.IsNullOrEmpty(HostedSave) ? "Nouvelle partie" : SaveSlotInfo.Read(HostedSave).Title;
        LoadingScreenUI.Show(title, "Partie en réseau : " + PlayerCount + " joueur(s)");
        NetRoster.Instance.ServerMarkStarted();
        NetRoster.Instance.LaunchingRpc(LocalName);

        Phase = NetPhase.InGame;
        NotifyChanged();
        SceneEventProgressStatus status = manager.SceneManager.LoadScene(SceneNames.Game, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogError($"{LogTag} Chargement de la scène de jeu refusé : {status}");
            LoadingScreenUI.Hide();
            Phase = NetPhase.Lobby;
            LastError = "Impossible de lancer la partie (" + status + ").";
            NotifyChanged();
        }
    }

    /// <summary>Client: the host announced the launch (loading screen before the scene switch).</summary>
    internal static void OnLaunchAnnounced(string hostName)
    {
        PrepareClientPrefs();
        LoadingScreenUI.Show($"Partie de {hostName}", "Connexion au monde de l'hôte");
        Phase = NetPhase.InGame;
        NotifyChanged();
    }

    // ---------- Leave ----------

    /// <summary>Leaves (client) or closes (host) the session, then goes back to the main menu if in game.</summary>
    public static async Task LeaveAsync(string message)
    {
        if (leaving) return;
        leaving = true;
        bool wasInGame = Phase == NetPhase.InGame;
        if (!string.IsNullOrEmpty(message)) PendingMessage = message;

        ISession s = session;
        session = null;
        if (s != null)
        {
            UnhookSession(s);
            try
            {
                if (s.IsHost) await s.AsHost().DeleteAsync();
                else await s.LeaveAsync();
            }
            catch (Exception e)
            {
                if (Verbose) Debug.LogWarning($"{LogTag} Sortie de session : {e.Message}");
            }
        }
        if (manager != null && manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown();

        UnhookSceneManager();
        Phase = NetPhase.Offline;
        Mode = NetMode.None;
        JoinCode = null; HostAddress = null; HostedSave = null;
        approvedNames.Clear(); avatars.Clear();
        ClientArrivalDone = false;
        leaving = false;
        NotifyChanged();
        Debug.Log($"{LogTag} Session fermée{(string.IsNullOrEmpty(message) ? "" : " : " + message)}");

        if (wasInGame && !SceneNames.IsMainMenuActive)
        {
            LoadingScreenUI.Hide();
            SceneManager.LoadScene(SceneNames.MainMenu);
        }
    }

    /// <summary>Back to the main menu by the game's own menus (pause « Menu principal »): the session ends.</summary>
    static void OnUnitySceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        if (scene.name == SceneNames.Game) ClientArrivalDone = false;
        if (scene.name == SceneNames.MainMenu && Phase == NetPhase.InGame && !leaving)
            _ = LeaveAsync(null);
    }

    internal static void MarkClientArrived() => ClientArrivalDone = true;

    // ---------- NetworkManager ----------

    static NetworkManager EnsureManager()
    {
        if (manager == null) manager = NetworkManager.Singleton;
        if (manager == null)
        {
            var prefab = Resources.Load<GameObject>(NetworkManagerResource);
            if (prefab == null)
                throw new NetFailure("Réseau non installé : lancer Tools/Claudius/Network/Construire le réseau dans l'éditeur.");
            var go = UnityEngine.Object.Instantiate(prefab);
            go.name = "NetworkManager";
            go.transform.SetParent(null); // root: NGO keeps it with DontDestroyOnLoad itself
            manager = go.GetComponent<NetworkManager>();
        }
        if (!hooked)
        {
            manager.NetworkConfig.ConnectionApproval = true;
            manager.ConnectionApprovalCallback = Approve;
            manager.OnServerStarted += OnServerStarted;
            manager.OnClientConnectedCallback += OnClientConnected;
            manager.OnClientDisconnectCallback += OnClientDisconnected;
            manager.OnTransportFailure += OnTransportFailure;
            hooked = true;
        }
        string payload = $"{PayloadTag}|{Application.version}|{LocalName}";
        manager.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(payload);
        SizeTransportQueues(manager);
        return manager;
    }

    /// <summary>
    /// Packets the transport can queue per frame and connection (UnityTransport default 128). A client joining a world
    /// in progress receives the whole shared state at once (NPCs, their gear and gestures, fauna, flyers, economy,
    /// effects): with 128, the queue overflowed, the Relay link dropped and the client timed out (test of 18 Dec.,
    /// « Receive queue is full … (128) » then « Relay: not connected »). Set before every start, all modes.
    /// </summary>
    const int TransportQueueSize = 2048;

    static void SizeTransportQueues(NetworkManager nm)
    {
        var t = nm != null ? nm.GetComponent<UnityTransport>() : null;
        if (t != null && t.MaxPacketQueueSize < TransportQueueSize) t.MaxPacketQueueSize = TransportQueueSize;
    }

    static UnityTransport Transport(NetworkManager nm)
    {
        var t = nm.GetComponent<UnityTransport>();
        if (t == null) throw new NetFailure("Réseau non installé (UnityTransport absent) : relancer Tools/Claudius/Network/Construire le réseau.");
        return t;
    }

    static void AfterStart()
    {
        UnhookSceneManager();
        if (manager != null && manager.SceneManager != null)
        {
            hookedSceneManager = manager.SceneManager;
            hookedSceneManager.OnSceneEvent += OnSceneEvent;
        }
    }

    static void UnhookSceneManager()
    {
        if (hookedSceneManager != null) hookedSceneManager.OnSceneEvent -= OnSceneEvent;
        hookedSceneManager = null;
    }

    static void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        response.CreatePlayerObject = false; // avatars are spawned once the game scene is loaded
        response.Pending = false;
        if (request.ClientNetworkId == NetworkManager.ServerClientId)
        {
            approvedNames[request.ClientNetworkId] = LocalName;
            response.Approved = true;
            return;
        }
        string[] parts = request.Payload != null ? Encoding.UTF8.GetString(request.Payload).Split('|') : new string[0];
        if (parts.Length < 3 || parts[0] != PayloadTag)
        {
            Reject(response, "Connexion refusée : ce n'est pas une partie de Claudius compatible.");
            return;
        }
        if (parts[1] != Application.version)
        {
            Reject(response, $"Version du jeu différente (hôte {Application.version}, toi {parts[1]}).");
            return;
        }
        if (manager.ConnectedClientsIds.Count >= MaxPlayers)
        {
            Reject(response, $"Partie pleine ({MaxPlayers} joueurs au maximum).");
            return;
        }
        approvedNames[request.ClientNetworkId] = CleanName(parts[2]);
        response.Approved = true;
    }

    static void Reject(NetworkManager.ConnectionApprovalResponse response, string reason)
    {
        response.Approved = false;
        response.Reason = reason;
        Debug.Log($"{LogTag} Connexion refusée : {reason}");
    }

    static void OnServerStarted()
    {
        EnsureRoster();
    }

    static void EnsureRoster()
    {
        if (manager == null || !manager.IsServer || NetRoster.Instance != null) return;
        var prefab = Resources.Load<GameObject>(RosterResource);
        if (prefab == null)
        {
            Debug.LogError($"{LogTag} Resources/{RosterResource} absent : lancer Tools/Claudius/Network/Construire le réseau.");
            return;
        }
        NetworkObject.InstantiateAndSpawn(prefab, manager, NetworkManager.ServerClientId, destroyWithScene: false);
    }

    static void OnClientConnected(ulong clientId)
    {
        if (manager.IsServer)
        {
            EnsureRoster();
            string name = approvedNames.TryGetValue(clientId, out string n) ? n : null;
            if (NetRoster.Instance != null) NetRoster.Instance.ServerAdd(clientId, name ?? $"Joueur {clientId + 1}");
            if (clientId != NetworkManager.ServerClientId) Debug.Log($"{LogTag} {name} a rejoint la partie.");
            if (clientId != NetworkManager.ServerClientId && Phase == NetPhase.InGame && NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo($"{name} a rejoint la partie.");
        }
        else if (clientId == manager.LocalClientId)
        {
            if (Phase == NetPhase.Connecting) Phase = NetPhase.Lobby;
            Debug.Log($"{LogTag} Connecté à l'hôte.");
        }
        NotifyChanged();
    }

    static void OnClientDisconnected(ulong clientId)
    {
        if (manager == null) return;
        if (manager.IsServer)
        {
            if (clientId == NetworkManager.ServerClientId) return;
            string name = NameOf(clientId);
            if (NetRoster.Instance != null) NetRoster.Instance.ServerRemove(clientId);
            avatars.Remove(clientId); // NGO destroys the objects owned by the leaving client
            approvedNames.Remove(clientId);
            Debug.Log($"{LogTag} {name} a quitté la partie.");
            if (Phase == NetPhase.InGame && NotificationManager.Instance != null)
                NotificationManager.Instance.ShowInfo($"{name} a quitté la partie.");
            NotifyChanged();
            return;
        }
        // Client side: we are the one disconnected (refused, host gone, connection lost).
        if (leaving || !IsActive) return;
        string reason = manager.DisconnectReason;
        string message;
        if (!string.IsNullOrEmpty(reason)) message = reason;
        else if (Phase == NetPhase.Connecting) message = "Impossible de joindre l'hôte (adresse, pare-feu ou partie fermée).";
        else message = "La connexion avec l'hôte est perdue : l'hôte a quitté la partie ou le réseau est coupé.";
        LastError = message;
        _ = LeaveAsync(message);
    }

    static void OnTransportFailure()
    {
        if (leaving || !IsActive) return;
        LastError = "Erreur réseau : la connexion a été coupée.";
        _ = LeaveAsync(LastError);
    }

    static void HookSession(ISession s)
    {
        s.RemovedFromSession += OnRemovedFromSession;
        s.Deleted += OnSessionDeleted;
    }

    static void UnhookSession(ISession s)
    {
        s.RemovedFromSession -= OnRemovedFromSession;
        s.Deleted -= OnSessionDeleted;
    }

    static void OnRemovedFromSession()
    {
        if (leaving || !IsActive || IsHost) return;
        // In game, the lobby only served to find the host: the Lobby service may drop a player from it
        // (test of 18 Dec.: kicked a few minutes in, game connection still fine). Keep playing while the
        // connection to the host holds; losing that connection still ends the session (OnClientDisconnect).
        if (Phase == NetPhase.InGame && manager != null && manager.IsConnectedClient)
        {
            Debug.LogWarning($"{LogTag} Retiré du salon (Lobby) en cours de partie : la connexion à l'hôte tient, on continue.");
            return;
        }
        LastError = "Tu as été retiré de la partie.";
        _ = LeaveAsync(LastError);
    }

    static void OnSessionDeleted()
    {
        if (leaving || !IsActive || IsHost) return;
        LastError = "L'hôte a fermé la partie.";
        _ = LeaveAsync(LastError);
    }

    // ---------- Scenes and avatars ----------

    static void OnSceneEvent(SceneEvent e)
    {
        if (manager == null) return;
        if (manager.IsServer)
        {
            bool loadedGame = e.SceneEventType == SceneEventType.LoadComplete && e.SceneName == SceneNames.Game;
            bool lateJoin = e.SceneEventType == SceneEventType.SynchronizeComplete && SceneNames.IsGameActive;
            if (loadedGame || lateJoin) SpawnAvatarFor(e.ClientId);
            return;
        }
        if (e.ClientId != manager.LocalClientId) return;
        if (e.SceneEventType == SceneEventType.Load && e.SceneName == SceneNames.Game && Phase != NetPhase.InGame)
            OnLaunchAnnounced(NameOf(NetworkManager.ServerClientId));
        else if (e.SceneEventType == SceneEventType.SynchronizeComplete && SceneNames.IsGameActive && Phase != NetPhase.InGame)
        {
            Phase = NetPhase.InGame; // late join: the host was already in the game
            NotifyChanged();
        }
    }

    static void SpawnAvatarFor(ulong clientId)
    {
        if (avatars.TryGetValue(clientId, out NetworkObject existing) && existing != null && existing.IsSpawned) return;
        if (!manager.ConnectedClients.ContainsKey(clientId)) return;
        var prefab = Resources.Load<GameObject>(AvatarResource);
        if (prefab == null)
        {
            Debug.LogError($"{LogTag} Resources/{AvatarResource} absent : lancer Tools/Claudius/Network/Construire le réseau.");
            return;
        }
        NetworkObject avatar = NetworkObject.InstantiateAndSpawn(prefab, manager, clientId, destroyWithScene: true);
        avatars[clientId] = avatar;
        if (Verbose) Debug.Log($"{LogTag} Avatar de {NameOf(clientId)} créé.");
    }

    // ---------- Services ----------

    static async Task EnsureSignedInAsync()
    {
        if (!servicesReady || UnityServices.State != ServicesInitializationState.Initialized)
        {
            var options = new InitializationOptions().SetProfile(AuthProfile());
            await UnityServices.InitializeAsync(options);
            servicesReady = true;
        }
        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    /// <summary>
    /// Anonymous sign-in profile: two instances on one machine (Multiplayer Play Mode, two builds) must not
    /// share the same player id, or the Lobby sees the same player twice. Editor: one profile per project
    /// folder (each virtual player has its own); build: « -netprofile nom » on the command line, else default.
    /// </summary>
    static string AuthProfile()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-netprofile") return Sanitize(args[i + 1]);
#if UNITY_EDITOR
        return "ed" + ((uint)Application.dataPath.GetHashCode()).ToString("x8");
#else
        return "default";
#endif
    }

    static string Sanitize(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
        string r = sb.Length == 0 ? "default" : sb.ToString();
        return r.Length > 30 ? r.Substring(0, 30) : r;
    }

    // ---------- Helpers ----------

    static bool TryParseAddress(string text, out string ip, out ushort port)
    {
        ip = null; port = DefaultLanPort;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;
        int colon = text.LastIndexOf(':');
        if (colon > 0)
        {
            if (!ushort.TryParse(text.Substring(colon + 1), out port) || port == 0) return false;
            text = text.Substring(0, colon);
        }
        if (text.Equals("localhost", StringComparison.OrdinalIgnoreCase)) text = "127.0.0.1";
        if (!IPAddress.TryParse(text, out IPAddress parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return false;
        ip = parsed.ToString();
        return true;
    }

    /// <summary>First non-loopback IPv4 of this machine (what the other LAN players type).</summary>
    public static string LocalIPv4()
    {
        try
        {
            foreach (IPAddress a in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) return a.ToString();
        }
        catch (Exception) { }
        return "127.0.0.1";
    }
}

/// <summary>A network failure with a message already in French, shown as is.</summary>
public class NetFailure : Exception
{
    public NetFailure(string message) : base(message) { }
}

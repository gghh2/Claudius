using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// « Suivez-moi » / « asseyons-nous » asked by a network client (lot mp_requetes_3). The request « npc.host »
/// (<see cref="NPCDialogueActions"/>) runs on the host: its NPC walks or sits with that client's avatar
/// (<see cref="NPCRoutine.StartHostWalk"/>), the client sees it through the NPC replication (<see cref="NetNpcSync"/>).
/// Once the client has joined it at the seat, the host asks his machine to reopen the dialogue (named message
/// « claudius.npc.reopen », host → that client only); the talk then resumes on the host, where the NPC asked for it
/// (<see cref="NPCTalkResume"/>, note of the arrival). A reopen that cannot happen at once (a panel open...) is tried
/// again for <see cref="ReopenWaitSeconds"/>; after that, the next talk (E) still resumes.
/// Solo: nothing here runs (no session, no avatar).
/// </summary>
public static class NetNpcHosting
{
    const string ReopenMessage = "claudius.npc.reopen";
    const string LogTag = "[NET][PNJ]";
    /// <summary>Seconds a client keeps trying to reopen the dialogue it was asked to.</summary>
    const float ReopenWaitSeconds = 10f;
    /// <summary>The client walked this far from the NPC meanwhile: no reopen (m).</summary>
    const float ReopenMaxDistance = 6f;

    static CustomMessagingManager registered;
    static string pendingNpc;
    static float pendingUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        registered = null;
        pendingNpc = null;
        pendingUntil = 0f;
    }

    static bool Verbose => GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC);

    // ───────────────────────── Host ─────────────────────────

    /// <summary>Host: the avatar of <paramref name="clientId"/>, or null.</summary>
    public static Transform AvatarOf(ulong clientId)
    {
        foreach (NetworkAvatar a in NetworkAvatar.All)
            if (a != null && a.IsSpawned && a.OwnerClientId == clientId) return a.transform;
        return null;
    }

    /// <summary>The traveller a request is run for: the local player, or a client's avatar (host); null when unknown.</summary>
    public static Transform GuestOf(RequestActor actor)
    {
        if (actor == null) return null;
        if (actor.Identity != null) return actor.Identity.transform;
        return AvatarOf(actor.ClientId);
    }

    /// <summary>Host: <paramref name="guest"/> is the avatar of another player of the session (<paramref name="clientId"/>).</summary>
    public static bool IsRemoteGuest(Transform guest, out ulong clientId)
    {
        clientId = 0;
        if (guest == null || !NetSession.IsHost) return false;
        NetworkAvatar avatar = guest.GetComponentInParent<NetworkAvatar>();
        if (avatar == null || !avatar.IsSpawned || avatar.IsOwner) return false;
        clientId = avatar.OwnerClientId;
        return true;
    }

    /// <summary>Host: asks <paramref name="clientId"/>'s machine to reopen its dialogue with <paramref name="npcName"/>.</summary>
    public static bool AskReopen(ulong clientId, string npcName)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer || string.IsNullOrEmpty(npcName) || !nm.ConnectedClients.ContainsKey(clientId)) return false;
        Tick();   // handler registered
        using (var w = new FastBufferWriter(256, Allocator.Temp, 4096))
        {
            w.WriteValueSafe(npcName);
            nm.CustomMessagingManager.SendNamedMessage(ReopenMessage, clientId, w, NetworkDelivery.ReliableSequenced);
        }
        if (Verbose) Debug.Log($"{LogTag} {npcName} : {NetSession.NameOf(clientId)} l'a rejoint, la conversation reprend chez lui.");
        return true;
    }

    // ───────────────────────── Client ─────────────────────────

    /// <summary>Called every frame (<see cref="NetQuestObjectsDriver"/>): handler, pending reopen.</summary>
    internal static void Tick()
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) { registered = null; pendingNpc = null; return; }
        if (registered != nm.CustomMessagingManager)
        {
            registered = nm.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(ReopenMessage, OnReopen);
        }
        if (pendingNpc == null) return;
        if (Time.unscaledTime > pendingUntil) { pendingNpc = null; return; }
        if (TryReopen(pendingNpc, out bool giveUp) || giveUp) pendingNpc = null;
    }

    static void OnReopen(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out string npcName);
        if (string.IsNullOrEmpty(npcName)) return;
        pendingNpc = npcName;
        pendingUntil = Time.unscaledTime + ReopenWaitSeconds;
    }

    /// <summary>Same conditions as the host's own reopen (NPCRoutine.TryReopenTalk), on this machine's player.</summary>
    static bool TryReopen(string npcName, out bool giveUp)
    {
        giveUp = false;
        if (!SceneNames.IsGameActive) { giveUp = true; return false; }
        NPC npc = WorldRequests.FindNpc(npcName);
        Transform me = PlayerRegistry.LocalTransform;
        if (npc == null || me == null) { giveUp = true; return false; }
        Vector3 d = npc.transform.position - me.position;
        d.y = 0f;
        if (d.sqrMagnitude > ReopenMaxDistance * ReopenMaxDistance) { giveUp = true; return false; }
        if (PlayerRespawn.IsProtectedFor(me) || PlayerDeathFlow.IsRunning) return false;
        PlayerSwimming swimming = me.GetComponent<PlayerSwimming>();
        if (swimming != null && swimming.IsInWater) return false;
        UnifiedUIManager ui = UnifiedUIManager.Current;
        if (ui != null && ui.IsShowingPanel) return false;
        if (DialogueUI.Instance == null || DialogueUI.Instance.IsDialogueOpen()) return false;
        giveUp = true;   // one try once nothing is in the way
        bool opened = npc.TryOpenDialogueWith(me);
        if (Verbose) Debug.Log($"{LogTag} {npcName} : {(opened ? "la conversation reprend" : "dialogue pas rouvert")} (à la demande de l'hôte).");
        return opened;
    }
}

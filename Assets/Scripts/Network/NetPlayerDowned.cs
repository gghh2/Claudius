using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// « À terre » over the network (lot mp_mort, ETUDE_MULTIJOUEUR §7.4), next to <see cref="NetworkAvatar"/> on the avatar
/// prefab (added by Tools/Claudius/Network/Construire le réseau).
/// - Owner: copies its player's <see cref="PlayerDowned"/> state into <see cref="downSeconds"/> (0 = standing, else the
///   seconds left, owner write: the damage stays local for now, the fauna is not synchronised).
/// - Others: the avatar lies down (the UAL death clip on the BodyState layer, else the model tipped over), a countdown
///   « À terre — 42 s » floats over it, a toast says who fell; this machine's player gets <see cref="PlayerReviveAction"/>.
/// - « Relever »: a request to the host (<see cref="RequestRevive"/>), which checks the state and the distance between
///   the two avatars, then sends it to the downed player's machine (<see cref="PlayerDowned.ReviveBy"/>).
/// Never spawned in solo.
/// </summary>
public class NetPlayerDowned : NetworkBehaviour
{
    /// <summary>Reach of « Relever » from the rescuer's feet to the body (m, horizontal).</summary>
    public const float ReviveReach = 2.2f;
    /// <summary>The host's tolerance over <see cref="ReviveReach"/> (interpolated positions).</summary>
    const float HostReachMargin = 2f;
    const float LabelHeight = 0.9f;
    const float LabelMaxDistance = 60f;
    const string DeathState = "Death01";

    readonly NetworkVariable<byte> downSeconds = new NetworkVariable<byte>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    /// <summary>Spawned instances (one per connected player, this machine's own included).</summary>
    public static readonly List<NetPlayerDowned> All = new List<NetPlayerDowned>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => All.Clear();

    /// <summary>This player is down (on every machine).</summary>
    public bool IsDown => IsSpawned && downSeconds.Value > 0;
    /// <summary>Seconds left before the downed player goes back to the rest point (0: standing).</summary>
    public int SecondsLeft => downSeconds.Value;
    public string PlayerName => NetSession.NameOf(OwnerClientId);

    Animator visualAnimator;
    Transform visualRoot;
    Quaternion visualRotation;
    Vector3 visualPosition;
    bool posed, tipped;
    int bodyLayer = -1;
    TextMeshPro label;
    int labelSeconds = -1;

    /// <summary>
    /// Someone other than this machine's player is standing (they could lift). False when they are all down or when
    /// this machine is alone: the downed player then goes back to the rest point (<see cref="PlayerDowned"/>).
    /// </summary>
    public static bool AnyOtherStanding()
    {
        for (int i = 0; i < All.Count; i++)
        {
            NetPlayerDowned d = All[i];
            if (d != null && d.IsSpawned && !d.IsOwner && !d.IsDown) return true;
        }
        return false;
    }

    /// <summary>The instance of client <paramref name="clientId"/>, or null.</summary>
    public static NetPlayerDowned Of(ulong clientId)
    {
        for (int i = 0; i < All.Count; i++)
            if (All[i] != null && All[i].IsSpawned && All[i].OwnerClientId == clientId) return All[i];
        return null;
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        if (IsOwner) return;
        visualAnimator = GetComponentInChildren<Animator>(true);
        visualRoot = transform.Find("Visual");
        if (visualRoot == null && visualAnimator != null) visualRoot = visualAnimator.transform;
        if (visualRoot != null) { visualRotation = visualRoot.localRotation; visualPosition = visualRoot.localPosition; }
        downSeconds.OnValueChanged += OnDownChanged;
        if (downSeconds.Value > 0) OnDownChanged(0, downSeconds.Value);   // late spawn: no change event for the initial value
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        downSeconds.OnValueChanged -= OnDownChanged;
        if (label != null) Destroy(label.gameObject);
        label = null;
    }

    void Update()
    {
        if (!IsSpawned) return;
        if (IsOwner) { PushLocalState(); return; }
        if (!IsDown) return;
        PlayerReviveAction.EnsureOn(PlayerRegistry.Local);
        // Over the weights NetworkAvatar copies from the owner (network events run before Update).
        if (posed && bodyLayer >= 0 && visualAnimator != null && bodyLayer < visualAnimator.layerCount)
            visualAnimator.SetLayerWeight(bodyLayer, 1f);
    }

    void LateUpdate()
    {
        if (!IsSpawned || IsOwner || label == null) return;
        Camera cam = Camera.main;
        bool show = IsDown && cam != null
                    && (cam.transform.position - transform.position).sqrMagnitude < LabelMaxDistance * LabelMaxDistance;
        if (label.gameObject.activeSelf != show) label.gameObject.SetActive(show);
        if (!show) return;
        label.transform.position = transform.position + Vector3.up * LabelHeight;
        label.transform.rotation = Quaternion.LookRotation(label.transform.position - cam.transform.position);
        if (labelSeconds != SecondsLeft)
        {
            labelSeconds = SecondsLeft;
            label.text = "À terre — " + labelSeconds + " s";
        }
    }

    // ---------- Owner ----------

    void PushLocalState()
    {
        PlayerDowned d = PlayerDowned.Local;
        byte v = d != null && d.IsDown ? (byte)Mathf.Clamp(Mathf.CeilToInt(d.SecondsLeft), 1, 255) : (byte)0;
        if (downSeconds.Value != v) downSeconds.Value = v;
    }

    // ---------- Others: the body on the ground ----------

    void OnDownChanged(byte previous, byte current)
    {
        bool wasDown = previous > 0, isDown = current > 0;
        if (wasDown == isDown) return;
        if (isDown)
        {
            LieDown();
            if (label == null) BuildLabel();
            if (NotificationManager.Instance != null)
                NotificationManager.Instance.ShowWarning(PlayerName + " est à terre : maintenez "
                    + GameInput.Label(GameAction.Interact, "E") + " près de lui pour le relever.");
        }
        else GetUp();
    }

    void LieDown()
    {
        posed = tipped = false;
        if (visualAnimator != null && visualAnimator.runtimeAnimatorController != null)
        {
            bodyLayer = visualAnimator.GetLayerIndex(PlayerBodyStates.BodyLayer);
            int hash = Animator.StringToHash(DeathState);
            if (bodyLayer >= 0 && visualAnimator.HasState(bodyLayer, hash))
            {
                visualAnimator.CrossFadeInFixedTime(hash, 0.15f, bodyLayer);
                visualAnimator.SetLayerWeight(bodyLayer, 1f);
                posed = true;
                return;
            }
        }
        // No death clip on this controller: the model tipped over on its back, at least a sign.
        if (visualRoot == null) return;
        visualRoot.localRotation = visualRotation * Quaternion.Euler(-90f, 0f, 0f);
        visualRoot.localPosition = visualPosition + Vector3.up * 0.2f;
        tipped = true;
    }

    void GetUp()
    {
        if (posed && visualAnimator != null && bodyLayer >= 0 && bodyLayer < visualAnimator.layerCount)
        {
            int empty = Animator.StringToHash(PlayerBodyStates.EmptyState);
            if (visualAnimator.HasState(bodyLayer, empty)) visualAnimator.CrossFadeInFixedTime(empty, 0f, bodyLayer);
            visualAnimator.SetLayerWeight(bodyLayer, 0f);
        }
        if (tipped && visualRoot != null)
        {
            visualRoot.localRotation = visualRotation;
            visualRoot.localPosition = visualPosition;
        }
        posed = tipped = false;
        if (label != null) label.gameObject.SetActive(false);
    }

    void BuildLabel()
    {
        var go = new GameObject("NetPlayerDownedLabel");
        label = go.AddComponent<TextMeshPro>();
        UITheme theme = UITheme.Current;
        if (theme.font != null) label.font = theme.font;
        label.fontSize = 2.6f;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.color = theme.accentError;
        label.outlineWidth = 0.2f;
        label.outlineColor = new Color32(0, 0, 0, 200);
        label.rectTransform.sizeDelta = new Vector2(8f, 1f);
        labelSeconds = -1;
        go.SetActive(false);
    }

    public override void OnDestroy()
    {
        All.Remove(this);
        if (label != null) Destroy(label.gameObject);
        base.OnDestroy();
    }

    // ---------- « Relever »: rescuer → host → downed player ----------

    /// <summary>This machine's player has held « Relever » long enough next to this body: ask the host.</summary>
    public void RequestRevive()
    {
        if (!IsSpawned || IsOwner || !IsDown) return;
        ReviveRequestRpc();
    }

    [Rpc(SendTo.Server)]
    void ReviveRequestRpc(RpcParams rpcParams = default)
    {
        ulong rescuer = rpcParams.Receive.SenderClientId;
        string refusal = HostCheck(rescuer);
        if (refusal != null)
        {
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
                Debug.Log($"[NET] Relever {PlayerName} refusé à {NetSession.NameOf(rescuer)} : {refusal}");
            ReviveRefusedRpc(refusal, RpcTarget.Single(rescuer, RpcTargetUse.Temp));
            return;
        }
        RevivedRpc(rescuer, RpcTarget.Single(OwnerClientId, RpcTargetUse.Temp));
    }

    /// <summary>Host: null when <paramref name="rescuer"/> may lift this player, else the reason in French.</summary>
    string HostCheck(ulong rescuer)
    {
        if (!IsDown) return PlayerName + " n'est plus à terre.";
        if (rescuer == OwnerClientId) return "On ne se relève pas seul.";
        NetPlayerDowned other = Of(rescuer);
        if (other == null) return "Joueur inconnu.";
        if (other.IsDown) return "Vous êtes vous-même à terre.";
        Vector3 d = other.transform.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > (ReviveReach + HostReachMargin) * (ReviveReach + HostReachMargin))
            return "Trop loin de " + PlayerName + " pour le relever.";
        return null;
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void RevivedRpc(ulong rescuer, RpcParams rpcParams)
    {
        PlayerDowned d = PlayerDowned.Local;
        if (d != null) d.ReviveBy(NetSession.NameOf(rescuer));
    }

    [Rpc(SendTo.SpecifiedInParams)]
    void ReviveRefusedRpc(string reason, RpcParams rpcParams)
    {
        if (!string.IsNullOrEmpty(reason) && NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(reason);
    }
}

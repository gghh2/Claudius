using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Animator state of a player, generic over its controller (lot mp_anim): every bool parameter as a bit, every float
/// and int parameter (controller order), the animator speed, and for every layer its weight and the state it is in or
/// going to (full path hash) with a counter bumped each time that state starts again (a second attack). The states
/// carry what the scripts play by name (attacks, shots, kneeling, hit, sitting, Jump trigger...), the parameters the
/// rest. Same controller on every machine. Caps: 64 bools, 31 floats, 15 layers.
/// </summary>
public struct AvatarAnimState : INetworkSerializable, IEquatable<AvatarAnimState>
{
    public const int MaxBools = 64;
    public const int MaxFloats = 31;   // FixedList128Bytes<float>
    public const int MaxLayers = 15;   // FixedList64Bytes<int>

    public bool Valid;
    public ulong Bools;
    public float Speed;                         // Animator.speed (slowed while swimming)
    public FixedList128Bytes<float> Floats;     // float and int parameters, rounded to 0.01 (no resend for jitter)
    public FixedList32Bytes<byte> Weights;      // layers 1.. (the base layer is always at 1), 0..255
    public FixedList64Bytes<int> States;        // layers 0..: full path hash of the current state, or of the next one in a transition
    public FixedList32Bytes<byte> Plays;        // layers 0..: bumped when that state starts again

    public static float Round(float v) => Mathf.Round(v * 100f) / 100f;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref Valid);
        s.SerializeValue(ref Bools);
        s.SerializeValue(ref Speed);

        byte n = (byte)Floats.Length;
        s.SerializeValue(ref n);
        if (s.IsReader) Floats.Clear();
        for (int i = 0; i < n; i++)
        {
            float v = s.IsReader ? 0f : Floats[i];
            s.SerializeValue(ref v);
            if (s.IsReader) Floats.Add(v);
        }

        n = (byte)Weights.Length;
        s.SerializeValue(ref n);
        if (s.IsReader) Weights.Clear();
        for (int i = 0; i < n; i++)
        {
            byte v = s.IsReader ? (byte)0 : Weights[i];
            s.SerializeValue(ref v);
            if (s.IsReader) Weights.Add(v);
        }

        n = (byte)States.Length;
        s.SerializeValue(ref n);
        if (s.IsReader) { States.Clear(); Plays.Clear(); }
        for (int i = 0; i < n; i++)
        {
            int h = s.IsReader ? 0 : States[i];
            byte p = s.IsReader ? (byte)0 : Plays[i];
            s.SerializeValue(ref h);
            s.SerializeValue(ref p);
            if (s.IsReader) { States.Add(h); Plays.Add(p); }
        }
    }

    public bool Equals(AvatarAnimState o) =>
        Valid == o.Valid && Bools == o.Bools && Speed == o.Speed && Floats.Equals(o.Floats) && Weights.Equals(o.Weights)
        && States.Equals(o.States) && Plays.Equals(o.Plays);
    public override bool Equals(object obj) => obj is AvatarAnimState s && Equals(s);
    public override int GetHashCode() => (int)Bools ^ Floats.Length ^ (States.Length > 0 ? States[0] : 0);
}

/// <summary>
/// Network « puppet » of a player (ETUDE_MULTIJOUEUR step 1): the scene's PlayerControllerCC stays the real
/// player on each machine (input, camera, HUD unchanged). One avatar per connected player is spawned by the
/// host (<see cref="NetSession"/>), owned by that player:
/// - on its owner it copies the local player's position, heading, animator (<see cref="AvatarAnimState"/>) and gear
///   (<see cref="AvatarGearState"/>: weapon or tool in hand, torch, back gear), and stays invisible; the NetworkTransform
///   (owner authority, interpolated) and <see cref="anim"/> / <see cref="gear"/> carry them to the others;
/// - on the other machines it shows the « Visual » model (copy of the player's model, built by
///   Tools/Claudius/Network/Construire le réseau) with the player's name above it: parameters eased toward the owner's
///   (no step at each tick), layer states followed (lot mp_anim), gear rebuilt by <see cref="NetworkAvatarGear"/>.
/// A client also uses the host's avatar to arrive next to the host (no guided start for a client).
/// The owner also publishes its character's look (<see cref="PlayerLook.NetCode"/>, lot mp_perso): the others dress
/// the « Visual » with it (<see cref="CharacterAppearanceApplier"/>); the name above it is the character's name
/// (roster name = <see cref="NetSession.LocalName"/>, set by the character creator).
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class NetworkAvatar : NetworkBehaviour
{
    [SerializeField] GameObject visual;
    [SerializeField] Animator visualAnimator;
    [SerializeField] float labelHeight = 2.15f;
    [SerializeField] float labelMaxDistance = 60f;

    const float ArrivalTimeout = 15f;
    const float ArrivalFollowSeconds = 60f;  // after arriving, a jump of the host is followed this long
    const float ArrivalWanderLimit = 12f;    // ... unless the client has walked farther than this from his arrival
    const float ArrivalStableSeconds = 1.5f;
    const float ArrivalJump = 15f;
    const float ArrivalFallStep = 0.5f;   // vertical move in one frame: the host is falling or jumping
    const float ArrivalUnderGround = 2f;

    /// <summary>Easing of the floats, the speed and the layer weights toward the owner's (1/s).</summary>
    const float Sharpness = 15f;
    /// <summary>Drop of normalized time that tells a state started again (a second attack of the same clip).</summary>
    const float RestartDrop = 0.1f;
    /// <summary>Cross-fade toward the owner's state of a layer.</summary>
    const float StateCrossFade = 0.12f;
    /// <summary>Seconds the puppet may sit in another state than the owner's before it is put there.</summary>
    const float ReconcileSeconds = 0.35f;
    /// <summary>Second, frame-rate independent easing of the interpolated position / rotation (NetworkTransform, s).</summary>
    const float TransformSmoothing = 0.1f;
    /// <summary>Cap of the animator states waiting for the shown motion (<see cref="animQueue"/>).</summary>
    const int AnimQueueMax = 64;

    bool HostOnGround()
    {
        Vector3 p = transform.position;
        return !PlayerUnstuck.TryGroundHeight(p, out float ground) || p.y > ground - ArrivalUnderGround;
    }

    readonly NetworkVariable<AvatarAnimState> anim = new NetworkVariable<AvatarAnimState>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    /// <summary>Character look of the owner (<see cref="CharacterAppearance.ToCode"/>), empty until known.</summary>
    readonly NetworkVariable<FixedString64Bytes> look = new NetworkVariable<FixedString64Bytes>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    string pushedLook, shownLook;

    /// <summary>What the owner carries (weapon, tool, torch, back gear), lot mp_anim.</summary>
    readonly NetworkVariable<AvatarGearState> gear = new NetworkVariable<AvatarGearState>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    NetworkAvatarGear gearView;

    /// <summary>Spawned avatars (all players, local one included): positions of the other players for future systems.</summary>
    public static readonly List<NetworkAvatar> All = new List<NetworkAvatar>();

    /// <summary>Display name of the player this avatar stands for.</summary>
    public string PlayerName => NetSession.NameOf(OwnerClientId);

    /// <summary>The owner has published its first state: the avatar stands where that player is (maps, lot mp_carte_joueurs).</summary>
    public bool HasState => anim.Value.Valid;

    Animator sourceAnimator;
    int[] srcBools, srcFloats, dstBools, dstFloats;
    bool[] srcInts, dstInts;
    RuntimeAnimatorController srcController, dstController;
    // Owner: per layer, the state seen last frame, its normalized time and its restart counter.
    readonly int[] srcState = new int[AvatarAnimState.MaxLayers];
    readonly float[] srcTime = new float[AvatarAnimState.MaxLayers];
    readonly byte[] srcPlays = new byte[AvatarAnimState.MaxLayers];
    // Others: per layer, the owner's state already followed, and how long the puppet has been elsewhere.
    readonly int[] shownState = new int[AvatarAnimState.MaxLayers];
    readonly byte[] shownPlay = new byte[AvatarAnimState.MaxLayers];
    readonly float[] offState = new float[AvatarAnimState.MaxLayers];
    int dstBodyLayer = -1;
    bool snap = true;
    // Others: the owner's animator states, held back as long as the NetworkTransform shows the motion in the past
    // (lot mp_lissage): the feet start and stop with the body, not before it.
    readonly Queue<KeyValuePair<double, AvatarAnimState>> animQueue = new Queue<KeyValuePair<double, AvatarAnimState>>();
    AvatarAnimState shownAnim;
    NetPlayerDowned downed;
    NetworkAvatarNameTag nameTag;   // same look as the NPC names (F7 BUG-20261218-203830)
    string labelText;
    float nextLabelRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => All.Clear();

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        if (visual != null) visual.SetActive(false);
        if (IsOwner) return;
        UseBufferedInterpolation();
        anim.OnValueChanged += OnAnimChanged;
        look.OnValueChanged += OnLookChanged;
        OnLookChanged(default, look.Value); // late spawn: the owner's look is already set
        downed = GetComponent<NetPlayerDowned>();
        if (visualAnimator != null)
        {
            gearView = gameObject.AddComponent<NetworkAvatarGear>();
            gearView.Bind(visualAnimator);
            gear.OnValueChanged += OnGearChanged;
            gearView.Show(gear.Value);       // late spawn: the owner's gear is already set
        }
        if (!IsOwner) { nameTag = new NetworkAvatarNameTag(); labelText = PlayerName; }
        OnAnimChanged(default, anim.Value); // late spawn: the initial value raises no change event
        if (!IsServer && IsOwnedByServer) StartCoroutine(ArriveNearHost());
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        anim.OnValueChanged -= OnAnimChanged;
        look.OnValueChanged -= OnLookChanged;
        gear.OnValueChanged -= OnGearChanged;
        if (gearView != null) Destroy(gearView);
        nameTag?.Destroy();
        nameTag = null;
    }

    void Update()
    {
        if (!IsSpawned) return;
        if (IsOwner) { PushLocalPlayer(); PushLook(); PushGear(); }
        else ApplyAnim(Time.deltaTime);
    }

    void LateUpdate()
    {
        if (!IsSpawned || IsOwner || nameTag == null) return;
        Camera cam = Camera.main;
        Vector3 anchor = transform.position + Vector3.up * labelHeight;
        bool show = visual != null && visual.activeSelf && cam != null
                    && (cam.transform.position - transform.position).sqrMagnitude < labelMaxDistance * labelMaxDistance
                    && OnScreen(cam, anchor);
        if (Time.unscaledTime >= nextLabelRefresh)
        {
            nextLabelRefresh = Time.unscaledTime + 1f;
            // Talking to an NPC, seen by all (lot mp_dialogue2).
            labelText = NetworkAvatarNameTag.Compose(PlayerName, NetTalkBoard.AvatarLine(OwnerClientId));
        }
        nameTag.Tick(cam, anchor, show, labelText);
    }

    /// <summary>In the view (not clamped to the screen border like a looked-at NPC: players are shown from afar).</summary>
    static bool OnScreen(Camera cam, Vector3 world)
    {
        Vector3 v = cam.WorldToViewportPoint(world);
        return v.z > 0f && v.x > -0.02f && v.x < 1.02f && v.y > -0.02f && v.y < 1.02f;
    }

    // ---------- Owner: copy the local player ----------

    void PushLocalPlayer()
    {
        PlayerControllerCC player = PlayerRegistry.Local;
        if (player == null) return;
        Transform src = player.transform;
        transform.SetPositionAndRotation(src.position, Quaternion.Euler(0f, src.eulerAngles.y, 0f));

        Animator a = player.animator != null ? player.animator : player.GetComponentInChildren<Animator>();
        var state = new AvatarAnimState { Valid = true, Speed = 1f };
        if (a != null && a.runtimeAnimatorController != null && a.isActiveAndEnabled)
        {
            if (a != sourceAnimator || a.runtimeAnimatorController != srcController)
            {
                sourceAnimator = a;
                srcController = a.runtimeAnimatorController;
                Collect(a, out srcBools, out srcFloats, out srcInts);
                System.Array.Clear(srcState, 0, srcState.Length);
            }
            for (int i = 0; i < srcBools.Length && i < AvatarAnimState.MaxBools; i++)
                if (a.GetBool(srcBools[i])) state.Bools |= 1ul << i;
            for (int i = 0; i < srcFloats.Length && i < AvatarAnimState.MaxFloats; i++)
                state.Floats.Add(AvatarAnimState.Round(srcInts[i] ? a.GetInteger(srcFloats[i]) : a.GetFloat(srcFloats[i])));
            state.Speed = AvatarAnimState.Round(a.speed);
            int layers = Mathf.Min(a.layerCount, AvatarAnimState.MaxLayers);
            for (int l = 0; l < layers; l++)
            {
                if (l > 0) state.Weights.Add((byte)Mathf.RoundToInt(Mathf.Clamp01(a.GetLayerWeight(l)) * 255f));
                AnimatorStateInfo info = a.IsInTransition(l) ? a.GetNextAnimatorStateInfo(l) : a.GetCurrentAnimatorStateInfo(l);
                int hash = info.fullPathHash;
                if (hash == srcState[l] && info.normalizedTime < srcTime[l] - RestartDrop) srcPlays[l]++;   // played again
                srcState[l] = hash;
                srcTime[l] = info.normalizedTime;
                state.States.Add(hash);
                state.Plays.Add(srcPlays[l]);
            }
        }
        if (!state.Equals(anim.Value)) anim.Value = state;
    }

    /// <summary>Publishes what the local player carries when it changes.</summary>
    void PushGear()
    {
        AvatarGearState g = NetworkAvatarGear.Capture(PlayerRegistry.Local);
        if (!g.Equals(gear.Value)) gear.Value = g;
    }

    /// <summary>Publishes the local character's look when it changes (creator, loaded save).</summary>
    void PushLook()
    {
        PlayerControllerCC player = PlayerRegistry.Local;
        PlayerLook pl = player != null ? player.GetComponent<PlayerLook>() : null;
        string code = pl != null ? pl.NetCode : null;
        if (string.IsNullOrEmpty(code) || code == pushedLook || code.Length > 60) return;
        pushedLook = code;
        look.Value = new FixedString64Bytes(code);
    }

    /// <summary>Bool parameters, and float and int ones (<paramref name="ints"/>: which are ints), in controller order. Triggers: by the layer states.</summary>
    static void Collect(Animator a, out int[] bools, out int[] floats, out bool[] ints)
    {
        var b = new List<int>();
        var f = new List<int>();
        var n = new List<bool>();
        foreach (AnimatorControllerParameter p in a.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Bool) b.Add(p.nameHash);
            else if (p.type == AnimatorControllerParameterType.Float || p.type == AnimatorControllerParameterType.Int)
            {
                f.Add(p.nameHash);
                n.Add(p.type == AnimatorControllerParameterType.Int);
            }
        }
        bools = b.ToArray();
        floats = f.ToArray();
        ints = n.ToArray();
    }

    // ---------- Others: show the puppet ----------

    /// <summary>
    /// Others (lot mp_lissage): NGO 2.x « Lerp » interpolation instead of the legacy one. The legacy lerp renders a
    /// fixed 1-2 ticks in the past whatever the latency: a client's avatar, relayed by the host (2 hops), often has no
    /// newer state to go to and moves by fits and starts. « Lerp » renders behind by the measured tick latency (one more
    /// tick for another client's avatar) and keeps a constant time to each target; the smoothing pass rounds the corners.
    /// Set here, on this machine's copy only: the owner keeps the authority, nothing changes on the wire.
    /// </summary>
    void UseBufferedInterpolation()
    {
        var nt = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (nt == null) return;
        nt.Interpolate = true;
        nt.PositionInterpolationType = Unity.Netcode.Components.NetworkTransform.InterpolationTypes.Lerp;
        nt.RotationInterpolationType = Unity.Netcode.Components.NetworkTransform.InterpolationTypes.Lerp;
        nt.PositionLerpSmoothing = true;
        nt.RotationLerpSmoothing = true;
        nt.PositionMaxInterpolationTime = TransformSmoothing;
        nt.RotationMaxInterpolationTime = TransformSmoothing;
    }

    /// <summary>How far in the past the NetworkTransform shows this avatar (its « Lerp » render time), in seconds.</summary>
    float ShownMotionDelay()
    {
        NetworkManager nm = NetworkManager;
        if (nm == null || nm.NetworkTimeSystem == null) return 0f;
        int ticks = Mathf.Max(1, nm.NetworkTimeSystem.TickLatency + Unity.Netcode.Components.NetworkTransform.InterpolationBufferTickOffset);
        if (!nm.IsServer && !IsOwnedByServer) ticks++;   // another client's avatar: relayed by the host
        return ticks * (float)nm.ServerTime.FixedDeltaTimeAsDouble;
    }

    /// <summary>The first state shows the puppet; the values are applied every frame (<see cref="ApplyAnim"/>).</summary>
    void OnAnimChanged(AvatarAnimState previous, AvatarAnimState current)
    {
        if (current.Valid)
        {
            animQueue.Enqueue(new KeyValuePair<double, AvatarAnimState>(Time.unscaledTimeAsDouble + ShownMotionDelay(), current));
            while (animQueue.Count > AnimQueueMax) shownAnim = animQueue.Dequeue().Value;
        }
        if (!current.Valid || visual == null || visual.activeSelf) return;
        visual.SetActive(true);
        snap = true;
    }

    void OnGearChanged(AvatarGearState previous, AvatarGearState current)
    {
        if (gearView != null) gearView.Show(current);
    }

    /// <summary>
    /// Others: the owner's animator on the puppet. Bools at once; floats, speed and layer weights eased toward the owner's
    /// (values arrive at the network tick); each layer goes to the owner's state when it changes or starts again, and back
    /// to it if the puppet's own transitions took it elsewhere for <see cref="ReconcileSeconds"/>. The BodyState layer is
    /// left to <see cref="NetPlayerDowned"/> while the player is down.
    /// </summary>
    void ApplyAnim(float dt)
    {
        double now = Time.unscaledTimeAsDouble;
        while (animQueue.Count > 0 && (animQueue.Peek().Key <= now || !shownAnim.Valid)) shownAnim = animQueue.Dequeue().Value;
        AvatarAnimState s = shownAnim.Valid ? shownAnim : anim.Value;
        if (!s.Valid || visual == null || !visual.activeInHierarchy) return;
        Animator a = visualAnimator;
        if (a == null || a.runtimeAnimatorController == null) return;
        if (dstController != a.runtimeAnimatorController || dstBools == null)
        {
            dstController = a.runtimeAnimatorController;
            Collect(a, out dstBools, out dstFloats, out dstInts);
            dstBodyLayer = a.GetLayerIndex(PlayerBodyStates.BodyLayer);
            System.Array.Clear(shownState, 0, shownState.Length);
            snap = true;
        }
        float k = snap ? 1f : 1f - Mathf.Exp(-Sharpness * dt);

        for (int i = 0; i < dstBools.Length && i < AvatarAnimState.MaxBools; i++)
            a.SetBool(dstBools[i], (s.Bools & (1ul << i)) != 0);
        for (int i = 0; i < dstFloats.Length && i < s.Floats.Length; i++)
        {
            if (dstInts[i]) a.SetInteger(dstFloats[i], Mathf.RoundToInt(s.Floats[i]));
            else a.SetFloat(dstFloats[i], Mathf.Lerp(a.GetFloat(dstFloats[i]), s.Floats[i], k));
        }
        a.speed = Mathf.Lerp(a.speed, s.Speed > 0f ? s.Speed : 1f, k);

        int skip = downed != null && downed.IsDown ? dstBodyLayer : -1;
        for (int l = 1; l < a.layerCount && l - 1 < s.Weights.Length; l++)
            if (l != skip) a.SetLayerWeight(l, Mathf.Lerp(a.GetLayerWeight(l), s.Weights[l - 1] / 255f, k));

        if (a.isInitialized)
        {
            for (int l = 0; l < a.layerCount && l < s.States.Length; l++)
                if (l != skip) FollowState(a, l, s.States[l], s.Plays[l], dt);
            snap = false;
        }
    }

    void FollowState(Animator a, int layer, int hash, byte play, float dt)
    {
        if (hash == 0) return;
        bool inTransition = a.IsInTransition(layer);
        int mine = (inTransition ? a.GetNextAnimatorStateInfo(layer) : a.GetCurrentAnimatorStateInfo(layer)).fullPathHash;
        if (hash != shownState[layer] || play != shownPlay[layer])
        {
            bool again = hash == shownState[layer] && !snap;
            shownState[layer] = hash;
            shownPlay[layer] = play;
            offState[layer] = 0f;
            if (mine != hash || again) GoTo(a, layer, hash, snap ? 0f : StateCrossFade);
            return;
        }
        if (mine == hash || inTransition) { offState[layer] = 0f; return; }
        offState[layer] += dt;
        if (offState[layer] < ReconcileSeconds) return;
        offState[layer] = 0f;
        GoTo(a, layer, hash, StateCrossFade);
    }

    static void GoTo(Animator a, int layer, int hash, float fade)
    {
        if (a.HasState(layer, hash)) a.CrossFadeInFixedTime(hash, fade, layer);
    }

    void OnLookChanged(FixedString64Bytes previous, FixedString64Bytes current)
    {
        string code = current.ToString();
        if (visual == null || string.IsNullOrEmpty(code) || code == shownLook) return;
        if (!CharacterAppearance.TryParseCode(code, out CharacterAppearance a)) return;
        if (CharacterAppearanceApplier.Apply(visual.transform, a)) shownLook = code;
    }

    // ---------- Client arrival ----------

    /// <summary>
    /// On a client, the host's avatar: once its position is known and settled (the host may still be placed
    /// by its own load or guided arrival), the local player is put next to it, once per game scene.
    /// </summary>
    IEnumerator ArriveNearHost()
    {
        if (NetSession.ClientArrivalDone) yield break;
        float start = Time.unscaledTime, stableSince = Time.unscaledTime;
        Vector3 last = transform.position;
        while (Time.unscaledTime - start < ArrivalTimeout)
        {
            yield return null;
            if (!anim.Value.Valid) { stableSince = Time.unscaledTime; last = transform.position; continue; }
            if ((transform.position - last).sqrMagnitude > ArrivalJump * ArrivalJump
                || Mathf.Abs(transform.position.y - last.y) > ArrivalFallStep || !HostOnGround())
                stableSince = Time.unscaledTime; // still placed, falling, or under the terrain: not where to arrive
            last = transform.position;
            if (Time.unscaledTime - stableSince >= ArrivalStableSeconds && PlayerRegistry.Local != null) break;
        }
        if (!anim.Value.Valid || NetSession.ClientArrivalDone) yield break;
        PlayerControllerCC player = PlayerRegistry.Local;
        if (player == null) yield break;
        NetSession.MarkClientArrived();
        Vector3 arrivedAt = PlaceNextToHost(player, "Arrivée près de l'hôte");

        // The host may still be moved after that (a save applied late, a guided arrival): during the first
        // minute, a jump of the host takes along a client who has not walked away from his arrival spot yet.
        float followUntil = Time.unscaledTime + ArrivalFollowSeconds;
        last = transform.position;
        while (Time.unscaledTime < followUntil)
        {
            yield return null;
            if (this == null || !IsSpawned) yield break;
            bool jumped = (transform.position - last).sqrMagnitude > ArrivalJump * ArrivalJump;
            last = transform.position;
            if (!jumped) continue;
            // Wait for the host to settle at the new place.
            float settle = Time.unscaledTime;
            while (Time.unscaledTime - settle < ArrivalStableSeconds)
            {
                yield return null;
                if (this == null || !IsSpawned) yield break;
                if ((transform.position - last).sqrMagnitude > 1f || !HostOnGround()) settle = Time.unscaledTime;
                last = transform.position;
            }
            player = PlayerRegistry.Local;
            if (player == null) yield break;
            Vector3 d = player.transform.position - arrivedAt;
            d.y = 0f;
            if (d.sqrMagnitude > ArrivalWanderLimit * ArrivalWanderLimit) yield break; // he has gone his own way
            arrivedAt = PlaceNextToHost(player, "L'hôte a été déplacé : nouvelle arrivée près de lui");
            last = transform.position;
        }
    }

    /// <summary>Puts the local player next to the host's avatar, on the ground. Returns the spot.</summary>
    Vector3 PlaceNextToHost(PlayerControllerCC player, string what)
    {
        Vector3 hostPos = transform.position;
        Quaternion heading = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Vector3 target = hostPos + heading * new Vector3(2.5f, 0f, -1f);
        if (Physics.Raycast(target + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)
            && Mathf.Abs(hit.point.y - hostPos.y) < 3f)
            target.y = hit.point.y + 0.05f;
        else if (PlayerUnstuck.TryGroundHeight(target, out float ground) && hostPos.y < ground)
            target.y = ground + 0.1f; // never under the terrain, even if the host is
        else
            target.y = hostPos.y + 0.05f;

        PlayerRespawn.TeleportTo(player.gameObject, target, heading);
        PlayerSpawnPoint.Set(target, heading); // « Respawn » brings the client back next to the host's arrival
        Debug.Log($"[NET] {what} : {target}");
        return target;
    }
}

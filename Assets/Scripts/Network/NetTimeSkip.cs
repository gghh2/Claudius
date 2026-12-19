using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// « Passer le temps » / sleep in a shared world (lot mp_temps, ETUDE_MULTIJOUEUR §7.2, default « tous au lit » with
/// a vote). In a session with more than one player <see cref="TimeSkipDirector.Begin(TimeSkipKind, float)"/> does not
/// skip at once: it sends a request to the host, which asks everyone else « X veut dormir — rejoindre / refuser ».
/// - Every player evaluates the existing refusals himself (<see cref="TimeSkipDirector.CanSkip"/>: predator near, in
///   the water...) and his body's limit (<see cref="TimeSkipDirector.AllowedHours"/>): a player who cannot refuses.
/// - All accept, or 30 s pass without a refusal: the host runs the skip for the shortest allowed duration, the wakers
///   (raids) being asked for every sleeper's position, and sends the lapse then the result (hour reached) to everyone.
///   The weather follows by itself (same seed, same clock, state resent right after).
/// - Each machine plays the lapse and catches up its own systems (<see cref="TimeSkipBus"/>): the player's needs
///   follow his own bedding (<see cref="RestSpot"/>), as in solo.
/// A player alone in a session, or solo: none of this runs, the skip is immediate as before.
/// Requests go through NGO named messages; the host sends them to itself the same way (same request path).
/// </summary>
public static class NetTimeSkip
{
    const string RequestMessage = "claudius.skip.request";
    const string VoteMessage = "claudius.skip.vote";
    const string AnswerMessage = "claudius.skip.answer";
    const string EndMessage = "claudius.skip.end";
    const string LapseMessage = "claudius.skip.lapse";
    const string DoneMessage = "claudius.skip.done";

    /// <summary>Seconds after which the players who did not answer count as joining.</summary>
    public const float VoteSeconds = 30f;
    public const KeyCode JoinKey = KeyCode.H;
    public const KeyCode RefuseKey = KeyCode.Backspace;

    /// <summary>More than one player in the game: the world time is shared, a skip needs everyone.</summary>
    public static bool InSharedWorld =>
        NetSession.IsActive && NetSession.Phase == NetPhase.InGame && NetSession.PlayerCount > 1 && NetWorldTime.Manager != null;

    // ---------- Local side (every machine) ----------

    struct Invite
    {
        public bool Active;
        public int Id;
        public string From;
        public TimeSkipKind Kind;
        public float Hours;
        public float Deadline;
        public bool Answered;
    }

    static Invite invite;
    static bool requestPending;
    static float requestDeadline;
    /// <summary>Berth chosen with E by the local requester (sleeps there when the shared skip starts).</summary>
    internal static PassersTent PendingTent;
    internal static int PendingBerth = -1;
    static NetTimeSkipPrompt prompt;

    /// <summary>An invitation is shown: H joins, Retour arrière refuses (the « Passer le temps » chooser stays closed).</summary>
    public static bool HasInvite => invite.Active && !invite.Answered;

    /// <summary>The time skip key belongs to the invitation this frame (the chooser must not open with the same press).</summary>
    public static bool BlocksSkipKey => HasInvite || answeredFrame == Time.frameCount;
    static int answeredFrame = -1;

    // ---------- Host side ----------

    class Vote
    {
        public int Id;
        public ulong Requester;
        public string RequesterName;
        public TimeSkipKind Kind;
        public float Hours;
        public float Deadline;
        public readonly List<ulong> Participants = new List<ulong>();
        public readonly Dictionary<ulong, float> Allowed = new Dictionary<ulong, float>();
        public readonly Dictionary<ulong, Vector3> Positions = new Dictionary<ulong, Vector3>();
    }

    static Vote vote;
    static int nextVoteId = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        invite = default;
        requestPending = false;
        PendingTent = null;
        PendingBerth = -1;
        prompt = null;
        vote = null;
        nextVoteId = 1;
    }

    /// <summary>Session gone: forget any vote or invitation.</summary>
    internal static void ResetLocal()
    {
        if (!invite.Active && !requestPending && vote == null) return;
        invite = default;
        requestPending = false;
        PendingTent = null;
        PendingBerth = -1;
        vote = null;
        if (prompt != null) prompt.Hide();
    }

    internal static void Register(CustomMessagingManager cmm)
    {
        cmm.RegisterNamedMessageHandler(RequestMessage, OnRequest);
        cmm.RegisterNamedMessageHandler(VoteMessage, OnVote);
        cmm.RegisterNamedMessageHandler(AnswerMessage, OnAnswer);
        cmm.RegisterNamedMessageHandler(EndMessage, OnEnd);
        cmm.RegisterNamedMessageHandler(LapseMessage, OnLapse);
        cmm.RegisterNamedMessageHandler(DoneMessage, OnDone);
    }

    static TimeSkipDirector Director => TimeSkipDirector.Instance;

    static PlayerControllerCC LocalPlayer => PlayerRegistry.Local;

    static Vector3 LocalPosition
    {
        get
        {
            PlayerControllerCC pc = LocalPlayer;
            return pc != null ? pc.transform.position : Vector3.zero;
        }
    }

    static void Warn(string text)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowWarning(text);
    }

    static void Info(string text)
    {
        if (NotificationManager.Instance != null) NotificationManager.Instance.ShowInfo(text);
    }

    // =====================================================================
    // Request (called by TimeSkipDirector.Begin in a shared world)
    // =====================================================================

    /// <summary>
    /// The local player wants to let <paramref name="hours"/> pass (already checked by <see cref="TimeSkipDirector.CanSkip"/>
    /// and cut to his body's limit). Sends the request to the host. False if refused at once.
    /// </summary>
    public static bool Request(TimeSkipKind kind, float hours, PassersTent tent, int berth)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) return false;
        if (kind == TimeSkipKind.Debug)
        {
            // Console « skip N »: the host jumps for everyone, no vote; a client may not.
            if (!nm.IsServer) { Warn("Seul l'hôte peut forcer le temps en réseau."); return false; }
            var positions = new List<Vector3>();
            return Director != null && Director.StartShared(kind, hours, hours, positions, null, -1);
        }
        if (requestPending || invite.Active) { Warn("Un vote pour passer le temps est déjà en cours."); return false; }

        PendingTent = tent;
        PendingBerth = tent != null ? berth : -1;
        requestPending = true;
        requestDeadline = Time.unscaledTime + VoteSeconds + 10f;
        using (var w = new FastBufferWriter(64, Allocator.Temp))
        {
            w.WriteValueSafe((int)kind);
            w.WriteValueSafe(hours);
            w.WriteValueSafe(LocalPosition);
            nm.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, w);
        }
        ShowPrompt();
        return true;
    }

    // ---------- Host: request, answers, decision ----------

    static void OnRequest(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        reader.ReadValueSafe(out int kindValue);
        reader.ReadValueSafe(out float hours);
        reader.ReadValueSafe(out Vector3 position);
        TimeSkipKind kind = kindValue == (int)TimeSkipKind.Sleep ? TimeSkipKind.Sleep : TimeSkipKind.Wait;
        hours = Mathf.Clamp(hours, 0.25f, TimeSkipDirector.MaxPresetHours);

        if (vote != null) { SendEnd(nm, sender, 0, false, "Un vote pour passer le temps est déjà en cours."); return; }
        if (TimeSkipDirector.IsBusy) { SendEnd(nm, sender, 0, false, "Le temps passe déjà."); return; }

        vote = new Vote
        {
            Id = nextVoteId++,
            Requester = sender,
            RequesterName = NetSession.NameOf(sender),
            Kind = kind,
            Hours = hours,
            Deadline = Time.unscaledTime + VoteSeconds,
        };
        foreach (ulong id in nm.ConnectedClientsIds) vote.Participants.Add(id);
        vote.Allowed[sender] = hours;
        vote.Positions[sender] = position;
        if (NetWorldTime.Verbose) Debug.Log($"[NET] {vote.RequesterName} demande {kind} {hours:0.##} h (vote {vote.Id}).");
        if (!CheckComplete(nm)) SendVote(nm, null);
    }

    static void SendVote(NetworkManager nm, ulong? target)
    {
        if (vote == null) return;
        float left = Mathf.Max(1f, vote.Deadline - Time.unscaledTime);
        using (var w = new FastBufferWriter(256, Allocator.Temp))
        {
            w.WriteValueSafe(vote.Id);
            w.WriteValueSafe(vote.Requester);
            w.WriteValueSafe(vote.RequesterName ?? "Un joueur");
            w.WriteValueSafe((int)vote.Kind);
            w.WriteValueSafe(vote.Hours);
            w.WriteValueSafe(left);
            CustomMessagingManager cmm = nm.CustomMessagingManager;
            if (target.HasValue) { cmm.SendNamedMessage(VoteMessage, target.Value, w); return; }
            foreach (ulong id in vote.Participants)
                if (id != vote.Requester) cmm.SendNamedMessage(VoteMessage, id, w);
        }
    }

    static void OnAnswer(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        reader.ReadValueSafe(out int id);
        reader.ReadValueSafe(out bool accept);
        reader.ReadValueSafe(out float allowed);
        reader.ReadValueSafe(out Vector3 position);
        reader.ReadValueSafe(out string reason);
        if (vote == null || vote.Id != id || !vote.Participants.Contains(sender)) return;
        if (!accept)
        {
            string who = NetSession.NameOf(sender);
            string text = string.IsNullOrEmpty(reason) ? who + " refuse de passer le temps." : who + " ne peut pas : " + reason;
            Finish(nm, false, text);
            return;
        }
        vote.Allowed[sender] = Mathf.Max(0.25f, allowed);
        vote.Positions[sender] = position;
        CheckComplete(nm);
    }

    /// <summary>Host, every frame: players who left drop out; at the deadline the silent ones join.</summary>
    internal static void Tick(NetworkManager nm)
    {
        if (nm.IsServer && vote != null)
        {
            IReadOnlyList<ulong> connected = nm.ConnectedClientsIds;
            for (int i = vote.Participants.Count - 1; i >= 0; i--)
            {
                bool still = false;
                for (int k = 0; k < connected.Count; k++) if (connected[k] == vote.Participants[i]) { still = true; break; }
                if (!still) vote.Participants.RemoveAt(i);
            }
            if (!vote.Participants.Contains(vote.Requester)) Finish(nm, false, vote.RequesterName + " est parti : on ne passe pas le temps.");
            else if (!CheckComplete(nm) && Time.unscaledTime >= vote.Deadline) Go(nm);
        }

        // Local: the invitation keys, the timeouts, the prompt.
        if (invite.Active && !invite.Answered)
        {
            if (DevConsole.Instance == null || !DevConsole.Instance.IsOpen)
            {
                if (!UIInputUtils.IsTypingInInputField())
                {
                    if (GameInput.Down(GameAction.TimeSkip, JoinKey)) Answer(nm, true);
                    else if (Input.GetKeyDown(RefuseKey)) Answer(nm, false);
                }
            }
        }
        if (invite.Active && Time.unscaledTime > invite.Deadline + 10f) { invite = default; HidePrompt(); }
        if (requestPending && Time.unscaledTime > requestDeadline) { requestPending = false; PendingTent = null; PendingBerth = -1; HidePrompt(); }
    }

    /// <summary>A late arrival during a vote: he is not counted, but he sees nothing odd (no invitation).</summary>
    internal static void OnClientArrived(NetworkManager nm, ulong clientId) { }

    static bool CheckComplete(NetworkManager nm)
    {
        if (vote == null) return true;
        foreach (ulong id in vote.Participants)
            if (!vote.Allowed.ContainsKey(id)) return false;
        Go(nm);
        return true;
    }

    static void Go(NetworkManager nm)
    {
        Vote v = vote;
        if (v == null) return;
        float hours = v.Hours;
        foreach (KeyValuePair<ulong, float> a in v.Allowed) hours = Mathf.Min(hours, a.Value);
        var positions = new List<Vector3>(v.Positions.Values);
        TimeSkipDirector director = Director;
        if (director == null || TimeSkipDirector.IsBusy) { Finish(nm, false, "Impossible de passer le temps maintenant."); return; }

        string verb = v.Kind == TimeSkipKind.Sleep ? "Tout le monde dort" : "Tout le monde attend";
        Finish(nm, true, verb + " : " + TimeSkipPanel.FormatDuration(hours) + ".");
        // The host's own berth, if it was the one who asked.
        bool hostAsked = v.Requester == NetworkManager.ServerClientId;
        director.StartShared(v.Kind, hours, v.Hours, positions, hostAsked ? PendingTent : null, hostAsked ? PendingBerth : -1);
        PendingTent = null;
        PendingBerth = -1;
    }

    static void Finish(NetworkManager nm, bool ok, string message)
    {
        int id = vote != null ? vote.Id : 0;
        List<ulong> targets = vote != null ? new List<ulong>(vote.Participants) : new List<ulong>();
        vote = null;
        using (var w = new FastBufferWriter(512, Allocator.Temp))
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(ok);
            w.WriteValueSafe(message ?? "");
            foreach (ulong t in targets) nm.CustomMessagingManager.SendNamedMessage(EndMessage, t, w);
        }
    }

    static void SendEnd(NetworkManager nm, ulong target, int id, bool ok, string message)
    {
        using (var w = new FastBufferWriter(512, Allocator.Temp))
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(ok);
            w.WriteValueSafe(message ?? "");
            nm.CustomMessagingManager.SendNamedMessage(EndMessage, target, w);
        }
    }

    // ---------- Every player: invitation, answer, end ----------

    static void OnVote(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null) return;
        reader.ReadValueSafe(out int id);
        reader.ReadValueSafe(out ulong requester);
        reader.ReadValueSafe(out string name);
        reader.ReadValueSafe(out int kindValue);
        reader.ReadValueSafe(out float hours);
        reader.ReadValueSafe(out float seconds);
        invite = new Invite
        {
            Active = true,
            Id = id,
            From = name,
            Kind = kindValue == (int)TimeSkipKind.Sleep ? TimeSkipKind.Sleep : TimeSkipKind.Wait,
            Hours = hours,
            Deadline = Time.unscaledTime + seconds,
        };

        // The existing refusals are evaluated here, for this player.
        string reason;
        if (Director == null) { Answer(nm, false, "pas prêt"); return; }
        if (!Director.CanSkip(out reason)) { Answer(nm, false, reason); Warn("Vous ne pouvez pas suivre : " + reason); return; }
        if (Director.Panel != null && Director.Panel.IsChooserOpen) Director.Panel.Close();
        ShowPrompt();
    }

    static void Answer(NetworkManager nm, bool accept, string forcedReason = null)
    {
        if (!invite.Active || invite.Answered) return;
        float allowed = 0f;
        string reason = forcedReason;
        if (accept)
        {
            TimeSkipDirector director = Director;
            string refusal = null, stop;
            if (director == null || !director.CanSkip(out refusal)) { accept = false; reason = refusal ?? "pas prêt"; }
            else
            {
                PlayerControllerCC pc = LocalPlayer;
                SleepQuality quality = invite.Kind == TimeSkipKind.Sleep && pc != null
                    ? RestSpot.Evaluate(pc.transform.position, pc.gameObject, null, -1).quality : SleepQuality.None;
                allowed = director.AllowedHours(invite.Kind, invite.Hours, quality, out refusal, out stop);
                if (allowed < 0.25f) { accept = false; reason = refusal; }
            }
            if (!accept) Warn("Vous ne pouvez pas suivre : " + reason);
        }
        invite.Answered = true;
        answeredFrame = Time.frameCount;
        using (var w = new FastBufferWriter(512, Allocator.Temp))
        {
            w.WriteValueSafe(invite.Id);
            w.WriteValueSafe(accept);
            w.WriteValueSafe(allowed);
            w.WriteValueSafe(LocalPosition);
            w.WriteValueSafe(reason ?? "");
            nm.CustomMessagingManager.SendNamedMessage(AnswerMessage, NetworkManager.ServerClientId, w);
        }
        ShowPrompt();
    }

    static void OnEnd(ulong sender, FastBufferReader reader)
    {
        reader.ReadValueSafe(out int id);
        reader.ReadValueSafe(out bool ok);
        reader.ReadValueSafe(out string message);
        bool mine = requestPending || (invite.Active && (id == 0 || invite.Id == id));
        invite = default;
        requestPending = false;
        if (!ok) { PendingTent = null; PendingBerth = -1; }
        HidePrompt();
        if (!mine || string.IsNullOrEmpty(message)) return;
        if (ok) Info(message);
        else Warn(message);
    }

    // ---------- The shared skip (host -> everyone) ----------

    /// <summary>Host: the lapse starts (from, planned end, kind, real duration); the clients play it too.</summary>
    internal static void SendLapse(float from, float to, TimeSkipKind kind, float duration, float requestedHours)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        using (var w = new FastBufferWriter(64, Allocator.Temp))
        {
            w.WriteValueSafe(from);
            w.WriteValueSafe(to);
            w.WriteValueSafe((int)kind);
            w.WriteValueSafe(duration);
            w.WriteValueSafe(requestedHours);
            foreach (ulong id in nm.ConnectedClientsIds)
                if (id != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(LapseMessage, id, w);
        }
    }

    /// <summary>Host: the skip is done (hour reached, woken or not); then the clock and weather state, at once.</summary>
    internal static void SendDone(TimeSkip skip, bool woken, string wakeReason)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || !nm.IsServer) return;
        using (var w = new FastBufferWriter(512, Allocator.Temp))
        {
            w.WriteValueSafe(skip.FromMinutes);
            w.WriteValueSafe(skip.ToMinutes);
            w.WriteValueSafe((int)skip.Kind);
            w.WriteValueSafe(woken);
            w.WriteValueSafe(wakeReason ?? "");
            foreach (ulong id in nm.ConnectedClientsIds)
                if (id != NetworkManager.ServerClientId) nm.CustomMessagingManager.SendNamedMessage(DoneMessage, id, w);
        }
        NetWorldTime.SendState(nm, null);
    }

    static void OnLapse(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out float from);
        reader.ReadValueSafe(out float to);
        reader.ReadValueSafe(out int kindValue);
        reader.ReadValueSafe(out float duration);
        reader.ReadValueSafe(out float requestedHours);
        invite = default;
        requestPending = false;
        HidePrompt();
        if (Director != null) Director.StartRemote(from, to, (TimeSkipKind)kindValue, duration, requestedHours, PendingTent, PendingBerth);
        PendingTent = null;
        PendingBerth = -1;
    }

    static void OnDone(ulong sender, FastBufferReader reader)
    {
        NetworkManager nm = NetWorldTime.Manager;
        if (nm == null || nm.IsServer) return;
        reader.ReadValueSafe(out float from);
        reader.ReadValueSafe(out float reached);
        reader.ReadValueSafe(out int kindValue);
        reader.ReadValueSafe(out bool woken);
        reader.ReadValueSafe(out string reason);
        if (Director != null) Director.FinishRemote(from, reached, (TimeSkipKind)kindValue, woken, reason);
    }

    // ---------- Prompt ----------

    static void ShowPrompt()
    {
        if (prompt == null)
        {
            var go = new GameObject("NetTimeSkipPrompt");
            Object.DontDestroyOnLoad(go);
            prompt = go.AddComponent<NetTimeSkipPrompt>();
        }
        prompt.Show();
    }

    static void HidePrompt()
    {
        if (prompt != null) prompt.Hide();
    }

    /// <summary>Text of the prompt now (null: nothing to show).</summary>
    internal static string PromptText()
    {
        if (invite.Active)
        {
            int left = Mathf.Max(0, Mathf.CeilToInt(invite.Deadline - Time.unscaledTime));
            string what = invite.Kind == TimeSkipKind.Sleep ? "veut dormir" : "veut passer le temps";
            string head = invite.From + " " + what + " (" + TimeSkipPanel.FormatDuration(invite.Hours) + ").";
            if (invite.Answered) return head + "\nEn attente des autres joueurs… " + left + " s";
            return head + "\n" + GameInput.Bracket(GameAction.TimeSkip) + " Rejoindre    [Retour arrière] Refuser    (" + left + " s, sans refus = rejoindre)";
        }
        if (requestPending)
        {
            int left = Mathf.Max(0, Mathf.CeilToInt(requestDeadline - 10f - Time.unscaledTime));
            return "Demande envoyée aux autres joueurs : on attend leur réponse… " + left + " s";
        }
        return null;
    }
}

/// <summary>The vote line at the top of the screen (own canvas, built by code). Never freezes the world.</summary>
public class NetTimeSkipPrompt : MonoBehaviour
{
    GameObject root;
    TMPro.TextMeshProUGUI label;

    public void Show()
    {
        if (root == null) Build();
        root.SetActive(true);
        Refresh();
    }

    public void Hide()
    {
        if (root != null) root.SetActive(false);
    }

    void Update()
    {
        if (root != null && root.activeSelf) Refresh();
    }

    void Refresh()
    {
        string text = NetTimeSkip.PromptText();
        if (text == null) { Hide(); return; }
        label.text = text;
    }

    void Build()
    {
        var canvasGo = new GameObject("NetTimeSkipCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 145; // above the HUD, under the time skip chooser (150)
        var scaler = canvasGo.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        canvasGo.AddComponent<DedicatedCanvas>();
        root = canvasGo;

        var panel = new GameObject("Panel");
        panel.transform.SetParent(canvasGo.transform, false);
        var rt = panel.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -90f);
        rt.sizeDelta = new Vector2(900f, 90f);
        var bg = panel.AddComponent<UnityEngine.UI.Image>();
        bg.color = new Color(0.08f, 0.07f, 0.06f, 0.82f);
        bg.raycastTarget = false;

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(panel.transform, false);
        var trt = textGo.AddComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(16f, 8f);
        trt.offsetMax = new Vector2(-16f, -8f);
        label = textGo.AddComponent<TMPro.TextMeshProUGUI>();
        label.fontSize = 24;
        label.alignment = TMPro.TextAlignmentOptions.Center;
        label.color = new Color(1f, 0.95f, 0.85f);
        label.raycastTarget = false;
    }
}

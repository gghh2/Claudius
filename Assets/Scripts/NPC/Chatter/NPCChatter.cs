using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lot 3b: two NPCs who swap news (<see cref="NPCFactExchange.Exchanged"/>) near the player say it
/// out loud in speech bubbles, 3 or 4 lines in turn (speaker, listener, speaker, listener) while they
/// stay together. Only when the player is within <see cref="HearingDistance"/> of one of them and both
/// are on screen. Lines from <see cref="NPCChatterAI"/> (ONE call for the whole exchange) when the
/// setting allows it, a call is free and there is something true to say (news, or a fact of the day
/// from <see cref="NPCChatterTopics"/>); otherwise (and on any AI failure) from <see cref="NPCChatterTemplates"/>.
///
/// Livelier chatter (2026-12-15): every <see cref="AmbientInterval"/> the director also starts a talk
/// near the player when none is playing: by day it pairs two free NPCs standing close
/// (<see cref="NPCRoutine.TryPromptedChat"/>), at the evening vigil it makes two neighbours at the fire
/// swap news (<see cref="NPCFactExchange.Exchange"/>), which then speak the same way.
/// </summary>
public class NPCChatter : MonoBehaviour
{
    public const float HearingDistance = 25f;
    /// <summary>Viewport margin: an NPC at the very edge of the screen does not count as visible.</summary>
    const float ScreenMargin = 0.05f;
    /// <summary>The next line starts when this share of the previous line's time has passed.</summary>
    const float ReplyDelayShare = 0.75f;
    /// <summary>Same pair again within this delay: they keep quiet (one chat can fire several exchanges).</summary>
    const float PairCooldownSeconds = 90f;
    /// <summary>Spoken exchanges playing at once (more turns a vigil into a din).</summary>
    const int MaxConcurrent = 2;
    /// <summary>Real seconds between two attempts of the director to start a talk near the player.</summary>
    static readonly Vector2 AmbientInterval = new Vector2(14f, 24f);
    /// <summary>Chance, at each attempt by day, to pair two free NPCs.</summary>
    const float DayPromptChance = 0.6f;
    /// <summary>Partner search radius of a prompted day chat (m).</summary>
    const float PromptedChatRadius = 12f;
    /// <summary>Length of a prompted day chat (real seconds): room for four lines.</summary>
    static readonly Vector2 PromptedChatSeconds = new Vector2(22f, 32f);

    static NPCChatter instance;
    readonly Dictionary<string, float> lastSpokenByPair = new Dictionary<string, float>();
    readonly List<NPCRoutine> candidates = new List<NPCRoutine>();
    Transform player;
    int playing;
    float nextAmbientTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("NPCChatter");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<NPCChatter>();
    }

    void OnEnable() => NPCFactExchange.Exchanged += OnExchanged;
    void OnDisable() => NPCFactExchange.Exchanged -= OnExchanged;

    void OnExchanged(NPCRoutine a, NPCRoutine b, IReadOnlyList<NPCFact> told, IReadOnlyList<NPCFact> heard)
    {
        if (a == null || b == null || playing >= MaxConcurrent || !CanBeHeard(a.transform, b.transform)) return;
        string pair = PairKey(a.NpcName, b.NpcName);
        if (OnCooldown(pair)) return;
        lastSpokenByPair[pair] = Time.unscaledTime;

        // The one with news speaks first.
        bool aSpeaks = told.Count > 0 || heard.Count == 0;
        NPCRoutine speaker = aSpeaks ? a : b, listener = aSpeaks ? b : a;
        IReadOnlyList<NPCFact> speakerTold = aSpeaks ? told : heard, listenerTold = aSpeaks ? heard : told;
        StartCoroutine(Speak(speaker, listener, speakerTold, listenerTold));
    }

    bool OnCooldown(string pair) =>
        lastSpokenByPair.TryGetValue(pair, out float last) && Time.unscaledTime - last < PairCooldownSeconds;

    // ───────────────────────── Director ─────────────────────────

    void Update()
    {
        if (Time.unscaledTime < nextAmbientTime) return;
        nextAmbientTime = Time.unscaledTime + Random.Range(AmbientInterval.x, AmbientInterval.y);
        if (playing > 0 || !FindPlayer()) return;
        // Network host: the clients' players hear the NPCs near them too, whatever covers this screen (mp_visuel).
        if (SpeechBubbles.HiddenByUI() && !NetVisualFx.HasRemoteListeners) return;

        GatherAudible();
        if (candidates.Count == 0) return;
        if (TryVigilTalk()) return;
        if (Random.value < DayPromptChance) TryDayTalk();
    }

    /// <summary>Ready NPCs near the player and on screen, shuffled.</summary>
    void GatherAudible()
    {
        candidates.Clear();
        Camera cam = Camera.main;
        if (cam == null) return;
        float hear = HearingDistance * HearingDistance;
        bool localHides = SpeechBubbles.HiddenByUI();
        foreach (NPCRoutine r in NPCRoutine.Active)
        {
            if (r == null || !r.IsReady || !r.isActiveAndEnabled) continue;
            bool local = !localHides && (r.transform.position - player.position).sqrMagnitude <= hear && OnScreen(cam, r.transform);
            if (!local && !NetVisualFx.RemoteListenerNear(r.transform.position, HearingDistance)) continue;
            candidates.Add(r);
        }
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }
    }

    /// <summary>Two neighbours at the fire swap news (the spoken exchange follows through <see cref="OnExchanged"/>).</summary>
    bool TryVigilTalk()
    {
        foreach (NPCRoutine r in candidates)
        {
            NPCRoutine mate = r.VigilNeighbour();
            if (mate == null || OnCooldown(PairKey(r.NpcName, mate.NpcName))) continue;
            NPCFactExchange.Exchange(r, mate);
            return true;
        }
        return false;
    }

    /// <summary>Two free NPCs standing close start a chat (ChatStarted, then the same path).</summary>
    void TryDayTalk()
    {
        foreach (NPCRoutine r in candidates)
            if (r.TryPromptedChat(PromptedChatRadius, Random.Range(PromptedChatSeconds.x, PromptedChatSeconds.y))) return;
    }

    // ───────────────────────── Speaking ─────────────────────────

    IEnumerator Speak(NPCRoutine speaker, NPCRoutine listener, IReadOnlyList<NPCFact> speakerTold, IReadOnlyList<NPCFact> listenerTold)
    {
        playing++;
        try
        {
            NPCChatterTemplates.Exchange? lines = null;
            NPC speakerNpc = speaker.GetComponent<NPC>(), listenerNpc = listener.GetComponent<NPC>();
            // 3 or 4 lines when they stay together (a day chat, the vigil); 2 for a passing word.
            int wanted = speaker.TalksWith(listener) ? Random.Range(3, 5) : 2;
            speaker.KeepChatting(10f + 5f * wanted);
            // AI only for something true to say: with nothing, a small model invents rumours
            // (« des étrangers arrivent ») that the world does not hold. Small talk stays on the templates.
            bool hasNews = speakerTold.Count > 0 || listenerTold.Count > 0;
            NPCChatterTopics.Topic topic = hasNews ? default : NPCChatterTopics.Pick(speaker, listener);
            string facts = hasNews ? null : NPCChatterTopics.Facts(speaker, listener);
            if ((hasNews || topic.Any) && speakerNpc != null && listenerNpc != null && NPCChatterSettings.UseAI && NPCChatterAI.CanCall)
                yield return NPCChatterAI.Request(speakerNpc, listenerNpc, speakerTold, listenerTold, facts, wanted, r => lines = r);
            if (!lines.HasValue)
                lines = NPCChatterTemplates.Build(speakerTold, listenerTold, NPCChatterAI.DayHighlight(listener.NpcName),
                                                  topic, speaker.NpcName).Trim(wanted);
            if (speaker == null || listener == null) yield break;

            NPCChatterTemplates.Exchange l = lines.Value;
            if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            {
                var log = new System.Text.StringBuilder($"[Chatter] {speaker.NpcName} / {listener.NpcName} :");
                for (int i = 0; i < l.Count; i++) log.Append(" « ").Append(l.Line(i)).Append(" »");
                Debug.Log(log.ToString());
            }
            for (int i = 0; i < l.Count; i++)
            {
                NPCRoutine who = i % 2 == 0 ? speaker : listener;
                if (who == null) yield break;
                // Past the first two lines, they must still be together and the world on show.
                if (i >= 2 && (speaker == null || listener == null || !speaker.TalksWith(listener)
                               || SpeechBubbles.HiddenByUI() && !NetVisualFx.RemoteListenerNear(who.transform.position, HearingDistance))) yield break;
                string line = l.Line(i);
                float seconds = SpeechBubbles.DurationFor(line);
                SpeechBubbles.Show(who.transform, line, seconds);
                if (i < l.Count - 1) yield return new WaitForSecondsRealtime(seconds * ReplyDelayShare);
            }
        }
        finally { playing--; }
    }

    /// <summary>The player is close to one of them, both are on screen, nothing covers the world.</summary>
    bool CanBeHeard(Transform a, Transform b)
    {
        if (!FindPlayer()) return false;
        // Network host: a client's player near one of them hears it on his own screen (mp_visuel).
        if (NetVisualFx.RemoteListenerNear(a.position, HearingDistance) || NetVisualFx.RemoteListenerNear(b.position, HearingDistance)) return true;
        if (SpeechBubbles.HiddenByUI()) return false;
        float hear = HearingDistance * HearingDistance;
        if ((a.position - player.position).sqrMagnitude > hear && (b.position - player.position).sqrMagnitude > hear) return false;
        Camera cam = Camera.main;
        return cam != null && OnScreen(cam, a) && OnScreen(cam, b);
    }

    /// <summary>The local listener (the camera's player: bubbles are drawn for this screen only).</summary>
    bool FindPlayer()
    {
        if (player != null) return true;
        GameObject p = PlayerRegistry.LocalObject;
        if (p == null) return false;
        player = p.transform;
        return true;
    }

    static bool OnScreen(Camera cam, Transform t)
    {
        Vector3 v = cam.WorldToViewportPoint(t.position + Vector3.up * 1.5f);
        return v.z > 0f && v.x > ScreenMargin && v.x < 1f - ScreenMargin && v.y > ScreenMargin && v.y < 1f - ScreenMargin;
    }

    static string PairKey(string x, string y) => string.CompareOrdinal(x, y) < 0 ? x + "|" + y : y + "|" + x;
}

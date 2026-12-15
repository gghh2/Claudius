using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lot 3b: two NPCs who swap news (<see cref="NPCFactExchange.Exchanged"/>) near the player say it
/// out loud in speech bubbles: a line over the speaker, then the reply over the listener.
/// Only when the player is within <see cref="HearingDistance"/> of one of them and both are on
/// screen. Lines from <see cref="NPCChatterAI"/> when the setting allows it and a call is free,
/// otherwise (and on any AI failure) from <see cref="NPCChatterTemplates"/>.
/// </summary>
public class NPCChatter : MonoBehaviour
{
    public const float HearingDistance = 25f;
    /// <summary>Viewport margin: an NPC at the very edge of the screen does not count as visible.</summary>
    const float ScreenMargin = 0.05f;
    /// <summary>The reply starts when this share of the first line's time has passed.</summary>
    const float ReplyDelayShare = 0.7f;
    /// <summary>Same pair again within this delay: they keep quiet (one chat can fire several exchanges).</summary>
    const float PairCooldownSeconds = 60f;

    static NPCChatter instance;
    readonly Dictionary<string, float> lastSpokenByPair = new Dictionary<string, float>();
    Transform player;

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
        if (a == null || b == null || !CanBeHeard(a.transform, b.transform)) return;
        string pair = PairKey(a.NpcName, b.NpcName);
        if (lastSpokenByPair.TryGetValue(pair, out float last) && Time.unscaledTime - last < PairCooldownSeconds) return;
        lastSpokenByPair[pair] = Time.unscaledTime;

        // The one with news speaks first.
        bool aSpeaks = told.Count > 0 || heard.Count == 0;
        NPCRoutine speaker = aSpeaks ? a : b, listener = aSpeaks ? b : a;
        IReadOnlyList<NPCFact> speakerTold = aSpeaks ? told : heard, listenerTold = aSpeaks ? heard : told;
        StartCoroutine(Speak(speaker, listener, speakerTold, listenerTold));
    }

    IEnumerator Speak(NPCRoutine speaker, NPCRoutine listener, IReadOnlyList<NPCFact> speakerTold, IReadOnlyList<NPCFact> listenerTold)
    {
        NPCChatterTemplates.Exchange? lines = null;
        NPC speakerNpc = speaker.GetComponent<NPC>(), listenerNpc = listener.GetComponent<NPC>();
        // AI only for real news: with nothing to tell, a small model invents rumours (« des étrangers
        // arrivent ») that the world does not hold. Small talk stays on the templates.
        bool hasNews = speakerTold.Count > 0 || listenerTold.Count > 0;
        if (hasNews && speakerNpc != null && listenerNpc != null && NPCChatterSettings.UseAI && NPCChatterAI.CanCall)
            yield return NPCChatterAI.Request(speakerNpc, listenerNpc, speakerTold, listenerTold, r => lines = r);
        if (!lines.HasValue)
            lines = NPCChatterTemplates.Build(speakerTold, listenerTold, NPCChatterAI.DayHighlight(listener.NpcName));
        if (speaker == null || listener == null) yield break;

        NPCChatterTemplates.Exchange l = lines.Value;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[Chatter] {speaker.NpcName} : « {l.first} » / {listener.NpcName} : « {l.reply} »");
        float first = SpeechBubbles.DurationFor(l.first);
        SpeechBubbles.Show(speaker.transform, l.first, first);
        yield return new WaitForSecondsRealtime(first * ReplyDelayShare);
        if (listener != null) SpeechBubbles.Show(listener.transform, l.reply, SpeechBubbles.DurationFor(l.reply));
    }

    /// <summary>The player is close to one of them, both are on screen, nothing covers the world.</summary>
    bool CanBeHeard(Transform a, Transform b)
    {
        if (SpeechBubbles.HiddenByUI()) return false;
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null) return false;
            player = p.transform;
        }
        float hear = HearingDistance * HearingDistance;
        if ((a.position - player.position).sqrMagnitude > hear && (b.position - player.position).sqrMagnitude > hear) return false;
        Camera cam = Camera.main;
        return cam != null && OnScreen(cam, a) && OnScreen(cam, b);
    }

    static bool OnScreen(Camera cam, Transform t)
    {
        Vector3 v = cam.WorldToViewportPoint(t.position + Vector3.up * 1.5f);
        return v.z > 0f && v.x > ScreenMargin && v.x < 1f - ScreenMargin && v.y > ScreenMargin && v.y < 1f - ScreenMargin;
    }

    static string PairKey(string x, string y) => string.CompareOrdinal(x, y) < 0 ? x + "|" + y : y + "|" + x;
}

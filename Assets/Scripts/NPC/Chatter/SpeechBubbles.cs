using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pool and visibility rules of the NPC speech bubbles (lot 3b). One bubble per speaker at a time
/// (a new line replaces the old one). Bubbles are hidden, not cut, while a dialogue or a gameplay
/// panel is open, while the NPC debug overlay (Tab) is on, during a time-lapse, and beyond
/// <see cref="HideDistance"/> from the player.
/// </summary>
public class SpeechBubbles : MonoBehaviour
{
    public const float HideDistance = 30f;
    const int MaxBubbles = 8;

    static SpeechBubbles instance;
    readonly List<SpeechBubble> pool = new List<SpeechBubble>(MaxBubbles);
    readonly Dictionary<Transform, SpeechAnchor> anchors = new Dictionary<Transform, SpeechAnchor>();
    Transform player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    static SpeechBubbles Instance
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("SpeechBubbles");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<SpeechBubbles>();
            }
            return instance;
        }
    }

    /// <summary>Shows <paramref name="line"/> above <paramref name="speaker"/> for <paramref name="seconds"/> (real time).</summary>
    public static void Show(Transform speaker, string line, float seconds)
    {
        if (speaker == null || string.IsNullOrWhiteSpace(line)) return;
        Instance.ShowInternal(speaker, line.Trim(), seconds);
    }

    /// <summary>Display time for a line: about 4 to 6 s depending on its length.</summary>
    public static float DurationFor(string line) =>
        Mathf.Clamp(3f + (line != null ? line.Length : 0) * 0.04f, 4f, 6f);

    /// <summary>The bubbles would be hidden right now (the chatter director skips its exchanges then).</summary>
    public static bool HiddenByUI()
    {
        if (UnifiedUIManager.HudShouldHide(false)) return true;
        if (DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen()) return true;
        if (NPCDebugOverlay.IsVisible) return true;
        return GameClock.Instance != null && GameClock.Instance.IsSkipping;
    }

    void ShowInternal(Transform speaker, string line, float seconds)
    {
        SpeechBubble bubble = null;
        foreach (SpeechBubble b in pool)
            if (b.Busy && b.Speaker == speaker) { bubble = b; break; }
        if (bubble == null)
            foreach (SpeechBubble b in pool)
                if (!b.Busy) { bubble = b; break; }
        if (bubble == null)
        {
            if (pool.Count >= MaxBubbles) return; // a crowd: the line is simply not shown
            bubble = SpeechBubble.Create(transform);
            pool.Add(bubble);
        }
        if (!anchors.TryGetValue(speaker, out SpeechAnchor anchor))
        {
            anchor = new SpeechAnchor(speaker);
            anchors[speaker] = anchor;
        }
        bubble.Show(anchor, line, seconds);
    }

    readonly List<SpeechBubble> showing = new List<SpeechBubble>(MaxBubbles);
    readonly List<Rect> placed = new List<Rect>(MaxBubbles);
    const float GapPixels = 4f;

    /// <summary>Nearest bubble keeps its place; each farther one is lifted above those it overlaps on screen.</summary>
    void Unoverlap(Camera cam)
    {
        showing.Clear();
        foreach (SpeechBubble b in pool) if (b.IsShowing) showing.Add(b);
        showing.Sort((x, y) => x.CameraDistance(cam).CompareTo(y.CameraDistance(cam)));
        placed.Clear();
        foreach (SpeechBubble b in showing)
        {
            if (!b.ScreenRect(cam, out Rect rect, out float worldPerPixel)) { b.SetTargetLift(0f); continue; }
            float baseY = rect.yMin;
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                foreach (Rect other in placed)
                {
                    if (!rect.Overlaps(other)) continue;
                    rect.y += other.yMax + GapPixels - rect.yMin;
                    moved = true;
                }
                if (!moved) break;
            }
            b.SetTargetLift((rect.yMin - baseY) * worldPerPixel);
            placed.Add(rect);
        }
    }

    void LateUpdate()
    {
        Camera cam = Camera.main;
        bool uiHides = HiddenByUI();
        if (player == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            player = p != null ? p.transform : null;
        }
        foreach (SpeechBubble b in pool)
        {
            if (!b.Busy) continue;
            bool far = player != null && b.Speaker != null
                       && (b.Speaker.position - player.position).sqrMagnitude > HideDistance * HideDistance;
            b.Tick(cam, uiHides || far);
        }
        if (cam != null) Unoverlap(cam);
        // Forget anchors of destroyed NPCs.
        if (anchors.Count > 0 && Time.frameCount % 300 == 0)
        {
            var dead = new List<Transform>();
            foreach (Transform t in anchors.Keys) if (t == null) dead.Add(t);
            foreach (Transform t in dead) anchors.Remove(t);
        }
    }
}

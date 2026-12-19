using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pool and visibility rules of the NPC speech bubbles (lot 3b). One bubble per speaker at a time
/// (a new line replaces the old one). Bubbles are hidden, not cut, while a dialogue or a gameplay
/// panel is open, while the NPC debug overlay (Tab) is on, during a time-lapse, and beyond
/// <see cref="HideDistance"/> from the player.
/// The bubbles live in one screen-space overlay canvas of their own (BUG-20261217-213341: a world-space
/// bubble was painted over by the fog and clouds composite against the sky), under the HUD and the panels.
/// The NPC name labels (<see cref="NPCNameDisplay"/>) are drawn in the same canvas, under the bubbles, for the
/// same reason (BUG-20261217-222403); a bubble sits above its speaker's name (<see cref="SpeechBubble"/>).
/// Who speaks (BUG-20261217-222500): a line never carries its speaker's name (« Nina : … » or « Nina Volkov dit … »
/// written by the AI is cut, <see cref="StripSpeakerName"/>); while two bubbles or more are on screen, each starts
/// with the first name, small, in parentheses and a muted colour: « (Nina) Je garderai l'œil ouvert. ».
/// </summary>
public class SpeechBubbles : MonoBehaviour
{
    public const float HideDistance = 30f;
    const int MaxBubbles = 8;

    static SpeechBubbles instance;
    readonly List<SpeechBubble> pool = new List<SpeechBubble>(MaxBubbles);
    readonly Dictionary<Transform, SpeechAnchor> anchors = new Dictionary<Transform, SpeechAnchor>();
    Transform player;
    Canvas canvas;
    RectTransform canvasRT;
    /// <summary>Under the HUD (90) and the panels (10 and up): the bubbles belong to the world.</summary>
    const int SortingOrder = 2;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; Shown = null; }

    /// <summary>A line was asked above a speaker (raw text, before the name is cut): relayed in a network session (NetVisualFx, lot mp_visuel).</summary>
    public static event System.Action<Transform, string, float> Shown;

    static SpeechBubbles Instance
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("SpeechBubbles");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<SpeechBubbles>();
                instance.BuildCanvas();
            }
            return instance;
        }
    }

    void BuildCanvas()
    {
        var cgo = new GameObject("SpeechBubblesCanvas", typeof(RectTransform));
        cgo.transform.SetParent(transform, false);
        canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        // Same reading size on every screen: 1080 px high reference, height only (ultra-wide screens too).
        var scaler = cgo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        cgo.AddComponent<DedicatedCanvas>();
        canvasRT = (RectTransform)cgo.transform;
    }

    /// <summary>
    /// The shared screen overlay (created on first use): <paramref name="root"/> to parent to,
    /// <paramref name="scale"/> screen pixels per canvas unit, <paramref name="size"/> the canvas size in units.
    /// </summary>
    public static void GetOverlay(out RectTransform root, out float scale, out Vector2 size)
    {
        SpeechBubbles s = Instance;
        root = s.canvasRT;
        scale = s.canvas != null ? s.canvas.scaleFactor : 1f;
        size = s.canvasRT != null ? s.canvasRT.rect.size : new Vector2(Screen.width, Screen.height);
    }

    /// <summary>Shows <paramref name="line"/> above <paramref name="speaker"/> for <paramref name="seconds"/> (real time).</summary>
    public static void Show(Transform speaker, string line, float seconds)
    {
        if (speaker == null || string.IsNullOrWhiteSpace(line)) return;
        Shown?.Invoke(speaker, line, seconds);
        NPC npc = speaker.GetComponent<NPC>();
        string name = npc != null ? npc.npcName : null;
        line = StripSpeakerName(line.Trim(), name);
        if (string.IsNullOrWhiteSpace(line)) return;
        Instance.ShowInternal(speaker, line, seconds, FirstName(name));
    }

    /// <summary>First name shown in the « (Nina) » tag: the first word of the formatted name, or null.</summary>
    static string FirstName(string npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName)) return null;
        string formatted = TextFormatter.FormatName(npcName).Trim();
        int space = formatted.IndexOf(' ');
        return space > 0 ? formatted.Substring(0, space) : formatted;
    }

    /// <summary>
    /// Cuts the speaker's own name at the start of a line: « Nina : … », « Nina Volkov — … », « (Nina) … »,
    /// « Nina Volkov dit : … », « Nina dit … » (full or first name, any case, raw or formatted).
    /// </summary>
    public static string StripSpeakerName(string line, string npcName)
    {
        if (string.IsNullOrEmpty(line) || string.IsNullOrWhiteSpace(npcName)) return line;
        string formatted = TextFormatter.FormatName(npcName).Trim();
        var names = new List<string> { npcName.Trim(), formatted };
        string first = FirstName(npcName);
        if (!string.IsNullOrEmpty(first)) names.Add(first);
        var alternatives = new List<string>();
        foreach (string n in names)
        {
            if (string.IsNullOrWhiteSpace(n)) continue;
            // « Nina_Volkov » or « Nina Volkov »: underscores and spaces alike.
            alternatives.Add(Regex.Escape(n).Replace("_", "[ _]").Replace("\\ ", "[ _]"));
        }
        if (alternatives.Count == 0) return line;
        // Longest first, so the full name is cut whole.
        alternatives.Sort((a, b) => b.Length.CompareTo(a.Length));
        string pattern = @"^\s*[\(\[«""]?\s*(?:" + string.Join("|", alternatives) + @")\s*[\)\]»""]?\s*(?:dit\s*)?(?:[:：—–\-]\s*|dit\s+)?";
        Match m = Regex.Match(line, pattern, RegexOptions.IgnoreCase);
        if (!m.Success || m.Length == 0) return line;
        // Only a real prefix: followed by a separator, « dit », or a closing bracket; not « Nina, tu viens ? ».
        string head = m.Value.TrimEnd();
        bool separated = head.EndsWith(":") || head.EndsWith("：") || head.EndsWith("—") || head.EndsWith("–") || head.EndsWith("-")
                         || head.EndsWith(")") || head.EndsWith("]") || head.EndsWith("»")
                         || head.EndsWith("dit", System.StringComparison.OrdinalIgnoreCase);
        if (!separated) return line;
        string rest = line.Substring(m.Length).TrimStart();
        if (rest.Length == 0) return line;
        return char.ToUpper(rest[0]) + rest.Substring(1);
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

    void ShowInternal(Transform speaker, string line, float seconds, string speakerTag)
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
            bubble = SpeechBubble.Create(canvasRT);
            pool.Add(bubble);
        }
        if (!anchors.TryGetValue(speaker, out SpeechAnchor anchor))
        {
            anchor = new SpeechAnchor(speaker);
            anchors[speaker] = anchor;
        }
        bubble.Show(anchor, line, seconds, speakerTag);
    }

    readonly List<SpeechBubble> showing = new List<SpeechBubble>(MaxBubbles);
    readonly List<Rect> placed = new List<Rect>(MaxBubbles);
    const float GapPixels = 4f;

    /// <summary>Nearest bubble keeps its place; each farther one is lifted above those it overlaps on screen.</summary>
    void Unoverlap()
    {
        showing.Clear();
        foreach (SpeechBubble b in pool) if (b.IsShowing) showing.Add(b);
        // Two bubbles or more on screen: each says who speaks (« (Nina) … »); one alone, no tag.
        bool tags = showing.Count >= 2;
        foreach (SpeechBubble b in showing) b.SetSpeakerTagShown(tags);
        showing.Sort((x, y) => x.CameraDistance.CompareTo(y.CameraDistance));
        placed.Clear();
        foreach (SpeechBubble b in showing)
        {
            Rect rect = b.RestRect;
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
            b.SetTargetLift(rect.yMin - baseY);
            placed.Add(rect);
        }
    }

    void LateUpdate()
    {
        Camera cam = Camera.main;
        bool uiHides = HiddenByUI();
        if (player == null)
        {
            GameObject p = PlayerRegistry.LocalObject;
            player = p != null ? p.transform : null;
        }
        float scale = canvas != null ? canvas.scaleFactor : 1f;
        Vector2 size = canvasRT != null ? canvasRT.rect.size : new Vector2(Screen.width, Screen.height);
        foreach (SpeechBubble b in pool)
        {
            if (!b.Busy) continue;
            bool far = player != null && b.Speaker != null
                       && (b.Speaker.position - player.position).sqrMagnitude > HideDistance * HideDistance;
            b.Tick(cam, uiHides || far, scale, size);
        }
        if (cam != null) Unoverlap();
        // Forget anchors of destroyed NPCs.
        if (anchors.Count > 0 && Time.frameCount % 300 == 0)
        {
            var dead = new List<Transform>();
            foreach (Transform t in anchors.Keys) if (t == null) dead.Add(t);
            foreach (Transform t in dead) anchors.Remove(t);
        }
    }
}

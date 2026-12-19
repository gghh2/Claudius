using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Plays a looping work clip over the NPC's Animator controller, with a short fade in and out,
/// through a small PlayableGraph (no state added to the NPC controller), and puts the chore's
/// tool in the hand meanwhile (<see cref="NPCChoreTools"/>, built once per kind and kept) — except the tools laid in
/// the world (<see cref="WorldTools.ForChore"/>: axe, broom, hammer...), taken and held by NPCRoutine.Tools.cs itself.
/// Also plays the one-shot gesture of taking or putting down such a tool (from its start, not looped in step).
/// Added on the model (Animator GameObject) by NPCRoutine.Chores.cs; the graph is destroyed
/// with the component.
/// </summary>
[DisallowMultipleComponent]
public class NPCChorePose : MonoBehaviour
{
    const float FadeSeconds = 0.4f;
    const float ToolShownWeight = 0.3f;   // the tool appears / goes away around this blend weight

    Animator body;
    PlayableGraph graph;
    AnimationPlayableOutput output;
    AnimationClip playing;
    AnimationClip wanted;
    ChoreKind wantedKind, playingKind;
    bool wantedFromStart;
    float weight;
    readonly Dictionary<ChoreKind, GameObject> tools = new Dictionary<ChoreKind, GameObject>();
    GameObject shownTool;
    ChoreKind shownKind;

    /// <summary>Kind of the tool in hand now (None: no tool). The back gear leaves it there (NPCBackGear).</summary>
    public ChoreKind ShownKind => shownTool != null ? shownKind : ChoreKind.None;

    /// <summary>Work loop playing now (its kind's own clip, not a gesture), None otherwise: replicated to the network clients (lot mp_pnj).</summary>
    public ChoreKind LoopKind => playing != null && wanted == playing && playing == NPCChoreLibrary.ClipFor(playingKind) ? playingKind : ChoreKind.None;

    /// <summary>What was asked last (<see cref="Set"/>): any clip, gestures and artisan work included (lot mp_visuel, NetNpcGestures).</summary>
    public AnimationClip WantedClip => wanted;
    public ChoreKind WantedKind => wantedKind;
    public bool WantedFromStart => wantedFromStart;

    /// <summary>
    /// Clip and tool of <paramref name="kind"/> (clip null = back to the controller, no tool). <paramref name="fromStart"/>:
    /// a gesture played from its first frame (a work loop starts anywhere, so that neighbours are not in step).
    /// </summary>
    public void Set(AnimationClip clip, ChoreKind kind, bool fromStart = false)
    {
        wanted = clip;
        wantedKind = clip != null ? kind : ChoreKind.None;
        wantedFromStart = fromStart;
    }

    void Awake() { body = GetComponent<Animator>(); }

    void Update()
    {
        if (body == null) return;
        // Another clip asked while one plays: fade out first, then switch.
        bool on = wanted != null && (playing == null || (playing == wanted && playingKind == wantedKind));
        if (on && !graph.IsValid()) Build(wanted, wantedKind);
        if (graph.IsValid())
        {
            weight = Mathf.MoveTowards(weight, on ? 1f : 0f, Time.deltaTime / FadeSeconds);
            output.SetWeight(weight);
        }
        // A tool laid in the world is never built here: the NPC took it (NPCRoutine.Tools.cs, outils_pnj).
        bool ownTool = WorldTools.ForChore(playingKind) == ToolKind.None;
        ShowTool(graph.IsValid() && weight >= ToolShownWeight && ownTool ? playingKind : ChoreKind.None);
        if (graph.IsValid() && weight <= 0f && !on) Release();
    }

    void Build(AnimationClip clip, ChoreKind kind)
    {
        graph = PlayableGraph.Create(name + "_Chore");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        output = AnimationPlayableOutput.Create(graph, "Chore", body);
        AnimationClipPlayable play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(true);
        play.SetTime(wantedFromStart ? 0f : Random.value * clip.length); // neighbours not in step
        output.SetSourcePlayable(play);
        output.SetWeight(0f);
        weight = 0f;
        playing = clip;
        playingKind = kind;
        graph.Play();
    }

    void ShowTool(ChoreKind kind)
    {
        GameObject tool = null;
        if (kind != ChoreKind.None && !tools.TryGetValue(kind, out tool))
        {
            tool = NPCChoreTools.Build(kind);
            if (tool != null && !NPCChoreTools.Attach(tool, body, NPCChoreTools.HandFor(kind)))
            {
                Destroy(tool);
                tool = null;
            }
            tools[kind] = tool;
        }
        if (tool == shownTool) return;
        if (shownTool != null) shownTool.SetActive(false);
        shownTool = tool;
        shownKind = kind;
        if (shownTool != null) shownTool.SetActive(true);
    }

    void Release()
    {
        if (graph.IsValid()) graph.Destroy();
        playing = null;
        playingKind = ChoreKind.None;
        weight = 0f;
    }

    void OnDisable()
    {
        Release();
        ShowTool(ChoreKind.None);
    }
}

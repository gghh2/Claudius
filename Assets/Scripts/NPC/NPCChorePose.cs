using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Plays a looping work clip over the NPC's Animator controller, with a short fade in and out,
/// through a small PlayableGraph (no state added to the NPC controller), and puts the chore's
/// tool in the hand meanwhile (<see cref="NPCChoreTools"/>, built once per kind and kept).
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
    float weight;
    readonly Dictionary<ChoreKind, GameObject> tools = new Dictionary<ChoreKind, GameObject>();
    GameObject shownTool;
    ChoreKind shownKind;

    /// <summary>Kind of the tool in hand now (None: no tool). The back gear leaves it there (NPCBackGear).</summary>
    public ChoreKind ShownKind => shownTool != null ? shownKind : ChoreKind.None;

    /// <summary>Clip and tool of <paramref name="kind"/> (clip null = back to the controller, no tool).</summary>
    public void Set(AnimationClip clip, ChoreKind kind)
    {
        wanted = clip;
        wantedKind = clip != null ? kind : ChoreKind.None;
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
        ShowTool(graph.IsValid() && weight >= ToolShownWeight ? playingKind : ChoreKind.None);
        if (graph.IsValid() && weight <= 0f && !on) Release();
    }

    void Build(AnimationClip clip, ChoreKind kind)
    {
        graph = PlayableGraph.Create(name + "_Chore");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        output = AnimationPlayableOutput.Create(graph, "Chore", body);
        AnimationClipPlayable play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(true);
        play.SetTime(Random.value * clip.length); // neighbours not in step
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

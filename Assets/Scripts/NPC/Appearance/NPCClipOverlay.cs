using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Plays one looping clip over an NPC's Animator controller (no state added to the controller), with a fade in
/// and out and a cross-fade when the clip changes (two-input mixer). Used by the guard post's lookout
/// (NPCRoutine.Lookout.cs): climbing the ladder, holding on, scanning from the deck.
/// Lives on the model (Animator GameObject), added on first use by <see cref="On"/>; the graph is destroyed
/// when nothing plays, and with the component.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public class NPCClipOverlay : MonoBehaviour
{
    const float DefaultFade = 0.3f;

    Animator body;
    PlayableGraph graph;
    AnimationPlayableOutput output;
    AnimationMixerPlayable mixer;
    int active;                 // mixer input of the clip asked last
    AnimationClip activeClip;
    float outputWeight, outputTarget, mixWeight, fade = DefaultFade;

    /// <summary>The clip being played or faded in (null: none, or fading out).</summary>
    public AnimationClip Clip => outputTarget > 0f ? activeClip : null;

    /// <summary>The overlay of <paramref name="animator"/>'s body, added if missing (null without an animator).</summary>
    public static NPCClipOverlay On(Animator animator)
    {
        if (animator == null) return null;
        NPCClipOverlay o = animator.GetComponent<NPCClipOverlay>();
        return o != null ? o : animator.gameObject.AddComponent<NPCClipOverlay>();
    }

    void Awake() { body = GetComponent<Animator>(); }

    /// <summary>Plays <paramref name="clip"/> (looping) at <paramref name="speed"/>; null = <see cref="Stop"/>.</summary>
    public void Play(AnimationClip clip, float speed = 1f, float fadeSeconds = DefaultFade)
    {
        if (clip == null) { Stop(fadeSeconds); return; }
        if (body == null) body = GetComponent<Animator>();
        if (body == null) return;
        fade = Mathf.Max(0.01f, fadeSeconds);
        outputTarget = 1f;
        if (!graph.IsValid())
        {
            graph = PlayableGraph.Create(name + "_Overlay");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            output = AnimationPlayableOutput.Create(graph, "Overlay", body);
            mixer = AnimationMixerPlayable.Create(graph, 2);
            output.SetSourcePlayable(mixer);
            outputWeight = 0f;
            output.SetWeight(0f);
            active = 0;
            activeClip = null;
            graph.Play();
        }
        if (clip == activeClip)
        {
            Playable p = mixer.GetInput(active);
            if (p.IsValid()) p.SetSpeed(speed);
            return;
        }
        // Over nothing (fading in): straight into the active input. Over a clip: cross-fade to the other input.
        if (activeClip != null && outputWeight > 0f)
        {
            active = 1 - active;
            mixWeight = 1f - mixWeight;
        }
        else mixWeight = 1f;
        SetInput(active, clip, speed);
        activeClip = clip;
        ApplyMix();
    }

    /// <summary>Back to the controller, faded out.</summary>
    public void Stop(float fadeSeconds = DefaultFade)
    {
        fade = Mathf.Max(0.01f, fadeSeconds);
        outputTarget = 0f;
    }

    void SetInput(int slot, AnimationClip clip, float speed)
    {
        Playable old = mixer.GetInput(slot);
        if (old.IsValid())
        {
            graph.Disconnect(mixer, slot);
            old.Destroy();
        }
        AnimationClipPlayable play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(true);
        play.SetSpeed(speed);
        play.SetTime(Random.value * clip.length); // two lookouts not in step
        graph.Connect(play, 0, mixer, slot);
    }

    void ApplyMix()
    {
        mixer.SetInputWeight(active, mixWeight);
        mixer.SetInputWeight(1 - active, 1f - mixWeight);
    }

    void Update()
    {
        if (!graph.IsValid()) return;
        float step = Time.deltaTime / fade;
        outputWeight = Mathf.MoveTowards(outputWeight, outputTarget, step);
        mixWeight = Mathf.MoveTowards(mixWeight, 1f, step);
        output.SetWeight(outputWeight);
        ApplyMix();
        if (outputTarget <= 0f && outputWeight <= 0f) Release();
    }

    void Release()
    {
        if (graph.IsValid()) graph.Destroy();
        activeClip = null;
        outputWeight = 0f;
        mixWeight = 0f;
    }

    void OnDisable() { Release(); outputTarget = 0f; }
}

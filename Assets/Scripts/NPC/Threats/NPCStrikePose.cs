using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// A defender's spear (<see cref="NPCDefender"/>): the spear in the right hand while it fights, and the
/// thrust, a one-shot clip played over the NPC's Animator controller with a short fade in and out through
/// a small PlayableGraph (like <see cref="NPCChorePose"/>: no state added to the NPC controller).
/// Added on the model (Animator GameObject) by NPCDefender; the graph and the spear go with the component.
/// </summary>
[DisallowMultipleComponent]
public class NPCStrikePose : MonoBehaviour
{
    const float FadeIn = 0.08f;
    const float FadeOut = 0.2f;

    Animator body;
    PlayableGraph graph;
    AnimationPlayableOutput output;
    AnimationClipPlayable play;
    AnimationClip built;
    float elapsed, duration;
    bool playing;
    GameObject spear;

    /// <summary>Thrusts played so far (wraps): a network client plays one when it changes (lot mp_visuel, NetNpcGestures).</summary>
    public byte NetStrikes { get; private set; }

    void Awake() { body = GetComponent<Animator>(); }

    /// <summary>The spear in hand (built once and kept).</summary>
    public void HoldSpear(bool on)
    {
        if (on && spear == null && body != null)
        {
            spear = NPCChoreTools.BuildSpear();
            if (spear != null && !NPCChoreTools.Attach(spear, body, HumanBodyBones.RightHand))
            {
                Destroy(spear);
                spear = null;
            }
        }
        if (spear != null) spear.SetActive(on);
    }

    /// <summary>Plays <paramref name="clip"/> from its start for <paramref name="seconds"/> (cut, faded out).</summary>
    public void Strike(AnimationClip clip, float seconds)
    {
        if (clip == null || body == null || !body.isActiveAndEnabled) return;
        NetStrikes++;
        if (!graph.IsValid() || built != clip) Build(clip);
        play.SetTime(0);
        play.SetTime(0);   // twice: no blend from the previous time (Playables quirk)
        elapsed = 0f;
        duration = Mathf.Min(seconds, clip.length);
        playing = true;
        graph.Play();
    }

    void Build(AnimationClip clip)
    {
        Release();
        graph = PlayableGraph.Create(name + "_Strike");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        output = AnimationPlayableOutput.Create(graph, "Strike", body);
        play = AnimationClipPlayable.Create(graph, clip);
        play.SetApplyFootIK(true);
        output.SetSourcePlayable(play);
        output.SetWeight(0f);
        built = clip;
    }

    void Update()
    {
        if (!playing || !graph.IsValid()) return;
        elapsed += Time.deltaTime;
        float w = Mathf.Min(Mathf.Clamp01(elapsed / FadeIn), Mathf.Clamp01((duration - elapsed) / FadeOut));
        output.SetWeight(w);
        if (elapsed >= duration)
        {
            playing = false;
            output.SetWeight(0f);
            graph.Stop();
        }
    }

    void Release()
    {
        if (graph.IsValid()) graph.Destroy();
        built = null;
        playing = false;
    }

    void OnDisable()
    {
        Release();
        if (spear != null) spear.SetActive(false);
    }

    void OnDestroy()
    {
        if (spear != null) Destroy(spear);
    }
}

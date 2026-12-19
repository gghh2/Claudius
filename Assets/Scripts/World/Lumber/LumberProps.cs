using UnityEngine;

/// <summary>
/// Sounds and optional models of the woodcutting (SPEC_bucheronnage), one asset in Resources (<see cref="ResourcePath"/>)
/// so the build carries the references; filled by the editor menu « Tools/Claudius/World/Lumber - Props » from
/// <c>Assets/Sounds/Lumber/</c> (requests S57-S62 in reference/SOUND_REQUESTS.md). Anything missing: silent,
/// and the billets and stumps built in code (<see cref="LumberVisuals"/>).
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Lumber Props", fileName = "LumberProps")]
public class LumberProps : ScriptableObject
{
    public const string ResourcePath = "World/LumberProps";

    [Header("Sounds (empty = silent)")]
    [Tooltip("Axe blows on a trunk (one drawn per blow).")]
    public AudioClip[] chop = new AudioClip[0];
    [Tooltip("The hinge gives: wood cracking, the fall begins.")]
    public AudioClip crack;
    [Tooltip("The crown sweeping down through the leaves.")]
    public AudioClip fall;
    [Tooltip("The trunk hits the ground.")]
    public AudioClip impact;
    [Tooltip("A billet put down / onto the woodpile.")]
    public AudioClip billetDrop;
    [Tooltip("A billet lifted onto the shoulder.")]
    public AudioClip billetPick;

    [Header("Models (empty = built in code)")]
    [Tooltip("Billet model, scaled to each billet (radius, length). Its length axis after billetEuler must be +Z.")]
    public GameObject billetPrefab;
    public Vector3 billetEuler = Vector3.zero;
    [Tooltip("Fresh-cut wood for the stump's top and the billets' ends.")]
    public Material cutWood;

    static LumberProps cached;
    static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { cached = null; loaded = false; }

    public static LumberProps Load()
    {
        if (!loaded)
        {
            loaded = true;
            cached = Resources.Load<LumberProps>(ResourcePath);
        }
        return cached;
    }
}

/// <summary>The woodcutting sounds at a point in the world (3D, short reach).</summary>
public static class LumberAudio
{
    public enum Kind { Chop, Crack, Fall, Impact, BilletDrop, BilletPick }

    public static void Play(Kind kind, Vector3 at)
    {
        LumberProps p = LumberProps.Load();
        if (p == null) return;
        AudioClip clip;
        float volume = 1f, reach = 45f;
        switch (kind)
        {
            case Kind.Chop: clip = p.chop != null && p.chop.Length > 0 ? p.chop[Random.Range(0, p.chop.Length)] : null; volume = 0.8f; reach = 60f; break;
            case Kind.Crack: clip = p.crack; reach = 70f; break;
            case Kind.Fall: clip = p.fall; reach = 80f; break;
            case Kind.Impact: clip = p.impact; reach = 110f; break;
            case Kind.BilletDrop: clip = p.billetDrop; volume = 0.7f; reach = 25f; break;
            default: clip = p.billetPick; volume = 0.6f; reach = 15f; break;
        }
        if (clip == null) return;
        var go = new GameObject("LumberSound");
        go.transform.position = at;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 2f;
        src.maxDistance = reach;
        src.volume = volume;
        src.pitch = Random.Range(0.94f, 1.06f);
        src.Play();
        Object.Destroy(go, clip.length / Mathf.Max(0.5f, src.pitch) + 0.2f);
    }
}

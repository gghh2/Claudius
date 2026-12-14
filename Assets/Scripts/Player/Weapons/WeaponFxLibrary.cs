using UnityEngine;

/// <summary>
/// Particles and sounds of the hunt, assigned once (Tools/Claudius/Weapons/Build FX Library):
/// Unity Particle Pack prefabs (muzzle flash, flesh / sand / wood / stone impacts; blood
/// re-tinted at runtime) and the ElevenLabs sounds of Assets/Sounds/Weapons (SOUND_REQUESTS S1,
/// S4-S7, S11, S16). Everything is optional: a missing entry plays nothing, except the rifle
/// shot which falls back to a procedural dry bang.
/// </summary>
[CreateAssetMenu(menuName = "Claudius/Weapons/FX Library")]
public class WeaponFxLibrary : ScriptableObject
{
    public const string ResourcePath = "Weapons/WeaponFxLibrary";

    [Header("Particle Pack")]
    public GameObject muzzleFlash;
    public GameObject fleshImpact;
    public GameObject dirtImpact;
    public GameObject woodImpact;
    public GameObject stoneImpact;
    [Tooltip("Blood colour applied to the flesh impact particles.")]
    public Color bloodColor = new Color(0.32f, 0.02f, 0.02f, 1f);

    [Header("Sounds (dry, no reverb: distance and echo are added by the game)")]
    public AudioClip[] gunshots;
    public AudioClip rifleReload;
    public AudioClip bowRelease;
    public AudioClip spearThrow;
    public AudioClip fleshHit;
    public AudioClip butcher;
    public AudioClip sizzle;
}

using UnityEngine;

/// <summary>
/// Village campfire: blazes from dusk to dawn (flames, embers, flickering warm
/// light, optional crackle loop) and only smoulders by day (a few flames and
/// more smoke, light off). Particle systems and light are children, assigned by
/// the prefab (built by Tools/Claudius/World, see CampfirePrefabFactory).
/// </summary>
[DisallowMultipleComponent]
public class Campfire : MonoBehaviour
{
    [SerializeField] ParticleSystem flames;
    [SerializeField] ParticleSystem smoke;
    [SerializeField] ParticleSystem embers;
    [SerializeField] Light fireLight;
    [Tooltip("Crackling loop (optional). Plays while the fire burns, volume follows its strength.")]
    [SerializeField] AudioSource crackle;

    [Header("Behaviour")]
    [Tooltip("Strength of the fire by day (0 = out, 1 = as at night).")]
    [Range(0f, 1f)] [SerializeField] float dayStrength = 0.12f;
    [SerializeField] float fadeDuration = 4f;
    [SerializeField] float lightIntensity = 2.2f;
    [Range(0f, 1f)] [SerializeField] float flickerAmount = 0.35f;
    [SerializeField] float flickerSpeed = 7f;
    [Tooltip("The light is switched off beyond this distance from the camera (m).")]
    [SerializeField] float maxLightDistance = 180f;

    float flamesRate, smokeRate, embersRate, crackleVolume = 1f;

    /// <summary>
    /// Override set by the villagers (NPCHamlet.SetLit): true = blazing, false =
    /// put out, null = automatic (blazes at night, smoulders by day).
    /// </summary>
    public bool? ForceLit { get; set; }
    float level = -1f;
    float noiseSeed;

    public void Configure(ParticleSystem flames, ParticleSystem smoke, ParticleSystem embers, Light fireLight, AudioSource crackle)
    {
        this.flames = flames;
        this.smoke = smoke;
        this.embers = embers;
        this.fireLight = fireLight;
        this.crackle = crackle;
    }

    void Awake()
    {
        flamesRate = FireFx.Rate(flames);
        smokeRate = FireFx.Rate(smoke);
        embersRate = FireFx.Rate(embers);
        if (crackle != null) crackleVolume = crackle.volume;
        noiseSeed = Random.value * 100f;
    }

    /// <summary>Takes the target level at once on the next frame (after a time skip, no fade).</summary>
    public void SnapNow() { level = -1f; }

    void Update()
    {
        float target = ForceLit.HasValue
            ? (ForceLit.Value ? 1f : 0f)
            : Mathf.Lerp(dayStrength, 1f, WorldDaylight.LightsOn(0.25f, 0.6f));
        level = level < 0f ? target : Mathf.MoveTowards(level, target, Time.deltaTime / Mathf.Max(0.01f, fadeDuration));

        FireFx.SetRate(flames, flamesRate * level);
        FireFx.SetRate(embers, embersRate * level * level);
        FireFx.SetRate(smoke, smokeRate * Mathf.Lerp(1.5f, 1f, level));   // smoulders by day: relatively more smoke

        float blaze = Mathf.InverseLerp(dayStrength + 0.05f, 1f, level);
        if (fireLight != null)
        {
            bool on = blaze > 0.01f && FireFx.NearCamera(transform.position, maxLightDistance);
            if (fireLight.enabled != on) fireLight.enabled = on;
            if (on) fireLight.intensity = lightIntensity * blaze * FireFx.Flicker(noiseSeed, flickerSpeed, flickerAmount);
        }

        if (crackle != null && crackle.clip != null)
        {
            crackle.volume = crackleVolume * level;
            if (!crackle.isPlaying) crackle.Play();
        }
    }
}

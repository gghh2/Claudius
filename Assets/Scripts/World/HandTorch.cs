using UnityEngine;

/// <summary>
/// A hand-held medieval torch: wooden stick, burning cloth head (flames, smoke,
/// embers), warm flickering point light, optional crackle loop. Lit / put out
/// with a short ignite / extinguish fade; the whole prop is hidden once it is
/// out and its last particles are gone. Lives on the root of the torch prefab
/// (built by Tools/Claudius/Player/Rebuild Torch Prefab); driven by
/// <see cref="PlayerTorch"/>.
/// Runs after PlayerTorch / FirstPersonHeldItem (order 100) so the surroundings
/// light follows the torch placed this frame, not the previous one.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(150)]
public class HandTorch : MonoBehaviour
{
    [SerializeField] ParticleSystem flames;
    [SerializeField] ParticleSystem smoke;
    [SerializeField] ParticleSystem embers;
    [SerializeField] Light fireLight;
    [Tooltip("Crackling loop (optional). Volume follows the flame.")]
    [SerializeField] AudioSource crackle;

    [Header("Behaviour")]
    [SerializeField] float igniteDuration = 0.6f;
    [SerializeField] float extinguishDuration = 0.8f;
    // URP point lights fall off as 1/d²: 4.5 lights the ground at the feet warmly
    // without burning the bearer; the reach comes from the surroundings light.
    [SerializeField] float lightIntensity = 4.5f;
    [Range(0f, 1f)] [SerializeField] float flickerAmount = 0.2f;
    [SerializeField] float flickerSpeed = 7f;
    [Tooltip("Shadows of the fire light: off by default (moving point-light shadows cost 6 shadow maps).")]
    [SerializeField] LightShadows shadows = LightShadows.None;
    [Tooltip("Seconds the prop stays visible after the flame is out (smoke fades).")]
    [SerializeField] float lingerAfterOut = 1.2f;

    [Header("Surroundings light")]
    [Tooltip("Second, wide light held above the bearer: lights the area around at night without " +
             "over-exposing the bearer (the flame light alone is either too short or burns the helmet).")]
    [SerializeField] bool surroundLight = true;
    [SerializeField] float surroundRange = 32f;
    // BUG-20261215-212942: 2.6 left the ground at 10-15 m black (1/d² falloff).
    // 20 at 5 m above the torch: ground at 12 m about 8x brighter, at the feet only 2x.
    [SerializeField] float surroundIntensity = 20f;
    [Tooltip("Height of the surroundings light above the torch (m): higher = softer on the bearer, wider pool.")]
    [SerializeField] float surroundHeight = 5f;
    [Tooltip("Range of the flame light itself (m).")]
    [SerializeField] float flameLightRange = 18f;

    Light surround;

    float flamesRate, smokeRate, embersRate, crackleVolume = 1f;
    float level;            // 0 = out, 1 = fully lit
    float outTimer;
    float noiseSeed;
    bool lit;
    bool initialized;
    float rangeBoost = 1f, intensityBoost = 1f;   // equipment upgrade (lanterne_a_plasma)

    public bool IsLit => lit;

    /// <summary>Multiplies the torch lights (equipment upgrade). (1, 1) restores the authored values.</summary>
    public void SetLightBoost(float rangeMultiplier, float intensityMultiplier)
    {
        Init();
        rangeBoost = Mathf.Max(0.1f, rangeMultiplier);
        intensityBoost = Mathf.Max(0f, intensityMultiplier);
        if (fireLight != null) fireLight.range = flameLightRange * rangeBoost;
        if (surround != null) surround.range = surroundRange * rangeBoost;
    }
    /// <summary>True while the prop is shown (lit, or fading out).</summary>
    public bool IsVisible => gameObject.activeSelf;

    public void Configure(ParticleSystem flames, ParticleSystem smoke, ParticleSystem embers, Light fireLight, AudioSource crackle)
    {
        this.flames = flames;
        this.smoke = smoke;
        this.embers = embers;
        this.fireLight = fireLight;
        this.crackle = crackle;
    }

    void Init()
    {
        if (initialized) return;
        initialized = true;
        flamesRate = FireFx.Rate(flames);
        smokeRate = FireFx.Rate(smoke);
        embersRate = FireFx.Rate(embers);
        if (crackle != null) crackleVolume = crackle.volume;
        if (fireLight != null)
        {
            fireLight.shadows = shadows;
            fireLight.range = flameLightRange;
        }
        noiseSeed = Random.value * 100f;
        if (surroundLight && fireLight != null) CreateSurroundLight();
    }

    /// <summary>Child light sharing the flame's colour; positioned in world space each frame (see LateUpdate).</summary>
    void CreateSurroundLight()
    {
        var go = new GameObject("TorchSurroundLight");
        go.transform.SetParent(transform, false);
        surround = go.AddComponent<Light>();
        surround.type = LightType.Point;
        surround.color = fireLight.color;
        surround.range = surroundRange;
        surround.shadows = LightShadows.None;
        surround.renderMode = LightRenderMode.ForcePixel;
        surround.enabled = false;
    }

    void LateUpdate()
    {
        // Straight above the flame whatever the hand animation does.
        if (surround != null) surround.transform.position = transform.position + Vector3.up * surroundHeight;
    }

    void Awake() => Init();

    /// <summary>Light (fade in) or put out (fade out, then hide).</summary>
    public void SetLit(bool on)
    {
        Init();
        lit = on;
        if (on)
        {
            outTimer = 0f;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }
    }

    /// <summary>Snap to a state without fading (e.g. at spawn).</summary>
    public void SetImmediate(bool on)
    {
        Init();
        lit = on;
        level = on ? 1f : 0f;
        outTimer = lingerAfterOut;
        if (!on)
        {
            ClearParticles();
            if (crackle != null) crackle.Stop();
        }
        gameObject.SetActive(on);
        if (on) Apply();
    }

    void ClearParticles()
    {
        if (flames != null) flames.Clear(true);
        if (smoke != null) smoke.Clear(true);
        if (embers != null) embers.Clear(true);
    }

    void Update()
    {
        float duration = lit ? igniteDuration : extinguishDuration;
        level = Mathf.MoveTowards(level, lit ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, duration));
        Apply();

        if (!lit && level <= 0f)
        {
            outTimer += Time.deltaTime;
            if (outTimer >= lingerAfterOut) gameObject.SetActive(false);
        }
    }

    void Apply()
    {
        // Ease: the flame catches quickly then settles, dies with a last puff of smoke.
        float flame = level * level * (3f - 2f * level);
        FireFx.SetRate(flames, flamesRate * flame);
        FireFx.SetRate(embers, embersRate * flame * flame);
        FireFx.SetRate(smoke, smokeRate * (lit ? flame : Mathf.Max(flame, level > 0f ? 1.5f : 0f)));

        if (fireLight != null)
        {
            bool on = flame > 0.01f;
            if (fireLight.enabled != on) fireLight.enabled = on;
            float flicker = on ? FireFx.Flicker(noiseSeed, flickerSpeed, flickerAmount) : 0f;
            if (on) fireLight.intensity = lightIntensity * intensityBoost * flame * flicker;
            if (surround != null)
            {
                if (surround.enabled != on) surround.enabled = on;
                // Half the flicker depth: a wide pool that pulses too much reads as a strobe.
                if (on) surround.intensity = surroundIntensity * intensityBoost * flame * Mathf.Lerp(1f, flicker, 0.5f);
            }
        }

        if (crackle != null && crackle.clip != null)
        {
            crackle.volume = crackleVolume * flame;
            if (flame > 0.01f && !crackle.isPlaying) crackle.Play();
            else if (flame <= 0.01f && crackle.isPlaying) crackle.Stop();
        }
    }
}

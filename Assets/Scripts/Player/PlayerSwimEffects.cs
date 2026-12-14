using UnityEngine;

/// <summary>
/// Everything the player sees and hears of <see cref="PlayerSwimming"/>:
/// - ripple rings on the surface around the body (wading and swimming);
/// - splashes on entering the water, on kicks, on sprint strokes and on wading steps;
/// - stroke sounds paced by the stroke cycle, entry splash, torch hiss;
/// - footsteps: silent while swimming, "water" surface while wading;
/// - swim pose: the model leans forward while stroking;
/// - the torch is put out when the player starts swimming.
///
/// Sounds: fields left empty are loaded from Resources/Swim/Strokes,
/// Resources/Swim/Splashes and Resources/Swim/TorchHiss (any clip dropped there).
/// Installed at runtime by <see cref="PlayerControllerCC"/>: nothing to place.
/// </summary>
[RequireComponent(typeof(PlayerSwimming))]
public class PlayerSwimEffects : MonoBehaviour
{
    const string StrokesResource = "Swim/Strokes";
    const string SplashesResource = "Swim/Splashes";
    const string TorchHissResource = "Swim/TorchHiss";
    const string WaterSurface = "water";

    [Header("Sounds (empty = Resources/Swim/...)")]
    public AudioClip[] strokeClips;
    public AudioClip[] splashClips;
    public AudioClip torchHissClip;
    [Range(0f, 1f)] public float strokeVolume = 0.45f;
    [Range(0f, 1f)] public float splashVolume = 0.8f;
    [Range(0f, 0.3f)] public float pitchVariation = 0.12f;

    [Header("Stroke cycle (s between strokes)")]
    public float slowStrokeInterval = 1.15f;
    public float sprintStrokeInterval = 0.55f;

    [Header("Ripples")]
    public Color rippleColor = new Color(0.85f, 0.95f, 1f, 0.5f);
    [Tooltip("Seconds between rings while still / while moving fast")]
    public float rippleIntervalIdle = 1.1f;
    public float rippleIntervalMoving = 0.3f;
    public float rippleSize = 2.2f;

    [Header("Splashes")]
    public Color splashColor = new Color(0.9f, 0.96f, 1f, 0.85f);
    public int entrySplashParticles = 40;
    public int strokeSplashParticles = 6;
    public int wadeStepSplashParticles = 4;

    [Header("Swim pose (no swim clip fallback)")]
    [Tooltip("Forward lean of the model while stroking (degrees)")]
    public float swimLean = 22f;
    public float leanSpeed = 4f;

    PlayerSwimming swimming;
    FootstepSystem footsteps;
    PlayerTorch torch;
    Transform model;
    AudioSource audioSource;
    ParticleSystem ripples;
    ParticleSystem splashes;
    float strokeTimer;
    float rippleTimer;
    float lean;

    static Material rippleMaterial;
    static Material splashMaterial;

    void Start()
    {
        swimming = GetComponent<PlayerSwimming>();
        swimming.StateChanged += OnStateChanged;
        swimming.Splashed += OnSplashed;

        footsteps = GetComponent<FootstepSystem>();
        if (footsteps != null) footsteps.Stepped += OnFootstep;

        Animator animator = GetComponentInChildren<Animator>();
        model = animator != null ? animator.transform : null;

        LoadDefaultClips();
        BuildAudio();
        ripples = BuildRipples(transform);
        splashes = BuildSplashes(transform);
    }

    void OnDestroy()
    {
        if (swimming != null)
        {
            swimming.StateChanged -= OnStateChanged;
            swimming.Splashed -= OnSplashed;
        }
        if (footsteps != null) footsteps.Stepped -= OnFootstep;
    }

    void LoadDefaultClips()
    {
        if (strokeClips == null || strokeClips.Length == 0) strokeClips = Resources.LoadAll<AudioClip>(StrokesResource);
        if (splashClips == null || splashClips.Length == 0) splashClips = Resources.LoadAll<AudioClip>(SplashesResource);
        if (torchHissClip == null)
        {
            AudioClip[] hiss = Resources.LoadAll<AudioClip>(TorchHissResource);
            if (hiss.Length > 0) torchHissClip = hiss[0];
        }
    }

    void BuildAudio()
    {
        // Own child: the player's AudioSource is shared by the footsteps and the controller.
        var go = new GameObject("SwimAudio");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.2f;
        audioSource = go.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 1f;
        audioSource.minDistance = 2f;
        audioSource.maxDistance = 25f;
        audioSource.rolloffMode = AudioRolloffMode.Linear;
        audioSource.dopplerLevel = 0f;
    }

    void Update()
    {
        if (Time.deltaTime <= 0f || swimming == null) return;

        if (footsteps != null)
        {
            footsteps.Muted = swimming.IsSwimming;
            footsteps.SurfaceOverride = swimming.State == WaterState.Wading ? WaterSurface : null;
        }

        if (!swimming.IsInWater) return;

        float speed01 = swimming.IsSwimming
            ? Mathf.Clamp01(swimming.SwimSpeedNormalized / 1.5f)
            : (footsteps != null && footsteps.IsWalking ? 0.6f : 0f);

        rippleTimer -= Time.deltaTime;
        if (rippleTimer <= 0f)
        {
            EmitRipple();
            rippleTimer = Mathf.Lerp(rippleIntervalIdle, rippleIntervalMoving, speed01);
        }

        if (swimming.IsSwimming) UpdateStrokes();
    }

    void UpdateStrokes()
    {
        if (swimming.SwimSpeedNormalized < 0.15f)
        {
            strokeTimer = Mathf.Min(strokeTimer, 0.3f); // first stroke right after starting
            return;
        }
        strokeTimer -= Time.deltaTime;
        if (strokeTimer > 0f) return;

        float t = swimming.IsSprintSwimming ? 1f : Mathf.Clamp01(swimming.SwimSpeedNormalized - 0.5f);
        strokeTimer = Mathf.Lerp(slowStrokeInterval, sprintStrokeInterval, t);
        PlayClip(strokeClips, strokeVolume * (swimming.IsSprintSwimming ? 1f : 0.7f));
        if (swimming.IsSprintSwimming) EmitSplash(strokeSplashParticles, 0.6f);
    }

    /// <summary>After the Animator: lean the model forward while stroking.</summary>
    void LateUpdate()
    {
        if (model == null || swimming == null) return;
        float target = swimming.IsSwimming && !swimming.IsClimbingOut
            ? swimLean * Mathf.Clamp01(swimming.SwimSpeedNormalized)
            : 0f;
        if (Mathf.Approximately(lean, 0f) && Mathf.Approximately(target, 0f)) return;
        lean = Mathf.MoveTowards(lean, target, leanSpeed * swimLean * Time.deltaTime);
        if (Mathf.Abs(lean) < 0.01f) lean = 0f;
        model.localRotation = Quaternion.Euler(lean, 0f, 0f);
    }

    void OnStateChanged(WaterState previous, WaterState next)
    {
        if (next == WaterState.Swimming)
        {
            strokeTimer = 0.3f;
            DouseTorch();
        }
    }

    void OnSplashed(float strength)
    {
        EmitSplash(Mathf.RoundToInt(entrySplashParticles * strength), 0.6f + strength);
        PlayClip(splashClips, splashVolume * Mathf.Lerp(0.4f, 1f, strength));
    }

    void OnFootstep()
    {
        if (swimming != null && swimming.State == WaterState.Wading)
            EmitSplash(wadeStepSplashParticles, 0.4f);
    }

    void DouseTorch()
    {
        if (torch == null) torch = GetComponent<PlayerTorch>();
        if (torch == null || !torch.Douse()) return;
        if (torchHissClip != null) audioSource.PlayOneShot(torchHissClip, 0.8f);
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Player))
            Debug.Log("[Swim] Torch put out by the water");
    }

    void PlayClip(AudioClip[] clips, float volume)
    {
        if (clips == null || clips.Length == 0 || audioSource == null) return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return;
        if (AudioDistanceManager.Instance != null) volume *= AudioDistanceManager.Instance.GetCurrentMultiplier();
        audioSource.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
        audioSource.PlayOneShot(clip, volume);
    }

    Vector3 SurfacePoint(float lift)
    {
        Vector3 p = transform.position;
        p.y = WaterLevel.Height + lift;
        return p;
    }

    void EmitRipple()
    {
        if (ripples == null) return;
        ripples.transform.position = SurfacePoint(0.03f);
        ripples.Emit(1);
    }

    void EmitSplash(int count, float force)
    {
        if (splashes == null || count <= 0) return;
        splashes.transform.SetPositionAndRotation(SurfacePoint(0.05f), Quaternion.Euler(-90f, 0f, 0f));
        var main = splashes.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * force, 3.2f * force);
        splashes.Emit(count);
    }

    // ===== Particle systems (built at runtime, no asset needed) =====

    ParticleSystem BuildRipples(Transform parent)
    {
        ParticleSystem ps = CreateSystem(parent, "SwimRipples", GetRippleMaterial(), ParticleSystemRenderMode.HorizontalBillboard);
        var main = ps.main;
        main.startLifetime = 1.6f;
        main.startSpeed = 0f;
        main.startSize = rippleSize;
        main.startColor = rippleColor;
        main.maxParticles = 48;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.25f, 1f, 1f));

        var color = ps.colorOverLifetime;
        color.enabled = true;
        color.color = FadeOut(Color.white, 1f);
        ps.Play();
        return ps;
    }

    ParticleSystem BuildSplashes(Transform parent)
    {
        ParticleSystem ps = CreateSystem(parent, "SwimSplashes", GetSplashMaterial(), ParticleSystemRenderMode.Billboard);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
        main.startColor = splashColor;
        main.gravityModifier = 1f;
        main.maxParticles = 160;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 28f;
        shape.radius = 0.35f;

        var color = ps.colorOverLifetime;
        color.enabled = true;
        color.color = FadeOut(Color.white, 0.9f);
        ps.Play();
        return ps;
    }

    static ParticleSystem CreateSystem(Transform parent, string name, Material material, ParticleSystemRenderMode mode)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        // AddComponent starts it playing: stop before editing the main module.
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.enabled = false; // only Emit() produces particles
        var shape = ps.shape;
        shape.enabled = false;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = mode;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    static Gradient FadeOut(Color color, float startAlpha)
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            new[] { new GradientAlphaKey(startAlpha, 0f), new GradientAlphaKey(startAlpha * 0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
        return gradient;
    }

    static Material GetRippleMaterial()
    {
        if (rippleMaterial == null) rippleMaterial = BuildMaterial("SwimRipple", BuildRadialTexture(64, true));
        return rippleMaterial;
    }

    static Material GetSplashMaterial()
    {
        if (splashMaterial == null) splashMaterial = BuildMaterial("SwimSplash", BuildRadialTexture(32, false));
        return splashMaterial;
    }

    static Material BuildMaterial(string name, Texture2D texture)
    {
        // Same shader as the footstep dust (always included in builds).
        var material = new Material(Shader.Find("Sprites/Default")) { name = name, mainTexture = texture };
        material.renderQueue = 3100; // after the transparent water plane
        return material;
    }

    /// <summary>Procedural white texture: a soft ring (ripple) or a soft dot (droplet).</summary>
    static Texture2D BuildRadialTexture(int size, bool ring)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float r = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                float alpha;
                if (ring)
                {
                    float d = (r - 0.8f) / 0.09f;
                    alpha = r > 1f ? 0f : Mathf.Exp(-d * d);
                }
                else
                {
                    alpha = Mathf.Clamp01(1f - r);
                    alpha *= alpha;
                }
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }
}

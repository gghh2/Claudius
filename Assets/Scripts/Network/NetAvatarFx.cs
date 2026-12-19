using UnityEngine;

/// <summary>
/// Another player's avatar, the rest of what shows him alive (lot mp_visuel), added by <see cref="NetVisualFx"/> on the
/// avatars this machine does not own, never in solo:
///   - his footsteps (<see cref="CharacterFootsteps"/>, motion read from the avatar's moves, feet of the « Visual » body);
///   - a body that cannot be walked through: a kinematic capsule on the avatar's layer, off while he is down
///     (<see cref="NetPlayerDowned"/>) and while the « Visual » is hidden;
///   - his fishing bobber and line (<see cref="ShowBobber"/>, from <see cref="PlayerFishingAction.NetBobber"/>),
///     moved like his own (<see cref="PlayerFishingAction"/>: rocking, nibble, bite, reeled in);
///   - the blood of a wound (<see cref="Hurt"/>).
/// </summary>
[DisallowMultipleComponent]
public class NetAvatarFx : MonoBehaviour
{
    const float BodyHeight = 1.8f, BodyRadius = 0.3f;

    NetworkAvatar avatar;
    NetPlayerDowned downed;
    Animator visual;
    CharacterFootsteps footsteps;
    CapsuleCollider body;

    // Bobber
    GameObject bobber;
    LineRenderer line;
    Transform rodTip;
    Vector3 castPoint;
    byte bobberState;
    float reelStart, nextTipSearch;
    static Material bobberMaterial, lineMaterial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { bobberMaterial = null; lineMaterial = null; }

    void Awake()
    {
        avatar = GetComponent<NetworkAvatar>();
        downed = GetComponent<NetPlayerDowned>();
    }

    void LateUpdate()
    {
        if (visual == null) visual = FindVisual();
        bool shown = visual != null && visual.gameObject.activeInHierarchy;
        if (shown && footsteps == null) AddFootsteps();
        UpdateBody(shown && (downed == null || !downed.IsDown));
        AnimateBobber();
    }

    Animator FindVisual()
    {
        foreach (Animator a in GetComponentsInChildren<Animator>(true))
            if (a.isHuman) return a;
        return null;
    }

    // ───────────────────────── Footsteps ─────────────────────────

    void AddFootsteps()
    {
        footsteps = GetComponent<CharacterFootsteps>();
        if (footsteps == null)
        {
            footsteps = gameObject.AddComponent<CharacterFootsteps>();   // its Start reads the fields set here
            footsteps.cameraShakeStrength = 0f;
        }
        Transform left = visual.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform right = visual.GetBoneTransform(HumanBodyBones.RightFoot);
        if (left != null && right != null) footsteps.SetFeet(new[] { left, right });
    }

    // ───────────────────────── Body ─────────────────────────

    void UpdateBody(bool solid)
    {
        if (body == null)
        {
            if (!solid) return;
            var go = new GameObject("NetAvatarBody");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            body = go.AddComponent<CapsuleCollider>();
            body.direction = 1;
            body.height = BodyHeight;
            body.radius = BodyRadius;
            body.center = new Vector3(0f, BodyHeight * 0.5f, 0f);
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
        }
        if (body.enabled != solid) body.enabled = solid;
    }

    // ───────────────────────── Wound ─────────────────────────

    /// <summary>He was bitten or struck on his machine: blood on the avatar's chest.</summary>
    public void Hurt(float amount)
    {
        if (visual == null || !visual.gameObject.activeInHierarchy) return;
        Transform chest = visual.GetBoneTransform(HumanBodyBones.Chest);
        Vector3 at = chest != null ? chest.position : transform.position + Vector3.up * 1.2f;
        Vector3 normal = transform.forward;
        WeaponFx.Impact(at, normal, null, true);
        if (amount >= 20f) WeaponFx.Impact(at + Vector3.up * 0.15f, -normal, null, true);   // a heavy blow bleeds more
    }

    // ───────────────────────── Bobber ─────────────────────────

    /// <summary>His bobber: <paramref name="state"/> 0 = none, 1 = on the water, 2 = nibble, 3 = bite, 4 = reeled in.</summary>
    public void ShowBobber(byte state, Vector3 at)
    {
        byte before = bobberState;
        bobberState = state;
        castPoint = at;
        if (state == 0)
        {
            DropBobber();
            return;
        }
        if (bobber == null)
        {
            BuildBobber();
            FishingRipples.Spawn(castPoint, 3, 0.75f, 1f);   // the plop
        }
        if (state == 2 && before != 2) FishingRipples.Spawn(castPoint, 1, 0.35f, 0.6f);
        if (state == 3 && before != 3) FishingRipples.Spawn(castPoint, 3, 0.6f, 1f);
        if (state == 4 && before != 4) reelStart = Time.time;
    }

    void BuildBobber()
    {
        bobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bobber.name = "FishingBobber (" + (avatar != null ? avatar.PlayerName : "?") + ")";
        bobber.hideFlags = HideFlags.DontSave;
        Destroy(bobber.GetComponent<Collider>());
        bobber.transform.localScale = Vector3.one * 0.09f;
        bobber.transform.position = castPoint;
        if (bobberMaterial == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh != null)
            {
                bobberMaterial = new Material(sh) { name = "FishingBobber" };
                bobberMaterial.SetColor("_BaseColor", new Color(0.75f, 0.18f, 0.12f));
                bobberMaterial.SetFloat("_Smoothness", 0.4f);
            }
        }
        if (bobberMaterial != null) bobber.GetComponent<Renderer>().sharedMaterial = bobberMaterial;
        if (lineMaterial == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                lineMaterial = new Material(sh) { name = "FishingLine" };
                lineMaterial.SetColor("_BaseColor", new Color(0.12f, 0.11f, 0.1f));
            }
        }
        line = bobber.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.widthMultiplier = 0.006f;
        line.useWorldSpace = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (lineMaterial != null) line.sharedMaterial = lineMaterial;
        line.enabled = false;
    }

    /// <summary>The tip of the rod in his hand (NetworkAvatarGear's prop), its hanging thread hidden while the line is out.</summary>
    Transform FindRodTip()
    {
        foreach (Transform t in GetComponentsInChildren<Transform>())
            if (t.name == "Tip")
            {
                foreach (Transform c in t) c.gameObject.SetActive(false);
                return t;
            }
        return null;
    }

    void AnimateBobber()
    {
        if (bobber == null) return;
        float t = Time.time;
        Vector3 p = castPoint;
        switch (bobberState)
        {
            case 2: p += new Vector3(Mathf.Sin(t * 31f), 0f, Mathf.Cos(t * 27f)) * 0.03f + Vector3.down * 0.03f * Mathf.Abs(Mathf.Sin(t * 19f)); break;
            case 3: p += Vector3.down * 0.14f; break;
            case 4:
                p = Vector3.Lerp(castPoint, transform.position + Vector3.up * 0.3f, Mathf.Clamp01((t - reelStart) / PlayerFishingAction.NetReelSeconds));
                break;
            default: p += Vector3.up * 0.015f * Mathf.Sin(t * 2.2f); break;
        }
        bobber.transform.position = p;
        if ((rodTip == null || !rodTip.gameObject.activeInHierarchy) && Time.unscaledTime >= nextTipSearch)
        {
            nextTipSearch = Time.unscaledTime + 0.5f;   // the rod prop may come a little after the bobber
            rodTip = FindRodTip();
        }
        line.enabled = rodTip != null;
        if (rodTip != null)
        {
            line.SetPosition(0, rodTip.position);
            line.SetPosition(1, p);
        }
    }

    void DropBobber()
    {
        if (bobber != null) Destroy(bobber);
        bobber = null;
        line = null;
        rodTip = null;   // its hanging thread stays hidden, as on his machine (PlayerFishingAction.End)
    }

    void OnDestroy()
    {
        DropBobber();
        if (body != null) Destroy(body.gameObject);
    }
}

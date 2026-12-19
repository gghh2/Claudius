using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gives an NPC a humanoid body assembled from the GanzSe modular character:
/// one part per category (chest, arms, belt, legs, feet, hair, eyes...),
/// chosen from a seed derived from the NPC name, so the same NPC looks the
/// same after a save/load or a new session.
///
/// Built in Start (spawners set the name right after Instantiate, before
/// Start). Also resizes the body collider to the model, moves the name label
/// above the head, hooks the feet to <see cref="CharacterFootsteps"/> and adds
/// <see cref="NPCAnimator"/> (idle / walk / talk).
///
/// Works on legacy cube NPCs too: the cube renderer is hidden and the model
/// is placed at the bottom of the existing collider.
/// </summary>
[DisallowMultipleComponent]
public class NPCAppearance : MonoBehaviour
{
    public const string ModelName = "Model";

    [Tooltip("Text used as seed instead of the NPC name (empty = NPC name)")]
    public string seedOverride = "";

    /// <summary>The built body (child named <see cref="ModelName"/>), null before Start.</summary>
    public Transform Model { get; private set; }
    /// <summary>Top of the head above the GameObject pivot (m).</summary>
    public float HeadTop { get; private set; }

    /// <summary>
    /// What the body draw depends on (lot mp_pnj_tenue): the seed (name), a woman, a guard (helmet odds). The same look
    /// gives the same body on every machine (same config, same code). Packed in a long for the network.
    /// </summary>
    public struct Look : System.IEquatable<Look>
    {
        public int Seed;
        public bool Female;
        public bool Guard;

        const long ValidBit = 1L << 40;

        /// <summary>Never 0 (0 = no look in a network payload).</summary>
        public long Pack() => ValidBit | (Guard ? 1L << 33 : 0L) | (Female ? 1L << 32 : 0L) | (long)(Seed & 0x7FFFFFFF);

        public static bool TryUnpack(long code, out Look look)
        {
            look = default;
            if ((code & ValidBit) == 0) return false;
            look.Seed = (int)(code & 0x7FFFFFFF);
            look.Female = (code & (1L << 32)) != 0;
            look.Guard = (code & (1L << 33)) != 0;
            return true;
        }

        public bool Equals(Look o) => Seed == o.Seed && Female == o.Female && Guard == o.Guard;
        public override bool Equals(object obj) => obj is Look o && Equals(o);
        public override int GetHashCode() => Pack().GetHashCode();
        public override string ToString() => $"seed {Seed}, {(Female ? "woman" : "man")}{(Guard ? ", guard" : "")}";
    }

    bool built;
    bool hasForcedLook;
    Look forcedLook;

    /// <summary>The look of the built body; before Start, the one Start will draw (current name, role, description).</summary>
    public Look CurrentLook => built ? BuiltLook : hasForcedLook ? forcedLook : ComputeLook();

    /// <summary>The look the body was built with (valid once built).</summary>
    public Look BuiltLook { get; private set; }

    /// <summary>
    /// Network client (lot mp_pnj_tenue): the host's look wins over the one drawn here, at Start or, if the body is
    /// already built with another look, now. The host keeps the body it built (the look of the role it had then).
    /// True when the body was built again.
    /// </summary>
    public bool ApplyLook(Look look)
    {
        hasForcedLook = true;
        forcedLook = look;
        if (!built || look.Equals(BuiltLook)) return false;
        Build();
        return true;
    }

    /// <summary>The look drawn from the NPC itself: as in solo.</summary>
    Look ComputeLook()
    {
        NPC npc = GetComponent<NPC>();
        string seedText = !string.IsNullOrEmpty(seedOverride) ? seedOverride : (npc != null ? npc.npcName : name);
        NPCAppearanceConfig config = NPCAppearanceConfig.Load();
        return new Look
        {
            Seed = ModularCharacterAssembler.StableHash(seedText),
            Female = NPCGender.IsFemale(npc),
            Guard = config != null && npc != null && ModularCharacterAssembler.IsGuard(npc.npcRole, config)
        };
    }

    void Start()
    {
        Build();
    }

    /// <summary>(Re)builds the body from the current NPC name.</summary>
    public void Build()
    {
        NPCAppearanceConfig config = NPCAppearanceConfig.Load();
        if (config == null || config.modularCharacterPrefab == null)
        {
            Debug.LogWarning($"[NPC] {name} : Resources/{NPCAppearanceConfig.ResourcePath} missing or without prefab, cube body kept.");
            return;
        }

        if (Model != null)
        {
            // Built again (a network client given the host's look): out of the hierarchy now, so nothing finds the old body.
            Transform old = Model;
            Model = null;
            old.gameObject.SetActive(false);
            old.SetParent(null, false);
            Destroy(old.gameObject);
        }

        NPC npc = GetComponent<NPC>();
        Look look = hasForcedLook ? forcedLook : ComputeLook();
        var rng = new System.Random(look.Seed);

        float feetOffset = HideLegacyBodyAndGetFeetOffset();
        float scale = config.bodyScale * Mathf.Lerp(config.scaleRange.x, config.scaleRange.y, (float)rng.NextDouble());

        GameObject body = Instantiate(config.modularCharacterPrefab, transform);
        body.name = ModelName;
        body.transform.localPosition = new Vector3(0f, -feetOffset, 0f);
        body.transform.localRotation = Quaternion.identity;
        body.transform.localScale = Vector3.one * scale;
        Model = body.transform;

        bool female = look.Female;
        // Helmet odds from the look (same as from the role in solo): the client draws the host's helmet.
        float helmetChance = look.Guard ? config.guardHelmetChance : config.helmetChance;
        List<Renderer> kept = ModularCharacterAssembler.Assemble(body.transform, rng, config, npc != null ? npc.npcRole : "",
                                                                 helmetChanceOverride: helmetChance, female: female);
        built = true;
        BuiltLook = look;
        CharacterBodyShape.Apply(body.transform, female); // same skeleton and height, the woman's shape (lot perso_femme)

        float top = ModularCharacterAssembler.Top(kept);
        HeadTop = float.IsNaN(top) ? 1.8f : top - transform.position.y;
        FitCollider(config, feetOffset);

        NPCNameDisplay nameDisplay = GetComponent<NPCNameDisplay>();
        if (nameDisplay != null) nameDisplay.SetAnchorHeight(HeadTop + config.nameMarginAboveHead);

        Animator animator = body.GetComponent<Animator>();
        if (animator != null)
        {
            animator.runtimeAnimatorController = config.animatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            body.AddComponent<NPCAnimator>().Init(config);
            body.AddComponent<FootPlantIK>(); // no foot sliding while idle

            CharacterFootsteps footsteps = GetComponent<CharacterFootsteps>();
            if (footsteps != null && animator.isHuman)
            {
                Transform left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (left != null && right != null) footsteps.SetFeet(new[] { left, right });
            }
        }

        StartCoroutine(AlignSoles(body.transform, -feetOffset));

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : body built ({look}, scale {scale:F2}, {kept.Count} parts, head top {HeadTop:F2} m).");
    }

    // ───────────────────────── Body ─────────────────────────

    const float MaxSoleCorrection = 0.2f; // m

    /// <summary>
    /// Once the idle pose is applied, puts the lowest skinned vertex (the real
    /// sole: boots differ in thickness, the body scale varies) on the ground
    /// level <paramref name="groundY"/> (local to the NPC).
    /// </summary>
    System.Collections.IEnumerator AlignSoles(Transform body, float groundY)
    {
        // Off screen the bones are not posed (CullUpdateTransforms): animate for the measure.
        Animator animator = body != null ? body.GetComponent<Animator>() : null;
        AnimatorCullingMode culling = animator != null ? animator.cullingMode : AnimatorCullingMode.AlwaysAnimate;
        if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        yield return null;
        yield return null;
        if (body == null) yield break;
        if (animator != null) animator.cullingMode = culling;

        float min = float.PositiveInfinity;
        var baked = new Mesh();
        foreach (SkinnedMeshRenderer smr in body.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            smr.BakeMesh(baked, true);
            Matrix4x4 toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            foreach (Vector3 v in baked.vertices) min = Mathf.Min(min, toWorld.MultiplyPoint3x4(v).y);
        }
        Destroy(baked);
        if (float.IsPositiveInfinity(min)) yield break;

        float sole = (min - transform.position.y) / Mathf.Max(0.0001f, transform.lossyScale.y);
        float correction = Mathf.Clamp(groundY - sole, -MaxSoleCorrection, MaxSoleCorrection);
        body.localPosition += Vector3.up * correction;
        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.NPC))
            Debug.Log($"[NPC] {name} : soles aligned ({correction * 100f:F1} cm).");
    }

    /// <summary>
    /// Hides the placeholder cube and returns how far below the pivot the
    /// feet stand (0 for a pivot-at-feet NPC, 0.5 for the old 1 m cube).
    /// </summary>
    float HideLegacyBodyAndGetFeetOffset()
    {
        MeshRenderer cube = GetComponent<MeshRenderer>();
        if (cube != null) cube.enabled = false;

        float scaleY = Mathf.Max(0.0001f, transform.lossyScale.y);
        foreach (Collider c in GetComponents<Collider>())
        {
            if (c.isTrigger) continue;
            if (c is BoxCollider box) return Mathf.Max(0f, box.size.y * 0.5f - box.center.y) * scaleY;
            if (c is CapsuleCollider capsule) return Mathf.Max(0f, capsule.height * 0.5f - capsule.center.y) * scaleY;
        }
        return 0f;
    }

    /// <summary>Stretches the existing solid collider to the body (keeps the component: others cache it).</summary>
    void FitCollider(NPCAppearanceConfig config, float feetOffset)
    {
        float scaleY = Mathf.Max(0.0001f, transform.lossyScale.y);
        float scaleXZ = Mathf.Max(0.0001f, Mathf.Max(transform.lossyScale.x, transform.lossyScale.z));
        float height = (HeadTop + feetOffset) / scaleY;
        float centerY = (HeadTop - feetOffset) * 0.5f / scaleY;
        float radius = config.colliderRadius / scaleXZ;

        foreach (Collider c in GetComponents<Collider>())
        {
            if (c.isTrigger) continue;
            if (c is BoxCollider box)
            {
                box.size = new Vector3(radius * 2f, height, radius * 2f);
                box.center = new Vector3(0f, centerY, 0f);
                return;
            }
            if (c is CapsuleCollider capsule)
            {
                capsule.direction = 1;
                capsule.radius = radius;
                capsule.height = height;
                capsule.center = new Vector3(0f, centerY, 0f);
                return;
            }
        }
    }
}

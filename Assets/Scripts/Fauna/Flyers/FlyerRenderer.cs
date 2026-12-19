using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws one species. InstancedMesh: Graphics.RenderMeshInstanced in two
/// batches (shadow casters / non-casters), per-instance wing data in
/// _FlapParams (x phase, y amplitude, z fold). Prefab: pooled GameObjects
/// (Animator parameters or the flap shader through a property block).
/// Optional ground blob shadow for big flyers beyond the shadow-map distance.
/// Allocation-free per frame.
/// </summary>
public class FlyerRenderer : System.IDisposable
{
    static readonly int FlapParamsId = Shader.PropertyToID("_FlapParams");
    static readonly int BlobParamsId = Shader.PropertyToID("_BlobParams");
    static readonly int AnimFlap = Animator.StringToHash("Flap");
    static readonly int AnimFlapSpeed = Animator.StringToHash("FlapSpeed");
    static readonly int AnimSpeed = Animator.StringToHash("Speed");
    static readonly int AnimPerched = Animator.StringToHash("Perched");
    static readonly int AnimTakeOff = Animator.StringToHash("TakeOff");
    static readonly int AnimDive = Animator.StringToHash("Dive");
    static readonly int AnimFold = Animator.StringToHash("Fold");

    static Mesh quad;

    readonly FlyingCreatureConfig cfg;
    readonly Material material;
    readonly Material blobMaterial;
    readonly Quaternion modelRotation;
    readonly int capacity;
    readonly Matrix4x4[] castM, plainM, blobM;
    readonly Vector4[] castP, plainP, blobP;
    readonly MaterialPropertyBlock castMpb = new MaterialPropertyBlock();
    readonly MaterialPropertyBlock plainMpb = new MaterialPropertyBlock();
    readonly MaterialPropertyBlock blobMpb = new MaterialPropertyBlock();
    readonly MaterialPropertyBlock prefabMpb = new MaterialPropertyBlock();
    readonly Plane[] planes = new Plane[6];

    public int DrawnLastFrame { get; private set; }

    /// <summary>Pooled instances of one flock (Prefab mode).</summary>
    class PrefabSet
    {
        public GameObject[] go;
        public Transform[] tr;
        public Animator[] anim;
        public Renderer[][] renderers;
        public bool[] flapShader;
        public bool[] wasPerched;
        public bool hasFlap, hasFlapSpeed, hasSpeed, hasPerched, hasTakeOff, hasDive, hasFold;
    }

    public FlyerRenderer(FlyingCreatureConfig config, int capacity, Transform poolParent)
    {
        cfg = config;
        this.capacity = Mathf.Clamp(capacity, 1, 1023);
        modelRotation = Quaternion.Euler(config.modelEuler);
        this.poolParent = poolParent;

        if (cfg.renderMode == FlyerRenderMode.InstancedMesh && cfg.mesh != null && cfg.material != null)
        {
            material = new Material(cfg.material) { name = cfg.material.name + " (flyers)", enableInstancing = true };
            ApplyFlapSettings(material);
            castM = new Matrix4x4[this.capacity]; plainM = new Matrix4x4[this.capacity];
            castP = new Vector4[this.capacity]; plainP = new Vector4[this.capacity];
        }
        if (cfg.blobShadow && cfg.blobShadowMaterial != null)
        {
            blobMaterial = new Material(cfg.blobShadowMaterial) { name = cfg.blobShadowMaterial.name + " (flyers)", enableInstancing = true };
            blobM = new Matrix4x4[this.capacity];
            blobP = new Vector4[this.capacity];
            if (quad == null) quad = BuildQuad();
        }
    }

    readonly Transform poolParent;

    void ApplyFlapSettings(Material m)
    {
        m.SetFloat("_ShoulderX", cfg.shoulderHalfWidth);
        m.SetFloat("_HalfSpan", Mathf.Max(cfg.wingHalfSpan, cfg.shoulderHalfWidth + 0.01f));
        m.SetFloat("_FlapAngle", cfg.flapAngle);
        m.SetFloat("_TipLag", cfg.tipLag);
        m.SetFloat("_BodyBob", cfg.bodyBob);
        m.SetFloat("_GlideDihedral", cfg.glideDihedral);
    }

    public void Dispose()
    {
        if (material != null) Object.Destroy(material);
        if (blobMaterial != null) Object.Destroy(blobMaterial);
    }

    static Mesh BuildQuad()
    {
        var m = new Mesh { name = "FlyerBlobQuad" };
        m.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(-0.5f, 0f, 0.5f) };
        m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.bounds = new Bounds(Vector3.zero, new Vector3(1f, 0.1f, 1f));
        return m;
    }

    Matrix4x4 ModelMatrix(ref Flyer b)
    {
        float s = cfg.modelScale * b.scale;
        Quaternion r = b.rotation * modelRotation;
        return Matrix4x4.TRS(b.position + r * (cfg.modelOffset * s), r, new Vector3(s, s, s));
    }

    static Vector4 FlapParams(ref Flyer b) => new Vector4(b.flapPhase, b.flapAmp, b.fold, 0f);

    /// <summary>Draws every flock of this species (call once per frame, after the simulation).</summary>
    public void Draw(List<FlyerFlock> flocks, Camera cam, FlyerWorld world, float shadowDistance, Vector3 sunForward)
    {
        DrawnLastFrame = 0;
        if (cam == null) return;
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        Vector3 camPos = cam.transform.position;
        float maxD2 = cfg.renderDistance * cfg.renderDistance;
        float radius = Mathf.Max(cfg.wingHalfSpan, 0.3f) * cfg.modelScale * 1.3f;

        if (cfg.renderMode == FlyerRenderMode.Prefab) { DrawPrefabs(flocks, camPos, maxD2); return; }
        if (material == null) return;

        int nCast = 0, nPlain = 0, nBlob = 0;
        Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), bMax = -bMin;
        bool sunUp = sunForward.y < -0.1f;

        for (int f = 0; f < flocks.Count; f++)
        {
            FlyerFlock flock = flocks[f];
            if (flock.Config != cfg) continue;
            Flyer[] birds = flock.Birds;
            for (int i = 0; i < birds.Length; i++)
            {
                ref Flyer b = ref birds[i];
                Vector3 p = b.position;
                float d2 = (p - camPos).sqrMagnitude;
                if (d2 > maxD2) continue;

                float heightAboveGround = -1f;
                if (blobMaterial != null && nBlob < capacity && b.state != FlyerState.Perched && sunUp)
                {
                    float ground = world.TerrainHeight(p.x, p.z);
                    heightAboveGround = p.y - ground;
                    AddBlob(ref b, world, p, heightAboveGround, Mathf.Sqrt(d2), shadowDistance, sunForward, ref nBlob);
                }

                float r = radius * b.scale;
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(p, new Vector3(r * 2f, r, r * 2f)))) continue;

                bMin = Vector3.Min(bMin, p); bMax = Vector3.Max(bMax, p);
                bool cast = cfg.castShadows;
                if (cast && cfg.shadowMaxHeight > 0f)
                {
                    if (heightAboveGround < 0f) heightAboveGround = p.y - world.GroundFast(p.x, p.z);
                    cast = heightAboveGround < cfg.shadowMaxHeight;
                }
                if (cast) { castM[nCast] = ModelMatrix(ref b); castP[nCast] = FlapParams(ref b); nCast++; }
                else { plainM[nPlain] = ModelMatrix(ref b); plainP[nPlain] = FlapParams(ref b); nPlain++; }
                if (nCast >= capacity || nPlain >= capacity) break;
            }
        }

        if (nCast + nPlain > 0)
        {
            var bounds = new Bounds((bMin + bMax) * 0.5f, bMax - bMin + Vector3.one * radius * 4f);
            if (nCast > 0) Submit(castMpb, castM, castP, nCast, bounds, ShadowCastingMode.On);
            if (nPlain > 0) Submit(plainMpb, plainM, plainP, nPlain, bounds, ShadowCastingMode.Off);
        }
        if (nBlob > 0)
        {
            blobMpb.SetVectorArray(BlobParamsId, blobP);
            var rp = new RenderParams(blobMaterial)
            {
                worldBounds = new Bounds(camPos, Vector3.one * cfg.renderDistance * 2f),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = blobMpb,
                lightProbeUsage = LightProbeUsage.Off
            };
            Graphics.RenderMeshInstanced(rp, quad, 0, blobM, nBlob);
        }
        DrawnLastFrame = nCast + nPlain;
    }

    void Submit(MaterialPropertyBlock mpb, Matrix4x4[] m, Vector4[] p, int n, Bounds bounds, ShadowCastingMode shadows)
    {
        mpb.SetVectorArray(FlapParamsId, p);
        var rp = new RenderParams(material)
        {
            worldBounds = bounds,
            shadowCastingMode = shadows,
            receiveShadows = true,
            matProps = mpb,
            lightProbeUsage = LightProbeUsage.Off
        };
        Graphics.RenderMeshInstanced(rp, cfg.mesh, 0, m, n);
    }

    void AddBlob(ref Flyer b, FlyerWorld world, Vector3 p, float h, float camDist, float shadowDistance, Vector3 sunForward, ref int nBlob)
    {
        if (h < 2f || h > cfg.blobShadowMaxHeight) return;
        float alpha = cfg.blobShadowOpacity * (1f - h / cfg.blobShadowMaxHeight);
        // Within the shadow-map range the real shadow takes over.
        if (cfg.castShadows && shadowDistance > 0f)
            alpha *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(shadowDistance * 0.7f, shadowDistance, camDist));
        if (alpha < 0.01f) return;

        // Projected along the sun direction onto the ground plane.
        float t = h / Mathf.Max(0.2f, -sunForward.y);
        Vector3 s = new Vector3(p.x + sunForward.x * t, 0f, p.z + sunForward.z * t);
        if (Mathf.Abs(s.x - p.x) + Mathf.Abs(s.z - p.z) > h * 3f) return; // grazing sun: no blob
        s.y = Mathf.Max(world.TerrainHeight(s.x, s.z), world.WaterLevel) + 0.25f; // lifted against z-fighting
        float spread = 1f + h / cfg.blobShadowMaxHeight * 0.8f; // softer and wider when high
        float k = cfg.modelScale * b.scale * spread;
        blobM[nBlob] = Matrix4x4.TRS(s, Quaternion.Euler(0f, b.yaw, 0f), new Vector3(cfg.blobShadowSize.x * k, 1f, cfg.blobShadowSize.y * k));
        blobP[nBlob] = new Vector4(alpha / spread, 0f, 0f, 0f);
        nBlob++;
    }

    // ================================================================== prefab mode

    void DrawPrefabs(List<FlyerFlock> flocks, Vector3 camPos, float maxD2)
    {
        if (cfg.prefab == null) return;
        int drawn = 0;
        for (int f = 0; f < flocks.Count; f++)
        {
            FlyerFlock flock = flocks[f];
            if (flock.Config != cfg) continue;
            var set = flock.RenderData as PrefabSet;
            if (set == null) flock.RenderData = set = CreateSet(flock.Count);
            Flyer[] birds = flock.Birds;
            for (int i = 0; i < birds.Length; i++)
            {
                ref Flyer b = ref birds[i];
                bool visible = (b.position - camPos).sqrMagnitude <= maxD2;
                if (set.go[i].activeSelf != visible) set.go[i].SetActive(visible);
                if (!visible) continue;
                drawn++;
                float s = cfg.modelScale * b.scale;
                Quaternion r = b.rotation * modelRotation;
                set.tr[i].SetPositionAndRotation(b.position + r * (cfg.modelOffset * s), r);
                set.tr[i].localScale = new Vector3(s, s, s);

                bool perched = b.state == FlyerState.Perched;
                Animator a = set.anim[i];
                if (a != null)
                {
                    if (set.hasFlap) a.SetFloat(AnimFlap, b.flapAmp);
                    if (set.hasFlapSpeed) a.SetFloat(AnimFlapSpeed, cfg.flapFrequency * b.speedBias);
                    if (set.hasSpeed) a.SetFloat(AnimSpeed, b.velocity.magnitude);
                    if (set.hasPerched) a.SetBool(AnimPerched, perched);
                    if (set.hasTakeOff && set.wasPerched[i] && !perched) a.SetTrigger(AnimTakeOff);
                    if (set.hasDive) a.SetBool(AnimDive, b.state == FlyerState.Diving);
                    if (set.hasFold) a.SetFloat(AnimFold, b.fold);
                }
                set.wasPerched[i] = perched;
                if (set.flapShader[i])
                {
                    prefabMpb.SetVector(FlapParamsId, FlapParams(ref b));
                    Renderer[] rs = set.renderers[i];
                    for (int k = 0; k < rs.Length; k++) rs[k].SetPropertyBlock(prefabMpb);
                }
            }
        }
        DrawnLastFrame = drawn;
    }

    /// <summary>
    /// The pooled instances of a flock that is gone (a network client rebuilt its flocks from the host's,
    /// <see cref="FlyerManager.NetRebuild"/>): destroyed. Instanced mode keeps nothing per flock.
    /// </summary>
    public static void Release(object renderData)
    {
        if (!(renderData is PrefabSet set)) return;
        foreach (GameObject go in set.go) if (go != null) Object.Destroy(go);
    }

    PrefabSet CreateSet(int count)
    {
        var set = new PrefabSet
        {
            go = new GameObject[count], tr = new Transform[count], anim = new Animator[count],
            renderers = new Renderer[count][], flapShader = new bool[count], wasPerched = new bool[count]
        };
        for (int i = 0; i < count; i++)
        {
            GameObject go = Object.Instantiate(cfg.prefab, poolParent);
            go.name = cfg.prefab.name;
            set.go[i] = go;
            set.tr[i] = go.transform;
            Animator a = go.GetComponentInChildren<Animator>();
            if (a != null) a.applyRootMotion = false;
            set.anim[i] = a;
            set.renderers[i] = go.GetComponentsInChildren<Renderer>(true);
            bool flap = false;
            foreach (Renderer r in set.renderers[i])
                if (r.sharedMaterial != null && r.sharedMaterial.HasProperty(FlapParamsId)) flap = true;
            set.flapShader[i] = flap;
            foreach (Renderer r in set.renderers[i])
                r.shadowCastingMode = cfg.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (i == 0 && a != null && a.runtimeAnimatorController != null)
            {
                foreach (AnimatorControllerParameter p in a.parameters)
                {
                    if (p.nameHash == AnimFlap) set.hasFlap = true;
                    else if (p.nameHash == AnimFlapSpeed) set.hasFlapSpeed = true;
                    else if (p.nameHash == AnimSpeed) set.hasSpeed = true;
                    else if (p.nameHash == AnimPerched) set.hasPerched = true;
                    else if (p.nameHash == AnimTakeOff) set.hasTakeOff = true;
                    else if (p.nameHash == AnimDive) set.hasDive = true;
                    else if (p.nameHash == AnimFold) set.hasFold = true;
                }
            }
        }
        return set;
    }
}

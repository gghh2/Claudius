using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// URP renderer feature for the atmosphere (runs only while an
/// <see cref="AtmosphereController"/> is active, i.e. in Play mode):
///  1. volumetric clouds, raymarched at reduced resolution then accumulated
///     temporally (one history per camera),
///  2. sun shafts (radial blur of the unoccluded sky around the sun),
///  3. forest light: shadow-mapped volumetric in-scattering of the main light
///     in a ground haze that thickens under the canopy (ForestLight.shader),
///     raymarched at low resolution and accumulated temporally,
///  4. a full-screen composite: height fog coloured like the sky behind each
///     pixel, clouds, cloud shadows and shafts.
/// Fog parameters come from <see cref="FogController"/> (shader globals).
/// </summary>
public class AtmosphereRenderFeature : ScriptableRendererFeature
{
    public enum CloudQuality { Low, Medium, High }

    [Serializable]
    public class CloudSettings
    {
        public bool enabled = true;
        public CloudQuality quality = CloudQuality.Medium;
        [Range(0f, 1f)] public float coverage = 0.38f;
        [Tooltip("Cloud base altitude (m).")]
        public float bottomAltitude = 1500f;
        [Tooltip("Cloud top altitude (m).")]
        public float topAltitude = 3800f;
        [Tooltip("Extinction per metre at full density.")]
        [Range(0.001f, 0.1f)] public float density = 0.022f;
        [Tooltip("Size of the base shape noise tile (m).")]
        public float shapeTile = 5000f;
        [Tooltip("Size of the erosion noise tile (m).")]
        public float detailTile = 900f;
        [Tooltip("Size of the coverage (weather) map tile (m).")]
        public float weatherTile = 24000f;
        [Range(0f, 1f)] public float detailErosion = 0.38f;
        [Tooltip("Wind speed (m/s).")]
        public float windSpeed = 12f;
        [Tooltip("Wind heading (degrees, 0 = +Z).")]
        public float windHeading = 60f;
        [Range(0f, 2f)] public float ambientStrength = 1f;
        [Tooltip("Rays are not marched beyond this distance (m).")]
        public float maxDistance = 45000f;
        [Tooltip("Distance (m) at which clouds are half dissolved in the horizon colour.")]
        public float horizonFadeDistance = 22000f;
        [Range(0f, 1f)] public float shadowStrength = 0.55f;
        [Range(0.02f, 1f)] public float temporalBlend = 0.1f;
    }

    [Serializable]
    public class ShaftSettings
    {
        public bool enabled = true;
        [Range(0f, 2f)] public float intensity = 0.35f;
        [Range(0.5f, 1f)] public float decay = 0.965f;
        [Range(0.1f, 1.5f)] public float length = 0.85f;
        [Tooltip("Radius of the light source around the sun, in screen heights.")]
        [Range(0.05f, 1f)] public float sunRadius = 0.35f;
    }

    [Serializable]
    public class ForestLightSettings
    {
        public bool enabled = true;
        [Tooltip("Low: 1/3 res, 16 steps. Medium: 1/2 res, 24 steps. High: 1/2 res, 40 steps.")]
        public CloudQuality quality = CloudQuality.Medium;
        [Tooltip("Rays are marched up to this distance (m), never beyond the shadow distance; the aerial fog takes over further away.")]
        public float maxDistance = 90f;
        [Tooltip("Haze extinction over open ground (1/m).")]
        [Range(0f, 0.01f)] public float baseDensity = 0.0012f;
        [Tooltip("Extra haze extinction under a dense canopy (1/m).")]
        [Range(0f, 0.05f)] public float canopyDensity = 0.018f;
        [Tooltip("Haze thickness above the ground (m): density is divided by e every N metres.")]
        public float hazeHeight = 22f;
        [Tooltip("Forward scattering (Henyey-Greenstein g): higher = shafts mostly visible when looking towards the light.")]
        [Range(0f, 0.95f)] public float anisotropy = 0.7f;
        [Tooltip("Share of the forward lobe; the rest scatters evenly (shafts stay visible from the side).")]
        [Range(0f, 1f)] public float forwardWeight = 0.7f;
        [Range(0f, 5f)] public float intensity = 2f;
        [Tooltip("Sky light scattered by the haze (the blue-green depth mist).")]
        [Range(0f, 2f)] public float ambientIntensity = 0.45f;
        public Color ambientTint = new Color(0.7f, 0.9f, 0.75f);
        [Tooltip("Shaft strength with a high sun (1 = same as morning / golden hour).")]
        [Range(0f, 1f)] public float noonStrength = 0.5f;
        [Tooltip("Haze density with a high sun (morning mist burns off by noon).")]
        [Range(0f, 1f)] public float noonDensityScale = 0.4f;
        [Tooltip("The forest haze never hides more than this share of what is behind it (keeps distant terrain readable).")]
        [Range(0f, 1f)] public float maxOpacity = 0.45f;
        [Tooltip("Shaft strength with the moon as main light.")]
        [Range(0f, 3f)] public float moonStrength = 1f;
        [Tooltip("Lit fraction of the haze under the canopy beyond the shadow map.")]
        [Range(0f, 1f)] public float canopyLitFraction = 0.3f;
        [Range(0.02f, 1f)] public float temporalBlend = 0.12f;
    }

    [Serializable]
    public class Resources
    {
        public Shader forestLightShader;
        public Shader compositeShader;
        public Shader cloudShader;
        public Shader skyboxShader;
        public Texture3D cloudShapeNoise;
        public Texture3D cloudDetailNoise;
        public Texture2D cloudWeatherMap;
    }

    public CloudSettings clouds = new CloudSettings();
    public ShaftSettings shafts = new ShaftSettings();
    public ForestLightSettings forestLight = new ForestLightSettings();
    public Resources resources = new Resources();

    /// <summary>Last created instance (the project has a single renderer).</summary>
    public static AtmosphereRenderFeature Active { get; private set; }

    /// <summary>Frame at which the composite was last recorded (lets FogController know the custom fog runs).</summary>
    public static int LastRenderedFrame { get; private set; } = -1000;

    public Shader SkyboxShader => resources.skyboxShader;

    AtmospherePass pass;
    Material compositeMaterial;
    Material cloudMaterial;
    Material forestMaterial;

    public override void Create()
    {
        Active = this;
        pass = new AtmospherePass(this) { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!AtmosphereController.HasActive || AtmosphereController.FogSuspended) return;

        Camera camera = renderingData.cameraData.camera;
        CameraType type = renderingData.cameraData.cameraType;
        bool gameCamera = type == CameraType.Game && camera.CompareTag("MainCamera");
        if (!gameCamera && type != CameraType.SceneView) return;

        if (!EnsureMaterials()) return;

        pass.Setup(compositeMaterial, cloudMaterial, forestMaterial);
        pass.ConfigureInput(ScriptableRenderPassInput.Depth);
        pass.requiresIntermediateTexture = true;
        renderer.EnqueuePass(pass);
        LastRenderedFrame = Time.frameCount;
    }

    bool EnsureMaterials()
    {
        if (compositeMaterial == null)
        {
            Shader s = resources.compositeShader != null ? resources.compositeShader : Shader.Find("Hidden/Claudius/Atmosphere/Composite");
            if (s == null || !s.isSupported) return false;
            compositeMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        if (cloudMaterial == null)
        {
            Shader s = resources.cloudShader != null ? resources.cloudShader : Shader.Find("Hidden/Claudius/Atmosphere/Clouds");
            if (s != null && s.isSupported) cloudMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        if (forestMaterial == null)
        {
            Shader s = resources.forestLightShader != null ? resources.forestLightShader : Shader.Find("Hidden/Claudius/Atmosphere/ForestLight");
            if (s != null && s.isSupported) forestMaterial = CoreUtils.CreateEngineMaterial(s);
        }
        return true;
    }

    internal bool CloudsAvailable =>
        clouds.enabled && cloudMaterial != null && resources.cloudShapeNoise != null &&
        resources.cloudDetailNoise != null && resources.cloudWeatherMap != null;

    protected override void Dispose(bool disposing)
    {
        pass?.Dispose();
        CoreUtils.Destroy(compositeMaterial);
        CoreUtils.Destroy(cloudMaterial);
        CoreUtils.Destroy(forestMaterial);
        compositeMaterial = null;
        cloudMaterial = null;
        forestMaterial = null;
        if (Active == this) Active = null;
    }

    // ------------------------------------------------------------------

    class AtmospherePass : ScriptableRenderPass
    {
        class History
        {
            public RTHandle[] buffers = new RTHandle[2];
            public int current;
            public bool valid;
            public Matrix4x4 prevViewProj;
            public int lastFrame;

            public void Release()
            {
                for (int i = 0; i < 2; i++) { buffers[i]?.Release(); buffers[i] = null; }
                valid = false;
            }
        }

        class CloudPassData
        {
            public Material material;
            public int passIndex;
            public TextureHandle source;
            public TextureHandle history;
        }

        class CompositePassData
        {
            public Material material;
            public TextureHandle clouds;
            public TextureHandle shafts;
            public TextureHandle depth;
        }

        class ForestPassData
        {
            public Material material;
            public int passIndex;
            public TextureHandle source;
            public TextureHandle history;
            public TextureHandle shadowMap;
        }

        class ShaftPassData
        {
            public Material material;
            public int passIndex;
            public TextureHandle source;
            public TextureHandle clouds;
        }

        static readonly int InvVPId = Shader.PropertyToID("_AtmoInvVP");
        static readonly int PrevVPId = Shader.PropertyToID("_AtmoPrevVP");
        static readonly int CamPosId = Shader.PropertyToID("_AtmoCamPos");
        static readonly int CloudLayerId = Shader.PropertyToID("_CloudLayer");
        static readonly int CloudShapeId = Shader.PropertyToID("_CloudShape");
        static readonly int CloudWeatherId = Shader.PropertyToID("_CloudWeather");
        static readonly int CloudOffsetsId = Shader.PropertyToID("_CloudOffsets");
        static readonly int CloudWindDirId = Shader.PropertyToID("_CloudWindDir");
        static readonly int CloudMarchId = Shader.PropertyToID("_CloudMarch");
        static readonly int CloudTemporalId = Shader.PropertyToID("_CloudTemporal");
        static readonly int CloudTexelSizeId = Shader.PropertyToID("_CloudTexelSize");
        static readonly int ShapeTexId = Shader.PropertyToID("_CloudShapeTex");
        static readonly int DetailTexId = Shader.PropertyToID("_CloudDetailTex");
        static readonly int WeatherTexId = Shader.PropertyToID("_CloudWeatherTex");
        static readonly int HistoryTexId = Shader.PropertyToID("_CloudHistoryTex");
        static readonly int CloudTexId = Shader.PropertyToID("_AtmoCloudTex");
        static readonly int ShaftTexId = Shader.PropertyToID("_AtmoShaftTex");
        static readonly int CompositeId = Shader.PropertyToID("_AtmoComposite");
        static readonly int ShaftsId = Shader.PropertyToID("_AtmoShafts");
        static readonly int ShaftParamsId = Shader.PropertyToID("_AtmoShaftParams");
        static readonly int ForestLightDirId = Shader.PropertyToID("_ForestLightDir");
        static readonly int ForestLightColorId = Shader.PropertyToID("_ForestLightColor");
        static readonly int ForestAmbientId = Shader.PropertyToID("_ForestAmbient");
        static readonly int ForestMediumId = Shader.PropertyToID("_ForestMedium");
        static readonly int ForestMarchId = Shader.PropertyToID("_ForestMarch");
        static readonly int ForestTemporalId = Shader.PropertyToID("_ForestTemporal");
        static readonly int ForestTexelSizeId = Shader.PropertyToID("_ForestTexelSize");
        static readonly int ForestHistoryTexId = Shader.PropertyToID("_ForestHistoryTex");
        static readonly int MainShadowmapId = Shader.PropertyToID("_MainLightShadowmapTexture");
        static readonly int BlitTextureId = Shader.PropertyToID("_BlitTexture");
        static readonly int BlitScaleBiasId = Shader.PropertyToID("_BlitScaleBias");

        static readonly MaterialPropertyBlock s_Block = new MaterialPropertyBlock();

        readonly AtmosphereRenderFeature feature;
        readonly Dictionary<Camera, History> histories = new Dictionary<Camera, History>();
        readonly Dictionary<Camera, History> forestHistories = new Dictionary<Camera, History>();
        static readonly Vector3[] s_AmbientDirs = { Vector3.up, Vector3.forward };
        static readonly Color[] s_AmbientResults = new Color[2];
        Material composite;
        Material cloudMat;
        Material forestMat;

        public AtmospherePass(AtmosphereRenderFeature feature)
        {
            this.feature = feature;
            profilingSampler = new ProfilingSampler("Atmosphere");
        }

        public void Setup(Material compositeMaterial, Material cloudMaterial, Material forestMaterial)
        {
            composite = compositeMaterial;
            cloudMat = cloudMaterial;
            forestMat = forestMaterial;
        }

        public void Dispose()
        {
            foreach (History h in histories.Values) h.Release();
            histories.Clear();
            foreach (History h in forestHistories.Values) h.Release();
            forestHistories.Clear();
        }

        static void Draw(RasterCommandBuffer cmd, Material material, int passIndex, RTHandle source)
        {
            s_Block.Clear();
            if (source != null) s_Block.SetTexture(BlitTextureId, source);
            s_Block.SetVector(BlitScaleBiasId, new Vector4(1f, 1f, 0f, 0f));
            cmd.DrawProcedural(Matrix4x4.identity, material, passIndex, MeshTopology.Triangles, 3, 1, s_Block);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            if (composite == null || !resources.cameraDepthTexture.IsValid()) return;

            Camera camera = cameraData.camera;
            Matrix4x4 view = cameraData.GetViewMatrix();
            // Always the "render into texture" convention: the passes read and write
            // intermediate textures, whatever IsCameraProjectionMatrixFlipped() reports
            // while recording (it said false and the reconstruction came out upside down).
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true);
            Matrix4x4 viewProj = proj * view;
            Matrix4x4 invViewProj = viewProj.inverse;
            Vector3 camPos = cameraData.worldSpaceCameraPos;
            Vector4 camPosFrame = new Vector4(camPos.x, camPos.y, camPos.z, Time.frameCount % 1024);

            RenderTextureDescriptor desc = cameraData.cameraTargetDescriptor;
            float daylight = AtmosphereController.Instance != null ? 1f - AtmosphereController.Instance.Night : 1f;

            // ---------------- Clouds ----------------
            TextureHandle cloudTex = TextureHandle.nullHandle;
            bool cloudsOn = feature.CloudsAvailable;
            CloudSettings cs = feature.clouds;
            if (cloudsOn)
            {
                ApplyCloudParams(cloudMat, cs);
                ApplyCloudParams(composite, cs);

                int downsample = cs.quality == CloudQuality.High ? 2 : cs.quality == CloudQuality.Medium ? 3 : 4;
                int steps = cs.quality == CloudQuality.High ? 48 : cs.quality == CloudQuality.Medium ? 36 : 24;
                int lightSteps = cs.quality == CloudQuality.Low ? 3 : 4;
                int w = Mathf.Max(16, desc.width / downsample);
                int h = Mathf.Max(16, desc.height / downsample);

                History history = GetHistory(histories, camera, w, h, "_AtmoCloudHistory");
                int prevIndex = history.current;
                int curIndex = 1 - prevIndex;

                cloudMat.SetMatrix(InvVPId, invViewProj);
                cloudMat.SetMatrix(PrevVPId, history.valid ? history.prevViewProj : viewProj);
                cloudMat.SetVector(CamPosId, camPosFrame);
                cloudMat.SetVector(CloudMarchId, new Vector4(steps, lightSteps, (cs.topAltitude - cs.bottomAltitude) / 10f, 1f / Mathf.Max(cs.horizonFadeDistance, 1f) * 0.6931f));
                cloudMat.SetVector(CloudTemporalId, new Vector4(cs.temporalBlend, history.valid ? 1f : 0f, 0f, 0f));
                cloudMat.SetVector(CloudTexelSizeId, new Vector4(1f / w, 1f / h, w, h));

                var rawDesc = new TextureDesc(w, h)
                {
                    colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = false,
                    name = "_AtmoCloudsRaw",
                };
                TextureHandle raw = renderGraph.CreateTexture(rawDesc);

                using (var builder = renderGraph.AddRasterRenderPass<CloudPassData>("Atmosphere Clouds March", out var data, profilingSampler))
                {
                    data.material = cloudMat;
                    data.passIndex = 0;
                    builder.SetRenderAttachment(raw, 0, AccessFlags.WriteAll);
                    builder.SetRenderFunc((CloudPassData d, RasterGraphContext ctx) => Draw(ctx.cmd, d.material, d.passIndex, null));
                }

                TextureHandle prev = renderGraph.ImportTexture(history.buffers[prevIndex]);
                TextureHandle cur = renderGraph.ImportTexture(history.buffers[curIndex]);
                using (var builder = renderGraph.AddRasterRenderPass<CloudPassData>("Atmosphere Clouds Temporal", out var data, profilingSampler))
                {
                    data.material = cloudMat;
                    data.passIndex = 1;
                    data.source = raw;
                    data.history = prev;
                    builder.UseTexture(raw, AccessFlags.Read);
                    builder.UseTexture(prev, AccessFlags.Read);
                    builder.SetRenderAttachment(cur, 0, AccessFlags.WriteAll);
                    builder.SetRenderFunc((CloudPassData d, RasterGraphContext ctx) =>
                    {
                        d.material.SetTexture(HistoryTexId, d.history);
                        Draw(ctx.cmd, d.material, d.passIndex, d.source);
                    });
                }

                history.current = curIndex;
                history.valid = true;
                history.prevViewProj = viewProj;
                history.lastFrame = Time.frameCount;
                cloudTex = cur;
            }

            // ---------------- Composite globals ----------------
            composite.SetMatrix(InvVPId, invViewProj);
            composite.SetVector(CamPosId, camPosFrame);

            // ---------------- Sun shafts ----------------
            TextureHandle shaftTex = TextureHandle.nullHandle;
            ShaftSettings ss = feature.shafts;
            Vector4 shaftsVec = Vector4.zero;
            if (ss.enabled && ss.intensity > 0f && AtmosphereController.Instance != null)
            {
                Vector3 sunDir = AtmosphereController.Instance.SunDirection;
                Vector4 clip = viewProj * new Vector4(sunDir.x * 1.0e5f + camPos.x, sunDir.y * 1.0e5f + camPos.y, sunDir.z * 1.0e5f + camPos.z, 1f);
                if (clip.w > 0f && sunDir.y > -0.05f)
                {
                    Vector2 ndc = new Vector2(clip.x / clip.w, clip.y / clip.w);
                    if (SystemInfo.graphicsUVStartsAtTop) ndc.y = -ndc.y;
                    Vector2 sunUV = ndc * 0.5f + new Vector2(0.5f, 0.5f);
                    float offscreen = Mathf.Max(Mathf.Abs(ndc.x), Mathf.Abs(ndc.y));
                    float visible = Mathf.Clamp01((1.6f - offscreen) / 0.6f) * Mathf.Clamp01((sunDir.y + 0.05f) / 0.1f);
                    if (visible > 0.001f)
                    {
                        shaftsVec = new Vector4(sunUV.x, sunUV.y, ss.intensity, visible);
                        composite.SetVector(ShaftsId, shaftsVec);
                        composite.SetVector(ShaftParamsId, new Vector4(ss.decay, ss.length, ss.sunRadius, (float)desc.width / Mathf.Max(1, desc.height)));
                        composite.SetVector(CompositeId, new Vector4(cloudsOn ? 1f : 0f, cs.shadowStrength, 1f, daylight));

                        int sw = Mathf.Max(16, desc.width / 4);
                        int sh = Mathf.Max(16, desc.height / 4);
                        var shaftDesc = new TextureDesc(sw, sh)
                        {
                            colorFormat = GraphicsFormat.B10G11R11_UFloatPack32,
                            filterMode = FilterMode.Bilinear,
                            wrapMode = TextureWrapMode.Clamp,
                            clearBuffer = false,
                            name = "_AtmoShaftMask",
                        };
                        TextureHandle mask = renderGraph.CreateTexture(shaftDesc);
                        shaftDesc.name = "_AtmoShafts";
                        shaftTex = renderGraph.CreateTexture(shaftDesc);

                        using (var builder = renderGraph.AddRasterRenderPass<ShaftPassData>("Atmosphere Shaft Mask", out var data, profilingSampler))
                        {
                            data.material = composite;
                            data.passIndex = 1;
                            data.clouds = cloudTex;
                            builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                            if (cloudTex.IsValid()) builder.UseTexture(cloudTex, AccessFlags.Read);
                            builder.SetRenderAttachment(mask, 0, AccessFlags.WriteAll);
                            builder.SetRenderFunc((ShaftPassData d, RasterGraphContext ctx) =>
                            {
                                if (d.clouds.IsValid()) d.material.SetTexture(CloudTexId, d.clouds);
                                Draw(ctx.cmd, d.material, d.passIndex, null);
                            });
                        }

                        using (var builder = renderGraph.AddRasterRenderPass<ShaftPassData>("Atmosphere Shaft Blur", out var data, profilingSampler))
                        {
                            data.material = composite;
                            data.passIndex = 2;
                            data.source = mask;
                            builder.UseTexture(mask, AccessFlags.Read);
                            builder.SetRenderAttachment(shaftTex, 0, AccessFlags.WriteAll);
                            builder.SetRenderFunc((ShaftPassData d, RasterGraphContext ctx) => Draw(ctx.cmd, d.material, d.passIndex, d.source));
                        }
                    }
                }
            }

            composite.SetVector(CompositeId, new Vector4(cloudsOn ? 1f : 0f, cs.shadowStrength, shaftTex.IsValid() ? 1f : 0f, daylight));
            if (shaftTex.IsValid()) composite.SetVector(ShaftsId, shaftsVec);

            // ---------------- Forest light ----------------
            RecordForestLight(renderGraph, frameData, resources, cameraData, viewProj, invViewProj, camPosFrame);

            // ---------------- Composite ----------------
            using (var builder = renderGraph.AddRasterRenderPass<CompositePassData>("Atmosphere Composite", out var data, profilingSampler))
            {
                data.material = composite;
                data.clouds = cloudTex;
                data.shafts = shaftTex;
                data.depth = resources.cameraDepthTexture;
                builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                if (cloudTex.IsValid()) builder.UseTexture(cloudTex, AccessFlags.Read);
                if (shaftTex.IsValid()) builder.UseTexture(shaftTex, AccessFlags.Read);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc((CompositePassData d, RasterGraphContext ctx) =>
                {
                    if (d.clouds.IsValid()) d.material.SetTexture(CloudTexId, d.clouds);
                    if (d.shafts.IsValid()) d.material.SetTexture(ShaftTexId, d.shafts);
                    Draw(ctx.cmd, d.material, 0, null);
                });
            }

            ReleaseStaleHistories(histories);
            ReleaseStaleHistories(forestHistories);
        }

        void RecordForestLight(RenderGraph renderGraph, ContextContainer frameData, UniversalResourceData resources,
            UniversalCameraData cameraData, Matrix4x4 viewProj, Matrix4x4 invViewProj, Vector4 camPosFrame)
        {
            ForestLightSettings fs = feature.forestLight;
            if (!fs.enabled || forestMat == null) return;

            UniversalLightData lightData = frameData.Get<UniversalLightData>();
            int mainIndex = lightData.mainLightIndex;
            if (mainIndex < 0 || mainIndex >= lightData.visibleLights.Length) return;
            VisibleLight mainLight = lightData.visibleLights[mainIndex];
            Vector3 lightDir = -(Vector3)mainLight.localToWorldMatrix.GetColumn(2);

            // Time of day: strongest with a low sun (morning, golden hour), weaker at noon, subtle moon shafts.
            AtmosphereController atmo = AtmosphereController.Instance;
            float strength = 1f;
            float densityScale = 1f;
            if (atmo != null)
            {
                float noon = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(20f, 55f, atmo.SunElevation)) * (1f - atmo.Night);
                strength = Mathf.Lerp(Mathf.Lerp(1f, fs.noonStrength, noon), fs.moonStrength, atmo.Night);
                densityScale = Mathf.Lerp(1f, fs.noonDensityScale, noon);
            }
            Color lightColor = mainLight.finalColor * (fs.intensity * strength);
            if (lightColor.maxColorComponent <= 1.0e-4f && fs.ambientIntensity <= 0f) return;

            RenderSettings.ambientProbe.Evaluate(s_AmbientDirs, s_AmbientResults);
            Color ambient = (s_AmbientResults[0] + s_AmbientResults[1]) * 0.5f;
            ambient = new Color(ambient.r * fs.ambientTint.r, ambient.g * fs.ambientTint.g, ambient.b * fs.ambientTint.b) * fs.ambientIntensity;

            bool shadowsOn = mainLight.light != null && mainLight.light.shadows != LightShadows.None &&
                             resources.mainShadowsTexture.IsValid() && cameraData.maxShadowDistance > 0f;
            float maxDistance = Mathf.Max(5f, shadowsOn ? Mathf.Min(fs.maxDistance, cameraData.maxShadowDistance) : fs.maxDistance);

            int downsample = fs.quality == CloudQuality.Low ? 3 : 2;
            int steps = fs.quality == CloudQuality.High ? 40 : fs.quality == CloudQuality.Medium ? 24 : 16;
            RenderTextureDescriptor desc = cameraData.cameraTargetDescriptor;
            int w = Mathf.Max(16, desc.width / downsample);
            int h = Mathf.Max(16, desc.height / downsample);

            History history = GetHistory(forestHistories, cameraData.camera, w, h, "_ForestLightHistory");
            int prevIndex = history.current;
            int curIndex = 1 - prevIndex;

            forestMat.SetMatrix(InvVPId, invViewProj);
            forestMat.SetMatrix(PrevVPId, history.valid ? history.prevViewProj : viewProj);
            forestMat.SetVector(CamPosId, camPosFrame);
            forestMat.SetVector(ForestLightDirId, new Vector4(lightDir.x, lightDir.y, lightDir.z, shadowsOn ? 1f : 0f));
            forestMat.SetVector(ForestLightColorId, new Vector4(lightColor.r, lightColor.g, lightColor.b, 0f));
            forestMat.SetVector(ForestAmbientId, new Vector4(ambient.r, ambient.g, ambient.b, 0f));
            forestMat.SetVector(ForestMediumId, new Vector4(fs.baseDensity * densityScale, fs.canopyDensity * densityScale, 1f / Mathf.Max(1f, fs.hazeHeight), fs.canopyLitFraction));
            forestMat.SetVector(ForestMarchId, new Vector4(steps, maxDistance, fs.anisotropy, fs.forwardWeight));
            forestMat.SetVector(ForestTemporalId, new Vector4(fs.temporalBlend, history.valid ? 1f : 0f, 1f - fs.maxOpacity, 0f));
            forestMat.SetVector(ForestTexelSizeId, new Vector4(1f / w, 1f / h, w, h));

            var rawDesc = new TextureDesc(w, h)
            {
                colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                clearBuffer = false,
                name = "_ForestLightRaw",
            };
            TextureHandle raw = renderGraph.CreateTexture(rawDesc);

            using (var builder = renderGraph.AddRasterRenderPass<ForestPassData>("Forest Light March", out var data, profilingSampler))
            {
                data.material = forestMat;
                data.passIndex = 0;
                data.shadowMap = shadowsOn ? resources.mainShadowsTexture : TextureHandle.nullHandle;
                builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                if (shadowsOn) builder.UseTexture(resources.mainShadowsTexture, AccessFlags.Read);
                builder.SetRenderAttachment(raw, 0, AccessFlags.WriteAll);
                builder.SetRenderFunc((ForestPassData d, RasterGraphContext ctx) =>
                {
                    if (d.shadowMap.IsValid()) d.material.SetTexture(MainShadowmapId, d.shadowMap);
                    Draw(ctx.cmd, d.material, d.passIndex, null);
                });
            }

            TextureHandle prev = renderGraph.ImportTexture(history.buffers[prevIndex]);
            TextureHandle cur = renderGraph.ImportTexture(history.buffers[curIndex]);
            using (var builder = renderGraph.AddRasterRenderPass<ForestPassData>("Forest Light Temporal", out var data, profilingSampler))
            {
                data.material = forestMat;
                data.passIndex = 1;
                data.source = raw;
                data.history = prev;
                builder.UseTexture(raw, AccessFlags.Read);
                builder.UseTexture(prev, AccessFlags.Read);
                builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                builder.SetRenderAttachment(cur, 0, AccessFlags.WriteAll);
                builder.SetRenderFunc((ForestPassData d, RasterGraphContext ctx) =>
                {
                    d.material.SetTexture(ForestHistoryTexId, d.history);
                    Draw(ctx.cmd, d.material, d.passIndex, d.source);
                });
            }

            history.current = curIndex;
            history.valid = true;
            history.prevViewProj = viewProj;
            history.lastFrame = Time.frameCount;

            using (var builder = renderGraph.AddRasterRenderPass<ForestPassData>("Forest Light Composite", out var data, profilingSampler))
            {
                data.material = forestMat;
                data.passIndex = 2;
                data.source = cur;
                builder.UseTexture(cur, AccessFlags.Read);
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc((ForestPassData d, RasterGraphContext ctx) => Draw(ctx.cmd, d.material, d.passIndex, d.source));
            }
        }

        void ApplyCloudParams(Material m, CloudSettings cs)
        {
            AtmosphereRenderFeature.Resources r = feature.resources;
            float thickness = Mathf.Max(10f, cs.topAltitude - cs.bottomAltitude);
            m.SetTexture(ShapeTexId, r.cloudShapeNoise);
            m.SetTexture(DetailTexId, r.cloudDetailNoise);
            m.SetTexture(WeatherTexId, r.cloudWeatherMap);
            m.SetVector(CloudLayerId, new Vector4(cs.bottomAltitude, cs.topAltitude, 1f / thickness, cs.maxDistance));
            // Weather layer (SPEC_meteo §3.1): cover and density from the weather, the feature's values without it.
            m.SetVector(CloudShapeId, new Vector4(WeatherLayer.Coverage(cs.coverage), cs.density * WeatherLayer.CloudDensityScale, 1f / Mathf.Max(cs.shapeTile, 1f), 1f / Mathf.Max(cs.detailTile, 1f)));
            m.SetVector(CloudWeatherId, new Vector4(1f / Mathf.Max(cs.weatherTile, 1f), cs.detailErosion, cs.ambientStrength, 1f));

            float heading = cs.windHeading * Mathf.Deg2Rad;
            Vector3 wind = new Vector3(Mathf.Sin(heading), 0f, Mathf.Cos(heading));
            // Offsets in texture space, wrapped to keep the uv small after hours of play.
            double travelled = Time.timeAsDouble * cs.windSpeed;
            float weatherU = (float)((travelled / Mathf.Max(cs.weatherTile, 1f)) % 1.0);
            float shapeU = (float)((travelled / Mathf.Max(cs.shapeTile, 1f)) % 1.0);
            float detailU = (float)((travelled * 1.6 / Mathf.Max(cs.detailTile, 1f)) % 1.0);
            m.SetVector(CloudOffsetsId, new Vector4(-wind.x * weatherU, -wind.z * weatherU, -shapeU, -detailU));
            m.SetVector(CloudWindDirId, wind);
        }

        static History GetHistory(Dictionary<Camera, History> histories, Camera camera, int w, int h, string name)
        {
            if (!histories.TryGetValue(camera, out History history))
            {
                history = new History();
                histories[camera] = history;
            }
            RTHandle b = history.buffers[0];
            if (b == null || b.rt == null || b.rt.width != w || b.rt.height != h)
            {
                history.Release();
                for (int i = 0; i < 2; i++)
                {
                    var rtDesc = new RenderTextureDescriptor(w, h, GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormat.None) { msaaSamples = 1, useMipMap = false };
                    history.buffers[i] = RTHandles.Alloc(rtDesc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: name + i);
                }
                history.valid = false;
                history.current = 0;
            }
            // A camera that was not rendered for a while has a stale history.
            if (Time.frameCount - history.lastFrame > 2) history.valid = false;
            return history;
        }

        static void ReleaseStaleHistories(Dictionary<Camera, History> histories)
        {
            List<Camera> stale = null;
            foreach (var pair in histories)
            {
                if (pair.Key == null || Time.frameCount - pair.Value.lastFrame > 600)
                {
                    (stale ??= new List<Camera>()).Add(pair.Key);
                }
            }
            if (stale == null) return;
            foreach (Camera c in stale)
            {
                histories[c].Release();
                histories.Remove(c);
            }
        }
    }
}

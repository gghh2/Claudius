using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Player-build FPS benchmark, inactive unless the player is launched with
/// <c>-claudiusBenchmark</c>. Loads Game, parks the camera on a fixed wide view and
/// measures the average frame time for a baseline, then with one rendering feature
/// switched off at a time (each restored before the next), then with the far-forest
/// impostors OFF. Writes <c>persistentDataPath/benchmark.txt</c> and quits.
/// All changes are runtime-only (player memory), nothing is saved.
/// </summary>
public class RenderBenchmark : MonoBehaviour
{
    const string Arg = "-claudiusBenchmark";
    const string GameScene = "Game";
    const float WarmupSeconds = 25f;
    const float SampleSeconds = 5f;
    const float SettleSeconds = 2f;

    static readonly Vector3 ViewPosition = new Vector3(38f, 65.86f, -189f);
    static readonly Vector3 ViewEuler = new Vector3(6f, 20f, 0f);

    // Last mesh LOD heights of the far-forest prefabs before impostors were wired.
    static readonly Dictionary<string, float> LegacyCullHeights = new Dictionary<string, float>
    {
        { "JungleGiant", 0.012f }, { "JunglePalm", 0.02f }, { "JungleTreeFern", 0.02f },
        { "RealTree_A", 0.012f }, { "RealTree_B", 0.012f }, { "RealTree_C", 0.012f },
    };

    readonly StringBuilder report = new StringBuilder();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (!Array.Exists(Environment.GetCommandLineArgs(), a => a == Arg)) return;
        var go = new GameObject("RenderBenchmark");
        DontDestroyOnLoad(go);
        go.AddComponent<RenderBenchmark>();
    }

    IEnumerator Start()
    {
        if (SceneManager.GetActiveScene().name != GameScene)
        {
            SceneManager.LoadScene(GameScene);
            yield return null;
        }

        yield return new WaitForSecondsRealtime(WarmupSeconds);
        ParkCamera();
        yield return new WaitForSecondsRealtime(3f);
        DescribeSetup();
        yield return Sample("baseline (vSync as configured)");
        // vSync paces Present to the display; with the display idle/asleep that can drop to ~4 Hz
        // and hide the real cost. Measure uncapped from here on.
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        yield return new WaitForSecondsRealtime(SettleSeconds);
        yield return Sample("baseline (vSync off)");
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.persistentDataPath, "benchmark_view.png"));
        yield return null;
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.isActiveAndEnabled || canvas.renderMode == RenderMode.WorldSpace) continue;
            var sb = new StringBuilder();
            foreach (Transform child in canvas.transform) if (child.gameObject.activeSelf) sb.Append(child.name).Append(", ");
            report.AppendLine($"  canvas {canvas.name} sort={canvas.sortingOrder} children: {sb}");
            canvas.enabled = false;
        }
        var main = Camera.main;
        report.AppendLine($"  main camera {(main != null ? main.name : "none")} pos={(main != null ? main.transform.position.ToString() : "-")} cullingMask={(main != null ? main.cullingMask : 0)} far={(main != null ? main.farClipPlane : 0)}");
        yield return new WaitForSecondsRealtime(0.5f);
        ScreenCapture.CaptureScreenshot(Path.Combine(Application.persistentDataPath, "benchmark_view_noui.png"));
        yield return null;
        yield return Sample("baseline (vSync off, UI hidden)");
        yield return OffscreenCheck(main);

        foreach (var experiment in Experiments())
        {
            Action restore;
            try { restore = experiment.Value(); }
            catch (Exception e) { report.AppendLine($"{experiment.Key}: FAILED {e.Message}"); continue; }
            yield return new WaitForSecondsRealtime(SettleSeconds);
            yield return Sample(experiment.Key);
            restore?.Invoke();
            yield return new WaitForSecondsRealtime(1f);
        }

        yield return Sample("baseline again");
        SetLegacyTrees();
        yield return new WaitForSecondsRealtime(SettleSeconds);
        yield return Sample("impostors OFF");

        report.AppendLine($"screen={Screen.width}x{Screen.height} gpu={SystemInfo.graphicsDeviceName} api={SystemInfo.graphicsDeviceType}");
        File.WriteAllText(Path.Combine(Application.persistentDataPath, "benchmark.txt"), report.ToString());
        Application.Quit();
    }

    // Renders the main camera into a texture (independent of the window / display state)
    // and saves it, to confirm the world is really drawn while timing it. Stays offscreen afterwards.
    IEnumerator OffscreenCheck(Camera cam)
    {
        if (cam == null) yield break;
        var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        yield return new WaitForSecondsRealtime(SettleSeconds);
        yield return Sample("main camera -> offscreen 1920x1080");
        yield return new WaitForEndOfFrame();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(Path.Combine(Application.persistentDataPath, "benchmark_offscreen.png"), tex.EncodeToPNG());
        // Keep rendering offscreen for the remaining samples: with a disconnected or sleeping
        // display, the on-screen path is paced or skipped and does not measure the real cost.
        Destroy(tex);
    }

    void DescribeSetup()
    {
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        report.AppendLine($"quality={QualitySettings.GetQualityLevel()} ({QualitySettings.names[QualitySettings.GetQualityLevel()]}) lodBias={QualitySettings.lodBias} vSync={QualitySettings.vSyncCount} " +
                          $"urp={(urp != null ? urp.name : "none")} grd={(urp != null ? urp.gpuResidentDrawerMode.ToString() : "-")} " +
                          $"msaa={(urp != null ? urp.msaaSampleCount : 0)} cameras={Camera.allCamerasCount} terrains={Terrain.activeTerrains.Length}");
        report.AppendLine($"focused={Application.isFocused} runInBackground={Application.runInBackground} targetFrameRate={Application.targetFrameRate} " +
                          $"fullScreenMode={Screen.fullScreenMode} refresh={Screen.currentResolution.refreshRateRatio.value:0.#} fixedDt={Time.fixedDeltaTime} maxDt={Time.maximumDeltaTime} timeScale={Time.timeScale}");
        foreach (var cam in Camera.allCameras)
            report.AppendLine($"  camera {cam.name} target={(cam.targetTexture != null ? cam.targetTexture.name : "screen")} depth={cam.depth}");
    }

    // Each experiment switches something off and returns the action that restores it.
    IEnumerable<KeyValuePair<string, Func<Action>>> Experiments()
    {
        yield return Item("physics auto-simulation off", () =>
        {
            var old = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            return () => Physics.simulationMode = old;
        });
        yield return Item("animators off", () =>
        {
            var off = new List<Animator>();
            foreach (var a in FindObjectsByType<Animator>(FindObjectsSortMode.None))
                if (a.enabled) { a.enabled = false; off.Add(a); }
            return () => { foreach (var a in off) if (a != null) a.enabled = true; };
        });
        yield return Item("audio paused", () =>
        {
            AudioListener.pause = true;
            return () => AudioListener.pause = false;
        });
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            yield return Item("GPU Resident Drawer off", () =>
            {
                var old = urp.gpuResidentDrawerMode;
                urp.gpuResidentDrawerMode = GPUResidentDrawerMode.Disabled;
                return () => urp.gpuResidentDrawerMode = old;
            });
            yield return Item("GPU occlusion off", () =>
            {
                bool old = urp.gpuResidentDrawerEnableOcclusionCullingInCameras;
                urp.gpuResidentDrawerEnableOcclusionCullingInCameras = false;
                return () => urp.gpuResidentDrawerEnableOcclusionCullingInCameras = old;
            });
            yield return Item("shadows off", () =>
            {
                float old = urp.shadowDistance;
                urp.shadowDistance = 0f;
                return () => urp.shadowDistance = old;
            });
            yield return Item("MSAA off", () =>
            {
                int old = urp.msaaSampleCount;
                urp.msaaSampleCount = 1;
                return () => urp.msaaSampleCount = old;
            });
            foreach (var feature in RendererFeatures(urp))
            {
                var f = feature;
                yield return Item($"feature {f.GetType().Name} off", () =>
                {
                    bool old = f.isActive;
                    f.SetActive(false);
                    return () => f.SetActive(old);
                });
            }
        }

        yield return Item("terrain details off", () =>
        {
            var olds = new List<KeyValuePair<Terrain, float>>();
            foreach (var t in Terrain.activeTerrains) { olds.Add(new KeyValuePair<Terrain, float>(t, t.detailObjectDistance)); t.detailObjectDistance = 0f; }
            return () => { foreach (var kv in olds) if (kv.Key != null) kv.Key.detailObjectDistance = kv.Value; };
        });
        yield return Item("terrain trees+details off", () =>
        {
            foreach (var t in Terrain.activeTerrains) t.drawTreesAndFoliage = false;
            return () => { foreach (var t in Terrain.activeTerrains) t.drawTreesAndFoliage = true; };
        });
        yield return Item("terrain heightmap off", () =>
        {
            foreach (var t in Terrain.activeTerrains) t.drawHeightmap = false;
            return () => { foreach (var t in Terrain.activeTerrains) t.drawHeightmap = true; };
        });
        yield return Item("far forest off", () =>
        {
            var ff = FarForestRenderer.Instance;
            if (ff == null) return null;
            ff.enabled = false;
            return () => ff.enabled = true;
        });
        yield return Item("water renderers off", () => DisableRenderers(r => ShaderNameContains(r, "water")));
        yield return Item("particle systems off", () => DisableRenderers(r => r is ParticleSystemRenderer));
        yield return Item("secondary cameras off", () =>
        {
            var off = new List<Camera>();
            foreach (var c in Camera.allCameras)
                if (c != Camera.main && c.enabled) { c.enabled = false; off.Add(c); }
            return () => { foreach (var c in off) if (c != null) c.enabled = true; };
        });
        yield return Item("all mesh renderers off", () => DisableRenderers(r => r is MeshRenderer || r is SkinnedMeshRenderer));
        yield return Item("additional lights off", () =>
        {
            var off = new List<Light>();
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type != LightType.Directional && l.enabled) { l.enabled = false; off.Add(l); }
            return () => { foreach (var l in off) if (l != null) l.enabled = true; };
        });
    }

    static KeyValuePair<string, Func<Action>> Item(string name, Func<Action> apply) =>
        new KeyValuePair<string, Func<Action>>(name, apply);

    static IEnumerable<ScriptableRendererFeature> RendererFeatures(UniversalRenderPipelineAsset urp)
    {
        var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var list = field != null ? field.GetValue(urp) as ScriptableRendererData[] : null;
        if (list == null) yield break;
        foreach (var data in list)
            if (data != null)
                foreach (var feature in data.rendererFeatures)
                    if (feature != null && feature.isActive) yield return feature;
    }

    static bool ShaderNameContains(Renderer r, string token)
    {
        foreach (var m in r.sharedMaterials)
            if (m != null && m.shader != null && m.shader.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    static Action DisableRenderers(Predicate<Renderer> match)
    {
        var off = new List<Renderer>();
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.enabled && match(r)) { r.enabled = false; off.Add(r); }
        return () => { foreach (var r in off) if (r != null) r.enabled = true; };
    }

    void ParkCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        foreach (var mb in cam.GetComponents<MonoBehaviour>())
            if (mb != this && mb.GetType().Name == "CameraFollow") mb.enabled = false;
        cam.transform.SetPositionAndRotation(ViewPosition, Quaternion.Euler(ViewEuler));
    }

    IEnumerator Sample(string label)
    {
        var frames = new List<float>();
        float end = Time.realtimeSinceStartup + SampleSeconds;
        while (Time.realtimeSinceStartup < end)
        {
            ParkCamera();
            yield return null;
            frames.Add(Time.unscaledDeltaTime);
        }
        frames.Sort();
        float sum = 0f;
        foreach (var f in frames) sum += f;
        float avg = sum / Mathf.Max(1, frames.Count);
        float p99 = frames.Count > 0 ? frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * 0.99f))] : 0f;
        report.AppendLine($"{label,-45}: {avg * 1000f,8:0.0} ms  ({1f / avg:0.0} fps, 1% low {1f / Mathf.Max(p99, 1e-5f):0.0}, {frames.Count} frames)");
    }

    static void SetLegacyTrees()
    {
        if (FarForestRenderer.Instance != null) FarForestRenderer.Instance.enabled = false;
        foreach (var terrain in Terrain.activeTerrains)
        {
            foreach (var proto in terrain.terrainData.treePrototypes)
            {
                if (proto.prefab == null || !LegacyCullHeights.TryGetValue(proto.prefab.name, out float cull)) continue;
                var group = proto.prefab.GetComponent<LODGroup>();
                if (group == null) continue;
                var lods = group.GetLODs();
                lods[lods.Length - 1].screenRelativeTransitionHeight = cull;
                group.SetLODs(lods);
            }
            terrain.terrainData.RefreshPrototypes();
        }
    }
}

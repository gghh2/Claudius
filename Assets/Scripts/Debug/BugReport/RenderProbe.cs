// Assets/Scripts/Debug/BugReport/RenderProbe.cs
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Render probe (dev tool) for visual glitches: what is drawn under the screen centre and with which
/// lighting, instead of guessing.
/// - <see cref="Describe"/>: markdown section added to every F7 report (material / shader of the hit,
///   terrain layers and weights at the point, sun, ambient, fog, bloom, post-processing).
/// - <see cref="RunSweep"/> (console « sonde », or F6): one screenshot per system switched off (post-processing,
///   bloom, fog, water, particles, sun, terrain with the stock URP shader, no terrain), the mean brightness of
///   each against the reference, a contact sheet and a report in .claude-docs/bugs/SONDE-*/.
/// Local machine only (Camera.main): a dev tool, never gameplay.
/// </summary>
public static class RenderProbe
{
    const float RayDistance = 300f;
    const int SheetColumns = 3;
    const int ThumbWidth = 640;

    // ===================== F7 section =====================

    public static string Describe(Camera cam)
    {
        var sb = new StringBuilder();
        if (cam == null) { sb.AppendLine("- (pas de caméra)"); return sb.ToString(); }

        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        if (FirstHitBehindPlayer(ray, out RaycastHit hit))
        {
            sb.AppendLine($"- Objet visé : `{BugReportContextCollector.PathOf(hit.collider.transform)}` à {hit.distance:F1} m, point {BugReportContextCollector.V(hit.point)}");
            Terrain terrain = hit.collider.GetComponent<Terrain>();
            if (terrain != null) AppendTerrain(sb, terrain, hit.point);
            else AppendRenderer(sb, hit.collider);
        }
        else sb.AppendLine($"- rien de solide sous le centre sur {RayDistance:0} m");

        AppendLighting(sb, cam);
        return sb.ToString();
    }

    /// <summary>First solid hit that is not this machine's player (the camera looks over its shoulder).</summary>
    static bool FirstHitBehindPlayer(Ray ray, out RaycastHit hit)
    {
        RaycastHit[] hits = Physics.RaycastAll(ray, RayDistance, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        Transform local = PlayerRegistry.Local != null ? PlayerRegistry.Local.transform : null;
        foreach (RaycastHit h in hits)
            if (local == null || !h.collider.transform.IsChildOf(local)) { hit = h; return true; }
        hit = default;
        return false;
    }

    static void AppendRenderer(StringBuilder sb, Collider c)
    {
        Renderer r = c.GetComponentInParent<Renderer>();
        if (r == null) r = c.GetComponentInChildren<Renderer>();
        if (r == null) { sb.AppendLine("- (aucun renderer sur cet objet)"); return; }
        foreach (Material m in r.sharedMaterials)
            sb.AppendLine(m == null ? "- matériau : (vide)" : $"- matériau `{m.name}` — shader `{m.shader.name}`");
    }

    static void AppendTerrain(StringBuilder sb, Terrain terrain, Vector3 point)
    {
        TerrainData d = terrain.terrainData;
        Material mat = terrain.materialTemplate;
        sb.AppendLine($"- Terrain `{terrain.name}`, matériau `{(mat != null ? mat.name : "-")}` — shader `{(mat != null ? mat.shader.name : "-")}`");
        Vector3 local = point - terrain.transform.position;
        int ax = Mathf.Clamp((int)(local.x / d.size.x * d.alphamapWidth), 0, d.alphamapWidth - 1);
        int az = Mathf.Clamp((int)(local.z / d.size.z * d.alphamapHeight), 0, d.alphamapHeight - 1);
        float[,,] a = d.GetAlphamaps(ax, az, 1, 1);
        TerrainLayer[] layers = d.terrainLayers;
        sb.AppendLine("  | # | Couche | Poids | Lissage | Métal | Remap couleur max | Remap masque max | Masque |");
        sb.AppendLine("  |---|---|---|---|---|---|---|---|");
        for (int i = 0; i < layers.Length; i++)
        {
            TerrainLayer l = layers[i];
            float w = i < a.GetLength(2) ? a[0, 0, i] : 0f;
            if (l == null) { sb.AppendLine($"  | {i} | (vide) | {w:F2} | | | | | |"); continue; }
            sb.AppendLine($"  | {i}{(i >= 4 ? " (passe 2)" : "")} | {l.name} | {w:F2} | {l.smoothness:F2} | {l.metallic:F2} | {l.diffuseRemapMax} | {l.maskMapRemapMax} | {(l.maskMapTexture != null ? l.maskMapTexture.name : "-")} |");
        }
    }

    static void AppendLighting(StringBuilder sb, Camera cam)
    {
        Light sun = RenderSettings.sun;
        if (sun == null)
            foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && l.isActiveAndEnabled) { sun = l; break; }
        if (sun != null)
            sb.AppendLine($"- Soleil `{sun.name}` : intensité {sun.intensity:F2}, couleur {sun.color}, hauteur {90f - Vector3.Angle(-sun.transform.forward, Vector3.up):F0}°, actif {sun.isActiveAndEnabled}");
        sb.AppendLine($"- Ambiance : mode {RenderSettings.ambientMode}, intensité {RenderSettings.ambientIntensity:F2}, réflexions {RenderSettings.reflectionIntensity:F2}");
        sb.AppendLine($"- Brouillard Unity : {(RenderSettings.fog ? RenderSettings.fogMode + ", densité " + RenderSettings.fogDensity.ToString("F4") + ", couleur " + RenderSettings.fogColor : "coupé")} ; _AtmoFogParams {Shader.GetGlobalVector("_AtmoFogParams")}");

        var camData = cam.GetComponent<UniversalAdditionalCameraData>();
        sb.AppendLine($"- Caméra : HDR {cam.allowHDR}, post-traitement {(camData != null ? camData.renderPostProcessing.ToString() : "?")}");
        foreach (Volume v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None))
        {
            if (!v.isActiveAndEnabled || v.sharedProfile == null) continue;
            string bloom = v.sharedProfile.TryGet(out Bloom b) && b.active
                ? $"bloom seuil {b.threshold.value:F2} intensité {b.intensity.value:F2} limite {b.clamp.value:F0}" : "pas de bloom";
            sb.AppendLine($"- Volume `{v.name}` ({(v.isGlobal ? "global" : "local")}, poids {v.weight:F2}) : {bloom}");
        }
    }

    // ===================== Isolation sweep =====================

    sealed class Step
    {
        public string label;
        public Func<Action> apply;   // switches something off, returns how to restore it
    }

    sealed class Runner : MonoBehaviour
    {
        void Update()
        {
            if (Input.GetKeyDown(HotKey) && !UIInputUtils.IsTypingInInputField()) Debug.Log("[RenderProbe] " + RunSweep());
        }
    }

    /// <summary>Sweep without the console, at the very moment a glitch shows (dev builds and the editor).</summary>
    public const KeyCode HotKey = KeyCode.F6;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void InstallHotKey()
    {
        if (!Debug.isDebugBuild) return;
        EnsureRunner();
    }

    static void EnsureRunner()
    {
        if (runner != null) return;
        var go = new GameObject("RenderProbeRunner") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(go);
        runner = go.AddComponent<Runner>();
    }

    static Runner runner;
    static bool running;

    /// <summary>Console « sonde »: starts the sweep; the result lands in bugs/SONDE-*/ (a few seconds).</summary>
    public static string RunSweep()
    {
        if (running) return "Sonde déjà en cours.";
        if (Camera.main == null) return "Pas de caméra principale.";
        EnsureRunner();
        runner.StartCoroutine(Sweep());
        return "Sonde lancée : une capture par système coupé (fermez la console, ne bougez pas la caméra quelques secondes).";
    }

    static List<Step> BuildSteps(Camera cam)
    {
        return new List<Step>
        {
            new Step { label = "reference", apply = () => () => { } },
            new Step { label = "sans_post_traitement", apply = () =>
            {
                var d = cam.GetComponent<UniversalAdditionalCameraData>();
                if (d == null) return () => { };
                bool was = d.renderPostProcessing; d.renderPostProcessing = false;
                return () => d.renderPostProcessing = was;
            }},
            new Step { label = "sans_bloom", apply = () =>
            {
                var restore = new List<Action>();
                foreach (Volume v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None))
                    if (v.sharedProfile != null && v.sharedProfile.TryGet(out Bloom b) && b.active)
                    { b.active = false; restore.Add(() => b.active = true); }
                return () => restore.ForEach(r => r());
            }},
            new Step { label = "sans_brouillard", apply = () =>
            {
                bool fog = RenderSettings.fog; Vector4 atmo = Shader.GetGlobalVector("_AtmoFogParams");
                RenderSettings.fog = false; Shader.SetGlobalVector("_AtmoFogParams", Vector4.zero);
                return () => { RenderSettings.fog = fog; Shader.SetGlobalVector("_AtmoFogParams", atmo); };
            }},
            new Step { label = "sans_eau", apply = () => DisableRenderers(r => UsesShader(r, "water")) },
            new Step { label = "sans_particules", apply = () => DisableRenderers(r => r is ParticleSystemRenderer) },
            new Step { label = "sans_soleil", apply = () =>
            {
                var restore = new List<Action>();
                // cullingMask rather than enabled: the day / night cycle switches its lights back on every frame.
                foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional && l.isActiveAndEnabled) { int m = l.cullingMask; l.cullingMask = 0; restore.Add(() => l.cullingMask = m); }
                return () => restore.ForEach(r => r());
            }},
            new Step { label = "sans_vegetation_terrain", apply = () =>
            {
                var restore = new List<Action>();
                foreach (Terrain t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                    if (t.drawTreesAndFoliage) { t.drawTreesAndFoliage = false; restore.Add(() => t.drawTreesAndFoliage = true); }
                return () => restore.ForEach(r => r());
            }},
            new Step { label = "sans_decalques", apply = () =>
            {
                var restore = new List<Action>();
                foreach (DecalProjector d in UnityEngine.Object.FindObjectsByType<DecalProjector>(FindObjectsSortMode.None))
                    if (d.enabled) { d.enabled = false; restore.Add(() => d.enabled = true); }
                return () => restore.ForEach(r => r());
            }},
            new Step { label = "terrain_shader_URP_standard", apply = () =>
            {
                Shader stock = Shader.Find("Universal Render Pipeline/Terrain/Lit");
                if (stock == null) return () => { };
                var mat = new Material(stock);
                var restore = new List<Action>();
                foreach (Terrain t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                { Material was = t.materialTemplate; t.materialTemplate = mat; restore.Add(() => t.materialTemplate = was); }
                return () => { restore.ForEach(r => r()); UnityEngine.Object.Destroy(mat); };
            }},
            new Step { label = "sans_terrain", apply = () =>
            {
                var restore = new List<Action>();
                foreach (Terrain t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                    if (t.drawHeightmap) { t.drawHeightmap = false; restore.Add(() => t.drawHeightmap = true); }
                return () => restore.ForEach(r => r());
            }},
        };
    }

    static bool UsesShader(Renderer r, string part)
    {
        foreach (Material m in r.sharedMaterials)
            if (m != null && m.shader != null && m.shader.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    static Action DisableRenderers(Predicate<Renderer> which)
    {
        var restore = new List<Renderer>();
        foreach (Renderer r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.enabled && which(r)) { r.enabled = false; restore.Add(r); }
        return () => { foreach (Renderer r in restore) if (r != null) r.enabled = true; };
    }

    static IEnumerator Sweep()
    {
        running = true;
        Camera cam = Camera.main;
        string dir = Path.Combine(BugReportStore.BugsDirectory, "SONDE-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        string context = Describe(cam);

        var thumbs = new List<Texture2D>();
        var rows = new StringBuilder();
        float reference = -1f;
        List<Step> steps = BuildSteps(cam);
        for (int i = 0; i < steps.Count; i++)
        {
            Step s = steps[i];
            Action restore = null;
            try { restore = s.apply(); }
            catch (Exception e) { rows.AppendLine($"| {i} | {s.label} | erreur : {e.Message} | |"); continue; }

            yield return null;   // let the change reach a rendered frame
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            try { restore?.Invoke(); } catch (Exception e) { Debug.LogWarning($"[RenderProbe] restauration {s.label} : {e.Message}"); }

            File.WriteAllBytes(Path.Combine(dir, $"{i:00}_{s.label}.png"), shot.EncodeToPNG());
            float mean = MeanLuminance(shot, out float whiteShare);
            if (reference < 0f) reference = mean;
            rows.AppendLine($"| {i} | {s.label} | {mean:F3} | {(reference > 0f ? (mean - reference) / reference * 100f : 0f):+0;-0;0} % | {whiteShare * 100f:F1} % |");
            thumbs.Add(Shrink(shot));
            UnityEngine.Object.Destroy(shot);
            yield return null;
        }

        File.WriteAllBytes(Path.Combine(dir, "planche.png"), Sheet(thumbs).EncodeToPNG());
        foreach (Texture2D t in thumbs) UnityEngine.Object.Destroy(t);

        var md = new StringBuilder();
        md.AppendLine($"# Sonde de rendu — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        md.AppendLine();
        md.AppendLine($"Planche : `planche.png` ({SheetColumns} colonnes, dans l'ordre du tableau). Le système dont la coupure fait le plus baisser la part de blanc est le suspect.");
        md.AppendLine();
        md.AppendLine("| # | Système coupé | Luminosité moyenne | Écart / référence | Pixels quasi blancs |");
        md.AppendLine("|---|---|---|---|---|");
        md.Append(rows);
        md.AppendLine();
        md.AppendLine("## Rendu sous le centre (référence)");
        md.Append(context);
        File.WriteAllText(Path.Combine(dir, "sonde.md"), md.ToString());
        Debug.Log($"[RenderProbe] Sonde terminée : {dir}");
        NotificationManager.Instance?.ShowNotification("Sonde de rendu terminée", NotificationType.Info);
        running = false;
    }

    static float MeanLuminance(Texture2D t, out float whiteShare)
    {
        Color32[] px = t.GetPixels32();
        double sum = 0; int white = 0; int step = Mathf.Max(1, px.Length / 200000);
        int n = 0;
        for (int i = 0; i < px.Length; i += step, n++)
        {
            float l = (0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b) / 255f;
            sum += l;
            if (l > 0.94f) white++;
        }
        whiteShare = n > 0 ? (float)white / n : 0f;
        return n > 0 ? (float)(sum / n) : 0f;
    }

    static Texture2D Shrink(Texture2D src)
    {
        int h = Mathf.Max(1, Mathf.RoundToInt(ThumbWidth * (float)src.height / src.width));
        RenderTexture rt = RenderTexture.GetTemporary(ThumbWidth, h, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(src, rt);
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var t = new Texture2D(ThumbWidth, h, TextureFormat.RGB24, false);
        t.ReadPixels(new Rect(0, 0, ThumbWidth, h), 0, 0);
        t.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        return t;
    }

    static Texture2D Sheet(List<Texture2D> thumbs)
    {
        int w = ThumbWidth, h = thumbs.Count > 0 ? thumbs[0].height : 1;
        int rowsCount = Mathf.Max(1, Mathf.CeilToInt(thumbs.Count / (float)SheetColumns));
        const int gap = 6;
        var sheet = new Texture2D(SheetColumns * (w + gap), rowsCount * (h + gap), TextureFormat.RGB24, false);
        var fill = new Color32[sheet.width * sheet.height];
        for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(20, 20, 20, 255);
        sheet.SetPixels32(fill);
        for (int i = 0; i < thumbs.Count; i++)
        {
            int col = i % SheetColumns, row = i / SheetColumns;
            int x = col * (w + gap), y = sheet.height - (row + 1) * (h + gap);   // first image top-left
            sheet.SetPixels(x, y, w, Mathf.Min(h, thumbs[i].height), thumbs[i].GetPixels(0, 0, w, Mathf.Min(h, thumbs[i].height)));
        }
        sheet.Apply();
        return sheet;
    }
}

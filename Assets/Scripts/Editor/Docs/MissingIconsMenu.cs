using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Claudius.EditorTools.Lore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Missing item icons (plan C3):
/// - « Icônes manquantes »: every known item id (<see cref="IconCoverage.KnownIds"/>) whose icon only
///   comes from a fallback (automatic render, substitute, category) is listed in the « À générer »
///   section of .claude-docs/reference/IMAGE_REQUESTS.md, one ChatGPT-ready line per icon (ids
///   sharing a family icon share a line), and duplicated I-numbers in the file are renumbered.
/// - « Icônes de secours (rendu 3D) »: for each icon with a 3D model below and no drawn icon yet, a
///   256 px render on a transparent background (temporary additive scene, own layer, camera and lights;
///   the open scenes are never touched) saved as Assets/UI/Icons/Auto/Icon_X_auto.png, then the icon library is rebuilt.
///   A drawn Icon_X.png always wins over its render (<see cref="ItemIconLibrary.Get"/>).
/// Third-party packs may be absent on this machine (not versioned): their prefabs are skipped.
/// </summary>
public static class MissingIconsMenu
{
    const string MenuRoot = "Tools/Claudius/Docs/";
    const string IconFolder = "Assets/UI/Icons";
    const string AutoFolder = "Assets/UI/Icons/Auto";
    const int AutoSize = 256;
    const int SuperSample = 2;

    const string SectionTitle = "## À générer (outil « Icônes manquantes »)";
    const string SectionAnchor = "## Concepts de lieux";

    /// <summary>Subjects for ChatGPT, by icon name (English, the style line comes once above the table).</summary>
    static readonly Dictionary<string, string> Subjects = new Dictionary<string, string>
    {
        { "Icon_Firewood", "a bundle of firewood sticks tied with a rope" },
        { "Icon_FoodSack", "a tied canvas food sack with roots and fruit peeking out" },
        { "Icon_Herbs", "a bunch of dried medicinal herbs tied with twine" },
        { "Icon_Infusion", "a small clay cup of herbal infusion with a cloth tea sachet beside it" },
        { "Icon_Relic", "a weathered ancient stone relic fragment with faint carved symbols" },
        { "Icon_Branch", "a single gnarled wooden branch" },
        { "Icon_Fiber", "a coil of twisted plant-fiber cord" },
        { "Icon_FlintStone", "a raw flint nodule with a freshly knapped sharp edge" },
        { "Icon_Resin", "a lump of golden amber tree resin on a leaf" },
        { "Icon_Bandage", "a rolled linen bandage" },
        { "Icon_Poultice", "an herbal poultice wrapped in a broad leaf, tied with string" },
        { "Icon_Leather", "a folded piece of tanned brown leather" },
        { "Icon_ArrowIron", "an arrow with a forged iron broadhead" },
        { "Icon_Stone", "two rounded grey river stones, one smooth, one rougher" },
        { "Icon_StoneFlake", "a sharp grey stone flake knapped from a pebble, thin translucent cutting edge" },
        { "Icon_ArrowFlake", "an arrow with a rough grey stone-flake point lashed with plant fibre" },
        { "Icon_Campfire", "a small campfire of crossed logs in a ring of stones with a modest flame" },
        { "Icon_Bottle", "a small corked glass bottle" },
        { "Icon_Hammer", "a blacksmith hammer with a wooden handle" },
        { "Icon_Axe", "a wood axe with a worn wooden handle" },
        { "Icon_Pickaxe", "an iron pickaxe with a worn hardwood handle" },
        { "Icon_Basket", "a woven wicker basket" },
        { "Icon_Bucket", "a wooden bucket with iron hoops" },
        { "Icon_Plank", "a few rough wooden planks" },
    };

    /// <summary>Icons that can be rendered from a 3D model (first prefab found wins).</summary>
    static readonly Dictionary<string, string[]> Models = new Dictionary<string, string[]>
    {
        { "Icon_Firewood", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/Firewood_01.prefab", "Assets/Prefabs/Props/Rustic/Prop_Firewood.prefab" } },
        { "Icon_FoodSack", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/Bag_01.prefab" } },
        { "Icon_Basket", new[] { "Assets/project/3D model Pack Baskets/Prefabs/light/Basket_01_light.prefab" } },
        { "Icon_Hammer", new[] { "Assets/Alstra Infinite/Tool Set - PolyPack/Prefabs/HammerV1.prefab", "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/Hammer_001.prefab" } },
        { "Icon_Axe", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/Axe_01.prefab", "Assets/Alstra Infinite/Tool Set - PolyPack/Prefabs/AxeV1.prefab" } },
        { "Icon_Pickaxe", new[] { "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/Pickaxe.prefab", "Assets/Alstra Infinite/Tool Set - PolyPack/Prefabs/PickAxeV1.prefab" } },
        { "Icon_Plank", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/WoodPlank_01.prefab" } },
        { "Icon_Bucket", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/Bucket_01.prefab" } },
        { "Icon_Bottle", new[] { "Assets/LowPolyMedievalPropsLite/Prefabs/Bottle_01.prefab" } },
        { "Icon_Infusion", new[] { "Assets/APOO_GLB_bottle/GLB_prefab/GLB_Bottle_Labeled_S_01.prefab" } },
        { "Icon_Campfire", new[] { "Assets/Prefabs/World/Campfire/Campfire.prefab" } },
        { "Icon_Stone", new[] { "Assets/Prefabs/Props/Nature/RealStone_1.prefab" } },
    };

    // ───────────────────────── Report + IMAGE_REQUESTS.md ─────────────────────────

    [MenuItem(MenuRoot + "Icônes manquantes", priority = 3)]
    public static void Report()
    {
        ItemIconLibrary.Invalidate();
        SortedDictionary<string, string> ids = IconCoverage.KnownIds();

        // Wanted icon -> ids; ids with no wanted icon (category only) get their own line.
        var byIcon = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var categoryOnly = new List<KeyValuePair<string, UIIcons.IconResolution>>();
        int fallbacks = 0, autos = 0;
        foreach (KeyValuePair<string, string> kv in ids)
        {
            UIIcons.IconResolution r = UIIcons.Resolve(kv.Key);
            if (r.IsAuto) autos++;
            if (r.wanted != null && ItemIconLibrary.HasDrawn(r.wanted)) continue;
            fallbacks++;
            if (r.wanted == null) { categoryOnly.Add(new KeyValuePair<string, UIIcons.IconResolution>(kv.Key, r)); continue; }
            if (!byIcon.TryGetValue(r.wanted, out List<string> list)) byIcon[r.wanted] = list = new List<string>();
            list.Add(kv.Key);
        }

        string section = BuildSection(ids, byIcon, categoryOnly, fallbacks);
        string path = DocPath;
        if (!File.Exists(path)) { Debug.LogError("[Icons] Fichier introuvable : " + path); return; }
        string text = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        text = ReplaceSection(text, section);
        int renumbered;
        text = RenumberDuplicates(text, out renumbered);
        File.WriteAllText(path, text, new UTF8Encoding(false));

        Debug.Log($"[Icons] {ids.Count} id(s) connus, {fallbacks} sans icône dessinée ({autos} avec un rendu 3D), " +
                  $"{byIcon.Count + categoryOnly.Count} ligne(s) « À générer » ; {renumbered} numéro(s) en double corrigé(s). -> {path}");
    }

    static string DocPath =>
        Path.Combine(Directory.GetParent(Application.dataPath).FullName, ".claude-docs", "reference", "IMAGE_REQUESTS.md");

    static string BuildSection(SortedDictionary<string, string> ids, SortedDictionary<string, List<string>> byIcon,
                               List<KeyValuePair<string, UIIcons.IconResolution>> categoryOnly, int fallbacks)
    {
        var sb = new StringBuilder();
        sb.Append(SectionTitle).Append("\n\n");
        sb.Append("> Section **réécrite** par `Tools/Claudius/Docs/Icônes manquantes` (").Append(DateTime.Now.ToString("yyyy-MM-dd"))
          .Append(") : ne pas l'éditer à la main.\n");
        sb.Append("> ").Append(ids.Count).Append(" identifiants connus (catalogues, recettes, boutiques générées, sauvegardes), ")
          .Append(fallbacks).Append(" sans icône dessinée. En attendant, le jeu montre un rendu 3D (`_auto`), une icône proche ou l'icône de la catégorie.\n");
        sb.Append("> Déposer `Icon_X.png` (256×256, fond transparent) dans `Assets/UI/Icons/`, puis `Tools/Claudius/Dev/De-sci-fi/4`.\n\n");
        sb.Append("Style commun (à coller avant chaque sujet) : *single game inventory icon, transparent background, no text, realistic hand-painted look, ")
          .Append("natural desaturated colors, soft top-left lighting, subtle dark outline, 3/4 view, grounded low-tech frontier survival game, no sci-fi, no glow.*\n\n");

        if (byIcon.Count == 0 && categoryOnly.Count == 0)
        {
            sb.Append("Aucune icône manquante.\n\n");
            return sb.ToString();
        }

        sb.Append("| # | Icône | Sujet (ChatGPT) | Montrée en attendant | Identifiants |\n|---|---|---|---|---|\n");
        int n = 1;
        foreach (KeyValuePair<string, List<string>> kv in byIcon)
        {
            string subject = Subjects.TryGetValue(kv.Key, out string s) ? s : "an item called « " + Humanize(kv.Key) + " »";
            string shown = UIIcons.Resolve(kv.Value[0]).resolved ?? "-";
            sb.Append($"| M{n++} | `{kv.Key}` | {subject} | `{shown}` | {Ids(kv.Value)} |\n");
        }
        foreach (KeyValuePair<string, UIIcons.IconResolution> kv in categoryOnly)
        {
            string name = ConsumableCatalog.DisplayName(kv.Key);
            sb.Append($"| M{n++} | `Icon_{Pascal(kv.Key)}` | a rustic item called « {name} » (invented by a shopkeeper; pick a fitting low-tech object) | `{kv.Value.resolved ?? "-"}` | `{kv.Key}` |\n");
        }
        sb.Append("\nLes objets inventés (dernières lignes) peuvent aussi recevoir une règle de famille dans `UIIcons.Convention` plutôt qu'une icône propre.\n\n");
        return sb.ToString();
    }

    static string Ids(List<string> ids)
    {
        const int Max = 8;
        var shown = new List<string>();
        for (int i = 0; i < ids.Count && i < Max; i++) shown.Add("`" + ids[i] + "`");
        return string.Join(", ", shown) + (ids.Count > Max ? $" (+{ids.Count - Max})" : "");
    }

    static string Humanize(string iconName) => iconName.StartsWith("Icon_") ? iconName.Substring(5) : iconName;

    static string Pascal(string id)
    {
        var sb = new StringBuilder();
        foreach (string part in id.Split('_'))
            if (part.Length > 0) sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
        return sb.ToString();
    }

    /// <summary>Replaces the generated section (title to the next « ## »), or inserts it before the concepts.</summary>
    static string ReplaceSection(string text, string section)
    {
        int start = text.IndexOf(SectionTitle, StringComparison.Ordinal);
        if (start >= 0)
        {
            int end = text.IndexOf("\n## ", start + SectionTitle.Length, StringComparison.Ordinal);
            end = end < 0 ? text.Length : end + 1;
            return text.Substring(0, start) + section + text.Substring(end);
        }
        int anchor = text.IndexOf(SectionAnchor, StringComparison.Ordinal);
        if (anchor < 0) return text.TrimEnd('\n') + "\n\n" + section;
        return text.Substring(0, anchor) + section + text.Substring(anchor);
    }

    static readonly Regex IRow = new Regex(@"^\|\s*(✅\s*)?I(\d+)\b", RegexOptions.Multiline);

    /// <summary>A table row « | I30 ... » whose number was already used above gets the next free number.</summary>
    static string RenumberDuplicates(string text, out int count)
    {
        var used = new HashSet<int>();
        int max = 0;
        foreach (Match m in IRow.Matches(text)) max = Math.Max(max, int.Parse(m.Groups[2].Value));
        int changed = 0;
        string result = IRow.Replace(text, m =>
        {
            int n = int.Parse(m.Groups[2].Value);
            if (used.Add(n)) return m.Value;
            int fresh = ++max;
            used.Add(fresh);
            changed++;
            return m.Value.Substring(0, m.Groups[2].Index - m.Index) + fresh;
        });
        count = changed;
        return result;
    }

    // ───────────────────────── Automatic 3D renders ─────────────────────────

    /// <summary>
    /// Rewritten 2026-12-15 (BACKLOG): no PreviewRenderUtility (it crashed the editor, FATAL « GetManagerFromContext:
    /// RenderSettings is NULL ») and no SubmitRenderRequest. A temporary additive scene holds the model far below the
    /// world on a free layer, with its own camera and lights culled to that layer; Camera.Render draws into a
    /// RenderTexture; the scene is closed before any PNG is imported. The open scenes are never modified.
    /// Asks for a confirmation first: run it by hand (scene saved), never from an automation.
    /// </summary>
    [MenuItem(MenuRoot + "Icônes de secours (rendu 3D)", priority = 4)]
    public static void BakeAutoIcons()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Icons] Pas en Play."); return; }
        if (!EditorUtility.DisplayDialog("Icônes de secours (rendu 3D)",
                "Rend les modèles 3D des icônes manquantes dans une scène temporaire (les scènes ouvertes ne sont pas modifiées).\n\n" +
                "Sauvegardez la scène avant : l'ancien outil avait fait planter l'éditeur.", "Rendre", "Annuler"))
            return;
        Directory.CreateDirectory(AutoFolder);
        int skipped = 0, absent = 0;
        var pngs = new Dictionary<string, byte[]>();
        int layer = FreeLayer();
        Scene active = SceneManager.GetActiveScene();
        Scene temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(active);   // the new scene must not become the active one
        try
        {
            Rig rig = BuildRig(temp, layer);
            foreach (KeyValuePair<string, string[]> kv in Models)
            {
                if (File.Exists($"{IconFolder}/{kv.Key}.png")) { skipped++; continue; }   // a drawn icon exists
                GameObject prefab = null;
                foreach (string path in kv.Value)
                    if ((prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path)) != null) break;
                if (prefab == null) { absent++; continue; }
                byte[] png = BakeOne(rig, temp, layer, prefab);
                if (png != null) pngs[$"{AutoFolder}/{kv.Key}{ItemIconLibrary.AutoSuffix}.png"] = png;
            }
        }
        finally
        {
            EditorSceneManager.CloseScene(temp, true);
        }
        foreach (KeyValuePair<string, byte[]> kv in pngs) WriteSprite(kv.Key, kv.Value);
        int baked = pngs.Count;
        Debug.Log(DesciMigrationMenu.BuildIconLibrary());
        ItemIconLibrary.Invalidate();
        Debug.Log($"[Icons] {baked} rendu(s) 3D dans {AutoFolder} ; {skipped} déjà dessinée(s) ; {absent} sans modèle sur cette machine.");
    }

    /// <summary>Far below the world: nothing of the open scenes in the frame, whatever the layers.</summary>
    static readonly Vector3 StudioOrigin = new Vector3(0f, -5000f, 0f);

    class Rig { public Camera camera; }

    /// <summary>An unnamed user layer (the renders see only it), else the last one.</summary>
    static int FreeLayer()
    {
        for (int i = 31; i >= 8; i--)
            if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) return i;
        return 31;
    }

    static Rig BuildRig(Scene scene, int layer)
    {
        var camGo = new GameObject("IconCamera");
        SceneManager.MoveGameObjectToScene(camGo, scene);
        camGo.layer = layer;
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.cullingMask = 1 << layer;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.fieldOfView = 25f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        AddLight(scene, layer, "Key", 1.25f, Quaternion.Euler(40f, -40f, 0f));
        AddLight(scene, layer, "Fill", 0.6f, Quaternion.Euler(-20f, 140f, 0f));
        return new Rig { camera = cam };
    }

    static void AddLight(Scene scene, int layer, string name, float intensity, Quaternion rotation)
    {
        var go = new GameObject("Icon" + name + "Light");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.layer = layer;
        go.transform.SetPositionAndRotation(StudioOrigin, rotation);
        var light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = Color.white;
        light.shadows = LightShadows.None;
        light.cullingMask = 1 << layer;
    }

    /// <summary>Renders <paramref name="prefab"/> to a transparent PNG (black / white backgrounds give the alpha), or null.</summary>
    static byte[] BakeOne(Rig rig, Scene scene, int layer, GameObject prefab)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        try
        {
            go.transform.position = StudioOrigin;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true)) ps.gameObject.SetActive(false);
            foreach (Light l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
            Bounds b = RendererBounds(go);
            if (b.size == Vector3.zero) return null;

            Camera cam = rig.camera;
            Vector3 dir = Quaternion.Euler(28f, -35f, 0f) * Vector3.back;
            float radius = b.extents.magnitude;
            float distance = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.08f;
            cam.transform.position = b.center + dir * distance;
            cam.transform.LookAt(b.center);
            cam.nearClipPlane = Mathf.Max(0.01f, distance - radius * 2f);
            cam.farClipPlane = distance + radius * 2f;

            int size = AutoSize * SuperSample;
            Color[] onBlack = RenderOn(cam, Color.black, size);
            Color[] onWhite = RenderOn(cam, Color.white, size);
            Texture2D icon = Compose(onBlack, onWhite, size);
            byte[] png = icon.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(icon);
            return png;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    /// <summary>Writes the PNG and imports it as an uncompressed sprite with transparency.</summary>
    static void WriteSprite(string file, byte[] png)
    {
        File.WriteAllBytes(file, png);
        AssetDatabase.ImportAsset(file);
        if (AssetImporter.GetAtPath(file) is TextureImporter importer)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }

    static Color[] RenderOn(Camera cam, Color background, int size)
    {
        var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previous = RenderTexture.active;
        try
        {
            cam.backgroundColor = background;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
            tex.Apply(false);
            Color[] pixels = tex.GetPixels();
            UnityEngine.Object.DestroyImmediate(tex);
            return pixels;
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    /// <summary>Alpha from the black / white difference, colour un-premultiplied, then 2×2 downsampled.</summary>
    static Texture2D Compose(Color[] black, Color[] white, int size)
    {
        int outSize = size / SuperSample;
        var result = new Texture2D(outSize, outSize, TextureFormat.RGBA32, false);
        var pixels = new Color[outSize * outSize];
        for (int y = 0; y < outSize; y++)
        for (int x = 0; x < outSize; x++)
        {
            float r = 0f, g = 0f, bl = 0f, a = 0f;
            for (int sy = 0; sy < SuperSample; sy++)
            for (int sx = 0; sx < SuperSample; sx++)
            {
                int i = (y * SuperSample + sy) * size + (x * SuperSample + sx);
                Color k = black[i], w = white[i];
                float alpha = Mathf.Clamp01(1f - ((w.r - k.r) + (w.g - k.g) + (w.b - k.b)) / 3f);
                r += k.r; g += k.g; bl += k.b; a += alpha;   // premultiplied (the render on black)
            }
            float n = SuperSample * SuperSample;
            a /= n;
            pixels[y * outSize + x] = a > 0.001f ? new Color(r / n / a, g / n / a, bl / n / a, a) : Color.clear;
        }
        result.SetPixels(pixels);
        result.Apply(false);
        return result;
    }

    static Bounds RendererBounds(GameObject go)
    {
        var bounds = new Bounds();
        bool any = false;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return any ? bounds : new Bounds(go.transform.position, Vector3.zero);
    }
}

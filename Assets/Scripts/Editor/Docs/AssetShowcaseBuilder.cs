using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Docs
{
    /// <summary>
    /// Builds Assets/Scenes/AssetShowcase.unity: every prefab of the project on a flat ground, one aisle per theme
    /// (AssetShowcaseRules), each with a label (name, pack, and a pink flag when a material is not URP), plus a board
    /// of the item icons. Re-runnable; the scene is generated and not versioned. Packs missing on this machine are
    /// skipped and reported by a sign. The scene is built additively and closed: the open scene is left untouched.
    /// </summary>
    public static class AssetShowcaseBuilder
    {
        const string MenuRoot = "Tools/Claudius/Docs/";
        const string BuildItem = MenuRoot + "Construire la scène vitrine";
        const string StaleItem = MenuRoot + "Scène vitrine (à reconstruire)";
        const float LabelStrip = 1.7f;
        const int LabelFontSize = 48;

        static readonly Color LabelColor = new Color(0.95f, 0.95f, 0.92f);
        static readonly Color PinkColor = new Color(1f, 0.25f, 0.75f);
        static readonly Color MissingColor = new Color(1f, 0.45f, 0.2f);
        static readonly Color TitleColor = new Color(1f, 0.85f, 0.4f);

        class Item
        {
            public string path, name, pack, theme;
        }

        class Stats
        {
            public int placed, failed, noRenderer, nonUrp, missingMesh;
            public readonly Dictionary<string, int> perTheme = new Dictionary<string, int>();
            public readonly Dictionary<string, int> nonUrpPerPack = new Dictionary<string, int>();
            public readonly List<string> unsorted = new List<string>();
            public readonly List<string> missingPacks = new List<string>();
            public readonly List<string> missingPackLabels = new List<string>();
            public readonly List<string> errors = new List<string>();
            public readonly List<string> broken = new List<string>();
            public readonly List<string> hidden = new List<string>();
        }

        // ------------------------------------------------------------------ menus

        [MenuItem(BuildItem, priority = 60)]
        static void BuildMenu() { Build(); }

        [MenuItem(BuildItem, true)]
        static bool BuildValidate() { return !EditorApplication.isPlayingOrWillChangePlaymode; }

        // Unity cannot rename a menu entry: this second entry is only enabled (and ticked) while the showcase is stale.
        [MenuItem(StaleItem, priority = 61)]
        static void StaleMenu() { Build(); }

        [MenuItem(StaleItem, true)]
        static bool StaleValidate()
        {
            bool stale = AssetShowcaseState.IsStale;
            Menu.SetChecked(StaleItem, stale);
            return stale && !EditorApplication.isPlayingOrWillChangePlaymode;
        }

        [MenuItem(MenuRoot + "Ouvrir la scène vitrine", priority = 62)]
        static void OpenMenu()
        {
            string path = AssetShowcaseRules.LoadOrCreate().scenePath;
            if (!File.Exists(path)) { Debug.LogWarning("[Docs] Scène vitrine absente : lancer d'abord « Construire la scène vitrine »."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }

        [MenuItem(MenuRoot + "Règles de la vitrine", priority = 63)]
        static void SelectRulesMenu()
        {
            AssetShowcaseRules rules = AssetShowcaseRules.LoadOrCreate();
            Selection.activeObject = rules;
            EditorGUIUtility.PingObject(rules);
        }

        // ------------------------------------------------------------------ build

        /// <summary>Regenerates the showcase scene. Returns a one-line summary (also logged).</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return Fail("impossible en mode Play.");
            AssetShowcaseRules rules = AssetShowcaseRules.LoadOrCreate();
            if (string.IsNullOrEmpty(rules.scenePath) || !rules.scenePath.EndsWith(".unity")) return Fail("scenePath invalide dans les règles.");

            var stats = new Stats();
            var allPrefabs = new List<string>();
            List<Item> items = Collect(rules, stats, allPrefabs);

            Scene previousActive = SceneManager.GetActiveScene();
            Scene scene = SceneManager.GetSceneByPath(rules.scenePath);
            bool reused = scene.IsValid() && scene.isLoaded;
            if (reused)
            {
                foreach (GameObject root in scene.GetRootGameObjects()) UnityEngine.Object.DestroyImmediate(root);
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            }

            bool saved = false;
            try
            {
                SceneManager.SetActiveScene(scene);
                Populate(scene, rules, items, stats);
                string dir = Path.GetDirectoryName(rules.scenePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                saved = EditorSceneManager.SaveScene(scene, rules.scenePath);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                stats.errors.Add("exception : " + e.Message);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                neutrals.Clear();
                shaderFlags.Clear();
                if (!reused)
                {
                    if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
            if (!saved) return Fail("la scène n'a pas pu être construite ou sauvée dans " + rules.scenePath + " (voir la console).");

            AssetShowcaseState.MarkBuilt(allPrefabs);
            string summary = Report(rules, stats);
            Debug.Log("[Docs] " + summary);
            return summary;
        }

        static string Fail(string why)
        {
            string message = "Scène vitrine non construite : " + why;
            Debug.LogError("[Docs] " + message);
            return message;
        }

        // ------------------------------------------------------------------ collect

        static List<Item> Collect(AssetShowcaseRules rules, Stats stats, List<string> allPrefabs)
        {
            foreach (AssetShowcaseRules.Pack pack in rules.packs)
            {
                if (pack == null || string.IsNullOrEmpty(pack.folder) || AssetDatabase.IsValidFolder(pack.folder.TrimEnd('/'))) continue;
                stats.missingPacks.Add(pack.label + "  (" + pack.folder + ")");
                stats.missingPackLabels.Add(pack.label);
            }

            var items = new List<Item>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || !seen.Add(path)) continue;
                allPrefabs.Add(path);
                if (rules.IsExcluded(path)) continue;
                string reason = rules.HiddenReason(path);
                if (reason != null) { stats.hidden.Add(path + " : " + reason); continue; }
                items.Add(MakeItem(rules, path));
            }

            var roots = new List<string>();
            foreach (string root in rules.modelRoots)
                if (!string.IsNullOrEmpty(root) && AssetDatabase.IsValidFolder(root.TrimEnd('/'))) roots.Add(root.TrimEnd('/'));
            if (roots.Count > 0)
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Model", roots.ToArray()))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!seen.Add(path) || rules.IsExcluded(path)) continue;
                    string reason = rules.HiddenReason(path);
                    if (reason != null) { stats.hidden.Add(path + " : " + reason); continue; }
                    items.Add(MakeItem(rules, path));
                }
            }

            items.Sort((a, b) =>
            {
                int c = string.Compare(a.pack, b.pack, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = EditorUtility.NaturalCompare(a.name, b.name);
                return c != 0 ? c : string.Compare(a.path, b.path, StringComparison.OrdinalIgnoreCase);
            });
            return items;
        }

        static Item MakeItem(AssetShowcaseRules rules, string path)
        {
            return new Item
            {
                path = path,
                name = Path.GetFileNameWithoutExtension(path),
                pack = rules.PackFor(path),
                theme = rules.ThemeFor(path)
            };
        }

        // ------------------------------------------------------------------ populate

        static void Populate(Scene scene, AssetShowcaseRules rules, List<Item> items, Stats stats)
        {
            var themeOrder = new List<string>(rules.themes);
            foreach (Item item in items)
                if (!themeOrder.Contains(item.theme) && item.theme != AssetShowcaseRules.UnsortedTheme) themeOrder.Add(item.theme);
            themeOrder.Remove(AssetShowcaseRules.UnsortedTheme);
            themeOrder.Add(AssetShowcaseRules.UnsortedTheme);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Transform aisles = new GameObject("Allées").transform;
            float z = 0f;
            float maxX = 20f;
            int done = 0;

            foreach (string theme in themeOrder)
            {
                List<Item> themed = items.FindAll(i => i.theme == theme);
                if (themed.Count == 0) continue;

                Transform aisle = new GameObject(theme + " (" + themed.Count + ")").transform;
                aisle.SetParent(aisles, false);
                Sign(aisle, font, theme + "\n" + themed.Count + " assets", new Vector3(-7f, 0f, z + LabelStrip), 1.1f, TitleColor, 3.2f);

                // Pass 1: instantiate and measure. Pass 2: lay the rows out (a row's label strip depends on its cells).
                var cells = new List<Cell>();
                foreach (Item item in themed)
                {
                    if ((done++ & 15) == 0)
                        EditorUtility.DisplayProgressBar("Scène vitrine", theme + " — " + item.name, (float)done / items.Count);

                    GameObject instance = Instantiate(item, scene, stats);
                    if (instance == null) continue;

                    Bounds bounds;
                    if (!TryBounds(instance, out bounds))
                    {
                        // UI, managers, pure logic: nothing to look at.
                        if (instance.GetComponentInChildren<ParticleSystem>(true) == null)
                        {
                            stats.noRenderer++;
                            UnityEngine.Object.DestroyImmediate(instance);
                            continue;
                        }
                        bounds = new Bounds(instance.transform.position + Vector3.up, Vector3.one * 2f);
                    }
                    cells.Add(MakeCell(item, instance, bounds, rules, stats));
                }

                float x = 0f;
                string lastPack = null;
                var row = new List<Cell>();
                foreach (Cell cell in cells)
                {
                    if (lastPack != null && lastPack != cell.item.pack && x > 0f) x += Mathf.Min(rules.packGap, Mathf.Max(0.6f, cell.w));
                    if (x > 0f && x + cell.w > rules.aisleLength)
                    {
                        z += PlaceRow(row, aisle, font, rules, z) + rules.cellPadding;
                        row.Clear();
                        x = 0f;
                    }
                    lastPack = cell.item.pack;
                    cell.x = x;
                    row.Add(cell);
                    x += cell.w + Mathf.Max(rules.cellPadding, cell.w * 0.12f);
                    maxX = Mathf.Max(maxX, x);
                }
                z += PlaceRow(row, aisle, font, rules, z);
                stats.placed += cells.Count;
                stats.perTheme[theme] = cells.Count;
                z += rules.aisleGap;
            }

            z += IconBoard(font, rules, new Vector3(0f, 0f, z + 3f), ref maxX) + 6f;

            Entrance(font, stats);
            Ground(maxX, z);
            Lighting(maxX);
        }

        class Cell
        {
            public Item item;
            public GameObject instance;
            public Bounds bounds;
            public float w, d, x, labelHeight;
            public bool small;
            public string text;
            public int lines;
            public Color color;
        }

        static Cell MakeCell(Item item, GameObject instance, Bounds bounds, AssetShowcaseRules rules, Stats stats)
        {
            var cell = new Cell { item = item, instance = instance, bounds = bounds };
            float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            cell.small = largest < rules.smallSize;
            float min = cell.small ? rules.smallMinCell : rules.minCell;
            cell.w = Mathf.Max(bounds.size.x, min);
            cell.d = Mathf.Max(bounds.size.z, cell.small ? min : Mathf.Min(min, 0.6f));

            string flag = MaterialFlag(instance);
            bool missingMesh = HasMissingMesh(instance);
            string broken = ExtraMaterials(instance);
            if (flag != null) { stats.nonUrp++; Count(stats.nonUrpPerPack, item.pack); }
            if (missingMesh) stats.missingMesh++;
            if (broken != null) stats.broken.Add(item.path + " : " + broken);
            if (item.theme == AssetShowcaseRules.UnsortedTheme) stats.unsorted.Add(item.path);

            Tame(instance, rules, broken == null);

            var lines = new List<string> { Shorten(item.name, 30), Shorten(item.pack, 30) };
            if (flag != null) lines.Add(flag);
            if (missingMesh) lines.Add("maillage manquant");
            if (broken != null) lines.Add("matériaux en trop");
            int longest = 1;
            foreach (string line in lines) longest = Mathf.Max(longest, line.Length);
            cell.text = string.Join("\n", lines.ToArray());
            cell.lines = lines.Count;
            cell.color = flag != null ? PinkColor : (missingMesh || broken != null ? MissingColor : LabelColor);
            // A character is about half as wide as the line is high: the longest line must fit the cell.
            cell.labelHeight = Mathf.Clamp(cell.w * 0.95f / (longest * 0.5f), rules.labelMinHeight, rules.labelMaxHeight);
            return cell;
        }

        /// <summary>Places one row at depth <paramref name="z"/>; returns the depth it takes (label strip + deepest cell).</summary>
        static float PlaceRow(List<Cell> row, Transform aisle, Font font, AssetShowcaseRules rules, float z)
        {
            if (row.Count == 0) return 0f;
            const float tilt = 55f;
            float strip = 0.25f, depth = 0f;
            float plinth = Mathf.Max(0f, rules.plinthHeight);
            foreach (Cell cell in row)
            {
                depth = Mathf.Max(depth, cell.d);
                // Labels of small props hang on the front of their plinth: they take no ground.
                if (cell.small && plinth > 0f) continue;
                strip = Mathf.Max(strip, cell.lines * cell.labelHeight * 1.2f * Mathf.Cos(tilt * Mathf.Deg2Rad) + 0.2f);
            }

            foreach (Cell cell in row)
            {
                float cx = cell.x + cell.w * 0.5f, cz = z + strip + cell.d * 0.5f;
                float lift = cell.small ? plinth : 0f;
                cell.instance.transform.position += new Vector3(cx - cell.bounds.center.x, lift - cell.bounds.min.y, cz - cell.bounds.center.z);
                cell.instance.transform.SetParent(aisle, true);

                if (lift > 0f)
                {
                    GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    block.name = "Socle " + cell.item.name;
                    UnityEngine.Object.DestroyImmediate(block.GetComponent<Collider>());
                    block.transform.SetParent(aisle, false);
                    block.transform.position = new Vector3(cx, lift * 0.5f, cz);
                    block.transform.localScale = new Vector3(cell.w, lift, cell.d);
                    block.GetComponent<MeshRenderer>().sharedMaterial = Neutral(new Color(0.3f, 0.3f, 0.29f));
                    GameObjectUtility.SetStaticEditorFlags(block, StaticEditorFlags.BatchingStatic);
                    float fit = Mathf.Min(cell.labelHeight, lift * 0.8f / (cell.lines * 1.2f));
                    Label(aisle, font, cell.item.name, cell.text, new Vector3(cx, lift * 0.92f, cz - cell.d * 0.5f - 0.005f), fit, cell.color, rules.labelCullHeight, 0f);
                }
                else
                {
                    Label(aisle, font, cell.item.name, cell.text, new Vector3(cx, 0.03f, z + strip - 0.08f), cell.labelHeight, cell.color, rules.labelCullHeight, tilt);
                }
            }
            return strip + depth;
        }

        /// <summary>Renderers with more materials than sub-meshes ("Material count ... higher than sub mesh count"), or null.</summary>
        static string ExtraMaterials(GameObject go)
        {
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (r.sharedMaterials.Length > filter.sharedMesh.subMeshCount)
                    return r.name + " (" + r.sharedMaterials.Length + " matériaux pour " + filter.sharedMesh.subMeshCount + " sous-maillage(s))";
            }
            foreach (SkinnedMeshRenderer r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                if (r.sharedMaterials.Length > r.sharedMesh.subMeshCount)
                    return r.name + " (" + r.sharedMaterials.Length + " matériaux pour " + r.sharedMesh.subMeshCount + " sous-maillage(s))";
            }
            return null;
        }

        static GameObject Instantiate(Item item, Scene scene, Stats stats)
        {
            try
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(item.path);
                if (asset == null) { stats.failed++; stats.errors.Add(item.path + " : chargement impossible"); return null; }
                var instance = PrefabUtility.InstantiatePrefab(asset, scene) as GameObject;
                if (instance == null) { stats.failed++; stats.errors.Add(item.path + " : instanciation impossible"); return null; }
                instance.transform.position = Vector3.zero;
                return instance;
            }
            catch (Exception e)
            {
                stats.failed++;
                stats.errors.Add(item.path + " : " + e.Message);
                return null;
            }
        }

        static bool TryBounds(GameObject go, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                Bounds b = r.bounds;
                if (b.size == Vector3.zero) continue;
                if (!any) { bounds = b; any = true; } else bounds.Encapsulate(b);
            }
            // A stray far-away child must not blow the grid up.
            if (any && bounds.size.magnitude > 400f) bounds = new Bounds(go.transform.position, Vector3.one * 20f);
            return any;
        }

        static bool HasMissingMesh(GameObject go)
        {
            foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh == null) return true;
            foreach (SkinnedMeshRenderer s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (s.sharedMesh == null) return true;
            return false;
        }

        /// <summary>Null when every material renders under URP, else the text of the pink flag.</summary>
        static string MaterialFlag(GameObject go)
        {
            string worst = null;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null)
                    {
                        if (!(r is ParticleSystemRenderer) && worst == null) worst = "matériau manquant / rose";
                        continue;
                    }
                    string flag = ShaderFlag(m.shader);
                    if (flag == null) continue;
                    if (flag.StartsWith("Built-in")) return flag;
                    worst = flag;
                }
            }
            return worst;
        }

        static readonly Dictionary<Shader, string> shaderFlags = new Dictionary<Shader, string>();

        static string ShaderFlag(Shader shader)
        {
            if (shader == null) return "shader manquant / rose";
            string flag;
            if (shaderFlags.TryGetValue(shader, out flag)) return flag;
            flag = ComputeShaderFlag(shader);
            shaderFlags[shader] = flag;
            return flag;
        }

        static string ComputeShaderFlag(Shader shader)
        {
            string name = shader.name ?? "";
            if (name == "Hidden/InternalErrorShader") return "shader manquant / rose";
            if (name.StartsWith("HDRP/") || name.StartsWith("HDRenderPipeline/")) return "HDRP / rose";
            if (name.StartsWith("Universal Render Pipeline/") || name.StartsWith("Shader Graphs/") || name.StartsWith("Sprites/") ||
                name.StartsWith("UI/") || name.StartsWith("GUI/") || name.StartsWith("Skybox/") || name.StartsWith("TextMeshPro/")) return null;
            if (name == "Standard" || name == "Standard (Specular setup)" || name == "Autodesk Interactive" || name.StartsWith("Legacy Shaders/") ||
                name.StartsWith("Mobile/") || name.StartsWith("Nature/") || name.StartsWith("Particles/Standard")) return "Built-in / rose";

            // Unknown shader: URP only draws passes tagged for it (or untagged ones). Surface shaders have neither.
            int passes = shader.passCount;
            if (passes == 0) return null;
            var lightMode = new ShaderTagId("LightMode");
            bool legacy = false;
            for (int i = 0; i < passes; i++)
            {
                string mode = shader.FindPassTagValue(i, lightMode).name;
                if (string.IsNullOrEmpty(mode) || mode == "UniversalForward" || mode == "UniversalForwardOnly" || mode == "SRPDefaultUnlit" ||
                    mode == "UniversalGBuffer" || mode == "Universal2D") return null;
                if (mode == "ForwardBase" || mode == "ForwardAdd" || mode == "Deferred" || mode == "PrepassBase" || mode == "Vertex" ||
                    mode == "Forward" || mode == "GBuffer") legacy = true;
            }
            return legacy ? "Built-in / rose" : null;
        }

        /// <summary>Keeps the scene light and inert: no scripts, lights, cameras or sounds from the prefabs.</summary>
        static void Tame(GameObject instance, AssetShowcaseRules rules, bool canBatch)
        {
            if (rules.disableBehaviours)
            {
                foreach (Behaviour b in instance.GetComponentsInChildren<Behaviour>(true))
                {
                    if (b == null) continue;   // missing script
                    if (b is MonoBehaviour || b is Light || b is Camera || b is AudioSource || b is AudioListener || b is Animator) b.enabled = false;
                }
                foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic = true;
            }
            // Static batching is what logs "Material count ... higher than sub mesh count" on broken prefabs: leave those dynamic.
            if (canBatch && rules.markStatic && instance.GetComponentInChildren<SkinnedMeshRenderer>(true) == null &&
                instance.GetComponentInChildren<ParticleSystem>(true) == null)
            {
                foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
            }
        }

        // ------------------------------------------------------------------ signs, board, set dressing

        static TextMesh Text(Transform parent, Font font, string name, string text, float lineHeight, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mesh = go.AddComponent<TextMesh>();
            mesh.font = font;
            mesh.fontSize = LabelFontSize;
            mesh.characterSize = lineHeight * 10f / LabelFontSize;
            mesh.text = text;
            mesh.color = color;
            mesh.anchor = TextAnchor.UpperCenter;
            mesh.alignment = TextAlignment.Center;
            var renderer = go.GetComponent<MeshRenderer>();
            if (font != null) renderer.sharedMaterial = font.material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return mesh;
        }

        /// <summary>Label in front of an asset: lying tilted on the ground, or upright (tilt 0) on the front of a plinth.</summary>
        static void Label(Transform parent, Font font, string assetName, string text, Vector3 position, float lineHeight, Color color, float cullHeight, float tilt)
        {
            TextMesh mesh = Text(parent, font, "Étiquette " + assetName, text, lineHeight, color);
            mesh.transform.position = position;
            mesh.transform.rotation = Quaternion.Euler(tilt, 0f, 0f);
            if (cullHeight > 0f)
            {
                var lod = mesh.gameObject.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(cullHeight, new Renderer[] { mesh.GetComponent<MeshRenderer>() }) });
                lod.RecalculateBounds();
            }
        }

        /// <summary>Standing sign: a post and an upright text.</summary>
        static void Sign(Transform parent, Font font, string text, Vector3 foot, float lineHeight, Color color, float top)
        {
            GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "Panneau";
            UnityEngine.Object.DestroyImmediate(post.GetComponent<Collider>());
            post.transform.SetParent(parent, false);
            post.transform.position = foot + Vector3.up * (top * 0.5f);
            post.transform.localScale = new Vector3(0.12f, top, 0.12f);
            post.GetComponent<MeshRenderer>().sharedMaterial = Neutral(new Color(0.25f, 0.2f, 0.15f));
            TextMesh mesh = Text(parent, font, "Texte " + text.Split('\n')[0], text, lineHeight, color);
            mesh.anchor = TextAnchor.LowerCenter;
            mesh.transform.position = foot + new Vector3(0f, top + 0.1f, 0f);
        }

        static void Entrance(Font font, Stats stats)
        {
            Transform entrance = new GameObject("Entrée").transform;
            string title = "VITRINE DES ASSETS — Claudius\n" + stats.placed + " assets, généré le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") +
                           "\nrose = matériau non URP (" + stats.nonUrp + ")";
            Sign(entrance, font, title, new Vector3(18f, 0f, -11f), 1.2f, TitleColor, 3.5f);

            float x = 0f;
            foreach (string label in stats.missingPackLabels)
            {
                Sign(entrance, font, Shorten(label, 28) + "\nabsent sur cette machine", new Vector3(x, 0f, -4f), 0.32f, MissingColor, 1.6f);
                x += 6.5f;
            }
        }

        /// <summary>Vertical board of the item icons (ItemIconLibrary). Returns the depth it takes on the ground.</summary>
        static float IconBoard(Font font, AssetShowcaseRules rules, Vector3 origin, ref float maxX)
        {
            Transform board = new GameObject("Objets du joueur (icônes)").transform;
            var library = Resources.Load<ItemIconLibrary>(ItemIconLibrary.ResourcePath);
            var entries = new List<ItemIconLibrary.Entry>();
            if (library != null)
                foreach (ItemIconLibrary.Entry e in library.icons)
                    if (e != null && e.sprite != null) entries.Add(e);
            entries.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));

            if (entries.Count == 0)
            {
                Sign(board, font, "Objets du joueur (icônes)\nItemIconLibrary absente ou vide", origin + new Vector3(8f, 0f, 0f), 0.6f, MissingColor, 2.5f);
                return 2f;
            }

            const float cell = 1.5f;
            int columns = Mathf.Max(1, rules.iconColumns);
            int rows = (entries.Count + columns - 1) / columns;
            float width = columns * cell, height = rows * cell;

            GameObject back = GameObject.CreatePrimitive(PrimitiveType.Cube);
            back.name = "Fond";
            UnityEngine.Object.DestroyImmediate(back.GetComponent<Collider>());
            back.transform.SetParent(board, false);
            back.transform.position = origin + new Vector3(width * 0.5f, 0.6f + height * 0.5f, 0.2f);
            back.transform.localScale = new Vector3(width + 0.6f, height + 0.6f, 0.15f);
            back.GetComponent<MeshRenderer>().sharedMaterial = Neutral(new Color(0.16f, 0.15f, 0.14f));

            for (int i = 0; i < entries.Count; i++)
            {
                int col = i % columns, row = i / columns;
                Vector3 center = origin + new Vector3((col + 0.5f) * cell, 0.6f + height - (row + 0.5f) * cell + 0.15f, 0f);
                var go = new GameObject(entries[i].name);
                go.transform.SetParent(board, false);
                go.transform.position = center;
                var sprite = go.AddComponent<SpriteRenderer>();
                sprite.sprite = entries[i].sprite;
                Vector3 size = entries[i].sprite.bounds.size;
                float largest = Mathf.Max(size.x, size.y, 0.0001f);
                go.transform.localScale = Vector3.one * (cell * 0.62f / largest);
                string caption = Shorten((entries[i].name ?? "").Replace("Icon_", ""), 18);
                TextMesh captionMesh = Text(board, font, "Nom " + entries[i].name, caption, 0.11f, LabelColor);
                captionMesh.transform.position = center + new Vector3(0f, -cell * 0.36f, -0.02f);
            }

            Sign(board, font, "Objets du joueur (icônes)\n" + entries.Count + " icônes", origin + new Vector3(-7f, 0f, 0f), 1.1f, TitleColor, 3.2f);
            maxX = Mathf.Max(maxX, width);
            return 3f;
        }

        static void Ground(float maxX, float maxZ)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Sol";
            float sizeX = maxX + 60f, sizeZ = maxZ + 60f;
            ground.transform.position = new Vector3(maxX * 0.5f - 4f, 0f, maxZ * 0.5f - 8f);
            ground.transform.localScale = new Vector3(sizeX / 10f, 1f, sizeZ / 10f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = Neutral(new Color(0.42f, 0.42f, 0.4f));
            GameObjectUtility.SetStaticEditorFlags(ground, StaticEditorFlags.BatchingStatic);
        }

        static void Lighting(float maxX)
        {
            var sun = new GameObject("Soleil neutre").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Color.white;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            RenderSettings.skybox = null;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.56f, 0.58f);
            RenderSettings.fog = false;

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.62f, 0.66f, 0.7f);
            camera.farClipPlane = 2000f;
            camera.transform.position = new Vector3(maxX * 0.5f, 45f, -40f);
            camera.transform.rotation = Quaternion.Euler(35f, 0f, 0f);
        }

        static readonly Dictionary<Color, Material> neutrals = new Dictionary<Color, Material>();

        static Material Neutral(Color color)
        {
            Material material;
            if (neutrals.TryGetValue(color, out material) && material != null) return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "Vitrine_" + ColorUtility.ToHtmlStringRGB(color) };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.05f);
            neutrals[color] = material;
            return material;
        }

        // ------------------------------------------------------------------ report

        static string Report(AssetShowcaseRules rules, Stats stats)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Scène vitrine — " + rules.scenePath + " — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine("Posés : " + stats.placed + " ; sans rendu (ignorés) : " + stats.noRenderer + " ; échecs : " + stats.failed +
                          " ; non URP : " + stats.nonUrp + " ; maillage manquant : " + stats.missingMesh + " ; assets cassés : " + stats.broken.Count +
                          " ; non posés : " + stats.hidden.Count);
            sb.AppendLine();
            sb.AppendLine("Par thème :");
            foreach (KeyValuePair<string, int> pair in stats.perTheme) sb.AppendLine("  " + pair.Value.ToString().PadLeft(5) + "  " + pair.Key);
            sb.AppendLine();
            sb.AppendLine("Non URP (rose) par pack :");
            foreach (KeyValuePair<string, int> pair in stats.nonUrpPerPack) sb.AppendLine("  " + pair.Value.ToString().PadLeft(5) + "  " + pair.Key);
            sb.AppendLine();
            sb.AppendLine("Packs absents sur cette machine (" + stats.missingPacks.Count + ") :");
            foreach (string pack in stats.missingPacks) sb.AppendLine("  " + pack);
            sb.AppendLine();
            sb.AppendLine("À classer (" + stats.unsorted.Count + ") — ajouter une règle dans " + AssetShowcaseRules.AssetPath + " :");
            foreach (string path in stats.unsorted) sb.AppendLine("  " + path);
            sb.AppendLine();
            sb.AppendLine("Assets cassés — plus de matériaux que de sous-maillages (" + stats.broken.Count + ") :");
            foreach (string line in stats.broken) sb.AppendLine("  " + line);
            sb.AppendLine();
            sb.AppendLine("Non posés, voir « hidden » dans les règles (" + stats.hidden.Count + ") :");
            foreach (string line in stats.hidden) sb.AppendLine("  " + line);
            sb.AppendLine();
            sb.AppendLine("Échecs (" + stats.errors.Count + ") :");
            foreach (string error in stats.errors) sb.AppendLine("  " + error);
            AssetShowcaseState.WriteReport(sb.ToString());

            return "Scène vitrine construite : " + stats.placed + " assets posés, " + stats.nonUrp + " non URP, " + stats.unsorted.Count +
                   " à classer, " + stats.broken.Count + " cassé(s), " + stats.missingPacks.Count + " pack(s) absent(s), " + stats.failed + " échec(s). Rapport : " + AssetShowcaseState.ReportFile;
        }

        static void Count(Dictionary<string, int> counts, string key)
        {
            int n;
            counts.TryGetValue(key, out n);
            counts[key] = n + 1;
        }

        static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
            return text.Substring(0, max - 1) + "…";
        }
    }
}

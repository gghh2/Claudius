using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Produit des copies URP (shader « Claudius/FoliageURP ») des matériaux de feuillage dont le
    /// shader ne rend pas correctement sous URP (shader graph HDRP « TerrainGrass » des
    /// TerrainSampleAssets, shader non supporté). Les matériaux sources ne sont jamais modifiés ;
    /// les copies sont mises à jour en place (GUID stable) à chaque génération.
    ///
    /// REFERENCE PALETTE: this converter is the source of truth for foliage colours. Every forest
    /// regen rewrites the FoliageURP materials with the values below (olive greens tuned for ACES,
    /// atmosphere pass 2026-12-13). Change colours here, not only in the .mat files, or the next
    /// regen reverts them.
    /// </summary>
    public static class FoliageMaterialConverter
    {
        // Shared olive palette: warm per-instance hue shift, brown-straw dry patches, strong value variation.
        private static readonly Color OliveHue = new Color(1f, 0.9f, 0.62f);
        private static readonly Color OliveDry = new Color(0.85f, 0.68f, 0.40f);
        private static readonly Color OliveLeaf = new Color(1.15f, 0.85f, 0.25f);
        private const float OliveBrightnessVariation = 0.4f;
        private const float MinDryAmount = 0.35f;

        public const string ShaderName = "Claudius/FoliageURP";
        private const string CopySuffix = "_FoliageURP";

        // Noms possibles de la texture de couleur selon les shaders sources.
        private static readonly string[] BaseMapNames = { "Texture2D_E1B0D043", "Base_Map", "_BaseMap", "_BaseColorMap", "_MainTex", "_Albedo" };
        private static readonly string[] CutoffNames = { "Alpha_Clip_Threshold", "_AlphaCutoff", "_Cutoff" };

        public static bool NeedsConversion(Material mat)
        {
            if (mat == null || mat.shader == null) return false;
            string name = mat.shader.name;
            if (name == ShaderName) return false;
            if (IsAlienPlant(mat)) return true; // URP Lit, mais converti pour le vent et le frôlement
            return name.Contains("TerrainGrass") || name.StartsWith("HDRP/") || name == "Hidden/InternalErrorShader" || !mat.shader.isSupported;
        }

        /// <summary>Matériaux du pack « Sci-fi ET plants » (feuilles et fleurs des alien_plant_ed_*).</summary>
        public static bool IsAlienPlant(Material mat)
        {
            if (mat == null) return false;
            string n = mat.name;
            return n.StartsWith("plants_base_mat") || n.StartsWith("blossom_mat");
        }

        public static bool AnyNeedsConversion(IEnumerable<Material> materials)
        {
            foreach (var m in materials) if (NeedsConversion(m)) return true;
            return false;
        }

        /// <summary>Retourne la copie URP du matériau (créée ou rafraîchie), ou le matériau tel quel s'il convient déjà.</summary>
        public static Material Convert(Material source, string folder, bool castShadows, bool isTerrainDetail)
        {
            if (!NeedsConversion(source)) return source;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning("[Vegetation] Shader " + ShaderName + " introuvable : matériau " + source.name + " laissé tel quel.");
                return source;
            }

            TerrainPrototypeBaker.EnsureFolder(folder);
            string path = folder + "/" + source.name + CopySuffix + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;
            if (created) mat = new Material(shader) { name = source.name + CopySuffix };
            else if (mat.shader != shader) mat.shader = shader;

            var baseMap = FindTexture(source);
            mat.SetTexture("_BaseMap", baseMap);
            mat.SetFloat("_Cutoff", FindFloat(source, CutoffNames, 0.45f));
            if (IsAlienPlant(source)) ApplyAlienLook(mat, source);
            else ApplyLook(mat, source.name);
            // Détails de terrain : fondu tramé avant la limite d'affichage + piétinement.
            mat.SetFloat("_DistanceFade", isTerrainDetail ? 1f : 0f);
            mat.SetFloat("_Trample", isTerrainDetail ? 1f : 0.25f);
            mat.SetFloat("_Brush", 1f); // s'écarte au passage (GrassTrampleSystem, canal alpha)
            mat.enableInstancing = true;
            mat.SetShaderPassEnabled("ShadowCaster", castShadows);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;

            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            if (baseMap == null) Debug.LogWarning("[Vegetation] Pas de texture de base trouvée sur " + source.name + ".");
            return mat;
        }

        private const string DetailSuffix = "_Detail";

        /// <summary>
        /// Copie « détail de terrain » d'un matériau déjà en FoliageURP (fondu tramé à distance,
        /// piétinement, pas d'ombre portée). Rafraîchie à chaque bake depuis la source (GUID conservé).
        /// Les copies issues de <see cref="Convert"/> sont déjà réglées et rendues telles quelles.
        /// </summary>
        public static Material DetailVariant(Material source, string folder)
        {
            if (source == null || source.shader == null || source.shader.name != ShaderName) return source;
            string sourcePath = AssetDatabase.GetAssetPath(source);
            if (sourcePath.StartsWith(folder + "/")) return source;

            TerrainPrototypeBaker.EnsureFolder(folder);
            string path = folder + "/" + source.name + DetailSuffix + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;
            if (created) mat = new Material(source) { name = source.name + DetailSuffix };
            else { mat.shader = source.shader; mat.CopyPropertiesFromMaterial(source); }

            mat.SetFloat("_DistanceFade", 1f);
            mat.SetFloat("_Trample", 1f);
            mat.SetFloat("_Brush", 1f);
            mat.enableInstancing = true;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;

            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        public const string JungleFoliagePath = "Assets/Models/Vegetation/Jungle/_Shared/Foliage.mat";

        /// <summary>
        /// Passe le feuillage partagé des prefabs Jungle (URP/Lit) sur FoliageURP pour lui donner
        /// du vent. Les noms de propriétés (_BaseMap, _BumpMap, _Cutoff, _BaseColor) sont communs :
        /// textures et découpe sont conservées. Les écorces restent en URP/Lit (troncs immobiles).
        /// Ré-exécutable ; retour arrière = remettre le shader « Universal Render Pipeline/Lit ».
        /// </summary>
        [MenuItem("Tools/Claudius/Vegetation/Apply Wind Shader To Jungle Foliage", priority = 60)]
        public static void ApplyToJungleFoliage()
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null) { Debug.LogWarning("[Vegetation] Shader " + ShaderName + " introuvable."); return; }
            // Feuillage partagé + tout matériau Jungle déjà passé sur FoliageURP (ex. prêles).
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Models/Vegetation/Jungle" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m != null && (path == JungleFoliagePath || m.shader == shader))
                {
                    ApplyJungleLook(m, shader);
                    SyncDetailWind(m);
                }
            }
            AssetDatabase.SaveAssets();
        }

        private static void ApplyJungleLook(Material mat, Shader shader)
        {

            var baseMap = mat.GetTexture("_BaseMap");
            var bump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
            float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;
            Color baseColor = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;

            mat.shader = shader;
            mat.SetTexture("_BaseMap", baseMap);
            mat.SetTexture("_BumpMap", bump);
            if (bump != null) mat.EnableKeyword("_NORMALMAP"); else mat.DisableKeyword("_NORMALMAP");
            mat.SetFloat("_Cutoff", cutoff);
            // Teinte olive par _BaseColor (l'atlas n'est pas retouché) : moins de vert fluo.
            mat.SetColor("_BaseColor", new Color(OliveLeaf.r, OliveLeaf.g, OliveLeaf.b, baseColor.a));
            mat.SetColor("_DryColor", OliveDry);
            mat.SetFloat("_DryAmount", MinDryAmount);
            mat.SetFloat("_Brightness", 0.82f);
            // Canopy leaves a little richer than the understory (ferns, gunnera, horsetail).
            mat.SetFloat("_Saturation", AssetDatabase.GetAssetPath(mat) == JungleFoliagePath ? 0.90f : 0.85f);
            mat.SetColor("_HueColor", OliveHue);
            mat.SetFloat("_HueAmount", 0.65f);
            mat.SetFloat("_BrightnessVariation", OliveBrightnessVariation);
            mat.SetFloat("_NormalUp", 0.25f);
            mat.SetFloat("_Translucency", 0.3f);
            mat.SetFloat("_AmbientBoost", 1.0f);
            mat.SetFloat("_DistanceFade", 0f);
            mat.SetFloat("_Trample", 0f);
            // Frôlement : sous-bois franc ; feuillage partagé des arbres plus raide (limité à 2,5 m dans le shader).
            mat.SetFloat("_Brush", AssetDatabase.GetAssetPath(mat) == JungleFoliagePath ? 0.6f : 1f);
            mat.SetFloat("_RootDarken", 0f);
            mat.SetFloat("_RootHeight", 1.5f);
            // Vent (F7 2026-12-17 : « rien ne bouge ») : 0,01 / 0,035 partout ne faisait que 2 à 3 cm sur une
            // fougère et ~10 cm en tête d'un géant, invisible. Le feuillage partagé des arbres garde une flexion
            // faible (troncs et branches immobiles : la feuille ne doit pas quitter sa branche) mais frémit plus ;
            // le sous-bois, entier sur ce shader et planté au pied, plie franchement (≈ fougères du terrain).
            JungleWind(AssetDatabase.GetAssetPath(mat), out float bend, out float flutter);
            mat.SetFloat("_WindStrength", bend);
            mat.SetFloat("_WindSpeed", 0.9f);
            mat.SetFloat("_Flutter", flutter);
            mat.SetFloat("_FlutterSpeed", 4.5f);
            mat.enableInstancing = true;
            mat.SetShaderPassEnabled("ShadowCaster", true);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            EditorUtility.SetDirty(mat);
        }

        // Flexion par mètre de hauteur et frémissement (m) des matériaux Jungle, à vent « 1 » (≈ 2,5 m/s).
        private static void JungleWind(string path, out float bend, out float flutter)
        {
            string file = System.IO.Path.GetFileNameWithoutExtension(path);
            if (path == JungleFoliagePath) { bend = 0.014f; flutter = 0.06f; }     // géants, palmiers, fougères arborescentes, buissons
            else if (file == "Understory") { bend = 0.05f; flutter = 0.03f; }      // fougères basses et hautes, crosses, mousses
            else if (file == "Horsetail") { bend = 0.04f; flutter = 0.025f; }      // prêles (tiges de 2-3 m)
            else if (file == "Gunnera") { bend = 0.03f; flutter = 0.045f; }        // grandes feuilles
            else { bend = 0.03f; flutter = 0.03f; }
        }

        // Copie « détail de terrain » déjà créée (Settings/Vegetation/Materials/<nom>_Detail.mat) : même vent
        // que sa source sans attendre le prochain bake (DetailVariant la recopie en entier à ce moment-là).
        private static void SyncDetailWind(Material source)
        {
            string path = "Assets/Settings/Vegetation/Materials/" + source.name + DetailSuffix + ".mat";
            var detail = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (detail == null || detail.shader != source.shader) return;
            detail.SetFloat("_WindStrength", source.GetFloat("_WindStrength"));
            detail.SetFloat("_WindSpeed", source.GetFloat("_WindSpeed"));
            detail.SetFloat("_Flutter", source.GetFloat("_Flutter"));
            detail.SetFloat("_FlutterSpeed", source.GetFloat("_FlutterSpeed"));
            EditorUtility.SetDirty(detail);
        }

        /// <summary>
        /// Plantes alien : couleurs d'origine gardées (pas de palette olive). Meshes minuscules (0,1 à
        /// 0,4 unité) agrandis x6 à x12 sur le terrain : flexion du vent forte par unité objet.
        /// L'émissif des fleurs n'était pas actif (mot-clé _EMISSION absent) : rien à garder.
        /// </summary>
        private static void ApplyAlienLook(Material mat, Material source)
        {
            Color baseColor = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : Color.white;
            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_HueColor", Color.white);
            mat.SetFloat("_HueAmount", 0.2f);
            mat.SetFloat("_BrightnessVariation", 0.25f);
            mat.SetColor("_DryColor", baseColor);
            mat.SetFloat("_DryAmount", 0f);
            mat.SetFloat("_Saturation", 1f);
            mat.SetFloat("_Brightness", 1f);
            mat.SetFloat("_Translucency", 0.3f);
            mat.SetFloat("_NormalUp", 0.3f);
            mat.SetFloat("_RootDarken", 0.2f);
            mat.SetFloat("_RootHeight", 0.05f);
            mat.SetFloat("_WindStrength", 0.3f);
            mat.SetFloat("_WindSpeed", 1.1f);
            mat.SetFloat("_Flutter", 0.02f);
            mat.SetFloat("_FlutterSpeed", 5f);
        }

        /// <summary>
        /// Passe les 4 prototypes générés alien_plant_ed_0*_URP_TR (arbres de terrain) sur des copies
        /// FoliageURP de leurs matériaux : vent et frôlement au passage. Relançable ; une régénération
        /// de la forêt fait la même chose (NeedsConversion reconnaît ces matériaux).
        /// Retour arrière : remettre les matériaux du pack sur les prefabs (ou supprimer les copies).
        /// </summary>
        [MenuItem("Tools/Claudius/Vegetation/Alien plants - FoliageURP (vent + frolement)", priority = 61)]
        public static void ConvertAlienPlantPrototypes()
        {
            const string folder = "Assets/Settings/Vegetation/Materials";
            int changed = 0;
            foreach (var guid in AssetDatabase.FindAssets("alien_plant_ed_ t:Prefab", new[] { "Assets/Prefabs/Vegetation/Generated" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith("_URP_TR.prefab")) continue;
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    bool dirty = false;
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            var converted = Convert(mats[i], folder, true, false);
                            if (converted != mats[i]) { mats[i] = converted; dirty = true; }
                        }
                        if (dirty) r.sharedMaterials = mats;
                    }
                    if (dirty) { PrefabUtility.SaveAsPrefabAsset(root, path); changed++; }
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
            foreach (Terrain t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None)) t.Flush();
            Debug.Log("[Vegetation] Plantes alien en FoliageURP : " + changed + " prefab(s) modifié(s).");
        }

        /// <summary>
        /// Palette « tropicale humide » réaliste : verts olive et profonds, taches sèches jaunâtres,
        /// pas de vert fluo (teintes < 1, saturation réduite, translucidité modérée).
        /// </summary>
        private static void ApplyLook(Material mat, string sourceName)
        {
            string n = sourceName.ToLowerInvariant();
            // Plants / heather by default: olive, slightly less yellow than tree leaves.
            Color healthy = new Color(1.05f, 0.85f, 0.30f);
            Color dry = OliveDry;
            float dryAmount = MinDryAmount, brightness = 0.95f, translucency = 0.3f, saturation = 0.78f;
            // Vent : flexion par unité de hauteur (brins souples, buissons raides) + frémissement.
            float bend = 0.06f, flutter = 0.015f;

            if (n.Contains("bush")) { bend = 0.025f; flutter = 0.02f; healthy = OliveLeaf; saturation = 0.85f; brightness = 0.82f; }
            if (n.Contains("dry")) { healthy = new Color(0.92f, 0.88f, 0.74f); dry = new Color(1.0f, 0.86f, 0.6f); dryAmount = 0.5f; translucency = 0.2f; saturation = 0.75f; brightness = 0.95f; bend = n.Contains("bush") ? bend : 0.1f; }
            else if (n.Contains("heather")) { translucency = 0.2f; bend = 0.04f; }
            // Herbes et fougères : olive de sous-bois (teinte 75-100°, réf. 08/09), saturation modérée.
            else if (n.Contains("fern")) { healthy = new Color(0.95f, 0.75f, 0.25f); translucency = 0.35f; bend = 0.05f; flutter = 0.02f; }
            else if (n.Contains("grass")) { healthy = new Color(0.90f, 0.78f, 0.25f); bend = 0.12f; }

            // Variation par instance : même décalage chaud (olive / jaune) pour toutes les plantes.
            mat.SetColor("_HueColor", OliveHue);
            mat.SetFloat("_HueAmount", 0.6f);
            mat.SetFloat("_BrightnessVariation", OliveBrightnessVariation);

            mat.SetFloat("_WindStrength", bend);
            mat.SetFloat("_Flutter", flutter);
            mat.SetFloat("_Saturation", saturation);
            mat.SetColor("_BaseColor", healthy);
            mat.SetColor("_DryColor", dry);
            mat.SetFloat("_DryAmount", dryAmount);
            mat.SetFloat("_Brightness", brightness);
            mat.SetFloat("_Translucency", translucency);
        }

        // Lecture des propriétés sérialisées : fonctionne même si le shader source ne compile pas
        // sous URP (Material.HasProperty serait alors faux pour tout).
        private static Texture FindTexture(Material source)
        {
            var saved = SavedTextures(source);
            foreach (var name in BaseMapNames)
                if (saved.TryGetValue(name, out var tex) && tex != null) return tex;
            foreach (var kv in saved)
            {
                string lower = kv.Key.ToLowerInvariant();
                if (kv.Value != null && (lower.Contains("base") || lower.Contains("albedo") || lower.Contains("main"))) return kv.Value;
            }
            return null;
        }

        private static float FindFloat(Material source, string[] names, float fallback)
        {
            var floats = new SerializedObject(source).FindProperty("m_SavedProperties.m_Floats");
            foreach (var name in names)
                for (int i = 0; floats != null && i < floats.arraySize; i++)
                {
                    var entry = floats.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue == name)
                        return Mathf.Clamp(entry.FindPropertyRelative("second").floatValue, 0.2f, 0.7f);
                }
            return fallback;
        }

        private static Dictionary<string, Texture> SavedTextures(Material source)
        {
            var result = new Dictionary<string, Texture>();
            var envs = new SerializedObject(source).FindProperty("m_SavedProperties.m_TexEnvs");
            for (int i = 0; envs != null && i < envs.arraySize; i++)
            {
                var entry = envs.GetArrayElementAtIndex(i);
                string key = entry.FindPropertyRelative("first").stringValue;
                var tex = entry.FindPropertyRelative("second.m_Texture").objectReferenceValue as Texture;
                if (!string.IsNullOrEmpty(key)) result[key] = tex;
            }
            return result;
        }
    }
}

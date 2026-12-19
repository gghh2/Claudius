using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Docs
{
    /// <summary>
    /// Ata Khani (Modular Sewer Props) : ses matériaux sont sur un shader maison Built-in (BRP_MaskMap) et
    /// sortent roses sous URP. Le pack fournit son équivalent URP (Shaders/URP_MaskMap.shadergraph) : on y bascule
    /// chaque matériau opaque en reportant les textures (albedo, mask map, normal map). Le matériau transparent des
    /// lampes (Cloth_Lights_Glass_Mat) passe en URP Lit transparent. Relançable : un matériau déjà en URP est laissé.
    /// Les autres packs demandés (Crates And Barrels, MedievalTavern, Blacksmith's Tools, Clay Pot, Baskets, Easy3D)
    /// sont déjà en URP (Lit ou AutodeskInteractive) : ce menu les vérifie seulement et le dit.
    /// </summary>
    public static class PackUrpConverter
    {
        const string AtaFolder = "Assets/Ata Khani/Modular Sewer Props";
        static readonly string[] CheckedFolders =
        {
            "Assets/Crates And Barrels Pack Volume 1 - Free Version", "Assets/MedievalTavernPack", "Assets/Project1",
            "Assets/3D Game Kit Clay Pot", "Assets/project/3D model Pack Baskets", "Assets/Easy3D",
        };

        [MenuItem("Tools/Claudius/Docs/Packs - convertir en URP (Ata Khani) et vérifier les autres", priority = 70)]
        public static void Convert()
        {
            int converted = 0, already = 0;
            var graph = AssetDatabase.LoadAssetAtPath<Shader>(AtaFolder + "/Shaders/URP_MaskMap.shadergraph");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!AssetDatabase.IsValidFolder(AtaFolder)) Debug.Log("[Packs] Ata Khani absent sur cette machine.");
            else if (graph == null) Debug.LogWarning("[Packs] URP_MaskMap.shadergraph introuvable : Ata Khani non converti.");
            else
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { AtaFolder }))
                {
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                    if (mat == null || mat.shader == null) continue;
                    if (mat.shader == graph || mat.shader == lit) { already++; continue; }
                    bool transparent = mat.shader.name.Contains("Transparent") || mat.name.Contains("Glass");
                    Texture albedo = First(mat, "_MainTex", "_Albedo_RGB", "_BaseMap");
                    Texture mask = First(mat, "_MaskMap");
                    Texture normal = First(mat, "_NormalMap", "_BumpMap");
                    Color color = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                    if (transparent)
                    {
                        mat.shader = lit;
                        mat.SetTexture("_BaseMap", albedo);
                        mat.SetColor("_BaseColor", color);
                        mat.SetFloat("_Surface", 1f);
                        mat.SetFloat("_Blend", 0f);
                        mat.SetOverrideTag("RenderType", "Transparent");
                        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        mat.SetInt("_ZWrite", 0);
                        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    }
                    else
                    {
                        mat.shader = graph;
                        Set(mat, "_Albedo_RGB", albedo);
                        Set(mat, "_MaskMap", mask);
                        Set(mat, "_NormalMap", normal);
                        if (mat.HasProperty("_Use_Mask_Map")) mat.SetFloat("_Use_Mask_Map", mask != null ? 1f : 0f);
                        if (mat.HasProperty("_Use_Normal_Map")) mat.SetFloat("_Use_Normal_Map", normal != null ? 1f : 0f);
                        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                    }
                    mat.enableInstancing = true;
                    EditorUtility.SetDirty(mat);
                    converted++;
                }
            }
            AssetDatabase.SaveAssets();

            var report = new System.Text.StringBuilder();
            report.Append("[Packs] Ata Khani : ").Append(converted).Append(" matériau(x) converti(s), ").Append(already).Append(" déjà en URP.");
            foreach (string folder in CheckedFolders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) { report.Append("\n  ").Append(folder).Append(" : absent sur cette machine"); continue; }
                int bad = 0, total = 0;
                foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (mat == null || mat.name.Contains("Skybox")) continue;
                    total++;
                    if (mat.shader == null || !mat.shader.isSupported || !IsUrp(mat.shader)) { bad++; report.Append("\n    non URP : ").Append(path).Append(" (").Append(mat.shader != null ? mat.shader.name : "null").Append(")"); }
                }
                report.Append("\n  ").Append(folder).Append(" : ").Append(total - bad).Append("/").Append(total).Append(" en URP");
            }
            Debug.Log(report.ToString());
        }

        static bool IsUrp(Shader s) => s.name.StartsWith("Universal Render Pipeline/") || s.name.StartsWith("Shader Graphs/") || s.name.StartsWith("Claudius/");

        static Texture First(Material m, params string[] names)
        {
            foreach (string n in names) if (m.HasProperty(n) && m.GetTexture(n) != null) return m.GetTexture(n);
            return null;
        }

        static void Set(Material m, string name, Texture t)
        {
            if (m.HasProperty(name)) m.SetTexture(name, t);
        }
    }
}

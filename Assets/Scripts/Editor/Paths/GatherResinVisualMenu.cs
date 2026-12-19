using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Visuel du point de collecte « résine » (il n'en avait pas : BACKLOG 1063). Un éclat d'écorce
    /// (RealStick_3) couvert de gouttes de résine ambrée, brillantes et légèrement lumineuses pour
    /// rester lisibles en sous-bois. Crée ou met à jour Assets/Prefabs/Props/Gather/Gather_Resin.prefab
    /// (même GUID au 2e passage) et le range dans GatherNodes.asset (visuals[Resin]). Relançable.
    /// </summary>
    public static class GatherResinVisualMenu
    {
        const string PrefabPath = "Assets/Prefabs/Props/Gather/Gather_Resin.prefab";
        const string MaterialPath = "Assets/Prefabs/Props/Gather/Gather_Resin_Amber.mat";
        const string StickPath = "Assets/Prefabs/Props/Nature/RealStick_3.prefab";
        const string SetPath = "Assets/Resources/World/GatherNodes.asset";

        // Gouttes : position locale (m), échelle (m).
        static readonly Vector3[] DropPositions =
        {
            new Vector3(0.05f, 0.045f, 0.02f), new Vector3(-0.08f, 0.04f, -0.01f), new Vector3(0.14f, 0.035f, -0.03f),
            new Vector3(-0.02f, 0.05f, 0.05f), new Vector3(0.22f, 0.03f, 0.01f),
        };
        static readonly Vector3[] DropScales =
        {
            new Vector3(0.07f, 0.045f, 0.06f), new Vector3(0.05f, 0.035f, 0.05f), new Vector3(0.045f, 0.03f, 0.04f),
            new Vector3(0.04f, 0.03f, 0.035f), new Vector3(0.035f, 0.025f, 0.03f),
        };

        [MenuItem("Tools/Claudius/World/Monde/Points de cueillette/Visuel de la résine (construire + assigner)", priority = 81)]
        public static void Build()
        {
            var stick = AssetDatabase.LoadAssetAtPath<GameObject>(StickPath);
            if (stick == null) { Debug.LogWarning("[Gather] " + StickPath + " introuvable : visuel de résine non créé."); return; }

            Material amber = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (amber == null)
            {
                amber = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(amber, MaterialPath);
            }
            amber.SetColor("_BaseColor", new Color(0.78f, 0.42f, 0.07f));
            amber.SetFloat("_Smoothness", 0.9f);
            amber.SetFloat("_Metallic", 0f);
            amber.EnableKeyword("_EMISSION");
            amber.SetColor("_EmissionColor", new Color(0.22f, 0.09f, 0.0f));
            amber.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            amber.enableInstancing = true;
            EditorUtility.SetDirty(amber);

            var root = new GameObject("Gather_Resin");
            try
            {
                var wood = (GameObject)PrefabUtility.InstantiatePrefab(stick);
                wood.transform.SetParent(root.transform, false);
                wood.transform.localRotation = Quaternion.Euler(0f, 20f, 0f);
                foreach (Collider c in wood.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

                Mesh sphere = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
                for (int i = 0; i < DropPositions.Length; i++)
                {
                    var drop = new GameObject("ResinDrop_" + i);
                    drop.transform.SetParent(root.transform, false);
                    drop.transform.localPosition = DropPositions[i];
                    drop.transform.localScale = DropScales[i];
                    drop.AddComponent<MeshFilter>().sharedMesh = sphere;
                    var mr = drop.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = amber;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var set = AssetDatabase.LoadAssetAtPath<GatherNodeSet>(SetPath);
            if (set != null && prefab != null)
            {
                int k = (int)GatherKind.Resin;
                if (set.visuals == null || set.visuals.Length <= k) System.Array.Resize(ref set.visuals, k + 1);
                set.visuals[k] = prefab;
                EditorUtility.SetDirty(set);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Gather] Visuel de résine : " + PrefabPath + (set != null ? " (rangé dans GatherNodes.asset)" : " (GatherNodes.asset introuvable)"));
        }
    }
}

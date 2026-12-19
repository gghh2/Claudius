using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// The pack beast's load, seen in its baskets (user decision of 2026-12-16 « bât chargé visible »,
    /// DomesticAnimal.PackLoad.cs). Pack Load Props adds under Basket_L and Basket_R of the prefab
    /// Protoceratops_Domestic a « PackLoad » object holding three families (Sacks, Wood, Hides), each in three
    /// steps T1..T3 (a third, two thirds, full; the steps add up), all inactive: the game turns them on.
    ///   - the PackGear, the saddle and the baskets (tuned by hand) are not moved: only « PackLoad » is rebuilt;
    ///   - simple shapes for now (burlap sacks, sticks, rolled hides; URP materials made in
    ///     Assets/Materials/PackLoad/), sized from each basket's mesh (rim = top of its bounds);
    ///   - re-runnable: an existing « PackLoad » is replaced. No scene is touched (the pen's beasts are instances of
    ///     the prefab).
    /// Pack Beast Scale (user decision pending, « monture »): the wild protoceratops (scale 1) is about 2.3 m long with
    /// its back at ~0.65 m, too small to carry a grown man; the colonists' pack breed is made <see cref="PackBeastScale"/>
    /// times bigger (back ~1.2 m, ~4 m long, a pony's height). Sets the prefab root's scale only (the hand-tuned
    /// PackGear scales with it, unmoved); the pen's beasts (prefab instances without a scale override) follow.
    /// Re-runnable; « Reset » puts it back to 1.
    /// </summary>
    public static class DomesticPackGearMenu
    {
        const string VariantPath = "Assets/Prefabs/Creatures/Domestic/Protoceratops_Domestic.prefab";
        const string MaterialFolder = "Assets/Materials/PackLoad";
        const string LoadName = DomesticAnimal.PackLoadName;
        static readonly string[] Baskets = { "Basket_L", "Basket_R" };

        /// <summary>The rim sits this far below the top of the basket's bounds (handles, strap loops), in basket heights.</summary>
        const float RimBelowTop = 0.04f;
        /// <summary>Inner radius of the basket mouth, from the smaller horizontal half extent.</summary>
        const float InnerRadiusFactor = 0.8f;
        const float StickRadius = 0.022f;
        /// <summary>The colonists' pack breed against the wild protoceratops (scale 1).</summary>
        public const float PackBeastScale = 1.8f;

        [MenuItem("Tools/Claudius/Fauna/Domestic Protoceratops - Pack Beast Scale (x1.8)")]
        public static void ScaleUp() => SetScale(PackBeastScale);

        [MenuItem("Tools/Claudius/Fauna/Domestic Protoceratops - Pack Beast Scale Reset (x1)")]
        public static void ScaleReset() => SetScale(1f);

        static void SetScale(float scale)
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Domestic] Pas en Play."); return; }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath) == null) { Debug.LogError("[Domestic] Prefab absent : " + VariantPath); return; }
            GameObject root = PrefabUtility.LoadPrefabContents(VariantPath);
            Vector3 before;
            try
            {
                before = root.transform.localScale;
                root.transform.localScale = Vector3.one * scale;
                PrefabUtility.SaveAsPrefabAsset(root, VariantPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Domestic] Échelle de la bête de bât : {before.y:0.##} -> {scale:0.##} (bât et paniers inchangés, à l'échelle).");
        }

        [MenuItem("Tools/Claudius/Fauna/Domestic Protoceratops - Pack Load Props")]
        public static void BuildLoadProps()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Domestic] Pas en Play."); return; }
            if (AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath) == null)
            {
                Debug.LogError("[Domestic] Prefab absent : " + VariantPath + " (Tools/Claudius/Fauna/Domestic Protoceratops - Build Prefab).");
                return;
            }
            Material burlap = LitMaterial("PackLoad_Burlap", new Color(0.56f, 0.46f, 0.32f), 0.05f);
            Material wood = LitMaterial("PackLoad_Wood", new Color(0.38f, 0.28f, 0.19f), 0.12f);
            Material bark = LitMaterial("PackLoad_Bark", new Color(0.27f, 0.21f, 0.15f), 0.08f);
            Material hide = LitMaterial("PackLoad_Hide", new Color(0.47f, 0.34f, 0.23f), 0.22f);
            Material fur = LitMaterial("PackLoad_Fur", new Color(0.33f, 0.26f, 0.19f), 0.02f);

            GameObject root = PrefabUtility.LoadPrefabContents(VariantPath);
            string report = "";
            try
            {
                for (int i = 0; i < Baskets.Length; i++)
                {
                    Transform basket = FindDeep(root.transform, Baskets[i]);
                    if (basket == null) { report += $" {Baskets[i]} introuvable ;"; continue; }
                    report += " " + Dress(basket, i == 0 ? -1f : 1f, burlap, wood, bark, hide, fur) + " ;";
                }
                PrefabUtility.SaveAsPrefabAsset(root, VariantPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            Debug.Log("[Domestic] Chargement des paniers :" + report);
        }

        /// <summary>Builds « PackLoad » in <paramref name="basket"/>; <paramref name="outward"/>: -1 left side, +1 right side.</summary>
        static string Dress(Transform basket, float outward, Material burlap, Material wood, Material bark, Material hide, Material fur)
        {
            Transform old = basket.Find(LoadName);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            MeshFilter mf = basket.GetComponent<MeshFilter>();
            Bounds lb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
            Vector3 ls = basket.localScale;
            float sx = Mathf.Max(1e-4f, Mathf.Abs(ls.x)), sy = Mathf.Max(1e-4f, Mathf.Abs(ls.y)), sz = Mathf.Max(1e-4f, Mathf.Abs(ls.z));
            float h = lb.size.y * sy;                                                    // basket height (m, beast scale 1)
            float r = Mathf.Min(lb.extents.x * sx, lb.extents.z * sz) * InnerRadiusFactor; // inner radius of the mouth

            // A container in metres (the basket's own scale undone), its origin on the rim, axes of the basket.
            var load = new GameObject(LoadName).transform;
            load.SetParent(basket, false);
            load.localPosition = new Vector3(lb.center.x, lb.max.y - RimBelowTop * lb.size.y, lb.center.z);
            load.localRotation = Quaternion.identity;
            load.localScale = new Vector3(1f / sx, 1f / sy, 1f / sz);

            // ── Sacks: a burlap sack standing in the basket, then sacks lying on top. ──
            Transform sacks = Group(load, "Sacks");
            Piece(Step(sacks, 1), PrimitiveType.Capsule, burlap, new Vector3(0f, -0.2f * h, 0f), Vector3.zero, new Vector3(1.7f * r, 0.32f * h, 1.5f * r));
            Piece(Step(sacks, 2), PrimitiveType.Capsule, burlap, new Vector3(0.1f * r * outward, 0.05f * h + 0.5f * r, 0f), new Vector3(90f, 0f, 0f), new Vector3(1.1f * r, 1.0f * r, 1.0f * r));
            Piece(Step(sacks, 3), PrimitiveType.Capsule, burlap, new Vector3(0.05f * r * outward, 0.05f * h + 1.4f * r, 0.1f * r), new Vector3(90f, 0f, 90f), new Vector3(0.95f * r, 0.95f * r, 0.9f * r));

            // ── Wood: faggots of sticks standing in the basket, higher at each step. ──
            Transform woodGroup = Group(load, "Wood");
            Sticks(Step(woodGroup, 1), bark, wood, r, h, 7, 0.95f * h, 0.12f * h, 11);
            Sticks(Step(woodGroup, 2), bark, wood, r * 0.8f, h, 6, 1.2f * h, 0.38f * h, 23);
            Sticks(Step(woodGroup, 3), bark, wood, r * 0.6f, h, 5, 1.45f * h, 0.62f * h, 37);

            // ── Hides: a folded hide with a flap over the rim, then rolled hides across the mouth. ──
            Transform hides = Group(load, "Hides");
            Transform t1 = Step(hides, 1);
            Piece(t1, PrimitiveType.Cube, hide, new Vector3(0f, 0.01f * h, 0f), Vector3.zero, new Vector3(2f * r, 0.08f * h, 1.9f * r));
            Piece(t1, PrimitiveType.Cube, fur, new Vector3(outward * (r + 0.012f), -0.16f * h, 0f), new Vector3(0f, 0f, -outward * 6f), new Vector3(0.018f, 0.36f * h, 1.5f * r));
            Piece(Step(hides, 2), PrimitiveType.Cylinder, fur, new Vector3(0f, 0.05f * h + 0.42f * r, 0f), new Vector3(90f, 0f, 0f), new Vector3(0.84f * r, 1.45f * r, 0.84f * r));
            Piece(Step(hides, 3), PrimitiveType.Cylinder, hide, new Vector3(0.08f * r * outward, 0.05f * h + 1.2f * r, 0.05f * r), new Vector3(90f, 0f, 0f), new Vector3(0.74f * r, 1.3f * r, 0.74f * r));

            return $"{basket.name} : hauteur {h:F2} m, rayon {r:F2} m";
        }

        /// <summary><paramref name="count"/> sticks of <paramref name="length"/> m whose tops reach <paramref name="topY"/> above the rim.</summary>
        static void Sticks(Transform parent, Material bark, Material wood, float radius, float h, int count, float length, float topY, int seed)
        {
            var random = new System.Random(seed);
            for (int i = 0; i < count; i++)
            {
                float angle = (float)(random.NextDouble() * Mathf.PI * 2f);
                float d = Mathf.Sqrt((float)random.NextDouble()) * radius * 0.75f;
                var p = new Vector3(Mathf.Cos(angle) * d, topY - length * 0.5f, Mathf.Sin(angle) * d);
                var tilt = new Vector3((float)(random.NextDouble() * 12.0 - 6.0), (float)(random.NextDouble() * 360.0), (float)(random.NextDouble() * 12.0 - 6.0));
                float thick = StickRadius * (0.7f + (float)random.NextDouble() * 0.6f) * 2f;
                Piece(parent, PrimitiveType.Cylinder, i % 3 == 0 ? wood : bark, p, tilt, new Vector3(thick, length * 0.5f, thick));
            }
            // The cord round the faggot.
            Piece(parent, PrimitiveType.Cylinder, wood, new Vector3(0f, topY - length * 0.35f, 0f), Vector3.zero,
                  new Vector3(radius * 1.6f + 0.02f, 0.012f, radius * 1.6f + 0.02f));
        }

        static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Transform Step(Transform family, int index)
        {
            var t = new GameObject("T" + index).transform;
            t.SetParent(family, false);
            t.gameObject.SetActive(false);   // the game shows the steps (DomesticAnimal.PackLoad.cs)
            return t;
        }

        static void Piece(Transform parent, PrimitiveType type, Material material, Vector3 position, Vector3 euler, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = type == PrimitiveType.Cylinder ? "Roll" : type == PrimitiveType.Capsule ? "Sack" : "Hide";
            Collider c = go.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.On;
        }

        static Material LitMaterial(string name, Color color, float smoothness)
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                Directory.CreateDirectory(MaterialFolder);
                AssetDatabase.Refresh();
            }
            string path = MaterialFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                m = new Material(lit) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Transform FindDeep(Transform root, string childName)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == childName) return t;
            return null;
        }
    }
}

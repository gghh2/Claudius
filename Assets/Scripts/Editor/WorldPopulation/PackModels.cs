using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Pack models measured and fitted in the editor (props_swap). The packs model at their own scale (Ata Khani
    /// barrels are 1.2 m high, boxes 0.9 m: about x1.33 too big) and their pivots differ, so a model is always
    /// placed by the bounds of what is drawn (LOD 0 renderers, the « _Collider » proxies left out, as
    /// <see cref="PathPropRenderer"/> draws them): bottom centre on a point, fitted to a height and a width.
    /// Paths of the packs used by the props_swap tools (all versioned, decision of 2026-12-16).
    /// </summary>
    public static class PackModels
    {
        public const string Rustic = "Assets/Prefabs/Props/Rustic/";
        public const string AtaKhaniDir = "Assets/Ata Khani/Modular Sewer Props/Prefabs/";
        public const string Baskets = "Assets/project/3D model Pack Baskets/Prefabs/";
        public const string Pots = "Assets/3D Game Kit Clay Pot/Prefabs/";
        public const string Easy3D = "Assets/Easy3D/Stylized Farm Asset Pack - Small/Prefabs/";
        public const string Rpg = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/";
        public const string Crates = "Assets/Crates And Barrels Pack Volume 1 - Free Version/Prefabs/";
        public const string Tavern = "Assets/MedievalTavernPack/Prefabs/";
        public const string Sack = Rustic + "Prop_Sack.prefab";            // ours (Blender): no pack has a sack
        public const string Wheel = Easy3D + "Wheel.prefab";

        public enum Fit
        {
            Uniform,    // one scale: height = h, and no wider than w (w 0: height only)
            Stretch,    // height h and width w separately (model space x / z): squat pack barrels made slimmer
            Longest,    // the longest side = h (a wheel's diameter, a rope coil)
        }

        /// <summary>A drawn mesh of a pack prefab, with its matrix in the prefab root's space.</summary>
        public struct Part { public MeshRenderer renderer; public Mesh mesh; public Matrix4x4 local; }

        static readonly Dictionary<string, GameObject> cache = new Dictionary<string, GameObject>();
        static readonly HashSet<string> missingSaid = new HashSet<string>();

        public static void ClearCache() { cache.Clear(); missingSaid.Clear(); }

        /// <summary>First model of the list present on this machine (null, said once, if none).</summary>
        public static GameObject Load(params string[] paths)
        {
            foreach (string p in paths)
            {
                if (!cache.TryGetValue(p, out GameObject go) || go == null)
                    cache[p] = go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go != null) return go;
            }
            string key = string.Join(" | ", paths);
            if (missingSaid.Add(key)) Debug.LogWarning("[Props] Modèle absent : " + key);
            return null;
        }

        /// <summary>The meshes drawn at LOD 0 (the whole prefab when it has no LOD group).</summary>
        public static List<Part> Parts(GameObject prefab)
        {
            var list = new List<Part>();
            var renderers = new List<MeshRenderer>();
            LODGroup lod = prefab.GetComponentInChildren<LODGroup>(true);
            if (lod != null && lod.lodCount > 0)
            {
                foreach (Renderer r in lod.GetLODs()[0].renderers) if (r is MeshRenderer mr) renderers.Add(mr);
            }
            else
            {
                foreach (MeshRenderer r in prefab.GetComponentsInChildren<MeshRenderer>(true))
                    if (!r.name.EndsWith("_Collider")) renderers.Add(r);
            }
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshRenderer r in renderers)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                list.Add(new Part { renderer = r, mesh = mf.sharedMesh, local = toRoot * r.transform.localToWorldMatrix });
            }
            return list;
        }

        /// <summary>Bounds of the drawn meshes in the prefab root's space.</summary>
        public static Bounds ModelBounds(GameObject prefab)
        {
            bool any = false;
            Bounds b = default;
            foreach (Part p in Parts(prefab))
                foreach (Vector3 c in Corners(p.mesh.bounds))
                {
                    Vector3 w = p.local.MultiplyPoint3x4(c);
                    if (any) b.Encapsulate(w); else { b = new Bounds(w, Vector3.zero); any = true; }
                }
            return b;
        }

        public static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++)
                yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
        }

        /// <summary>Model-space scale fitting the model (already turned by <paramref name="rot"/>) to h / w.</summary>
        public static Vector3 FitScale(Bounds model, Quaternion rot, Fit fit, float h, float w)
        {
            Bounds turned = Turned(model, rot, Vector3.one);
            switch (fit)
            {
                case Fit.Stretch:
                {
                    float sy = h / Mathf.Max(0.01f, model.size.y);
                    float sxz = w > 0f ? w / Mathf.Max(0.01f, Mathf.Max(model.size.x, model.size.z)) : sy;
                    return new Vector3(sxz, sy, sxz);
                }
                case Fit.Longest:
                    return Vector3.one * (h / Mathf.Max(0.01f, Mathf.Max(turned.size.x, Mathf.Max(turned.size.y, turned.size.z))));
                default:
                {
                    float s = h / Mathf.Max(0.01f, turned.size.y);
                    if (w > 0f) s = Mathf.Min(s, w / Mathf.Max(0.01f, Mathf.Max(turned.size.x, turned.size.z)));
                    return Vector3.one * s;
                }
            }
        }

        /// <summary>Axis-aligned bounds of the model scaled (model space) then turned.</summary>
        public static Bounds Turned(Bounds model, Quaternion rot, Vector3 scale)
        {
            bool any = false;
            Bounds b = default;
            foreach (Vector3 c in Corners(model))
            {
                Vector3 p = rot * Vector3.Scale(scale, c);
                if (any) b.Encapsulate(p); else { b = new Bounds(p, Vector3.zero); any = true; }
            }
            return b;
        }

        /// <summary>Position of the prefab root so that its turned, scaled bounds stand with their bottom centre on <paramref name="foot"/>.</summary>
        public static Vector3 RootFor(Vector3 foot, Bounds model, Quaternion rot, Vector3 scale)
        {
            Bounds t = Turned(model, rot, scale);
            return foot - new Vector3(t.center.x, t.min.y, t.center.z);
        }

        /// <summary>Rotation laying the thinnest side of the model along <paramref name="axis"/> (a wheel on its axle).</summary>
        public static Quaternion ThinAxisTo(Bounds model, Vector3 axis)
        {
            Vector3 s = model.size;
            Vector3 thin = s.x <= s.y && s.x <= s.z ? Vector3.right : s.y <= s.z ? Vector3.up : Vector3.forward;
            return Quaternion.FromToRotation(thin, axis);
        }

        /// <summary>
        /// Copies the drawn meshes of <paramref name="prefab"/> under <paramref name="parent"/> (plain GameObjects:
        /// no LOD group, no pack collider, no pack script), as a child « name » at (position, rot, scale).
        /// Returns that child and the renderers made.
        /// </summary>
        public static Transform Flatten(GameObject prefab, Transform parent, string name, Vector3 position, Quaternion rot, Vector3 scale,
                                        List<Renderer> made)
        {
            var piece = new GameObject(name).transform;
            piece.SetParent(parent, false);
            piece.localPosition = position;
            piece.localRotation = rot;
            piece.localScale = scale;
            int n = 0;
            foreach (Part p in Parts(prefab))
            {
                var go = new GameObject(p.renderer.name + "_" + (n++));
                go.transform.SetParent(piece, false);
                go.transform.localPosition = p.local.GetColumn(3);
                go.transform.localRotation = p.local.rotation;
                go.transform.localScale = p.local.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = p.renderer.sharedMaterials;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                made?.Add(mr);
            }
            return piece;
        }

        /// <summary>One box collider over the piece's model bounds (model space, under the piece's transform).</summary>
        public static void BoxFor(Transform holder, string name, Bounds model, Vector3 position, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var box = go.AddComponent<BoxCollider>();
            box.center = model.center;
            box.size = model.size;
        }

        public static string Size(Bounds b) => string.Format("{0:0.00} x {1:0.00} x {2:0.00} m", b.size.x, b.size.y, b.size.z);
    }
}

using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>Undo-aware creation of scene objects, standing upright on the ground.</summary>
    public static class ScenePlacement
    {
        public const string UndoName = "Populate World";

        public static GameObject CreateEmpty(string name, Transform parent, Vector3 position)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = position;
            return go;
        }

        /// <summary>
        /// Prefab instance (link kept) under parent, scaled, turned to yaw, resting on the
        /// ground, with its real materials (see <see cref="ModelMaterialFixer"/>).
        /// </summary>
        public static GameObject Spawn(GameObject prefab, Transform parent, Vector3 position, float yaw, float scale,
                                       IWorldHeightField ground, float sink, Material material = null)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, UndoName);
            ModelMaterialFixer.Apply(go, prefab, material);
            go.transform.SetParent(parent, false);
            go.transform.localScale = prefab.transform.localScale * scale;
            go.transform.SetPositionAndRotation(new Vector3(position.x, ground.Height(position.x, position.z), position.z),
                                                Quaternion.Euler(0f, yaw, 0f));
            RestOnGround(go, ground, sink);
            return go;
        }

        /// <summary>
        /// Lowers / raises the object so the bottom of its renderers sits sink metres
        /// under the lowest ground point below it (no corner left floating on a slope).
        /// </summary>
        public static void RestOnGround(GameObject go, IWorldHeightField ground, float sink)
        {
            Bounds b;
            if (!TryGetBounds(go, out b)) return;
            float lowest = ground.Height(b.center.x, b.center.z);
            lowest = Mathf.Min(lowest, ground.Height(b.min.x, b.min.z));
            lowest = Mathf.Min(lowest, ground.Height(b.min.x, b.max.z));
            lowest = Mathf.Min(lowest, ground.Height(b.max.x, b.min.z));
            lowest = Mathf.Min(lowest, ground.Height(b.max.x, b.max.z));
            go.transform.position += Vector3.up * (lowest - sink - b.min.y);
        }

        /// <summary>Horizontal radius of the object's renderers (m).</summary>
        public static float FootprintRadius(GameObject go)
        {
            Bounds b;
            return TryGetBounds(go, out b) ? Mathf.Max(b.extents.x, b.extents.z) : 1f;
        }

        public static bool TryGetBounds(GameObject go, out Bounds bounds)
        {
            bounds = default(Bounds);
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        /// <summary>Yaw (deg) that makes +Z look from 'from' towards 'to' on the horizontal plane.</summary>
        public static float YawTowards(Vector3 from, Vector3 to)
        {
            return Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        }
    }
}

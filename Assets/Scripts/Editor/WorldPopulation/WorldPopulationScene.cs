using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// The generated content's root in the open scene: find it, create it, and
    /// clear it (restoring what the tool moved outside of it). Undo-able.
    /// </summary>
    public static class WorldPopulationScene
    {
        public static WorldPopulationRoot FindRoot()
        {
            WorldPopulationRoot[] roots = Object.FindObjectsByType<WorldPopulationRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return roots.Length > 0 ? roots[0] : null;
        }

        public static WorldPopulationRoot CreateRoot(WorldPopulationSettings s)
        {
            GameObject go = ScenePlacement.CreateEmpty(s.rootName, null, Vector3.zero);
            var root = go.AddComponent<WorldPopulationRoot>();
            root.seed = s.seed;
            return root;
        }

        /// <summary>
        /// Puts the moved objects back, restores their changed values, deletes every
        /// root. Terrain heights / trees are not restored (use Undo, or re-run the
        /// relief and vegetation tools). Returns a short report.
        /// </summary>
        public static string Clear()
        {
            int roots = 0, restored = 0;
            WorldPopulationRoot root;
            while ((root = FindRoot()) != null)
            {
                foreach (WorldPopulationRoot.MovedObject m in root.movedObjects)
                {
                    if (m.target == null) continue;
                    Undo.RecordObject(m.target, ScenePlacement.UndoName);
                    m.target.SetPositionAndRotation(m.position, m.rotation);
                    restored++;
                }
                // Reverse order: a value changed twice gets its very first value back.
                for (int i = root.floatOverrides.Count - 1; i >= 0; i--)
                {
                    WorldPopulationRoot.FloatOverride o = root.floatOverrides[i];
                    if (o.target == null) continue;
                    var so = new SerializedObject(o.target);
                    SerializedProperty prop = so.FindProperty(o.propertyPath);
                    if (prop == null) continue;
                    prop.floatValue = o.originalValue;
                    so.ApplyModifiedProperties();
                }
                Undo.DestroyObjectImmediate(root.gameObject);
                roots++;
            }
            return roots == 0 ? "nothing to clear" : $"{roots} root(s) removed, {restored} moved object(s) restored";
        }
    }
}

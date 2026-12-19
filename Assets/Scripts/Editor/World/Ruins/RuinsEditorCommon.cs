using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Claudius.EditorTools.Ruins
{
    /// <summary>Shared bits of the ruin tools (Tools/Claudius/World/Monde/Ruines/...): guards, scene backup, reports, bounds.</summary>
    static class RuinsEditorCommon
    {
        public const string MenuRoot = "Tools/Claudius/World/Monde/Ruines/";
        public const string BackupFolder = "Library/ClaudiusDev/SceneBackups";
        public const string ReportFolder = "Library/ClaudiusDev/Reports";
        public const string UndoName = "Ruines";

        /// <summary>Not in Play, not compiling, the game scene open. Logs why not.</summary>
        public static bool CanRun(out Scene scene)
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Ruines] Pas en Play."); return false; }
            if (EditorApplication.isCompiling) { Debug.LogWarning("[Ruines] Compilation en cours : relancer ensuite."); return false; }
            if (!scene.IsValid() || scene.name != "Game")
            {
                Debug.LogWarning("[Ruines] Ouvrir Assets/Scenes/Game.unity d'abord (scène active : " + scene.name + ").");
                return false;
            }
            if (Terrain.activeTerrains.Length == 0) { Debug.LogWarning("[Ruines] Aucun terrain actif dans la scène."); return false; }
            return true;
        }

        /// <summary>Game.unity saved when dirty, and a copy of the file kept in Library/ClaudiusDev/SceneBackups, before any change.</summary>
        public static bool SaveFirst(Scene scene, string tag)
        {
            if (scene.isDirty && !EditorSceneManager.SaveScene(scene))
            {
                Debug.LogError("[Ruines] La scène n'a pas pu être sauvée : rien n'est fait.");
                return false;
            }
            try
            {
                Directory.CreateDirectory(BackupFolder);
                string copy = $"{BackupFolder}/{scene.name}_{System.DateTime.Now:yyyyMMdd_HHmmss}_{tag}.unity";
                File.Copy(scene.path, copy, true);
                Debug.Log("[Ruines] Copie de la scène : " + copy);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Ruines] Copie de sauvegarde impossible (" + e.Message + ") : rien n'est fait.");
                return false;
            }
            return true;
        }

        /// <summary>Writes a long report under Library/ClaudiusDev/Reports (the console truncates) and returns its path.</summary>
        public static string WriteReport(string name, StringBuilder text)
        {
            try
            {
                Directory.CreateDirectory(ReportFolder);
                string path = $"{ReportFolder}/{name}_{System.DateTime.Now:yyyyMMdd_HHmmss}.txt";
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                return path;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Ruines] Rapport non écrit : " + e.Message);
                return null;
            }
        }

        /// <summary>World bounds of the enabled renderers of <paramref name="go"/> (particles aside).</summary>
        public static bool TryBounds(GameObject go, out Bounds bounds)
        {
            bounds = default(Bounds);
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        public static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        public static float FlatDistance(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        public static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (Transform p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        /// <summary>Asset path of the prefab whose outermost instance root is <paramref name="go"/>, else null.</summary>
        public static string PrefabPathOf(GameObject go)
        {
            if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go)) return null;
            string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            return string.IsNullOrEmpty(path) ? null : path;
        }

        public static string Size(Vector3 s) => $"{s.x:F2} × {s.y:F2} × {s.z:F2}";
    }
}

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>
    /// Points d'entrée : menu Tools/Claudius/Vegetation et boutons dans l'inspecteur du profil.
    /// Cibles : terrains sélectionnés dans la hiérarchie, sinon tous les terrains de la scène.
    /// </summary>
    public static class VegetationMenu
    {
        public const string DefaultProfilePath = "Assets/Settings/Vegetation/VegetationScatterProfile_Default.asset";

        [MenuItem("Tools/Claudius/Vegetation/Clear + Generate (all terrains)", priority = 10)]
        public static void GenerateMenu()
        {
            var profile = ResolveProfile();
            if (profile != null) Run(profile, true);
        }

        [MenuItem("Tools/Claudius/Vegetation/Clear (all terrains)", priority = 11)]
        public static void ClearMenu()
        {
            var profile = ResolveProfile();
            if (profile != null) Run(profile, false);
        }

        [MenuItem("Tools/Claudius/Vegetation/Clear + Generate (selected terrains)", priority = 20)]
        public static void GenerateSelectedMenu()
        {
            var profile = ResolveProfile();
            if (profile != null) Run(profile, true, SelectedTerrains());
        }

        [MenuItem("Tools/Claudius/Vegetation/Clear (selected terrains)", priority = 21)]
        public static void ClearSelectedMenu()
        {
            var profile = ResolveProfile();
            if (profile != null) Run(profile, false, SelectedTerrains());
        }

        [MenuItem("Tools/Claudius/Vegetation/Select Default Profile", priority = 30)]
        public static void SelectProfile()
        {
            var profile = ResolveProfile();
            if (profile != null) { Selection.activeObject = profile; EditorGUIUtility.PingObject(profile); }
        }

        /// <summary>Exécute le profil sur les terrains cibles. Renvoie le rapport (aussi loggé).</summary>
        public static string Run(VegetationScatterProfile profile, bool generate)
        {
            return Run(profile, generate, AllTerrains());
        }

        public static string Run(VegetationScatterProfile profile, bool generate, List<Terrain> terrains)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                const string msg = "[Vegetation] Sortir du Play mode avant de peindre la végétation.";
                Debug.LogWarning(msg);
                return msg;
            }
            if (terrains.Count == 0)
            {
                const string msg = "[Vegetation] Aucun terrain ciblé.";
                Debug.LogWarning(msg);
                return msg;
            }
            NavMeshDirtyZones.MarkAll("végétation (arbres de terrain)");
            string report = generate ? VegetationScatterer.Generate(profile, terrains) : VegetationScatterer.Clear(profile, terrains);
            Debug.Log(report);
            return report;
        }

        /// <summary>Profil sélectionné, sinon le profil par défaut, sinon le premier trouvé.</summary>
        public static VegetationScatterProfile ResolveProfile()
        {
            var selected = Selection.activeObject as VegetationScatterProfile;
            if (selected != null) return selected;
            var profile = AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(DefaultProfilePath);
            if (profile != null) return profile;
            var guid = AssetDatabase.FindAssets("t:VegetationScatterProfile").FirstOrDefault();
            if (guid != null) return AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(AssetDatabase.GUIDToAssetPath(guid));
            Debug.LogWarning("[Vegetation] Aucun VegetationScatterProfile (Create > Claudius > Vegetation Scatter Profile).");
            return null;
        }

        public static List<Terrain> AllTerrains()
        {
            return Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None).ToList();
        }

        public static List<Terrain> SelectedTerrains()
        {
            return Selection.gameObjects.Select(g => g.GetComponent<Terrain>()).Where(t => t != null).ToList();
        }
    }

    [CustomEditor(typeof(VegetationScatterProfile))]
    public class VegetationScatterProfileEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Cible : tous les terrains de la scène ouverte (menu Tools/Claudius/Vegetation pour la sélection seule). " +
                                    "Ne modifie que les TerrainData (la scène n'est pas touchée).", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Clear + Generate", GUILayout.Height(28)))
                    VegetationMenu.Run((VegetationScatterProfile)target, true);
                if (GUILayout.Button("Clear", GUILayout.Height(28)))
                    VegetationMenu.Run((VegetationScatterProfile)target, false);
            }
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }
    }
}

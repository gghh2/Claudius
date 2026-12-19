using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Fauna
{
    /// <summary>
    /// The protoceratops' voice made small (BUG-20261217-214219: « ce sont de petits animaux »): its provisional calls
    /// are the velociraptor's, until now at full volume, pitched DOWN (0.8), heard at full strength within 15 m and up
    /// to 80 m. Here: quieter, higher, heard close only, and rarer. Set on the CreatureVoice and the AudioSource of
    /// Assets/Prefabs/Creatures/Protoceratops.prefab; the domestic variant (Protoceratops_Domestic) inherits them: any
    /// override of these fields on the variant is reverted. The scene is not touched (the pen beasts do not override
    /// them). Idempotent.
    /// </summary>
    public static class ProtoceratopsVoiceMenu
    {
        const string BasePrefab = "Assets/Prefabs/Creatures/Protoceratops.prefab";
        const string DomesticVariant = "Assets/Prefabs/Creatures/Domestic/Protoceratops_Domestic.prefab";

        const float Volume = 0.35f;                                   // was 1
        const float Pitch = 1.35f;                                    // was 0.8: a small animal's voice
        static readonly Vector2 IdleInterval = new Vector2(60f, 150f); // was 25-55 s
        const float IdleChance = 0.45f;                               // was 0.7
        const float FaunaAlarmRadius = 15f;                           // was 35 m: its alarm call scares the birds close by only
        const float MinDistance = 2f;                                 // was 15 m (full volume within it)
        const float MaxDistance = 22f;                                // was 80 m (linear roll-off: silent beyond)

        static readonly string[] VoiceFields = { "volume", "pitch", "idleSoundInterval", "idleSoundChance", "faunaAlarmRadius" };
        static readonly string[] SourceFields = { "m_Volume", "MinDistance", "MaxDistance", "rolloffMode" };

        [MenuItem("Tools/Claudius/Fauna/Protoceratops - Small Voice")]
        public static void Apply()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[Fauna] Pas en Play."); return; }
            var report = new StringBuilder("[Fauna] Protoceratops - Small Voice\n");
            GameObject root = PrefabUtility.LoadPrefabContents(BasePrefab);
            try
            {
                CreatureVoice voice = root.GetComponentInChildren<CreatureVoice>(true);
                if (voice == null) { Debug.LogError("[Fauna] Protoceratops.prefab : pas de CreatureVoice."); return; }
                var so = new SerializedObject(voice);
                so.FindProperty("volume").floatValue = Volume;
                so.FindProperty("pitch").floatValue = Pitch;
                so.FindProperty("idleSoundInterval").vector2Value = IdleInterval;
                so.FindProperty("idleSoundChance").floatValue = IdleChance;
                so.FindProperty("faunaAlarmRadius").floatValue = FaunaAlarmRadius;
                so.ApplyModifiedPropertiesWithoutUndo();

                AudioSource source = voice.GetComponent<AudioSource>();
                source.volume = 1f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = MinDistance;
                source.maxDistance = MaxDistance;

                PrefabUtility.SaveAsPrefabAsset(root, BasePrefab);
                report.AppendFormat("  base : volume {0}, pitch {1}, cris {2}-{3} s ({4:P0}), portée {5}-{6} m, alerte faune {7} m\n",
                    Volume, Pitch, IdleInterval.x, IdleInterval.y, IdleChance, MinDistance, MaxDistance, FaunaAlarmRadius);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }

            report.AppendLine("  variante domestique : " + RevertVariantOverrides());
            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
        }

        /// <summary>The domestic variant takes the base's voice: overrides of these fields are reverted.</summary>
        static string RevertVariantOverrides()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(DomesticVariant) == null) return "absente (rien à faire)";
            GameObject root = PrefabUtility.LoadPrefabContents(DomesticVariant);
            int reverted = 0;
            try
            {
                CreatureVoice voice = root.GetComponentInChildren<CreatureVoice>(true);
                if (voice == null) return "pas de CreatureVoice";
                reverted += Revert(voice, VoiceFields);
                AudioSource source = voice.GetComponent<AudioSource>();
                if (source != null) reverted += Revert(source, SourceFields);
                if (reverted > 0) PrefabUtility.SaveAsPrefabAsset(root, DomesticVariant);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return reverted > 0 ? reverted + " surcharge(s) retirée(s)" : "hérite déjà de la base";
        }

        static int Revert(Object target, string[] fields)
        {
            var so = new SerializedObject(target);
            int n = 0;
            foreach (string field in fields)
            {
                SerializedProperty p = so.FindProperty(field);
                if (p == null || !p.prefabOverride) continue;
                PrefabUtility.RevertPropertyOverride(p, InteractionMode.AutomatedAction);
                n++;
            }
            return n;
        }
    }
}

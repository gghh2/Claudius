using System.Collections.Generic;
using System.Text;
using Claudius.EditorTools.Vegetation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Claudius.EditorTools.Lore
{
    /// <summary>
    /// De-sci-fi pass 2 (PLAN_retrait_scifi.md § 3): one-shot migration of the
    /// serialized values the code cannot rename by itself.
    ///  - Open scene: QuestZone ids / names / descriptions of the 6 renamed zones,
    ///    NPCHamlet / NPCHome zoneId, Hamlet_* GameObject names (and the matching
    ///    vegetation clearing anchors), AIDialogueManager.gameContext.
    ///  - Assets: npcPersonality of GardePrompts / ScientifiquePrompts, and the
    ///    item icon library (Resources/UI/ItemIconLibrary.asset).
    /// Idempotent. Scene edits go through Undo and only mark the scene dirty:
    /// saving the scene is left to the user.
    /// </summary>
    public static class DesciMigrationMenu
    {
        const string Root = "Tools/Claudius/Dev/De-sci-fi/";
        const string IconFolder = "Assets/UI/Icons";
        const string IconLibraryPath = "Assets/Resources/UI/ItemIconLibrary.asset";
        const string PromptFolder = "Assets/Scripts/AI/Prompts/";

        struct ZoneText { public string display, description; }

        // New id -> player-facing name and description for the AI (rustic, present state).
        static readonly Dictionary<string, ZoneText> NewZones = new Dictionary<string, ZoneText>
        {
            { "grange", new ZoneText { display = "La Grange", description =
                "Grande grange ouverte de la colonie : on y abrite les bêtes de somme, les charrettes et le foin. " +
                "Palefreniers, charretiers et bouviers y travaillent." } },
            { "forge", new ZoneText { display = "La Forge", description =
                "Foyer, enclume et soufflet : on y forge les outils, les ferrures et les pièces de charrette " +
                "de toute la colonie." } },
            { "poste_de_garde", new ZoneText { display = "Le Poste de garde", description =
                "Ponton de bois et tour de guet au-dessus de l'eau : les gardes y surveillent les rives et les " +
                "dinosaures qui approchent de la colonie." } },
            { "herboristerie", new ZoneText { display = "L'Herboristerie", description =
                "Séchoirs à plantes, établi à mortier et jardin de plantes alien lumineuses : on y prépare " +
                "remèdes, teintures et onguents." } },
            { "maison_du_guerisseur", new ZoneText { display = "La Maison du guérisseur", description =
                "Hutte ronde avec un lit de paille, un chaudron et des herbes qui sèchent : on y soigne " +
                "blessures, morsures et fièvres." } },
            { "grenier", new ZoneText { display = "Le Grenier", description =
                "Grenier sur pilotis où la colonie garde son grain, ses tonneaux et ses provisions à l'abri " +
                "des bêtes." } },
        };

        // ------------------------------------------------------------------ menus

        [MenuItem(Root + "1. Scène : plan (dry run)", priority = 300)]
        static void PlanScene() { Debug.Log(MigrateScene(false)); }

        [MenuItem(Root + "2. Scène : appliquer (ne sauvegarde pas)", priority = 301)]
        static void ApplyScene() { Debug.Log(MigrateScene(true)); }

        [MenuItem(Root + "3. Prompts de rôle (Garde, Scientifique)", priority = 302)]
        static void ApplyPrompts() { Debug.Log(MigratePrompts()); }

        [MenuItem(Root + "4. Construire la bibliothèque d'icônes", priority = 303)]
        static void BuildIcons() { Debug.Log(BuildIconLibrary()); }

        // ------------------------------------------------------------------ scene

        public static string MigrateScene(bool apply)
        {
            var report = new StringBuilder("[Desci] Scène — " + (apply ? "application" : "plan (dry run)") + "\n");
            int changes = 0;
            var hamletRenames = new Dictionary<string, string>();

            // 1. Quest zones.
            foreach (QuestZone zone in Object.FindObjectsByType<QuestZone>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string newId = ZoneIdAliases.Resolve(zone.zoneName);
                ZoneText text;
                if (!NewZones.TryGetValue(newId, out text)) continue;
                bool idChanged = newId != zone.zoneName;
                bool textChanged = zone.displayName != text.display || zone.description != text.description;
                if (!idChanged && !textChanged) continue;

                report.AppendFormat("  Zone '{0}' -> id '{1}', nom '{2}'\n", zone.zoneName, newId, text.display);
                hamletRenames["Hamlet_" + Sanitize(zone.zoneName)] = "Hamlet_" + Capitalize(Sanitize(newId));
                changes++;
                if (!apply) continue;
                Undo.RecordObject(zone, "De-sci-fi zone");
                zone.zoneName = newId;
                zone.displayName = text.display;
                zone.description = text.description;
                EditorUtility.SetDirty(zone);
            }

            // 2. Hamlets and homes (serialized zoneId).
            changes += MigrateZoneIds<NPCHamlet>(apply, report);
            changes += MigrateZoneIds<NPCHome>(apply, report);

            // 3. Hamlet GameObject names (+ vegetation clearing anchors that point at them).
            foreach (NPCHamlet hamlet in Object.FindObjectsByType<NPCHamlet>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string target;
                if (!hamletRenames.TryGetValue(hamlet.gameObject.name, out target))
                {
                    // Zones already migrated on a previous run: derive the name from the old id.
                    foreach (var pair in OldHamletNames())
                        if (hamlet.gameObject.name == pair.Key) { target = pair.Value; break; }
                }
                if (string.IsNullOrEmpty(target) || target == hamlet.gameObject.name) continue;
                report.AppendFormat("  GameObject '{0}' -> '{1}'\n", hamlet.gameObject.name, target);
                changes++;
                if (!apply) continue;
                Undo.RecordObject(hamlet.gameObject, "De-sci-fi hamlet name");
                hamlet.gameObject.name = target;
            }
            changes += RenameVegetationAnchors(apply, report);

            // 4. AIDialogueManager.gameContext (scene override of the code default).
            foreach (AIDialogueManager manager in Object.FindObjectsByType<AIDialogueManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string ctx = manager.gameContext ?? "";
                if (ctx == WorldLore.DefaultGameContext) continue;
                if (!(ctx.Contains("space opera") || ctx.Contains("station spatiale") || ctx.Length == 0)) continue;
                report.AppendLine("  AIDialogueManager.gameContext -> WorldLore.DefaultGameContext");
                changes++;
                if (!apply) continue;
                Undo.RecordObject(manager, "De-sci-fi gameContext");
                manager.gameContext = WorldLore.DefaultGameContext;
                EditorUtility.SetDirty(manager);
            }

            if (apply && changes > 0)
                EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            report.AppendFormat("{0} changement(s){1}.", changes,
                apply ? (changes > 0 ? " appliqué(s) — scène marquée modifiée, NON sauvegardée" : "") : " à appliquer");
            return report.ToString();
        }

        static int MigrateZoneIds<T>(bool apply, StringBuilder report) where T : Component
        {
            int changes = 0;
            foreach (T comp in Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(comp);
                SerializedProperty prop = so.FindProperty("zoneId");
                if (prop == null || string.IsNullOrEmpty(prop.stringValue)) continue;
                string newId = ZoneIdAliases.Resolve(prop.stringValue);
                if (newId == prop.stringValue) continue;
                report.AppendFormat("  {0} '{1}' : zoneId '{2}' -> '{3}'\n", typeof(T).Name, comp.gameObject.name, prop.stringValue, newId);
                changes++;
                if (!apply) continue;
                Undo.RecordObject(comp, "De-sci-fi zoneId");
                prop.stringValue = newId;
                so.ApplyModifiedProperties();
            }
            return changes;
        }

        static IEnumerable<KeyValuePair<string, string>> OldHamletNames()
        {
            foreach (string old in new[] { "Hangar", "Local Ingénieur", "Sécurity Area", "Laboratoire Principal", "Baie Medical", "Entrepot" })
                yield return new KeyValuePair<string, string>(
                    "Hamlet_" + Sanitize(old), "Hamlet_" + Capitalize(Sanitize(ZoneIdAliases.Resolve(old))));
        }

        static int RenameVegetationAnchors(bool apply, StringBuilder report)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VegetationScatterProfile>(VegetationMenu.DefaultProfilePath);
            if (profile == null || profile.exclusions == null || profile.exclusions.anchors == null) return 0;
            int changes = 0;
            foreach (var anchor in profile.exclusions.anchors)
            {
                if (anchor == null || string.IsNullOrEmpty(anchor.objectName)) continue;
                foreach (var pair in OldHamletNames())
                {
                    if (anchor.objectName != pair.Key) continue;
                    report.AppendFormat("  Ancre de végétation '{0}' -> '{1}'\n", pair.Key, pair.Value);
                    changes++;
                    if (apply)
                    {
                        Undo.RecordObject(profile, "De-sci-fi anchors");
                        anchor.objectName = pair.Value;
                    }
                    break;
                }
            }
            if (apply && changes > 0)
            {
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
            }
            return changes;
        }

        // ------------------------------------------------------------------ prompts

        public static string MigratePrompts()
        {
            var report = new StringBuilder("[Desci] Prompts de rôle\n");
            report.AppendLine(SetPersonality("GardePrompts", "garde impérial",
                "Vous êtes un garde de la colonie, strict mais juste. Vous parlez de manière directe et un peu " +
                "militaire, toujours attentif aux dangers (dinosaures, rôdeurs) et aux règles de la colonie."));
            report.AppendLine(SetPersonality("ScientifiquePrompts", "découvertes alien",
                "Vous êtes le naturaliste de la colonie, passionné par la faune et la flore alien de la planète. Vous " +
                "parlez avec enthousiasme de vos observations et de vos carnets, avec parfois des mots savants."));

            // The planet name is never hard-coded (given by the first colonist who mentions it).
            foreach (string asset in new[] { "DefaultPrompt", "GardePrompts", "MarchandPrompts", "ScientifiquePrompts" })
            {
                string path = PromptFolder + asset + ".asset";
                var config = AssetDatabase.LoadAssetAtPath<AIPromptConfig>(path);
                if (config == null) { report.AppendLine("  " + asset + " : introuvable"); continue; }
                string g = (config.globalInstructions ?? "").Replace("sur la planète sauvage Zorion", "sur une planète alien sauvage");
                string r = (config.roleSpecificExamples ?? "").Replace("la faune de Zorion", "la faune de cette planète");
                if (g == config.globalInstructions && r == config.roleSpecificExamples) continue;
                Undo.RecordObject(config, "De-sci-fi planet name");
                config.globalInstructions = g;
                config.roleSpecificExamples = r;
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssetIfDirty(config);
                report.AppendLine("  " + asset + " : nom de planète « Zorion » retiré");
            }
            return report.ToString();
        }

        static string SetPersonality(string assetName, string oldMarker, string personality)
        {
            string path = PromptFolder + assetName + ".asset";
            var config = AssetDatabase.LoadAssetAtPath<AIPromptConfig>(path);
            if (config == null) return "  " + assetName + " : introuvable (" + path + ")";
            string current = System.Text.RegularExpressions.Regex.Replace(config.npcPersonality ?? "", @"\s+", " ");
            if (config.npcPersonality == personality) return "  " + assetName + " : déjà à jour";
            if (!current.Contains(oldMarker))
                return "  " + assetName + " : texte modifié entre-temps, laissé tel quel (à revoir à la main)";
            Undo.RecordObject(config, "De-sci-fi personality");
            config.npcPersonality = personality;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssetIfDirty(config);
            return "  " + assetName + " : npcPersonality mis à jour";
        }

        // ------------------------------------------------------------------ icons

        public static string BuildIconLibrary()
        {
            var library = AssetDatabase.LoadAssetAtPath<ItemIconLibrary>(IconLibraryPath);
            if (library == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/Resources/UI"))
                    AssetDatabase.CreateFolder("Assets/Resources", "UI");
                library = ScriptableObject.CreateInstance<ItemIconLibrary>();
                AssetDatabase.CreateAsset(library, IconLibraryPath);
            }

            library.icons.Clear();
            foreach (string guid in AssetDatabase.FindAssets("Icon_ t:Sprite", new[] { IconFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite == null) continue;
                library.icons.Add(new ItemIconLibrary.Entry { name = System.IO.Path.GetFileNameWithoutExtension(path), sprite = sprite });
            }
            library.icons.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);

            var missing = new List<string>();
            foreach (EquipmentDefinition def in EquipmentCatalog.All)
                if (!string.IsNullOrEmpty(def.iconName) && library.icons.Find(e => e.name == def.iconName) == null)
                    missing.Add(def.iconName);
            return "[Desci] Bibliothèque d'icônes : " + library.icons.Count + " icône(s) dans " + IconLibraryPath +
                   (missing.Count > 0 ? " ; MANQUANTES pour l'équipement : " + string.Join(", ", missing.ToArray()) : " ; équipement complet.");
        }

        // ------------------------------------------------------------------ helpers

        // Same rule as NPCHomePlacer.Sanitize (hamlet GameObject names).
        static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString();
        }

        static string Capitalize(string s)
        {
            return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Docs
{
    /// <summary>
    /// Sorting rules of the asset showcase scene (Tools/Claudius/Docs/Construire la scène vitrine).
    /// A new pack is filed by adding one line to <see cref="rules"/> (folder or pattern → theme) and one line to
    /// <see cref="packs"/> (so that its absence on a machine is reported). Anything unmatched lands in « À classer ».
    /// The asset is the source of truth: the defaults in code only seed it the first time.
    /// </summary>
    public class AssetShowcaseRules : ScriptableObject
    {
        public const string AssetPath = "Assets/Settings/Docs/AssetShowcaseRules.asset";
        public const string UnsortedTheme = "À classer";

        [Serializable]
        public class Rule
        {
            [Tooltip("Morceau de chemin d'asset, insensible à la casse ; « * » remplace n'importe quelle suite de caractères.")]
            public string pattern;
            public string theme;
            public Rule(string pattern, string theme) { this.pattern = pattern; this.theme = theme; }
        }

        [Serializable]
        public class Pack
        {
            public string folder;   // Assets/...
            public string label;    // nom affiché sur les étiquettes
            public Pack(string folder, string label) { this.folder = folder; this.label = label; }
        }

        [Serializable]
        public class Hidden
        {
            [Tooltip("Morceau de chemin d'asset (mêmes règles que le rangement).")]
            public string pattern;
            [Tooltip("Pourquoi l'asset n'est pas posé ; repris dans le rapport.")]
            public string reason;
            public Hidden(string pattern, string reason) { this.pattern = pattern; this.reason = reason; }
        }

        [Header("Sortie")]
        public string scenePath = "Assets/Scenes/AssetShowcase.unity";

        [Header("Thèmes (une allée chacun, dans cet ordre)")]
        public List<string> themes = new List<string>();

        [Header("Rangement : la première règle qui correspond gagne")]
        public List<Rule> rules = new List<Rule>();

        [Header("Packs connus (dossier → nom) ; un dossier absent donne un panneau « absent sur cette machine »")]
        public List<Pack> packs = new List<Pack>();

        [Header("Chemins ignorés (doublons HDRP, sauvegardes, UI)")]
        public List<string> excludes = new List<string>();

        [Header("Assets non posés mais listés dans le rapport (rendu faux hors de leur contexte)")]
        public List<Hidden> hidden = new List<Hidden>();

        [Header("Dossiers dont on montre aussi les modèles sans prefab (FBX, OBJ)")]
        public List<string> modelRoots = new List<string>();

        [Header("Mise en page (mètres)")]
        public float aisleLength = 110f;
        public float aisleGap = 7f;
        [Tooltip("Largeur minimale d'une case pour un asset normal.")]
        public float minCell = 1.2f;
        [Tooltip("Un asset dont la plus grande dimension est sous ce seuil est « petit ».")]
        public float smallSize = 0.5f;
        [Tooltip("Largeur minimale d'une case pour un petit asset.")]
        public float smallMinCell = 0.6f;
        [Tooltip("Hauteur du socle sous les petits assets (0 = pas de socle).")]
        public float plinthHeight = 0.9f;
        [Tooltip("Hauteur de ligne des étiquettes : bornes basse et haute.")]
        public float labelMinHeight = 0.03f;
        public float labelMaxHeight = 0.4f;
        public float cellPadding = 0.35f;
        public float packGap = 2.5f;
        public int iconColumns = 12;

        [Header("Performance")]
        [Tooltip("Marque les instances sans animation comme statiques (batching).")]
        public bool markStatic = true;
        [Tooltip("Coupe les lumières, caméras, sons et scripts des prefabs posés.")]
        public bool disableBehaviours = true;
        [Tooltip("Hauteur d'écran sous laquelle une étiquette n'est plus dessinée (0 = toujours).")]
        [Range(0f, 0.2f)] public float labelCullHeight = 0.012f;

        public static AssetShowcaseRules LoadOrCreate()
        {
            var rules = AssetDatabase.LoadAssetAtPath<AssetShowcaseRules>(AssetPath);
            if (rules != null) return rules;
            EnsureFolder(Path.GetDirectoryName(AssetPath).Replace('\\', '/'));
            rules = CreateInstance<AssetShowcaseRules>();
            rules.ResetToDefaults();
            AssetDatabase.CreateAsset(rules, AssetPath);
            AssetDatabase.SaveAssetIfDirty(rules);   // never SaveAssets: it would also flush pack materials Unity upgraded in memory
            Debug.Log("[Docs] Règles de la vitrine créées : " + AssetPath);
            return rules;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // ------------------------------------------------------------------ matching

        public static bool Matches(string path, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            if (pattern.IndexOf('*') < 0) return path.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
            string regex = Regex.Escape(pattern).Replace("\\*", ".*");
            return Regex.IsMatch(path, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public bool IsExcluded(string path)
        {
            foreach (string e in excludes) if (Matches(path, e)) return true;
            return false;
        }

        /// <summary>Reason why <paramref name="path"/> is listed in the report instead of being placed, or null.</summary>
        public string HiddenReason(string path)
        {
            foreach (Hidden h in hidden) if (h != null && Matches(path, h.pattern)) return string.IsNullOrEmpty(h.reason) ? "non posé" : h.reason;
            return null;
        }

        public string ThemeFor(string path)
        {
            foreach (Rule r in rules)
                if (r != null && !string.IsNullOrEmpty(r.theme) && Matches(path, r.pattern)) return r.theme;
            return UnsortedTheme;
        }

        /// <summary>Display name of the pack owning <paramref name="path"/>: longest known folder, else a guess from the path.</summary>
        public string PackFor(string path)
        {
            Pack best = null;
            foreach (Pack p in packs)
            {
                if (p == null || string.IsNullOrEmpty(p.folder)) continue;
                string folder = p.folder.TrimEnd('/') + "/";
                if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (best == null || p.folder.Length > best.folder.Length)) best = p;
            }
            if (best != null) return best.label;
            string[] parts = path.Split('/');
            if (parts.Length > 2 && parts[1] == "AssetsStore") return parts[2];
            if (parts.Length > 1 && (parts[1] == "Prefabs" || parts[1] == "Resources" || parts[1] == "Models")) return "Claudius";
            return parts.Length > 2 ? parts[1] : "Claudius";
        }

        // ------------------------------------------------------------------ defaults

        const string TBuildings = "Bâtiments et architecture";
        const string TFurniture = "Mobilier";
        const string TContainers = "Contenants";
        const string TRustic = "Props rustiques";
        const string TSalvage = "Épave et récupération";
        const string TTools = "Outils et forge";
        const string TWeapons = "Armes";
        const string TFood = "Cuisine et vivres";
        const string TLight = "Lumière et feu";
        const string TFences = "Clôtures, chemins et bois d'œuvre";
        const string TNature = "Nature et roches";
        const string TVegetation = "Végétation et arbres";
        const string TFauna = "Faune";
        const string TCharacters = "Personnages";
        const string TVfx = "VFX";
        const string TQuest = "Quête et gameplay";
        const string TOffTone = "Hors ton (sci-fi, cartoon)";

        [ContextMenu("Réinitialiser aux valeurs par défaut")]
        public void ResetToDefaults()
        {
            themes = new List<string>
            {
                TBuildings, TFurniture, TContainers, TRustic, TSalvage, TTools, TWeapons, TFood, TLight, TFences,
                TNature, TVegetation, TFauna, TCharacters, TVfx, TQuest, TOffTone
            };

            excludes = new List<string>
            {
                "/HD RENDER PIPELINE/", "/HDRP/", "/Built_in_RP/", "/Prefabs_HDRP/",
                "Assets/Prefabs/Buildings/ORIGINAL/", "Assets/_Recovery/", "Assets/_UALImport/",
                "Assets/Prefabs/StaminaBar", "Assets/Materials/"
            };

            hidden = new List<Hidden>
            {
                new Hidden("Assets/AssetsStore/RockBlobs/",
                           "FBX bruts sans prefab, à l'échelle d'import (jusqu'à 121 m de large) et en matériau Built-in (rose)"),
                new Hidden("Assets/AssetsStore/Sci-Fi Styled Modular Pack/Prefabs/Decorative elements/floor_corner_ornament.prefab",
                           "asset cassé : 2 matériaux pour 1 sous-maillage, erreur console « Material count ... higher than sub mesh count » dès qu'il est affiché")
            };

            modelRoots = new List<string> { "Assets/AssetsStore/Blink", "Assets/AssetsStore/Rabbits", "Assets/AssetsStore/RockBlobs" };

            packs = new List<Pack>
            {
                // Packs imported on 2026-12-14 (see .claude-docs/reference/ASSET_INVENTORY.md)
                new Pack("Assets/3D Game Kit Clay Pot", "3D Game Kit Clay Pot"),
                new Pack("Assets/APOO_GLB_bottle", "APOO bottles"),
                new Pack("Assets/Alstra Infinite", "Alstra Tool Set PolyPack"),
                new Pack("Assets/Ata Khani", "Ata Khani Sewer Props"),
                new Pack("Assets/Crates And Barrels Pack Volume 1 - Free Version", "Crates And Barrels"),
                new Pack("Assets/Dnk_Dev", "Dnk_Dev RockPack"),
                new Pack("Assets/Dzeruza", "Dzeruza CliffStonePackL"),
                new Pack("Assets/Easy3D", "Easy3D Stylized Farm"),
                new Pack("Assets/Gardening_Tools_Pack_26_PBR_objects", "Gardening Tools"),
                new Pack("Assets/LowPolyMedievalPropsLite", "LowPolyMedievalPropsLite"),
                new Pack("Assets/MedievalTavernPack", "MedievalTavernPack"),
                new Pack("Assets/Project1", "Blacksmith's Tools"),
                new Pack("Assets/RPG MEDIEVAL PROPS", "RPG MEDIEVAL PROPS"),
                new Pack("Assets/RainFall BenchAsset", "RainFall BenchAsset"),
                new Pack("Assets/RawWoodenFurnitureFree", "RawWoodenFurnitureFree"),
                new Pack("Assets/RockFREE", "RockFREE"),
                new Pack("Assets/ithappy", "ithappy Weapons FREE"),
                new Pack("Assets/project", "3D model Pack Baskets"),
                // Older third-party content
                new Pack("Assets/AssetsStore/3D_Sci-fi_ET_plants_ed_02", "Sci-fi ET plants"),
                new Pack("Assets/AssetsStore/ArvisMag_Assets", "ArvisMag SpaceShuttle"),
                new Pack("Assets/AssetsStore/Blink", "Blink animals"),
                new Pack("Assets/AssetsStore/Cartoon Animal Pack 01", "Cartoon Animal Pack 01"),
                new Pack("Assets/AssetsStore/Columns ancient  ruins", "Columns ancient ruins"),
                new Pack("Assets/AssetsStore/FreeAnimatedSpaceMan", "FreeAnimatedSpaceMan"),
                new Pack("Assets/AssetsStore/IgniteCoders", "IgniteCoders Water"),
                new Pack("Assets/AssetsStore/JC_StylizedRocks_Lite", "JC_StylizedRocks_Lite"),
                new Pack("Assets/AssetsStore/Megapoly.Art", "Megapoly Vintage Controls"),
                new Pack("Assets/AssetsStore/Rabbits", "Rabbits"),
                new Pack("Assets/AssetsStore/RockBlobs", "RockBlobs"),
                new Pack("Assets/AssetsStore/Rocks and Boulders 2", "Rocks and Boulders 2"),
                new Pack("Assets/AssetsStore/Sci-Fi Styled Modular Pack", "Sci-Fi Styled Modular Pack"),
                new Pack("Assets/AssetsStore/TerrainSampleAssets", "TerrainSampleAssets"),
                new Pack("Assets/UnityTechnologies/ParticlePack", "Unity ParticlePack"),
                new Pack("Assets/URP GanzSe Free Modular Character Pack", "GanzSe Modular Character"),
                new Pack("Assets/JC_StylizedModularCharacters", "JC Stylized Characters"),
                // Project-owned heavy folders kept out of Git: prefabs that use them come up empty when they are missing
                new Pack("Assets/Models/Props", "Claudius (Models/Props)"),
                new Pack("Assets/Models/Vegetation", "Claudius (Models/Vegetation)"),
                new Pack("Assets/Models/Buildings", "Claudius (Models/Buildings)")
            };

            rules = new List<Rule>
            {
                // --- hors ton d'abord : ces packs ne se mélangent pas aux allées utiles
                new Rule("Assets/AssetsStore/Sci-Fi Styled Modular Pack/", TOffTone),
                new Rule("Assets/AssetsStore/Megapoly.Art/", TOffTone),
                new Rule("Assets/AssetsStore/FreeAnimatedSpaceMan/", TOffTone),
                new Rule("Assets/AssetsStore/Cartoon Animal Pack 01/", TOffTone),
                new Rule("Assets/ithappy/", TOffTone),
                new Rule("Assets/LowPolyMedievalPropsLite/", TOffTone),
                new Rule("Assets/Alstra Infinite/", TOffTone),
                new Rule("Assets/Prefabs/Monitor_Round", TOffTone),
                new Rule("Assets/Prefabs/Quest/TerminalPrefab", TOffTone),
                new Rule("Assets/Prefabs/Buildings/Magic Tower/", TOffTone),

                // --- VFX, personnages, faune, quête
                new Rule("Assets/UnityTechnologies/ParticlePack/", TVfx),
                new Rule("Assets/URP GanzSe Free Modular Character Pack/", TCharacters),
                new Rule("Assets/JC_StylizedModularCharacters/", TCharacters),
                new Rule("Assets/Resources/Player/", TCharacters),
                new Rule("NPC_Template", TCharacters),
                new Rule("Dr. Elena Vasquez", TCharacters),
                new Rule("Assets/Prefabs/Quest/NPC_Quest", TCharacters),
                new Rule("Assets/Prefabs/Creatures/", TFauna),
                new Rule("Assets/AssetsStore/Blink/", TFauna),
                new Rule("Assets/AssetsStore/Rabbits/", TFauna),
                new Rule("Assets/Prefabs/Quest/", TQuest),
                new Rule("Assets/Prefabs/Save/", TQuest),

                // --- épave et récupération
                new Rule("Assets/Prefabs/Vehicles/", TSalvage),
                new Rule("Assets/AssetsStore/ArvisMag_Assets/", TSalvage),
                new Rule("Assets/Prefabs/Props/Vignettes/", TSalvage),
                new Rule("/Anchor", TSalvage),

                // --- lumière et feu (avant mobilier et bâtiments)
                new Rule("Lantern", TLight),
                new Rule("/Lamp_", TLight),
                new Rule("/Chandelier", TLight),
                new Rule("/Fireplace", TLight),
                new Rule("Assets/Prefabs/World/Campfire/", TLight),
                new Rule("Hamlet_CookTripod", TLight),
                new Rule("Hamlet_Chimney", TLight),

                // --- bâtiments
                new Rule("Assets/MedievalTavernPack/Prefabs/Architecture/", TBuildings),
                new Rule("Assets/Prefabs/Buildings/", TBuildings),
                new Rule("Assets/AssetsStore/Columns ancient  ruins/", TBuildings),
                new Rule("/Forge_Shelter", TBuildings),
                new Rule("/Granary_Raised", TBuildings),
                new Rule("/Grange_Barn", TBuildings),
                new Rule("/Healer_Corner", TBuildings),
                new Rule("/Herbalist_Workshop", TBuildings),
                new Rule("/Poste_", TBuildings),

                // --- armes, cuisine
                new Rule("/Shield_", TWeapons),
                new Rule("/Knife_", TWeapons),
                new Rule("Assets/MedievalTavernPack/Prefabs/Ornaments/Axe", TWeapons),
                new Rule("Assets/MedievalTavernPack/Prefabs/Tableware/", TFood),
                new Rule("Hamlet_VegBed", TFood),
                new Rule("Prop_HayBales", TFood),

                // --- contenants
                new Rule("Assets/3D Game Kit Clay Pot/", TContainers),
                new Rule("Assets/APOO_GLB_bottle/", TContainers),
                new Rule("Assets/Crates And Barrels Pack Volume 1 - Free Version/", TContainers),
                new Rule("Assets/project/3D model Pack Baskets/", TContainers),
                new Rule("/Barrel", TContainers),
                new Rule("/Barel", TContainers),
                new Rule("/Box_", TContainers),
                new Rule("/Crate", TContainers),
                new Rule("/Bucket", TContainers),
                new Rule("/Trunk", TContainers),
                new Rule("Hamlet_BarrelsBaskets", TContainers),
                new Rule("Prop_CratesSacks", TContainers),

                // --- mobilier
                new Rule("Assets/MedievalTavernPack/Prefabs/Furniture/", TFurniture),
                new Rule("Assets/RawWoodenFurnitureFree/", TFurniture),
                new Rule("Assets/RainFall BenchAsset/", TFurniture),

                // --- outils et forge
                new Rule("Assets/Gardening_Tools_Pack_26_PBR_objects/", TTools),
                new Rule("Assets/Project1/", TTools),
                new Rule("/Axe", TTools),
                new Rule("/Hammer", TTools),
                new Rule("/Pickaxe", TTools),
                new Rule("/Pitchfork", TTools),
                new Rule("/Rake", TTools),

                // --- clôtures, chemins, bois d'œuvre
                new Rule("/Fence", TFences),
                new Rule("Palisade", TFences),
                new Rule("Assets/Prefabs/Props/Paths/", TFences),
                new Rule("/Ladder_", TFences),
                new Rule("/Scaffold_", TFences),
                new Rule("/Wooden_Plank", TFences),
                new Rule("/PlanksPile", TFences),
                new Rule("/Rope", TFences),
                new Rule("/Wooden Sign", TFences),
                new Rule("Prop_Firewood", TFences),

                // --- végétation (avant nature : herbes des packs de roches)
                new Rule("/SM_Grass", TVegetation),
                new Rule("/Dandelion", TVegetation),
                new Rule("/LongGrass", TVegetation),
                new Rule("/Small Leaves", TVegetation),
                new Rule("GlowMushrooms", TVegetation),
                new Rule("MushroomTree", TVegetation),
                new Rule("Assets/Prefabs/Vegetation/", TVegetation),
                new Rule("Assets/Prefabs/Trees/", TVegetation),
                new Rule("Assets/Prefabs/Plants/", TVegetation),
                new Rule("Assets/AssetsStore/TerrainSampleAssets/", TVegetation),
                new Rule("Assets/AssetsStore/3D_Sci-fi_ET_plants_ed_02/", TVegetation),

                // --- nature et roches
                new Rule("Assets/Dzeruza/", TNature),
                new Rule("Assets/Dnk_Dev/", TNature),
                new Rule("Assets/RockFREE/", TNature),
                new Rule("Assets/AssetsStore/Rocks and Boulders 2/", TNature),
                new Rule("Assets/AssetsStore/JC_StylizedRocks_Lite/", TNature),
                new Rule("Assets/AssetsStore/RockBlobs/", TNature),
                new Rule("Assets/AssetsStore/IgniteCoders/", TNature),
                new Rule("Assets/Prefabs/Rocks/", TNature),
                new Rule("Assets/Prefabs/Props/Nature/", TNature),
                new Rule("Assets/Prefabs/Water/", TNature),
                new Rule("/Rock", TNature),
                new Rule("/Small Stone", TNature),
                new Rule("/CrystalCluster", TNature),

                // --- le reste des props rustiques
                new Rule("Assets/Prefabs/Props/Rustic/", TRustic),
                new Rule("Assets/Easy3D/", TRustic)
            };
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.Vegetation
{
    /// <summary>Comment une entrée est peinte dans le TerrainData.</summary>
    public enum VegetationKind
    {
        /// <summary>Prototype d'arbre du terrain : échelle/rotation/couleur par instance, collider possible.</summary>
        Tree,
        /// <summary>Couche de détail (mesh instancié) : herbe, fougères… jamais de collision.</summary>
        Detail
    }

    /// <summary>Collider du prototype d'arbre de terrain (un seul par prototype : il vaut pour toutes ses instances).</summary>
    public enum PrototypeColliderMode
    {
        /// <summary>Comportement historique : capsule si blocksMovement, sinon rien.</summary>
        Auto,
        /// <summary>Aucun collider.</summary>
        None,
        /// <summary>Capsule verticale (troncs).</summary>
        Capsule,
        /// <summary>
        /// Boîte ajustée au mesh du prototype (rochers), légèrement rentrée à l'horizontale —
        /// seulement si la plus petite instance possible (plus grande dimension × minScale) atteint
        /// RockMinSize ; en dessous, aucun collider (cailloux enjambables). Pas de MeshCollider :
        /// le TerrainCollider l'ignore sur les arbres de terrain (testé en Play, Unity 6.3), alors
        /// que Box et Capsule fonctionnent et suivent la rotation de l'instance.
        /// </summary>
        RockBox
    }

    /// <summary>Quand l'outil doit fabriquer une version « terrain-ready » du prefab.</summary>
    public enum PrototypeBakeMode
    {
        /// <summary>Bake seulement si le prefab n'est pas utilisable tel quel (pas de LODGroup racine, collider à corriger, enfoncement).</summary>
        Auto,
        /// <summary>Toujours fusionner les meshes dans un prefab généré.</summary>
        Always,
        /// <summary>Utiliser le prefab source tel quel (il doit être terrain-ready).</summary>
        Never
    }

    /// <summary>
    /// Place écologique d'une entrée : décide sur quel champ du paysage elle se cale
    /// (forêt, lisière, prairie, rive, éboulis, affleurement…).
    /// </summary>
    public enum EcologicalRole
    {
        /// <summary>Aucun : seules les règles d'habitat et le bruit de massif comptent.</summary>
        None,
        /// <summary>Arbres de canopée : cœurs de forêt (densité ∝ forêt²).</summary>
        ForestCanopy,
        /// <summary>Sous-bois : sous le couvert forestier.</summary>
        Understory,
        /// <summary>Lisière / écotone : maximal en bordure de forêt.</summary>
        ForestEdge,
        /// <summary>Prairie, clairière : hors forêt.</summary>
        Meadow,
        /// <summary>Ripisylve : bande le long des lacs et rivières.</summary>
        Riparian,
        /// <summary>Éboulis : pied des pentes raides / falaises (bande de distance réglable → tri des tailles).</summary>
        Scree,
        /// <summary>Affleurement : crêtes et faces raides.</summary>
        Outcrop,
        /// <summary>Blocs de rive / de lit de rivière.</summary>
        Shore,
        /// <summary>Rochers isolés, partout (faible densité).</summary>
        Scatter,
        /// <summary>Uniquement pour « attachTo » : n'importe quel rocher (Scree/Outcrop/Shore/Scatter/Cliff).</summary>
        AnyRock,
        /// <summary>Pan de falaise : faces raides (≈ 40-70°), encastré dans la pente, face vers la vallée.</summary>
        Cliff
    }

    /// <summary>
    /// Une essence / un élément de décor et ses règles d'habitat.
    /// Toutes les altitudes sont relatives au niveau de l'eau.
    /// </summary>
    [Serializable]
    public class VegetationEntry
    {
        public string label = "New entry";
        public bool enabled = true;
        public GameObject prefab;
        public VegetationKind kind = VegetationKind.Tree;
        [Tooltip("Place dans le paysage (forêt, lisière, prairie, rive, éboulis…).")]
        public EcologicalRole role = EcologicalRole.None;

        [Header("Densité")]
        [Tooltip("Instances pour 100 m² dans un habitat idéal (au cœur du champ visé).")]
        [Min(0f)] public float densityPer100m2 = 1f;
        [Tooltip("Distance minimale (m) avec toute autre instance d'arbre (arbres uniquement).")]
        [Min(0f)] public float minSpacing = 2f;

        [Header("Échelle / variation")]
        [Min(0.01f)] public float minScale = 0.8f;
        [Min(0.01f)] public float maxScale = 1.2f;
        [Tooltip("Variation hauteur/largeur indépendante (0 = proportions conservées).")]
        [Range(0f, 0.5f)] public float aspectJitter = 0.1f;
        [Tooltip("Teinte appliquée aléatoirement (lerp blanc → cette couleur).")]
        public Color tint = new Color(0.85f, 0.95f, 0.8f, 1f);
        [Range(0f, 1f)] public float colorVariation = 0.3f;

        [Header("Habitat")]
        [Tooltip("Pente autorisée en degrés.")]
        public Vector2 slopeRange = new Vector2(0f, 30f);
        [Tooltip("Altitude au-dessus de l'eau (m), min/max.")]
        public Vector2 altitudeRange = new Vector2(0.3f, 60f);
        [Tooltip("La densité décroît jusqu'à 0 sur ces derniers mètres sous l'altitude max (limite des arbres).")]
        [Min(0f)] public float altitudeFade = 0f;
        [Tooltip("Arbres rabougris : l'échelle descend jusqu'à 55 % dans la bande de raréfaction en altitude.")]
        public bool stuntNearTreeline;
        [Tooltip("0 = indifférent, 1 = presque uniquement sur les pentes raides.")]
        [Range(0f, 1f)] public float preferSteep = 0f;
        [Tooltip("Humidité : 0 = sec (hauteurs, versants sud, loin de l'eau), 1 = rive / fond de vallée.")]
        public Vector2 moistureRange = new Vector2(0f, 1f);
        [Tooltip("Éboulis : distance (m) au pied de la pente raide la plus proche. Gros blocs = plus loin en aval.")]
        public Vector2 screeDistance = new Vector2(3f, 25f);
        [Tooltip("Couvert forestier maximal (0..1). 1 = pas de limite ; ex. 0,6 = exclu du cœur de la jungle.")]
        [Range(0f, 1f)] public float maxForest = 1f;

        [Header("Massifs (bruit propre à l'espèce)")]
        [Tooltip("Taille moyenne d'un massif (m).")]
        [Min(1f)] public float patchSize = 40f;
        [Tooltip("Part du terrain couverte par des massifs (0..1). 1 = pas de modulation.")]
        [Range(0f, 1f)] public float patchCoverage = 0.5f;
        [Tooltip("Douceur du bord des massifs.")]
        [Range(0.01f, 0.5f)] public float patchSoftness = 0.15f;

        [Header("Regroupement (arbres)")]
        [Tooltip("Rejets moyens autour de chaque « parent » de la même espèce (0 = individus isolés).")]
        [Min(0f)] public float clusterChildren = 0f;
        [Tooltip("Rayon (m) autour du parent où poussent les rejets.")]
        [Min(0f)] public float clusterRadius = 8f;
        [Tooltip("Pousse aussi autour des instances d'un autre rôle (sous-bois sous les grands arbres, cailloux autour des rochers).")]
        public EcologicalRole attachTo = EcologicalRole.None;
        [Tooltip("Nombre moyen d'instances autour de chaque hôte.")]
        [Min(0f)] public float attachCount = 0f;
        [Tooltip("Rayon (m, à l'échelle 1 de l'hôte) autour de l'hôte.")]
        [Min(0f)] public float attachRadius = 6f;

        [Header("Exclusions")]
        [Tooltip("Facteur appliqué aux distances de dégagement (zones, bâtiments). 1 = normal, <1 = ose s'approcher.")]
        [Min(0f)] public float clearanceFactor = 1f;
        [Tooltip("Autorisée en bordure des ruines (zones de type Ruins).")]
        public bool allowedNearRuins = true;

        [Header("Prototype (arbres)")]
        [Tooltip("Ajoute un CapsuleCollider : bloque le joueur, les PNJ et les créatures.")]
        public bool blocksMovement;
        [Tooltip("Rayon du capsule collider relatif à la demi-emprise du mesh.")]
        [Range(0.1f, 1f)] public float colliderRadiusFactor = 0.6f;
        [Tooltip("Collider du prototype. Auto = capsule si blocksMovement. RockBox = rochers (au-dessus de 0,6 m seulement). " +
                 "Indépendant de blocksMovement, qui règle aussi l'espacement des arbres.")]
        public PrototypeColliderMode colliderMode = PrototypeColliderMode.Auto;
        [Tooltip("Part de la hauteur du mesh enfoncée dans le sol (rochers).")]
        [Range(0f, 0.5f)] public float sinkFraction;
        public PrototypeBakeMode bakeMode = PrototypeBakeMode.Auto;
        [Range(0f, 1f)] public float bendFactor;
        [Tooltip("Posé en GameObject de scène incliné selon la pente (comme les rochers) : troncs couchés, dalles moussues…")]
        public bool placeAsObject;

        [Header("Prototype (détails)")]
        public Color healthyColor = Color.white;
        public Color dryColor = new Color(0.85f, 0.8f, 0.6f, 1f);
        [Tooltip("Nombre max d'instances de détail par cellule (sécurité perf).")]
        [Range(1, 16)] public int maxPerCell = 4;

        public bool IsValid => enabled && prefab != null && (densityPer100m2 > 0f || attachCount > 0f);

        public bool IsRock => role == EcologicalRole.Scree || role == EcologicalRole.Outcrop ||
                              role == EcologicalRole.Shore || role == EcologicalRole.Scatter ||
                              role == EcologicalRole.Cliff;

        /// <summary>Converti en GameObject de scène par <see cref="RockObjectPlacer"/>.</summary>
        public bool IsSceneObject => (IsRock || placeAsObject) && attachTo == EcologicalRole.None;
    }

    /// <summary>
    /// Modèle de paysage : humidité (rives, fonds de vallée, ubac/adret) et couvert forestier
    /// (massifs à grande échelle, lisières en dégradé, clairières). Partagé par toutes les entrées.
    /// </summary>
    [Serializable]
    public class VegetationEcologySettings
    {
        [Header("Champs")]
        [Tooltip("Résolution (m) des champs calculés sur tout le monde.")]
        [Range(2f, 16f)] public float fieldCellSize = 4f;

        [Header("Humidité")]
        [Tooltip("Largeur (m) de la bande humide le long de l'eau (décroissance exponentielle).")]
        public float riparianWidth = 80f;
        [Tooltip("Altitude (m au-dessus de l'eau) où l'effet « plaine basse » s'annule.")]
        public float lowlandHeight = 180f;
        public float riparianWeight = 0.45f;
        public float lowlandWeight = 0.45f;
        [Tooltip("Bonus des creux de vallée (relief à grande échelle négatif).")]
        public float valleyWeight = 0.2f;
        [Tooltip("Versant nord (ubac) plus humide, versant sud (adret) plus sec.")]
        public float aspectWeight = 0.12f;
        [Tooltip("Pluies orographiques : les versants montagneux sont plus humides (verts) que les plaines sèches.")]
        public float orographicWeight = 0.35f;
        [Tooltip("Altitude (m au-dessus de l'eau) début / plein de l'effet orographique.")]
        public Vector2 orographicAltitude = new Vector2(70f, 200f);
        public float moistureNoiseSize = 160f;
        public float moistureNoiseWeight = 0.3f;

        [Header("Forêt")]
        [Tooltip("Taille des grands massifs forestiers (m).")]
        public float forestNoiseLarge = 300f;
        [Tooltip("Variation moyenne d'échelle (m).")]
        public float forestNoiseMedium = 85f;
        [Tooltip("Influence de l'humidité sur le couvert.")]
        public float forestMoistureWeight = 0.65f;
        [Tooltip("Seuil de forêt : plus haut = moins de forêt.")]
        [Range(0f, 1f)] public float forestThreshold = 0.52f;
        [Tooltip("Largeur de la lisière (dégradé) en unités de bruit.")]
        [Range(0.02f, 0.4f)] public float forestEdgeWidth = 0.16f;
        [Tooltip("Taille des clairières (m).")]
        public float clearingNoiseSize = 70f;
        [Tooltip("Seuil des clairières : plus bas = plus de clairières.")]
        [Range(0.4f, 1f)] public float clearingThreshold = 0.64f;
        [Tooltip("Début / fin (m au-dessus de l'eau) de la limite des arbres.")]
        public Vector2 treeline = new Vector2(150f, 215f);
        [Tooltip("Pente (°) où le couvert forestier commence / finit de disparaître (falaises nues).")]
        public Vector2 forestSlopeCut = new Vector2(30f, 45f);
        [Tooltip("Crêtes dégagées : relief local (m au-dessus des environs) où le couvert commence / finit de disparaître. (0,0) = désactivé.")]
        public Vector2 ridgeOpen = Vector2.zero;

        [Header("Roches")]
        [Tooltip("Pente (°) à partir de laquelle une face est « raide » (source des éboulis).")]
        public float cliffAngle = 36f;
    }

    /// <summary>Règles d'exclusion communes à toutes les entrées.</summary>
    [Serializable]
    public class VegetationExclusionSettings
    {
        [Header("Eau")]
        [Tooltip("Nom du GameObject dont le Y donne le niveau de l'eau (vide = valeur fixe).")]
        public string waterObjectName = "WaterBlock_50m";
        public float fallbackWaterLevel = 1.5f;

        [Header("Zones de quête")]
        [Tooltip("Marge ajoutée au rayon de chaque QuestZone (m).")]
        public float zoneMargin = 6f;
        [Tooltip("Rayon minimal d'une zone sans collider (m).")]
        public float minZoneRadius = 12f;
        [Tooltip("Largeur du fondu de densité au-delà de la zone dégagée (m).")]
        public float zoneFadeWidth = 12f;
        [Tooltip("Ruines : part du rayon gardée totalement dégagée (le reste reçoit une végétation clairsemée).")]
        [Range(0f, 1f)] public float ruinsInnerClearFraction = 0.55f;

        [Header("Bâtiments / colliders")]
        [Tooltip("Marge autour des bounds des colliders statiques (m).")]
        public float colliderMargin = 2.5f;
        [Tooltip("Les colliders plus larges que ça (m) sont ignorés (sols, volumes géants).")]
        public float maxColliderFootprint = 120f;
        [Tooltip("Racines dont les colliders sont ignorés (créatures, PNJ, joueur…).")]
        public List<string> ignoredRootNames = new List<string> { "Faune", "NPC", "Player", "TRex", "Velociraptor", "Brachiosaurus", "UI", "InteractionCanvas", RockObjectPlacer.RootName, "PathDressing" };

        [Header("Chemins")]
        [Tooltip("Demi-largeur (m) gardée nue de part et d'autre des chemins (WorldPathNetwork) : demi-largeur du chemin + 1 m. 0 = pas d'exclusion.")]
        [Min(0f)] public float pathClearance = 2.75f;

        [Header("Points dégagés")]
        public List<ClearingAnchor> anchors = new List<ClearingAnchor>
        {
            new ClearingAnchor { objectName = "ShuttleWreck", radius = 35f },
            new ClearingAnchor { objectName = "PlayerRespawn", radius = 12f },
            new ClearingAnchor { objectName = "Player", radius = 10f }
        };
    }

    /// <summary>
    /// Repeinte du sol (splatmap) à partir des mêmes champs écologiques que la végétation :
    /// sous-bois humifère, prairies humides / sèches, bruyère d'altitude, roche sur les pentes
    /// raides et en altitude, galets / vase sur les rives. Les couches sont désignées par NOM
    /// parmi celles déjà présentes sur les terrains : l'outil n'en ajoute ni n'en réordonne jamais
    /// (les bruits de pas se basent sur l'index des couches). Une couche absente = règle ignorée.
    /// </summary>
    [Serializable]
    public class VegetationGroundSettings
    {
        [Tooltip("Repeindre le sol pendant « Clear + Generate ».")]
        public bool enabled = true;

        [Header("Couches (noms des TerrainLayer)")]
        public string forestFloorLayer = "Grass_Soil_TerrainLayer";
        public string humidMeadowLayer = "Grass_B_TerrainLayer";
        public string riparianLayer = "Grass_A_TerrainLayer";
        public string dryLayer = "Grass_Dry_TerrainLayer";
        public string heatherLayer = "Heather_TerrainLayer";
        public string rockLayer = "Rock_TerrainLayer";
        public string screeLayer = "rock_C_TerrainLayer";
        [Tooltip("Rives : galets (part 1 - shoreMudShare) et vase (part shoreMudShare).")]
        public string shorePebbleLayer = "rock_C_TerrainLayer";
        public string shoreMudLayer = "Grass_Soil_TerrainLayer";
        [Range(0f, 1f)] public float shoreMudShare = 0.4f;

        [Header("Règles")]
        [Tooltip("Pente (°) début / plein de la roche nue.")]
        public Vector2 rockSlope = new Vector2(34f, 46f);
        [Tooltip("Altitude (m au-dessus de l'eau) début / plein de la roche d'altitude.")]
        public Vector2 rockAltitude = new Vector2(225f, 300f);
        [Tooltip("Largeur (m) de la bande de rive (galets / vase).")]
        public float shoreWidth = 9f;
        [Tooltip("Largeur (m) de la bande d'éboulis au pied des pentes raides.")]
        public float screeWidth = 12f;
        [Tooltip("Couvert forestier début / plein du sous-bois.")]
        public Vector2 forestFloor = new Vector2(0.3f, 0.75f);
        [Tooltip("Part minimale de litière brune sous canopée dense (0 = taches de litière seules, sans renfort).")]
        [Range(0f, 1f)] public float denseCanopyLitter = 0f;
        [Tooltip("Couvert forestier début / plein du renfort de litière sous canopée dense.")]
        public Vector2 denseCanopyForest = new Vector2(0.7f, 0.9f);
        [Tooltip("Humidité début / plein de la prairie verte (en dessous : herbe sèche).")]
        public Vector2 humidMoisture = new Vector2(0.26f, 0.48f);
        [Tooltip("Largeur (m) de la bande verte franche le long de l'eau.")]
        public float riparianWidth = 30f;
        [Tooltip("Altitude début / plein de la bruyère (si sec).")]
        public Vector2 heatherAltitude = new Vector2(120f, 190f);
        [Tooltip("Taille (m) du bruit qui casse les limites entre couches.")]
        public float noiseSize = 22f;
        [Range(0f, 1f)] public float noiseStrength = 0.45f;
        [Tooltip("Contraste du mélange (1 = doux, 3 = transitions nettes).")]
        [Range(1f, 4f)] public float sharpness = 2.2f;
    }

    /// <summary>Un point du monde (par nom de GameObject) à garder dégagé.</summary>
    [Serializable]
    public class ClearingAnchor
    {
        public string objectName;
        [Min(0f)] public float radius = 10f;
    }

    /// <summary>
    /// Preset de peuplement végétal d'un terrain. Ré-exécutable : « Clear + Generate »
    /// remplace uniquement ce que ce profil gère (les autres prototypes restent intacts).
    /// </summary>
    [CreateAssetMenu(menuName = "Claudius/Vegetation Scatter Profile", fileName = "VegetationScatterProfile")]
    public class VegetationScatterProfile : ScriptableObject
    {
        [Tooltip("Graine : même graine + mêmes règles = même résultat.")]
        public int seed = 1337;

        [Header("Budget")]
        [Tooltip("Plafond d'instances d'arbres par terrain (sécurité perf).")]
        public int maxTreeInstancesPerTerrain = 20000;

        [Tooltip("Dossier des prefabs terrain-ready générés.")]
        public string generatedPrefabFolder = "Assets/Prefabs/Vegetation/Generated";

        [Header("Matériaux de feuillage")]
        [Tooltip("Remplacer (dans les prototypes générés) les matériaux non compatibles URP — shader graph HDRP TerrainGrass — par des copies « Claudius/FoliageURP ». Les originaux ne sont jamais modifiés.")]
        public bool convertFoliageMaterials = true;
        [Tooltip("Dossier des copies de matériaux URP.")]
        public string foliageMaterialFolder = "Assets/Settings/Vegetation/Materials";

        public VegetationEcologySettings ecology = new VegetationEcologySettings();
        public VegetationGroundSettings ground = new VegetationGroundSettings();
        public VegetationExclusionSettings exclusions = new VegetationExclusionSettings();
        public List<VegetationEntry> entries = new List<VegetationEntry>();
    }
}

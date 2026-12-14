using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Piece = Claudius.EditorTools.Paths.PathVignetteSet.Piece;
using Vignette = Claudius.EditorTools.Paths.PathVignetteSet.Vignette;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// The default catalogue of roadside vignettes (BUG-20261214-144738: "each POI / prop must tell a story").
    /// Colonists from the stars living rustic lives on Zorion: no visible tech except the shuttle wreck and what was
    /// salvaged from it; dinosaurs; glowing alien plants. Prefabs are looked up by path, then by file name (packs may
    /// move under Assets/AssetsStore). Built-in (pink) prefabs are listed as alternatives but skipped by the placer
    /// until their materials are converted to URP.
    /// </summary>
    public static class PathVignetteDefaults
    {
        const string Menu = "Tools/Claudius/Paths/Vignettes/";

        const string Rustic = "Assets/Prefabs/Props/Rustic/";
        const string Nature = "Assets/Prefabs/Props/Nature/";
        const string Bones = "Assets/Prefabs/Props/Nature/Skeleton/";
        const string PathsDir = "Assets/Prefabs/Props/Paths/";
        const string Rpg = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/";
        const string Bench = "Assets/RainFall BenchAsset/URP/Prefabs/";
        const string Pots = "Assets/3D Game Kit Clay Pot/Prefabs/";
        const string Bottles = "Assets/APOO_GLB_bottle/GLB_prefab/";
        const string Rocks = "Assets/Dnk_Dev/RockPack/Prefab/";
        const string Garden = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/";          // Built-in: skipped until converted
        const string Baskets = "Assets/project/3D model Pack Baskets/Prefabs/";                // Built-in: skipped until converted

        // Salvage from the shuttle: sub-meshes of the ARES model with the wreck materials (BuildScrapPrefabs).
        public const string ScrapDir = "Assets/Prefabs/Props/Vignettes/";
        public const string ScrapDoor = ScrapDir + "Scrap_HullDoor.prefab";
        const string ShuttleFbx = "Assets/Models/Vehicles/Shuttle/ares_shuttle.fbx";
        const string WreckFallbackMaterial = "Assets/Models/Vehicles/Shuttle/Materials/Wreck/mat_metal_painted_grey_warm_wreck.mat";

        static readonly string[] Sticks =
        {
            Nature + "RealStick_1.prefab", Nature + "RealStick_2.prefab", Nature + "RealStick_3.prefab",
            Nature + "RealStick_4.prefab", Nature + "RealStick_5.prefab", Nature + "RealStick_6.prefab"
        };
        static readonly string[] Stones =
        {
            Nature + "RealStone_1.prefab", Nature + "RealStone_2.prefab", Nature + "RealStone_3.prefab",
            Nature + "RealStone_4.prefab", Nature + "RealStone_5.prefab", Nature + "RealStone_6.prefab"
        };

        [MenuItem(Menu + "Select Vignette Set", priority = 60)]
        static void SelectMenu()
        {
            PathVignetteSet set = PathVignetteSet.LoadOrCreate(PathDressingSettings.LoadOrCreate().vignetteSetPath);
            Selection.activeObject = set;
            EditorGUIUtility.PingObject(set);
        }

        [MenuItem(Menu + "Reset Vignettes to Defaults", priority = 61)]
        static void ResetMenu()
        {
            PathVignetteSet set = PathVignetteSet.LoadOrCreate(PathDressingSettings.LoadOrCreate().vignetteSetPath);
            Fill(set);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            Debug.Log("[Paths] Vignettes reset to the defaults (" + set.vignettes.Count + "). Run Dress Paths to place them.");
        }

        [MenuItem(Menu + "Build Scrap Prefabs (from the shuttle wreck)", priority = 62)]
        static void ScrapMenu() { Debug.Log("[Paths] " + BuildScrapPrefabs()); }

        // ------------------------------------------------------------------ catalogue

        public static void Fill(PathVignetteSet set)
        {
            BuildScrapPrefabs();
            set.vignettes = new List<Vignette>
            {
                BrokenCart(), Cairn(), HunterCache(), Grave(), AbandonedCamp(), GnawedCarcass(), PatchedFootbridge(),
                HamletMilestone(), DraggedWreckage(), RainShelter(), LightOffering(), UnfinishedFelling(), GiantCrossing()
            };
            // Themes shared with the imported scenes: near-duplicates keep familySpacing (600 m) apart.
            string[] families = { "cargaison", "", "cache", "tombe", "camp", "", "pont", "", "epave", "abri", "", "bucheron", "herbivore" };
            for (int i = 0; i < families.Length && i < set.vignettes.Count; i++) set.vignettes[i].family = families[i];
            Debug.Log("[Paths] " + PathVignetteImport.AppendTo(set.vignettes));
        }

        // 1. A haulier bound for the barn broke a wheel in a rut; what could be carried was saved, the rest left.
        static Vignette BrokenCart()
        {
            var v = V(1, "Charrette brisée", "Un charroi vers La Grange a cassé une roue dans l'ornière ; on a sauvé ce qu'on pouvait porter, le reste est resté là.");
            v.onGameTrail = false; v.minHamletDistance = 300f; v.maxHamletDistance = 1500f; v.maxSlope = 14f; v.maxRelief = 1f;
            v.copies = 5; v.radius = 3.5f; v.edgeOffset = new Vector2(1.5f, 3f);
            // The cart has lost its left front wheel: it lies tipped on that corner, the load spilled downhill.
            v.pieces.Add(P("charrette renversée sur le flanc", Rustic + "Prop_Cart.prefab").At(0f, 0.6f).Rot(74f, 90f, 6f).Sink(0.12f).Align(0.2f).Tilt(2f).Yaw(6f).Solid());
            v.pieces.Add(P("roue arrachée, à plat", Bench + "SmallHalfLogFirst.prefab", Bench + "SmallHalfLogSecond.prefab").At(-2.1f, 1.5f).Stretch(1f, 0.35f, 1f).Fit(0.95f).Sink(0.03f).Align(1f));
            v.pieces.Add(P("roue de rechange appuyée", Bench + "SmallHalfLogSecond.prefab", Bench + "SmallHalfLogFirst.prefab").At(1.3f, -0.55f).Stretch(1f, 0.35f, 1f).Rot(0f, 0f, 72f).Fit(0.95f).Sink(0.05f).Align(0f).Chance(0.6f));
            v.pieces.Add(P("caisse ouverte renversée", Rpg + "Crate2Open.prefab").At(-1.9f, -0.4f).Rot(0f, 30f, 88f).Fit(0.8f).Sink(0.06f).Solid());
            v.pieces.Add(P("caisse tombée, de travers", Rpg + "Crate1.prefab", Rpg + "Crate2.prefab").At(-1.2f, 1.9f).Rot(24f, 50f, 12f).Fit(0.7f).Sink(0.15f).Align(0.3f).Solid());
            v.pieces.Add(P("tonneau couché, roulé plus loin", Rpg + "Barel1.prefab").At(-2.8f, 2.6f).Orient(VignetteOrient.LongestSide).Rot(0f, 35f, 0f).Fit(0.95f).Sink(0.1f).Yaw(20f).Solid());
            v.pieces.Add(P("planches de ridelle arrachées", Rpg + "PlanksPile.prefab").At(1.9f, 1.6f).Rot(0f, 70f, 6f).Fit(1.6f).Align(1f).Chance(0.8f));
            v.pieces.Add(P("corde", Rpg + "Rope.prefab").At(-0.6f, 1.3f).Fit(0.5f).Chance(0.7f));
            v.pieces.Add(P("brancard cassé", Sticks).At(2.6f, 0.2f).Orient(VignetteOrient.LongestSide).Rot(0f, 25f, 0f).Fit(1.6f).Chance(0.6f));
            return v;
        }

        // 2. Hunters pile stones at the forks so as not to get lost on the way back.
        static Vignette Cairn()
        {
            var v = V(2, "Cairn de sente", "Les chasseurs empilent des pierres aux embranchements pour retrouver le chemin du retour.");
            v.anchor = VignetteAnchor.Junction; v.onMain = false; v.minHamletDistance = 500f;
            v.marker = true;
            v.copies = 18; v.spacingSame = 150f; v.spacingOthers = 40f; v.radius = 1f; v.edgeOffset = new Vector2(0.6f, 1.2f);
            v.maxSlope = 20f;
            v.pieces.Add(P("pierre d'assise", Stones).Fit(0.8f).Sink(0.12f).Solid().Align(0.3f));
            v.pieces.Add(P("pierre 2", Stones).Fit(0.6f).Seat(VignetteSeat.OnPrevious).Sink(0.06f).Jitter(0.05f));
            v.pieces.Add(P("pierre 3", Stones).Fit(0.45f).Seat(VignetteSeat.OnPrevious).Sink(0.05f).Jitter(0.04f));
            v.pieces.Add(P("pierre de sommet", Stones).Fit(0.3f).Seat(VignetteSeat.OnPrevious).Sink(0.04f).Jitter(0.03f).Chance(0.6f));
            return v;
        }

        // 3. A hunter keeps wood, hides and a few supplies under a log so as not to carry everything on each trip.
        static Vignette HunterCache()
        {
            var v = V(3, "Cache de chasseur", "Un chasseur garde bois, peaux et provisions sous un tronc pour ne pas tout porter à chaque sortie.");
            v.onMain = false; v.minHamletDistance = 600f; v.maxHamletDistance = 2500f; v.minForest = 0.3f; v.maxSlope = 26f; v.maxRelief = 1.2f;
            v.copies = 6; v.radius = 2.5f;
            v.pieces.Add(P("tronc couché (abri de la cache)", Nature + "JungleLogFallen.prefab").At(0f, 0.8f).Rot(0f, 90f, 0f).Solid());
            v.pieces.Add(P("bois sec", Rustic + "Prop_Firewood.prefab").At(0.4f, 0f).Fit(1.3f));
            v.pieces.Add(P("séchoir à peaux", Rustic + "Hamlet_HideRack.prefab").At(-1.7f, 0.6f).Rot(0f, 180f, 0f).Solid());
            v.pieces.Add(P("caisse fermée", Rpg + "Crate2.prefab", Rpg + "Crate1.prefab").At(1.2f, -0.2f).Fit(0.6f).Solid());
            v.pieces.Add(P("couteau posé sur la caisse (après conversion URP)", Garden + "Knife_001.prefab", Garden + "Knife_002.prefab").At(1.2f, -0.2f).Seat(VignetteSeat.OnPrevious).Orient(VignetteOrient.LyingFlat).Fit(0.3f).Off(0.08f).Chance(0.5f));
            v.pieces.Add(P("jarre de provisions", Pots + "pot1.prefab", Pots + "pot4.prefab").At(1.9f, 0.5f).Fit(0.45f).Chance(0.6f));
            v.pieces.Add(P("corde enroulée près de la caisse", Rpg + "Rope.prefab").At(1.9f, -0.6f).Fit(0.4f).Chance(0.7f));
            return v;
        }

        // 4. A colonist who died in the first season, buried beside the trail he had cleared.
        static Vignette Grave()
        {
            var v = V(4, "Tombe de colon", "Mort pendant la première saison, enterré au bord du chemin qu'il avait ouvert.");
            v.onGameTrail = false; v.minHamletDistance = 200f; v.maxHamletDistance = 800f; v.maxSlope = 10f; v.maxRelief = 0.5f;
            v.copies = 4; v.radius = 1.6f; v.edgeOffset = new Vector2(2f, 3f);
            // Border of stones around the mound (oval 1.9 x 0.9 m, long side across the anchor frame).
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                v.pieces.Add(P("bordure " + (i + 1), Stones).At(Mathf.Cos(a) * 0.95f, 0.2f + Mathf.Sin(a) * 0.5f).Fit(0.24f).Sink(0.08f).Jitter(0.06f));
            }
            v.pieces.Add(P("butte de terre (pierre plate)", Nature + "JungleMossSlab.prefab", Rocks + "P_Rock_03.prefab").At(0f, 0.2f).Fit(1.6f).Stretch(1f, 0.18f, 0.55f).Sink(0.1f).Align(1f));
            // Makeshift wooden cross: two lashed sticks at the head of the grave.
            // Makeshift cross of two lashed rounds of wood, ~1 m, leaning back a little with the years.
            v.pieces.Add(P("croix : montant", Bench + "Log.prefab").At(0f, 0.95f).Stretch(0.3f, 2.4f, 0.3f).Rot(7f, 0f, 0f).Sink(0.2f).Tilt(0f).Yaw(0f).Off(0f).Align(0f).Jitter(0f).Solid());
            v.pieces.Add(P("croix : traverse", Bench + "Log.prefab").At(0f, 1.04f).Orient(VignetteOrient.LongestSide).Stretch(1.35f, 0.25f, 0.25f).Rot(7f, 0f, 0f).Seat(VignetteSeat.Float).Lift(0.72f).Tilt(0f).Yaw(0f).Off(0f));
            v.pieces.Add(P("croix : ligature", Rpg + "Rope.prefab").At(0f, 1.05f).Fit(0.2f).Rot(7f, 0f, 0f).Seat(VignetteSeat.Float).Lift(0.72f).Tilt(0f).Off(0f));
            v.pieces.Add(P("offrande lumineuse", Rustic + "GlowMushrooms.prefab").At(0.5f, -0.4f).Fit(0.45f).Chance(0.7f));
            v.pieces.Add(P("pelle oubliée (après conversion URP)", Garden + "Shovel_001.prefab", Garden + "Shovel_002.prefab").At(-1.2f, 0.6f).Orient(VignetteOrient.LongestUp).Rot(18f, 0f, 0f).Fit(1.2f).Sink(0.2f).Chance(0.5f));
            return v;
        }

        // 5. A prospecting party broke camp in a hurry (raptors?): the fire cold, the tripod still standing.
        static Vignette AbandonedCamp()
        {
            var v = V(5, "Campement abandonné", "Une équipe de prospection a levé le camp en hâte, peut-être à cause des raptors : le feu est froid, le trépied encore debout.");
            v.onMain = false; v.minHamletDistance = 600f; v.maxHamletDistance = 3000f; v.maxWaterDistance = 150f;
            v.maxSlope = 28f; v.maxRelief = 1.2f; v.copies = 5; v.radius = 2.8f; v.edgeOffset = new Vector2(3f, 5f);
            for (int i = 0; i < 7; i++)
            {
                float a = i * Mathf.PI * 2f / 7f;
                v.pieces.Add(P("cercle du foyer " + (i + 1), Stones).At(Mathf.Cos(a) * 0.55f, Mathf.Sin(a) * 0.55f).Fit(0.3f).Sink(0.08f).Jitter(0.05f));
            }
            for (int i = 0; i < 3; i++)
                v.pieces.Add(P("tison " + (i + 1), Sticks)
                    .At(0f, 0f).Orient(VignetteOrient.LongestForward).Rot(6f, i * 120f, 0f).Fit(0.9f).Sink(0.03f).Off(0.05f));
            v.pieces.Add(P("trépied de cuisine", Rustic + "Hamlet_CookTripod.prefab").At(0f, 0f).Tilt(6f).Chance(0.8f));
            v.pieces.Add(P("banc en rondin", Bench + "LogBench.prefab").At(0f, 1.8f).Rot(0f, 90f, 0f).Solid());
            v.pieces.Add(P("demi-rondin (siège)", Bench + "HalfLog.prefab").At(-1.7f, -0.4f).Rot(0f, 20f, 0f).Fit(1.2f));
            v.pieces.Add(P("bois sec", Rustic + "Prop_Firewood.prefab").At(1.9f, -1.4f).Fit(1.3f));
            v.pieces.Add(P("seau renversé", Rpg + "BucketLarge.prefab", Rpg + "Bucket.prefab").At(1.2f, 1.1f).Rot(0f, 0f, 95f).Fit(0.45f).Chance(0.7f));
            v.pieces.Add(P("bouteille clissée", Bottles + "GLB_Bottle_Wicker_S_02_01.prefab", Bottles + "GLB_Bottle_Wicker_L_01.prefab").At(-0.9f, 1.4f).Rot(0f, 0f, 90f).Fit(0.32f).Chance(0.6f));
            v.pieces.Add(P("fagot", Nature + "RealStickPile.prefab").At(2.2f, 0.4f).Chance(0.6f));
            v.pieces.Add(P("pioche de prospecteur", Rpg + "Pickaxe.prefab").At(-1.9f, 1.1f).Rot(0f, 40f, 88f).Fit(0.85f).Chance(0.6f));
            return v;
        }

        // 6. Prey dragged here by raptors: a warning that the trail crosses a hunting ground.
        static Vignette GnawedCarcass()
        {
            var v = V(6, "Carcasse rongée", "Une proie traînée là par des raptors : la sente traverse un territoire de chasse.");
            v.onMain = false; v.minHamletDistance = 800f;
            v.copies = 8; v.radius = 1.8f; v.edgeOffset = new Vector2(2f, 4f); v.maxSlope = 28f; v.maxRelief = 1.2f;
            v.pieces.Add(P("cage thoracique", Bones + "Bone_Ribcage.prefab").At(0f, 0f).Yaw(180f).Fit(1.4f).Sink(0.15f).Align(0.7f));
            v.pieces.Add(P("os épars", Bones + "Bone_Scatter.prefab").At(1.4f, -0.6f).Yaw(180f).Fit(1.8f).Align(1f));
            v.pieces.Add(P("crâne", Bones + "Bone_Skull.prefab", Bones + "Bone_SkullSunk.prefab").At(-1.5f, 0.7f).Yaw(180f).Fit(0.9f).Sink(0.1f).Chance(0.8f).Align(0.8f));
            v.pieces.Add(P("queue", Bones + "Bone_TailChain.prefab").At(1.8f, 1.2f).Yaw(180f).Fit(2f).Chance(0.6f).Align(1f));
            v.pieces.Add(P("pattes", Bones + "Bone_LegBones.prefab").At(-0.6f, -1.4f).Yaw(180f).Fit(1.2f).Chance(0.6f).Align(1f));
            return v;
        }

        // 7. The colonists threw logs over the stream and decked them with a panel salvaged from the wreck.
        static Vignette PatchedFootbridge()
        {
            var v = V(7, "Passerelle rafistolée", "Les colons ont fendu un tronc en deux, jeté les moitiés sur le ruisseau et les ont calées avec des pieux et de la corde.");
            v.anchor = VignetteAnchor.Ford; v.fordLength = new Vector2(1.5f, 7f);
            v.copies = 8; v.spacingSame = 60f; v.spacingOthers = 30f; v.radius = 1.5f;
            // Ford frame: z = along the trail (across the water), x = across the trail.
            v.pieces.Add(P("demi-tronc gauche", Bench + "HalfLog.prefab").At(-0.36f, 0f).Orient(VignetteOrient.LongestForward).Fit(2.5f).Rot(0f, 0f, 180f).Span().Seat(VignetteSeat.Float).Lift(0f).Yaw(1.5f).Off(0.03f).Tilt(1f).Solid());
            v.pieces.Add(P("demi-tronc droit", Bench + "HalfLog.prefab").At(0.36f, 0f).Orient(VignetteOrient.LongestForward).Fit(2.5f).Rot(0f, 0f, 180f).Span().Seat(VignetteSeat.Float).Lift(0f).Yaw(1.5f).Off(0.03f).Tilt(1f).Solid());
            v.pieces.Add(P("corde d'amarrage", Rpg + "Rope.prefab").At(0.75f, -0.6f).End(-1).Fit(0.5f).Chance(0.8f));
            v.pieces.Add(P("pieu de rive", Bench + "Log.prefab").At(-0.9f, -0.7f).End(-1).Stretch(0.6f, 2.6f, 0.6f).Sink(0.35f).Align(0f).Tilt(4f).Solid());
            v.pieces.Add(P("pieu de rive", Bench + "Log.prefab").At(0.9f, -0.7f).End(-1).Stretch(0.6f, 2.6f, 0.6f).Sink(0.35f).Align(0f).Tilt(4f).Chance(0.7f).Solid());
            v.pieces.Add(P("pieu de rive", Bench + "Log.prefab").At(-0.9f, 0.7f).End(1).Stretch(0.6f, 2.6f, 0.6f).Sink(0.35f).Align(0f).Tilt(4f).Chance(0.7f).Solid());
            v.pieces.Add(P("pieu de rive", Bench + "Log.prefab").At(0.9f, 0.7f).End(1).Stretch(0.6f, 2.6f, 0.6f).Sink(0.35f).Align(0f).Tilt(4f).Solid());
            return v;
        }

        // 8. Each hamlet raised a standing stone to tell the traveller he is arriving.
        static Vignette HamletMilestone()
        {
            var v = V(8, "Borne de hameau", "Chaque hameau a dressé une pierre levée pour dire au voyageur qu'il arrive.");
            v.anchor = VignetteAnchor.HamletApproach; v.onGameTrail = false; v.minHamletDistance = 150f; v.maxHamletDistance = 300f;
            v.marker = true;
            v.copies = 15; v.spacingSame = 200f; v.spacingOthers = 60f; v.radius = 1f; v.edgeOffset = new Vector2(0.8f, 1.5f);
            v.maxSlope = 15f;
            v.pieces.Add(P("pierre levée", Rocks + "P_Rock_02.prefab", Rocks + "P_Rock_01.prefab", Nature + "RealStone_4.prefab")
                .Orient(VignetteOrient.LongestUp).Stretch(0.45f, 1f, 0.35f).Fit(1.8f).Sink(0.3f).Align(0f).Tilt(3f).Solid());
            v.pieces.Add(P("calage", Stones).At(0.45f, 0.15f).Fit(0.3f).Sink(0.08f));
            v.pieces.Add(P("calage", Stones).At(-0.4f, -0.2f).Fit(0.25f).Sink(0.08f).Chance(0.7f));
            v.pieces.Add(P("dalle au pied", PathsDir + "PathFlag_B.prefab", PathsDir + "PathFlag_A.prefab").At(0f, -0.5f).Fit(0.7f).Sink(0.02f).Align(1f).Chance(0.6f));
            return v;
        }

        // 9. Scavengers dragged parts of the shuttle towards the hamlets and left the heaviest one on the way.
        static Vignette DraggedWreckage()
        {
            var v = V(9, "Fragments d'épave traînés", "Des récupérateurs ont tiré des pièces de la navette vers les hameaux et abandonné la plus lourde en route.");
            v.maxWreckDistance = 1500f; v.minWreckDistance = 80f;
            v.copies = 4; v.spacingSame = 200f; v.radius = 3f; v.edgeOffset = new Vector2(1.5f, 3f);
            v.pieces.Add(P("panneau de coque à demi enfoncé", ScrapDoor).At(0f, 0.5f).Orient(VignetteOrient.LyingFlat).Rot(-35f, 15f, 0f).Fit(2.2f).Sink(0.35f).Align(0.3f).Solid());
            v.pieces.Add(P("second panneau, à plat", ScrapDoor).At(-1.9f, 1.3f).Orient(VignetteOrient.LyingFlat).Rot(0f, 70f, 0f).Fit(2f).Sink(0.05f).Align(1f).Chance(0.6f).Solid());
            v.pieces.Add(P("corde de halage", Rpg + "Rope.prefab").At(0.4f, -1f).Fit(0.6f));
            v.pieces.Add(P("perche de traîneau", Sticks).At(0.6f, -0.3f).Orient(VignetteOrient.LongestForward).Rot(0f, -10f, 0f).Fit(2f));
            v.pieces.Add(P("perche de traîneau", Sticks).At(-0.6f, -0.3f).Orient(VignetteOrient.LongestForward).Rot(0f, 10f, 0f).Fit(2f));
            v.pieces.Add(P("caisse vidée", Rpg + "Crate2Open.prefab").At(1.8f, 1.4f).Fit(0.7f).Chance(0.5f).Solid());
            return v;
        }

        // 10. A lean-to halfway between two hamlets, to wait out the downpour; dry wood left for the next one.
        static Vignette RainShelter()
        {
            var v = V(10, "Abri de pluie", "Un appentis à mi-chemin entre deux hameaux pour laisser passer l'averse ; on y laisse du bois sec pour le suivant.");
            v.onMain = false; v.onGameTrail = false; v.minHamletDistance = 1200f; v.maxHamletDistance = 3000f;
            v.maxSlope = 20f; v.maxRelief = 1f; v.copies = 4; v.radius = 2.5f; v.edgeOffset = new Vector2(2f, 3.5f);
            v.pieces.Add(P("appentis (séchoir couvert de peaux)", Rustic + "Hamlet_HideRack.prefab").At(0f, 0.6f).Yaw(180f).Solid());
            v.pieces.Add(P("banc en rondin", Bench + "LogBench.prefab").At(0f, -0.2f).Rot(0f, 90f, 0f).Solid());
            v.pieces.Add(P("bois sec laissé pour le suivant", Rustic + "Prop_Firewood.prefab").At(1.5f, 0.6f).Fit(1.6f));
            v.pieces.Add(P("fagot", Nature + "RealStickPile.prefab").At(-1.5f, 0.8f).Chance(0.7f));
            v.pieces.Add(P("seau", Rpg + "Bucket.prefab").At(-1.1f, -0.4f).Fit(0.4f).Chance(0.7f));
            return v;
        }

        // 11. The colonists leave a gift to the glowing plants so they "guide" them at night (a Zorion superstition).
        static Vignette LightOffering()
        {
            var v = V(11, "Offrande aux lumières", "Les colons laissent une offrande aux plantes lumineuses pour qu'elles les guident la nuit, une superstition née sur Zorion.");
            v.onGameTrail = false; v.minHamletDistance = 200f;
            v.nearZones = new List<string> { "temple", "obelisk", "obelisque", "labyrinth", "labyrinthe", "ruin" }; v.maxZoneDistance = 1000f;
            v.copies = 6; v.spacingSame = 250f; v.radius = 1.5f; v.edgeOffset = new Vector2(1.6f, 2.5f);
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3f;
                v.pieces.Add(P("anneau de pierres " + (i + 1), Stones).At(Mathf.Cos(a) * 0.7f, Mathf.Sin(a) * 0.7f).Fit(0.25f).Sink(0.06f).Jitter(0.05f));
            }
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f + 0.5f;
                v.pieces.Add(P("champignons lumineux " + (i + 1), Rustic + "GlowMushrooms.prefab").At(Mathf.Cos(a) * 1.2f, Mathf.Sin(a) * 1.2f).Fit(0.5f).Chance(0.85f));
            }
            v.pieces.Add(P("bol d'offrande", Pots + "pot3.prefab", Pots + "pot5.prefab", Pots + "pot6.prefab").Fit(0.32f));
            v.pieces.Add(P("bouteille clissée", Bottles + "GLB_Bottle_Wicker_S_02_02.prefab", Bottles + "GLB_Bottle_Wicker_S_02_01.prefab").At(0.3f, 0.2f).Fit(0.28f).Chance(0.5f));
            v.pieces.Add(P("panier (après conversion URP)", Baskets + "light/Basket_01_light.prefab", Baskets + "dark/Basket_02_dark.prefab").At(-0.3f, 0.1f).Fit(0.35f).Chance(0.6f));
            return v;
        }

        // 12. A woodcutter felled a tree, cut up half of it, and never came back.
        static Vignette UnfinishedFelling()
        {
            var v = V(12, "Abattage interrompu", "Un bûcheron a abattu un arbre, en a débité la moitié, et n'est jamais revenu.");
            v.onGameTrail = false; v.minHamletDistance = 200f; v.maxHamletDistance = 900f; v.maxSlope = 16f; v.maxRelief = 1f; v.minForest = 0.2f;
            v.copies = 8; v.spacingSame = 250f; v.radius = 3.5f; v.edgeOffset = new Vector2(2.5f, 4f);
            v.pieces.Add(P("souche", Nature + "JungleStump.prefab").At(-1.5f, 0f).Solid());
            v.pieces.Add(P("hache plantée dans la souche", Rpg + "Axe1.prefab").At(-1.5f, 0f).Seat(VignetteSeat.OnPrevious).Rot(55f, 30f, 0f).Fit(0.75f).Sink(0.12f).Off(0.03f).Chance(0.8f));
            v.pieces.Add(P("fût abattu", Nature + "JungleLogFallen.prefab").At(1f, 0.6f).Rot(0f, 75f, 0f).Solid());
            v.pieces.Add(P("tronçon scié", Rpg + "Trunk.prefab").At(2.4f, -1f).Fit(0.9f).Off(0f).Solid());
            v.pieces.Add(P("scie posée sur le tronçon (après conversion URP)", Garden + "Saw_001.prefab", Garden + "Saw_002.prefab").At(2.4f, -1f).Seat(VignetteSeat.OnPrevious).Orient(VignetteOrient.LyingFlat).Fit(0.7f).Off(0.05f).Chance(0.5f));
            v.pieces.Add(P("tronçon scié", Rpg + "Trunk.prefab").At(3.1f, -0.2f).Orient(VignetteOrient.LongestSide).Fit(0.9f).Chance(0.7f).Solid());
            v.pieces.Add(P("bûches fendues", Rustic + "Prop_Firewood.prefab").At(0.4f, -1.3f).Fit(1.5f).Chance(0.8f));
            v.pieces.Add(P("branches", Sticks).At(-0.2f, 1.6f).Orient(VignetteOrient.LongestSide).Fit(1.8f));
            v.pieces.Add(P("branches", Sticks).At(0.8f, 2f).Orient(VignetteOrient.LongestSide).Rot(0f, 40f, 0f).Fit(1.5f).Chance(0.7f));
            return v;
        }

        // 13. A large herbivore crossed the trail: roots torn up, branches broken, old bones trampled.
        static Vignette GiantCrossing()
        {
            var v = V(13, "Passage de géant", "Un grand herbivore a traversé la sente : racines arrachées, branches cassées, ossements piétinés.");
            v.onMain = false; v.minHamletDistance = 600f;
            v.copies = 5; v.radius = 3f; v.edgeOffset = new Vector2(1f, 2.5f); v.maxSlope = 32f; v.maxRelief = 1.4f;
            v.pieces.Add(P("racines arrachées", Nature + "JungleRootsExposed.prefab").At(0f, 0.5f).Align(1f));
            for (int i = 0; i < 4; i++)
                v.pieces.Add(P("branche cassée " + (i + 1), Sticks).At(-2f + i * 1.3f, -0.4f + (i % 2) * 1.4f).Orient(VignetteOrient.LongestSide).Rot(0f, i * 47f, 0f).Fit(1.4f).Chance(0.85f));
            v.pieces.Add(P("os piétinés", Bones + "Bone_Scatter.prefab").At(1.6f, 1.6f).Fit(1.8f).Chance(0.7f).Align(1f));
            v.pieces.Add(P("tronc renversé", Nature + "JungleLogFallen.prefab").At(-0.5f, 2.2f).Rot(0f, 25f, 8f).Chance(0.6f).Solid());
            return v;
        }

        // ------------------------------------------------------------------ salvage prefabs

        /// <summary>
        /// Scrap_HullDoor: the door_left sub-mesh of the ARES shuttle (the gear mesh spans the whole hull: unusable), with the
        /// materials the scene's ShuttleWreck uses for them (fallback: the weathered grey wreck paint), a MeshCollider.
        /// Rebuilt only if missing.
        /// </summary>
        public static string BuildScrapPrefabs()
        {
            var b = new System.Text.StringBuilder();
            b.Append(BuildScrap(ScrapDoor, "door_left"));
            return b.ToString();
        }

        static string BuildScrap(string path, string meshName)
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && existing.GetComponent<MeshFilter>() == null) return System.IO.Path.GetFileNameWithoutExtension(path) + " exists";
            Mesh mesh = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(ShuttleFbx))
                if (o is Mesh m && m.name == meshName) { mesh = m; break; }
            if (mesh == null) return meshName + ": mesh not found in " + ShuttleFbx;

            Material[] mats = WreckMaterials(meshName);
            if (mats == null || mats.Length == 0)
            {
                var fallback = AssetDatabase.LoadAssetAtPath<Material>(WreckFallbackMaterial);
                mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
                for (int i = 0; i < mats.Length; i++) mats[i] = fallback;
            }

            PathAssetBuilder.EnsureFolder(ScrapDir.TrimEnd('/'));
            // The sub-mesh keeps its place in the shuttle (metres away from the origin): a child re-centres it, so
            // the prefab's pivot is the middle of the piece's bottom.
            var go = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
            try
            {
                var part = new GameObject("Mesh");
                part.transform.SetParent(go.transform, false);
                Bounds b = mesh.bounds;
                part.transform.localPosition = -new Vector3(b.center.x, b.min.y, b.center.z);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = mats;
                part.AddComponent<MeshCollider>().sharedMesh = mesh;
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally { Object.DestroyImmediate(go); }
            return System.IO.Path.GetFileNameWithoutExtension(path) + " built (" + mats.Length + " material(s))";
        }

        /// <summary>Materials of the ShuttleWreck child renderer of that name (the wreck's weathered paint), or null.</summary>
        static Material[] WreckMaterials(string childName)
        {
            GameObject wreck = GameObject.Find("ShuttleWreck");
            if (wreck == null) return null;
            foreach (MeshFilter mf in wreck.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.sharedMesh.name != childName) continue;
                MeshRenderer r = mf.GetComponent<MeshRenderer>();
                if (r != null) return r.sharedMaterials;
            }
            return null;
        }

        // ------------------------------------------------------------------ builders

        static Vignette V(byte id, string name, string story) => new Vignette { id = id, name = name, story = story };

        static Piece P(string label, params string[] paths)
        {
            var piece = new Piece { label = label };
            foreach (string p in paths)
            {
                GameObject g = Load(p);
                if (g != null && !piece.prefabs.Contains(g)) piece.prefabs.Add(g);
            }
            if (piece.prefabs.Count == 0) Debug.LogWarning("[Paths] Vignette piece '" + label + "': no prefab found (" + string.Join(", ", paths) + ")");
            return piece;
        }

        /// <summary>By path, then by file name anywhere under Assets (packs may be moved under AssetsStore).</summary>
        static GameObject Load(string path)
        {
            var g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (g != null) return g;
            string file = System.IO.Path.GetFileNameWithoutExtension(path);
            foreach (string guid in AssetDatabase.FindAssets(file.Trim() + " t:Prefab"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(p) == file) return AssetDatabase.LoadAssetAtPath<GameObject>(p);
            }
            return null;
        }
    }

    /// <summary>Fluent setters for the default catalogue.</summary>
    static class VignettePieceExtensions
    {
        public static Piece At(this Piece p, float along, float away) { p.offset = new Vector3(along, p.offset.y, away); return p; }
        public static Piece Rot(this Piece p, float pitch, float yaw, float roll) { p.rotation = new Vector3(pitch, yaw, roll); return p; }
        public static Piece Yaw(this Piece p, float jitter) { p.yawJitter = jitter; return p; }
        public static Piece Tilt(this Piece p, float jitter) { p.tiltJitter = jitter; return p; }
        public static Piece Off(this Piece p, float jitter) { p.offsetJitter = jitter; return p; }
        public static Piece Jitter(this Piece p, float offset) { p.offsetJitter = offset; return p; }
        public static Piece Fit(this Piece p, float size) { p.fitSize = size; return p; }
        public static Piece Stretch(this Piece p, float x, float y, float z) { p.stretch = new Vector3(x, y, z); return p; }
        public static Piece Orient(this Piece p, VignetteOrient o) { p.orient = o; return p; }
        public static Piece Seat(this Piece p, VignetteSeat s) { p.seat = s; return p; }
        public static Piece Sink(this Piece p, float m) { p.sink = m; return p; }
        public static Piece Lift(this Piece p, float m) { p.lift = m; return p; }
        public static Piece Align(this Piece p, float a) { p.alignToGround = a; return p; }
        public static Piece Chance(this Piece p, float c) { p.probability = c; return p; }
        public static Piece Solid(this Piece p) { p.solid = true; return p; }
        public static Piece Span(this Piece p) { p.fitToSpan = true; return p; }
        public static Piece End(this Piece p, int side) { p.spanEnd = side; return p; }
    }
}

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Piece = Claudius.EditorTools.Paths.PathVignetteSet.Piece;
using Vignette = Claudius.EditorTools.Paths.PathVignetteSet.Vignette;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Imports the vignettes written outside Unity (.claude-docs/specs/vignettes_chatgpt_v1.jsonl, one JSON object per
    /// line: story, pieces with offsets / rotations / scale, placement rules, a lore line) into the vignette set, after
    /// the 13 hand-made ones (ids 14 and up, in file order: keep the order stable, the lore pass keys on the ids).
    /// The offsets are intent: sizes come from the meshes (a real-world size per prefab x the file's scale), pieces are
    /// seated on the ground by the placer, and a few scenes are fixed or made readable at 5-8 m (Fix).
    /// </summary>
    public static class PathVignetteImport
    {
        public const string SpecPath = ".claude-docs/specs/vignettes_chatgpt_v1.jsonl";
        public const byte FirstId = 14;

        const string Rustic = "Assets/Prefabs/Props/Rustic/";
        const string Nature = "Assets/Prefabs/Props/Nature/";
        const string Bones = "Assets/Prefabs/Props/Nature/Skeleton/";
        const string PathsDir = "Assets/Prefabs/Props/Paths/";
        const string Rpg = "Assets/RPG MEDIEVAL PROPS/UNIVERSAL RENDER PIPELINE/Prefabs/";
        const string Bench = "Assets/RainFall BenchAsset/URP/Prefabs/";
        const string Pots = "Assets/3D Game Kit Clay Pot/Prefabs/";
        const string Bottles = "Assets/APOO_GLB_bottle/GLB_prefab/";
        const string Garden = "Assets/Gardening_Tools_Pack_26_PBR_objects/Prefabs/";
        const string Baskets = "Assets/project/3D model Pack Baskets/Prefabs/light/";
        const string Smith = "Assets/Project1/KristianDeLeon/Props/Blacksmith's_Tools/Prefabs/";
        const string Tavern = "Assets/MedievalTavernPack/Prefabs/";
        const string RawWood = "Assets/RawWoodenFurnitureFree/Prefabs/";
        const string Farm = "Assets/Easy3D/Stylized Farm Asset Pack - Small/Prefabs/";
        const string Sewer = "Assets/Ata Khani/Modular Sewer Props/Prefabs/";
        const string Settler = "Assets/Prefabs/Buildings/Settler/";

        // Folders searched, in order, for a bare prefab name.
        static readonly string[] SearchDirs =
        {
            Rustic, Nature, Bones, PathsDir, Rpg, Bench, Pots, Bottles, Garden, Baskets, Smith, Tavern + "Furniture/",
            Tavern + "Ornaments/", Tavern + "Tableware/", RawWood, Farm, Sewer, Settler, PathVignetteDefaults.ScrapDir
        };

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

        // ------------------------------------------------------------------ file format

        [System.Serializable] class JPiece { public string prefab; public float x, z, y, rot_y, incl_x, incl_z, echelle = 1f; public string etat; }
        [System.Serializable] class JPlace { public string type_de_sentier; public float[] distance_hameau_m; public float pente_max_deg; public string pres_de; public int copies = 1; }
        [System.Serializable] class JVignette
        {
            public string id, nom, histoire, lecture_2s, element_central, sol, note_lore;
            public JPiece[] pieces;
            public JPlace placement;
        }

        [MenuItem("Tools/Claudius/Paths/Vignettes/Re-import Spec Vignettes (keeps the 13 defaults)", priority = 63)]
        static void ImportMenu()
        {
            PathVignetteSet set = PathVignetteSet.LoadOrCreate(PathDressingSettings.LoadOrCreate().vignetteSetPath);
            set.vignettes.RemoveAll(v => v == null || v.id >= FirstId);
            string report = AppendTo(set.vignettes);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            Debug.Log("[Paths] " + report + " Run Dress Paths to place them.");
        }

        /// <summary>Appends the spec vignettes (ids from FirstId) to the list. Returns a one-line report.</summary>
        public static string AppendTo(List<Vignette> list)
        {
            string file = Path.Combine(Directory.GetParent(Application.dataPath).FullName, SpecPath);
            if (!File.Exists(file)) return "Spec vignettes: " + SpecPath + " not found.";
            var missing = new HashSet<string>();
            int n = 0;
            byte id = FirstId;
            foreach (string raw in File.ReadAllLines(file, System.Text.Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                JVignette j;
                try { j = JsonUtility.FromJson<JVignette>(line); }
                catch (System.Exception e) { Debug.LogWarning("[Paths] Spec vignette line skipped: " + e.Message); continue; }
                if (j == null || j.pieces == null || j.placement == null) continue;
                Vignette v = Build(j, id, missing);
                Fix(v, j, missing);
                list.Add(v);
                n++;
                id++;
            }
            return "Spec vignettes: " + n + " imported (ids " + FirstId + "-" + (id - 1) + ")" +
                   (missing.Count > 0 ? "; prefabs not found: " + string.Join(", ", missing) : "") + ".";
        }

        // ------------------------------------------------------------------ conversion

        static Vignette Build(JVignette j, byte id, HashSet<string> missing)
        {
            var v = new Vignette { id = id, key = j.id, name = j.nom, story = j.histoire, lore = j.note_lore, family = Family(j.id) };
            JPlace p = j.placement;
            string tier = (p.type_de_sentier ?? "").ToLowerInvariant();
            v.onMain = !tier.StartsWith("sente");
            v.onSecondary = true;
            v.onGameTrail = tier.StartsWith("sente");
            if (p.distance_hameau_m != null && p.distance_hameau_m.Length >= 2)
            {
                // The file's ring is a wish: widened outward so the jungle relief leaves enough flat spots.
                v.minHamletDistance = Mathf.Max(100f, p.distance_hameau_m[0]);
                v.maxHamletDistance = Mathf.Max(p.distance_hameau_m[1] * 1.5f, v.minHamletDistance + 300f);
            }
            // The file asks 4-8 deg: the jungle relief has almost nothing that flat beside the trails.
            v.maxSlope = Mathf.Max(14f, p.pente_max_deg * 2f);
            v.maxRelief = 1f;
            string near = (p.pres_de ?? "").ToLowerInvariant();
            if (near.StartsWith("for")) v.minForest = 0.25f;
            else if (near.StartsWith("eau")) v.maxWaterDistance = 80f;
            else if (near.StartsWith("embranchement")) { v.anchor = VignetteAnchor.Junction; v.junctionFallback = true; }
            v.copies = Mathf.Max(1, p.copies);
            v.spacingSame = 400f;
            v.spacingOthers = 150f;

            float reach = 0f;
            foreach (JPiece jp in j.pieces)
            {
                Piece piece = ToPiece(jp, missing);
                if (piece == null) continue;
                v.pieces.Add(piece);
                reach = Mathf.Max(reach, new Vector2(jp.x, jp.z).magnitude + piece.fitSize * 0.4f);
            }
            v.radius = Mathf.Clamp(reach + 0.4f, 1.2f, 3.5f);
            float edge = Mathf.Max(1.5f, v.radius * 0.7f);
            v.edgeOffset = new Vector2(edge, edge + 1.5f);
            return v;
        }

        static Piece ToPiece(JPiece jp, HashSet<string> missing)
        {
            string path = Resolve(jp.prefab);
            if (path == null) { missing.Add(jp.prefab); return null; }
            var piece = Make(jp.prefab + (string.IsNullOrEmpty(jp.etat) ? "" : " : " + jp.etat), path);
            if (piece.prefabs.Count == 0) { missing.Add(jp.prefab); return null; }
            float scale = jp.echelle > 0f ? jp.echelle : 1f;
            float size = BaseSize(jp.prefab, piece.prefabs[0]);
            piece.fitSize = size * scale;
            piece.offset = new Vector3(jp.x, jp.y < 0f ? jp.y : 0f, jp.z);
            piece.rotation = new Vector3(jp.incl_x, jp.rot_y, jp.incl_z);
            piece.yawJitter = 12f;
            piece.tiltJitter = 3f;
            piece.offsetJitter = 0.1f;
            bool lying = Mathf.Abs(jp.incl_x) > 40f || Mathf.Abs(jp.incl_z) > 40f;
            piece.alignToGround = lying ? 0.8f : 0.5f;
            piece.sink = piece.fitSize > 1.2f ? 0.1f : 0.04f;
            piece.solid = piece.fitSize >= 0.7f;
            return piece;
        }

        /// <summary>Real-world longest dimension (m) for a scale of 1; the prefab's own size where it is already right.</summary>
        static float BaseSize(string name, GameObject prefab)
        {
            string n = name.Trim();
            if (n.StartsWith("Wooden_Plank_0")) return n.EndsWith("1") || n.EndsWith("2") ? 1.8f : 2f;
            if (n.StartsWith("Basket_")) return n.StartsWith("Basket_03") ? 0.7f : 0.55f;
            if (n.StartsWith("pot")) return n.StartsWith("pot7") ? 0.5f : 0.45f;
            if (n.StartsWith("RealStone_")) return 0.4f;
            if (n.StartsWith("RealStick_")) return 0.9f;
            if (n.StartsWith("Knife_")) return 0.3f;
            if (n.StartsWith("Hammer_")) return 0.4f;
            if (n.StartsWith("Pincers_")) return 0.4f;
            if (n.StartsWith("Sickle_")) return 0.5f;
            if (n.StartsWith("Saw_")) return 0.7f;
            if (n.StartsWith("Axe_0")) return 0.8f;
            if (n.StartsWith("Rake_")) return 1.6f;
            if (n.StartsWith("Shovel_")) return 1.3f;
            if (n.StartsWith("GLB_Bottle_")) return n.Contains("_L_") ? 0.3f : 0.2f;
            switch (n)
            {
                case "Anvil": return 0.9f;
                case "TongA": return 0.6f;
                case "Lamp_01": return 0.4f;
                case "Shield_01": return 0.8f;
                case "Jug_01": return 0.3f;
                case "Glass_01": return 0.14f;
                case "Scaffold_01": return 2.6f;
                case "Box_A_02": return 0.75f;
                case "Barrel_B_03": return 1.5f;
                case "RockBig": return 1.7f;
                case "Pickaxe": return 0.9f;
                case "Rope": return 0.5f;
                case "Bucket": return 0.4f;
                case "BucketLarge": return 0.8f;
                case "MushroomTree_Giant": return 4f;
                case "JungleStrataRock": return 1.8f;
                case "JungleMossSlab": return 1.4f;
                case "JungleRootsExposed": return 3f;
                case "GlowMushrooms": return 0.5f;
                case "Prop_Firewood": return 1.4f;
                case "Crate2Open": return 0.8f;
                case "Crate1": return 0.7f;
                case "Bone_Ribcage": return 1.4f;
                case "Bone_Scatter": return 1.6f;
                case "Bone_LegBones": return 1.2f;
                case "Scrap_HullDoor": return 2.2f;
                case "RealStickPile": return 1f;
            }
            return Longest(prefab);
        }

        /// <summary>Near-duplicate themes (comma-separated); the 13 defaults carry the matching tags.</summary>
        static string Family(string key)
        {
            switch (key)
            {
                case "le_chasseur_trop_confiant": case "le_bouclier_du_garde": return "bouclier";
                case "la_forge_abandonnee": case "le_potier_interrompu": case "le_repas_du_voyageur": return "ouvrage_interrompu";
                case "la_lanterne_renversee": case "la_derniere_recolte": case "le_garde_mangeur_de_champignons": return "fuite";
                case "le_bucheron_et_le_serpent": return "fuite,bucheron";
                case "halte_du_blessé": case "le_dernier_bois": case "la_corde_de_secours": return "blesse";
                case "le_panier_trop_haut": case "le_panier_de_la_reconciliation": return "panier";
                case "la_cloture_franchie": case "la_recolte_detruite": return "herbivore";
                case "le_passage_des_enfants": return "enfants";
                case "le_faux_tombeau": return "enfants,crane";
                case "le_mauvais_cadeau": return "crane";
                case "la_reparation_de_dernier_recours": case "le_tas_de_pierres_du_pont": return "pont";
                case "la_pile_de_caisses_effondree": case "le_chargement_perdu": return "cargaison";
                case "le_mauvais_balisage": case "le_dernier_passage": case "la_bouteille_du_message": return "balise";
                case "le_chariot_de_demontage": return "epave";
                case "le_camp_du_fugueur": case "le_cercle_de_garde": return "camp";
                case "le_tronc_scelle": case "la_cachette_des_bouteilles": return "cache";
                case "le_petit_autel_de_pierre": return "tombe";
                case "le_stock_de_bois_mouille": return "abri";
                case "la_fausse_piste": return "herbivore";
            }
            return "";
        }

        // ------------------------------------------------------------------ fixes and readability

        /// <summary>
        /// Scene-specific fixes: missing prefabs, the lit campfire, and readability at 5-8 m (a scene whose largest piece is
        /// a basket or a bottle gets a bigger centre or a mid-size prop; knives, glasses, pincers stay details).
        /// </summary>
        static void Fix(Vignette v, JVignette j, HashSet<string> missing)
        {
            switch (j.id)
            {
                case "le_panier_trop_haut":
                    Size(v, "Basket_02", 0.85f);
                    v.pieces.Insert(0, Make("branche arrachée (le panier y pendait)", Sticks).At(-0.3f, 0.9f).Orient(VignetteOrient.LongestSide).Rot(0f, 20f, 0f).Fit(2.4f).Align(1f));
                    break;
                case "la_forge_abandonnee":
                    // The anvil stands on its chopping block; a quench tub beside it.
                    v.pieces.RemoveAll(p => p.label.StartsWith("Log"));
                    v.pieces.Insert(0, Make("billot de l'enclume", Bench + "Log.prefab").Stretch(1.3f, 1.2f, 1.3f).Fit(0.7f).Sink(0.1f).Align(0f).Tilt(1f).Solid());
                    Piece anvil = Find(v, "Anvil");
                    if (anvil != null) { v.pieces.Remove(anvil); anvil.seat = VignetteSeat.OnPrevious; anvil.sink = 0.03f; anvil.offset = Vector3.zero; anvil.rotation = new Vector3(0f, anvil.rotation.y, 0f); anvil.alignToGround = 0f; anvil.fitSize = 0.95f; v.pieces.Insert(1, anvil); }
                    v.pieces.Add(Make("baquet de trempe", Rpg + "BucketLarge.prefab").At(1.3f, 0.6f).Fit(0.85f).Solid());
                    break;
                case "le_bucheron_et_le_serpent":
                {
                    // The axe is still stuck in the split log.
                    Piece axe = Find(v, "Axe1");
                    Piece log = Find(v, "HalfLog");
                    if (axe != null && log != null)
                    {
                        v.pieces.Remove(axe);
                        axe.seat = VignetteSeat.OnPrevious; axe.sink = 0.12f; axe.offset = log.offset; axe.rotation = new Vector3(35f, axe.rotation.y, 0f);
                        v.pieces.Insert(v.pieces.IndexOf(log) + 1, axe);
                    }
                    break;
                }
                case "le_chasseur_trop_confiant":
                    Size(v, "Shield_01", 1f);
                    v.pieces.Add(Make("épieu brisé", Sticks).At(-1.1f, 0.5f).Orient(VignetteOrient.LongestSide).Rot(0f, 70f, 0f).Fit(1.9f).Align(1f));
                    break;
                case "la_corde_de_secours":
                {
                    Size(v, "Rope", 0.9f);
                    Piece rope = Find(v, "Rope");
                    if (rope != null) rope.offset.y = 0f;
                    break;
                }
                case "le_banc_des_deux_vieux":
                    // No walking stick in the assets: two benches side by side, a basket and a bottle left on one of them.
                    v.pieces.Clear();
                    // Log benches (the RainFall WoodenBench is stained orange, off tone).
                    v.pieces.Add(Make("banc de celui qui revient", Bench + "LogBench.prefab").At(-1.5f, 0f).Rot(0f, 90f, 0f).Align(0.3f).Tilt(1f).Off(0f).Solid());
                    v.pieces.Add(Make("banc de l'absent", Bench + "LogBench.prefab").At(1.5f, 0.1f).Rot(0f, 86f, 0f).Align(0.3f).Tilt(1f).Off(0f).Solid());
                    v.pieces.Add(Make("panier laissé sur le banc", Baskets + "Basket_01_light.prefab").At(1.9f, 0.1f).Seat(VignetteSeat.OnPrevious).Fit(0.45f).Sink(0.02f).Tilt(0f).Off(0f));
                    v.pieces.Add(Make("bouteille laissée sur le banc", Bottles + "GLB_Bottle_Wicker_L_01.prefab").At(1.1f, 0.12f).Seat(VignetteSeat.Float).Lift(0.68f).Fit(0.3f).Tilt(0f).Off(0f));
                    v.radius = 2.6f;
                    v.edgeOffset = new Vector2(1.8f, 3.3f);
                    missing.Remove("Walking");
                    break;
                case "le_mauvais_balisage":
                {
                    // The flagstones are flat: the crooked sign is the centre.
                    Piece sign = Find(v, "Wooden Sign");
                    if (sign != null) { v.pieces.Remove(sign); sign.offset = new Vector3(0.2f, 0f, 0.3f); sign.rotation = new Vector3(8f, 100f, 12f); /* the board faces the trail */ sign.sink = 0.25f; sign.fitSize = 1.7f; sign.alignToGround = 0f; v.pieces.Insert(0, sign); }
                    break;
                }
                case "la_bouteille_du_message":
                {
                    // The bottle is wedged on top of a boulder.
                    Piece bottle = Find(v, "GLB_Bottle_Glass_L_01");
                    v.pieces.Insert(0, Make("rocher où le message est calé", Stones).Fit(0.95f).Sink(0.15f).Align(0.4f).Solid());
                    if (bottle != null) { v.pieces.Remove(bottle); bottle.seat = VignetteSeat.OnPrevious; bottle.offset = Vector3.zero; bottle.rotation = new Vector3(0f, bottle.rotation.y, 70f); bottle.fitSize = 0.35f; bottle.sink = 0.08f; v.pieces.Insert(1, bottle); }
                    break;
                }
                case "le_dernier_bois":
                    Size(v, "RealStickPile", 1.6f);
                    v.pieces.Add(Make("fagot lâché", Rustic + "Prop_Firewood.prefab").At(0.9f, 0.8f).Rot(0f, 30f, 6f).Fit(1.2f));
                    break;
                case "le_panier_de_la_reconciliation":
                {
                    // On a stump between the two trails, so it reads from the path.
                    Piece basket = Find(v, "Basket_03");
                    v.pieces.Insert(0, Make("souche où le panier est posé", Nature + "JungleStump.prefab").Fit(1.3f).Sink(0.1f).Align(0.3f).Solid());
                    if (basket != null) { v.pieces.Remove(basket); basket.seat = VignetteSeat.OnPrevious; basket.offset = Vector3.zero; basket.rotation = new Vector3(0f, basket.rotation.y, 0f); basket.fitSize = 0.75f; basket.sink = 0.05f; basket.alignToGround = 0f; v.pieces.Insert(1, basket); }
                    break;
                }
                case "le_cercle_de_garde":
                {
                    // Cold hearth instead of the lit campfire: a ring of stones and burnt sticks.
                    v.pieces.RemoveAll(p => p.label.StartsWith("Campfire"));
                    for (int i = 0; i < 7; i++)
                    {
                        float a = i * Mathf.PI * 2f / 7f;
                        v.pieces.Insert(i, Make("cercle du foyer " + (i + 1), Stones).At(Mathf.Cos(a) * 0.55f, Mathf.Sin(a) * 0.55f).Fit(0.3f).Sink(0.08f).Off(0.05f));
                    }
                    for (int i = 0; i < 3; i++)
                        v.pieces.Insert(7 + i, Make("tison " + (i + 1), Sticks).Orient(VignetteOrient.LongestForward).Rot(6f, i * 120f, 0f).Fit(0.9f).Sink(0.03f).Off(0.05f));
                    break;
                }
                case "la_derniere_recolte":
                    Size(v, "Basket_01", 0.85f);
                    break;
                case "le_dernier_passage":
                    // The "marque de passage": a stake with a rag of rope, the flagstone at its foot.
                    v.pieces.Insert(0, Make("pieu de passage", Bench + "Log.prefab").At(0f, 0.3f).Stretch(0.3f, 2.8f, 0.3f).Rot(6f, 0f, 4f).Sink(0.25f).Align(0f).Tilt(2f).Solid());
                    v.pieces.Insert(1, Make("corde nouée au pieu", Rpg + "Rope.prefab").At(0f, 0.3f).Seat(VignetteSeat.Float).Lift(0.9f).Fit(0.25f).Tilt(0f).Off(0f));
                    break;
                case "le_garde_mangeur_de_champignons":
                    // The giant mushroom (33 m) brought down to a large one beside the trail.
                    Size(v, "MushroomTree_Giant", 3.5f);
                    break;
            }
        }

        static Piece Find(Vignette v, string prefabName)
        {
            foreach (Piece p in v.pieces) if (p.label.StartsWith(prefabName)) return p;
            return null;
        }

        static void Size(Vignette v, string prefabName, float fit)
        {
            Piece p = Find(v, prefabName);
            if (p != null) { p.fitSize = Mathf.Max(p.fitSize, fit); p.solid |= fit >= 0.7f; }
        }

        // ------------------------------------------------------------------ prefabs

        static Piece Make(string label, params string[] paths)
        {
            var piece = new Piece { label = label };
            foreach (string p in paths)
            {
                GameObject g = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (g == null) { string r = Resolve(Path.GetFileNameWithoutExtension(p)); if (r != null) g = AssetDatabase.LoadAssetAtPath<GameObject>(r); }
                if (g != null && !piece.prefabs.Contains(g)) piece.prefabs.Add(g);
            }
            return piece;
        }

        /// <summary>A bare prefab name (as written in the spec) to an asset path; the URP variant of a pack.</summary>
        static string Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.Trim();
            if (n == "Walking") return null;
            if (n == "Log" || n == "HalfLog") return Bench + n + ".prefab";
            if (n.StartsWith("Basket_0")) n = n + "_light";
            foreach (string dir in SearchDirs)
            {
                string p = dir + n + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(p) != null) return p;
                p = dir + n + " .prefab";   // the clay pot pack has trailing spaces in some names
                if (AssetDatabase.LoadAssetAtPath<GameObject>(p) != null) return p;
            }
            foreach (string guid in AssetDatabase.FindAssets(n + " t:Prefab"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.Contains("HD RENDER") || p.Contains("/HDRP/")) continue;
                if (Path.GetFileNameWithoutExtension(p).Trim() == n) return p;
            }
            return null;
        }

        static float Longest(GameObject prefab)
        {
            bool any = false;
            Bounds b = new Bounds();
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.name.EndsWith("_Collider")) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    c = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(c, Vector3.zero); any = true; }
                    else b.Encapsulate(c);
                }
            }
            return any ? Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) : 1f;
        }
    }
}

using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Part types and colours the GanzSe modular character really has, per slot, read once from the prefab
/// of <see cref="NPCAppearanceConfig"/> (the creator's choices and the random draw stay in step with the pack).
/// </summary>
public sealed class CharacterPartCatalog
{
    readonly int[][] types = new int[CharacterAppearance.Categories.Length][];
    readonly int[][] colours = new int[CharacterAppearance.Categories.Length][];

    static CharacterPartCatalog cached;

    /// <summary>Catalogue of the modular prefab, null when the config or its prefab is missing.</summary>
    public static CharacterPartCatalog Get()
    {
        if (cached != null) return cached;
        GameObject prefab = CharacterAppearanceApplier.SourcePrefab;
        if (prefab == null) return null;
        var c = new CharacterPartCatalog();
        foreach (CharacterSlot slot in CharacterAppearance.AllSlots)
        {
            var t = new SortedSet<int>();
            var k = new SortedSet<int>();
            Transform category = ModularCharacterAssembler.FindDeep(prefab.transform, CharacterAppearance.CategoryOf(slot));
            if (category != null)
                foreach (Transform part in category)
                    if (CharacterAppearanceApplier.TryParsePart(part.name, out int type, out int colour))
                    {
                        t.Add(type);
                        if (colour > 0) k.Add(colour);
                    }
            c.types[(int)slot] = new List<int>(t).ToArray();
            c.colours[(int)slot] = new List<int>(k).ToArray();
        }
        cached = c;
        return c;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => cached = null;

    /// <summary>Part types of the slot, ascending (never 0: « none » is the creator's own choice).</summary>
    public int[] Types(CharacterSlot slot) => types[(int)slot] ?? new int[0];

    /// <summary>Part types of the slot the character creator offers (see <see cref="CharacterAppearance.OfferedInCreator"/>).</summary>
    public int[] CreatorTypes(CharacterSlot slot) =>
        System.Array.FindAll(Types(slot), t => CharacterAppearance.OfferedInCreator(slot, t));

    /// <summary>Colour variants of the slot, ascending (empty: no variants, nose and ears).</summary>
    public int[] Colours(CharacterSlot slot) => colours[(int)slot] ?? new int[0];
}

/// <summary>
/// Dresses a GanzSe modular body with a <see cref="CharacterAppearance"/> (lot mp_perso), without rebuilding it:
/// in each slot's category folder, the wanted part is kept (or copied from the pack's prefab and skinned on the
/// body's own bones when the body was stripped, like the player's model and the network avatar) and the other
/// parts are removed. The Animator, the bones and what hangs on them (weapons, back gear) are not touched.
/// The NPCs keep their own assembly (<see cref="ModularCharacterAssembler"/>), nothing changes for them.
/// </summary>
public static class CharacterAppearanceApplier
{
    static readonly Regex PartNamePattern = new Regex(@"Type (\d+)(?: Color (\d+))?", RegexOptions.Compiled);
    const string ArmorRoot = "ARMOR PARTS";

    /// <summary>The full modular character (every part), from Resources/NPCAppearanceConfig.</summary>
    public static GameObject SourcePrefab
    {
        get
        {
            NPCAppearanceConfig config = NPCAppearanceConfig.Load();
            return config != null ? config.modularCharacterPrefab : null;
        }
    }

    public static bool TryParsePart(string partName, out int type, out int colour)
    {
        type = 0; colour = 0;
        Match m = PartNamePattern.Match(partName ?? "");
        if (!m.Success) return false;
        type = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (m.Groups[2].Success) colour = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>The modular body under <paramref name="root"/> (the object holding « ARMOR PARTS »), or null.</summary>
    public static Transform FindBody(Transform root)
    {
        if (root == null) return null;
        Transform armor = ModularCharacterAssembler.FindDeep(root, ArmorRoot);
        return armor != null ? armor.parent : null;
    }

    /// <summary>
    /// Look currently worn by the body under <paramref name="root"/> (first active part of each slot), name
    /// left empty. Null when it is not a GanzSe modular body.
    /// </summary>
    public static CharacterAppearance Read(Transform root)
    {
        Transform body = FindBody(root);
        if (body == null) return null;
        var a = new CharacterAppearance();
        int eyebrowColour = 0;
        foreach (CharacterSlot slot in CharacterAppearance.AllSlots)
        {
            Transform category = ModularCharacterAssembler.FindDeep(body, CharacterAppearance.CategoryOf(slot));
            int type = 0, colour = 0;
            if (category != null)
                foreach (Transform part in category)
                    if (part.gameObject.activeSelf && TryParsePart(part.name, out type, out colour)) break;
                    else { type = 0; colour = 0; }
            a.SetType(slot, type);
            if (slot == CharacterSlot.Eyebrows) eyebrowColour = colour;
            else if (colour > 0 && slot != CharacterSlot.Beard) a.SetColour(slot, colour);
        }
        if (a.hair == 0 && eyebrowColour > 0) a.hairColour = eyebrowColour;
        if (a.eyebrows == 0) a.eyebrows = 1;
        a.SetBody(CharacterBodyShape.IsFemale(body) ? CharacterAppearance.BodyWoman : CharacterAppearance.BodyMan);
        return a.IsValid ? a : null;
    }

    /// <summary>
    /// Dresses the body under <paramref name="root"/>. Returns false (body unchanged) when it is not a GanzSe
    /// body, the look is invalid or the pack's prefab is missing. New parts take the layer of their folder.
    /// </summary>
    public static bool Apply(Transform root, CharacterAppearance look)
    {
        if (look == null || !look.IsValid) return false;
        Transform body = FindBody(root);
        GameObject source = SourcePrefab;
        if (body == null || source == null) return false;

        Dictionary<string, Transform> bones = null;
        int missingBones = 0;
        foreach (CharacterSlot slot in CharacterAppearance.AllSlots)
        {
            string categoryName = CharacterAppearance.CategoryOf(slot);
            Transform category = ModularCharacterAssembler.FindDeep(body, categoryName);
            if (category == null) continue;
            int type = look.SlotAllowed(slot) ? look.TypeOf(slot) : 0; // a woman: no beard, whatever the code says
            int colour = look.ColourOf(slot);

            // Keep the wanted part, remove the others (also several copies of the wanted one).
            GameObject kept = null;
            var discard = new List<GameObject>();
            foreach (Transform part in category)
            {
                if (!TryParsePart(part.name, out int t, out int c)) continue;
                bool wanted = type > 0 && t == type && (c == colour || c == 0 || colour == 0) && kept == null;
                if (wanted) kept = part.gameObject;
                else discard.Add(part.gameObject);
            }
            foreach (GameObject go in discard)
            {
                go.SetActive(false); // gone this frame (Destroy waits for the end of the frame)
                if (Application.isPlaying) Object.Destroy(go);
                else Object.DestroyImmediate(go);
            }

            if (type > 0 && kept == null)
            {
                SkinnedMeshRenderer src = FindSourcePart(source.transform, categoryName, type, colour);
                if (src == null)
                {
                    Debug.LogWarning($"[Player] Pièce introuvable dans le pack : {categoryName} type {type} couleur {colour}.");
                    continue;
                }
                if (bones == null) bones = BoneMap(body);
                kept = CopyPart(src, category, bones, ref missingBones);
            }
            if (kept != null && !kept.activeSelf) kept.SetActive(true);
        }
        if (missingBones > 0)
            Debug.LogWarning($"[Player] {missingBones} os introuvables en habillant « {body.name} » : pièces mal déformées possibles.");
        CharacterBodyShape.Apply(body, look.IsFemale);
        return true;
    }

    static SkinnedMeshRenderer FindSourcePart(Transform sourceRoot, string categoryName, int type, int colour)
    {
        Transform category = ModularCharacterAssembler.FindDeep(sourceRoot, categoryName);
        if (category == null) return null;
        SkinnedMeshRenderer fallback = null;
        foreach (Transform part in category)
        {
            if (!TryParsePart(part.name, out int t, out int c) || t != type) continue;
            SkinnedMeshRenderer smr = part.GetComponent<SkinnedMeshRenderer>();
            if (smr == null) continue;
            if (c == colour || c == 0) return smr;
            if (fallback == null) fallback = smr; // colour not in the pack: first colour of the type
        }
        return fallback;
    }

    /// <summary>Bones of the body by name (the parts' own folders left out).</summary>
    static Dictionary<string, Transform> BoneMap(Transform body)
    {
        var map = new Dictionary<string, Transform>();
        foreach (Transform t in body.GetComponentsInChildren<Transform>(true))
            if (!map.ContainsKey(t.name)) map.Add(t.name, t);
        return map;
    }

    static GameObject CopyPart(SkinnedMeshRenderer src, Transform category, Dictionary<string, Transform> bones, ref int missing)
    {
        var go = new GameObject(src.name);
        go.layer = category.gameObject.layer;
        go.transform.SetParent(category, false);
        go.transform.localPosition = src.transform.localPosition;
        go.transform.localRotation = src.transform.localRotation;
        go.transform.localScale = src.transform.localScale;

        var smr = go.AddComponent<SkinnedMeshRenderer>();
        Transform[] srcBones = src.bones;
        var mapped = new Transform[srcBones.Length];
        for (int i = 0; i < srcBones.Length; i++)
        {
            if (srcBones[i] == null) continue;
            if (bones.TryGetValue(srcBones[i].name, out Transform b)) mapped[i] = b;
            else missing++;
        }
        smr.sharedMesh = src.sharedMesh;
        smr.sharedMaterials = src.sharedMaterials;
        smr.bones = mapped;
        if (src.rootBone != null && bones.TryGetValue(src.rootBone.name, out Transform root)) smr.rootBone = root;
        smr.localBounds = src.localBounds;
        smr.quality = src.quality;
        smr.updateWhenOffscreen = src.updateWhenOffscreen;
        smr.shadowCastingMode = src.shadowCastingMode;
        smr.receiveShadows = src.receiveShadows;
        return go;
    }

    /// <summary>Puts every object under <paramref name="root"/> on <paramref name="layer"/>.</summary>
    public static void SetLayer(Transform root, int layer)
    {
        if (root == null) return;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }
}

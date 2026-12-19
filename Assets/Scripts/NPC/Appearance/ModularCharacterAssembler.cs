using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Picks one part per category on an instance of the GanzSe modular character
/// (which ships every part enabled) and removes the others. Deterministic for
/// a given seed. Shared by <see cref="NPCAppearance"/> (runtime) and the
/// editor tool that builds the player body.
/// </summary>
public static class ModularCharacterAssembler
{
    static readonly Regex PartNamePattern = new Regex(@"Type (\d+)(?: Color (\d+))?", RegexOptions.Compiled);

    static readonly string[] OutfitCategories = { "CHESTS", "ARMS", "BELTS", "LEGS", "FEET" };
    const string HelmetCategory = "HEADS";
    const string FacePartsRoot = "FACE DETAILS PARTS";

    struct Part
    {
        public GameObject go;
        public int type;
        public int colour;
    }

    /// <summary>
    /// Keeps one part per category under <paramref name="root"/> and destroys
    /// the rest. Returns the renderers kept (base mesh included).
    /// </summary>
    /// <param name="helmetChanceOverride">Helmet odds; negative = from config and role.</param>
    /// <param name="immediate">DestroyImmediate (edit mode) instead of Destroy.</param>
    /// <param name="female">A woman (lot perso_femme): never bald nor bearded, long hair at <see cref="NPCAppearanceConfig.femaleLongHairChance"/>.
    /// A man never draws the long hair types, so the men keep the look they had before those types existed.</param>
    public static List<Renderer> Assemble(Transform root, System.Random rng, NPCAppearanceConfig config,
                                          string role, float helmetChanceOverride = -1f, bool immediate = false, bool female = false)
    {
        var keep = new HashSet<GameObject>();

        // Outfit: one colour shared by the armour pieces, some pieces may differ.
        int outfitColour = rng.Next(1, 4);
        foreach (string category in OutfitCategories)
        {
            bool mixed = rng.NextDouble() < config.mixedColourChance;
            AddPick(keep, FindDeep(root, category), rng, mixed ? 0 : outfitColour);
        }

        float helmetChance = helmetChanceOverride >= 0f ? helmetChanceOverride
                           : IsGuard(role, config) ? config.guardHelmetChance : config.helmetChance;
        bool helmet = rng.NextDouble() < helmetChance;
        if (helmet) AddPick(keep, FindDeep(root, HelmetCategory), rng, outfitColour);

        Transform faceRoot = FindDeep(root, FacePartsRoot);
        if (!helmet)
        {
            int hairColour = rng.Next(1, 6);
            bool notBald = rng.NextDouble() >= config.baldChance;
            if (!female)
            {
                if (notBald) AddPick(keep, FindDeep(root, "HAIRS"), rng, hairColour, t => !CharacterAppearance.IsLongHair(t));
            }
            else
            {
                bool longHair = rng.NextDouble() < config.femaleLongHairChance;
                AddPick(keep, FindDeep(root, "HAIRS"), rng, hairColour, t => CharacterAppearance.IsLongHair(t) == longHair);
            }
            if (rng.NextDouble() < config.facialHairChance && !female) AddPick(keep, FindDeep(root, "FACE HAIRS"), rng, hairColour);
            AddPick(keep, FindDeep(root, "EYEBROWS"), rng, hairColour);
            AddPick(keep, FindDeep(root, "EYES"), rng, 0);
            AddPick(keep, FindDeep(root, "NOSES"), rng, 0);
            AddPick(keep, FindDeep(root, "EARS"), rng, 0);
        }

        var kept = new List<Renderer>();
        var discard = new List<GameObject>();
        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            // Parts live in category folders; the base body sits directly under the root.
            bool isPart = smr.transform.parent != root;
            // The pack's demo hides the whole face under a helmet.
            bool hiddenByHelmet = helmet && faceRoot != null && smr.transform.IsChildOf(faceRoot);
            if ((!isPart || keep.Contains(smr.gameObject)) && !hiddenByHelmet)
            {
                smr.gameObject.SetActive(true);
                kept.Add(smr);
            }
            else discard.Add(smr.gameObject);
        }
        foreach (GameObject go in discard)
        {
            if (immediate) Object.DestroyImmediate(go);
            else Object.Destroy(go);
        }
        return kept;
    }

    static void AddPick(HashSet<GameObject> keep, Transform category, System.Random rng, int preferredColour,
                        System.Predicate<int> allowType = null)
    {
        // Always draw the same numbers, found or not, so one missing category
        // does not reshuffle the rest of the character.
        int typeRoll = rng.Next();
        int colourRoll = rng.Next();
        if (category == null) return;

        var parts = new List<Part>();
        var types = new List<int>();
        foreach (Transform child in category)
        {
            Match m = PartNamePattern.Match(child.name);
            if (!m.Success) continue;
            var part = new Part
            {
                go = child.gameObject,
                type = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                colour = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0
            };
            parts.Add(part);
            if (!types.Contains(part.type)) types.Add(part.type);
        }
        if (allowType != null && types.Exists(allowType)) // none allowed (prefab without the long hair): any type
        {
            types.RemoveAll(t => !allowType(t));
            parts.RemoveAll(p => !allowType(p.type));
        }
        if (parts.Count == 0) return;
        types.Sort();

        int type = types[typeRoll % types.Count];
        List<Part> variants = parts.FindAll(p => p.type == type);
        variants.Sort((a, b) => a.colour.CompareTo(b.colour));

        GameObject chosen = null;
        if (preferredColour > 0) chosen = variants.Find(p => p.colour == preferredColour).go;
        if (chosen == null) chosen = variants[colourRoll % variants.Count].go;
        keep.Add(chosen);
    }

    public static Transform FindDeep(Transform root, string childName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == childName) return t;
        return null;
    }

    /// <summary>The role is a guard (helmet odds), read by NPCAppearance.Look too (lot mp_pnj_tenue).</summary>
    public static bool IsGuard(string role, NPCAppearanceConfig config)
    {
        if (string.IsNullOrEmpty(role) || config.guardRoleKeywords == null) return false;
        string r = RemoveAccents(role.ToLowerInvariant());
        foreach (string keyword in config.guardRoleKeywords)
            if (!string.IsNullOrEmpty(keyword) && r.Contains(keyword)) return true;
        return false;
    }

    static string RemoveAccents(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>FNV-1a: unlike string.GetHashCode, identical across runs and platforms.</summary>
    public static int StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in (text ?? "").Trim().ToLowerInvariant())
            {
                hash ^= c;
                hash *= 16777619;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }

    /// <summary>Highest point of <paramref name="renderers"/> (world Y), NaN if none.</summary>
    public static float Top(List<Renderer> renderers)
    {
        float top = float.NegativeInfinity;
        foreach (Renderer r in renderers)
            if (r != null) top = Mathf.Max(top, r.bounds.max.y);
        return float.IsNegativeInfinity(top) ? float.NaN : top;
    }
}

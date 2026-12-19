using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Man or woman body (lot perso_femme). The modular character prefab of <see cref="NPCAppearanceConfig"/>, rebuilt by
/// Tools/Claudius/Characters/Corps féminin - Construire, carries a « Female » blend shape on every mesh of the pack
/// (body, face parts, hair, every outfit piece): breasts, slimmer waist, wider hips, narrower shoulders, thinner face.
/// Same skeleton, same parts, same height: animations, weapons, back gear and outfits work unchanged, and the outfit
/// follows the shape because each piece has the same shape.
/// A body made from the pack's original prefab (the player's model, the network avatar) still wears the original meshes:
/// <see cref="Apply"/> swaps each one for the shaped copy of the same part (same vertices, same bones order).
/// </summary>
public static class CharacterBodyShape
{
    /// <summary>Name of the blend shape (Blender shape key) of the woman's shape.</summary>
    public const string FemaleShape = "Female";
    public const string BaseMeshName = "Base Character Mesh";

    static Dictionary<string, Mesh> shapedByPart;
    static GameObject shapedFrom;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { shapedByPart = null; shapedFrom = null; }

    /// <summary>Shows the woman's (true) or the man's shape on every part under <paramref name="body"/>.</summary>
    public static void Apply(Transform body, bool female)
    {
        if (body == null) return;
        foreach (SkinnedMeshRenderer smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Mesh mesh = smr.sharedMesh;
            if (mesh == null) continue;
            int index = mesh.GetBlendShapeIndex(FemaleShape);
            if (index < 0)
            {
                if (!female) continue; // the original mesh is the man's shape
                Mesh shaped = ShapedFor(smr.gameObject.name, mesh);
                if (shaped == null) continue;
                smr.sharedMesh = shaped;
                index = shaped.GetBlendShapeIndex(FemaleShape);
            }
            smr.SetBlendShapeWeight(index, female ? 100f : 0f);
        }
    }

    /// <summary>The body under <paramref name="body"/> shows the woman's shape.</summary>
    public static bool IsFemale(Transform body)
    {
        if (body == null) return false;
        foreach (SkinnedMeshRenderer smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.gameObject.name != BaseMeshName || smr.sharedMesh == null) continue;
            int index = smr.sharedMesh.GetBlendShapeIndex(FemaleShape);
            return index >= 0 && smr.GetBlendShapeWeight(index) > 50f;
        }
        return false;
    }

    /// <summary>The prefab's shaped copy of the part named <paramref name="partName"/>, or null (prefab not rebuilt).</summary>
    static Mesh ShapedFor(string partName, Mesh original)
    {
        GameObject source = CharacterAppearanceApplier.SourcePrefab;
        if (source == null) return null;
        if (shapedByPart == null || shapedFrom != source)
        {
            shapedFrom = source;
            shapedByPart = new Dictionary<string, Mesh>();
            foreach (SkinnedMeshRenderer smr in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.sharedMesh != null && smr.sharedMesh.GetBlendShapeIndex(FemaleShape) >= 0 && !shapedByPart.ContainsKey(smr.gameObject.name))
                    shapedByPart.Add(smr.gameObject.name, smr.sharedMesh);
        }
        if (!shapedByPart.TryGetValue(partName, out Mesh shaped)) return null;
        return shaped.vertexCount == original.vertexCount ? shaped : null; // another mesh under the same name: left alone
    }
}

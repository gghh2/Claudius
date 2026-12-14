using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Original material → terrain-blend twin (Assets/Materials/TerrainBlend/*_TerrainBlend.mat).
/// Written by the editor (TerrainBlendTwins) whenever a twin is created; read at runtime by
/// <see cref="TerrainBlendRuntime"/> to swap materials of objects spawned in play mode.
/// Lives in Resources/ so builds include it (and the twins it references).
/// </summary>
public class TerrainBlendMaterialMap : ScriptableObject
{
    public const string ResourceName = "TerrainBlendMaterialMap";

    [Serializable]
    public struct Pair
    {
        public Material source;
        public Material twin;
    }

    public List<Pair> pairs = new List<Pair>();

    [NonSerialized] Dictionary<Material, Material> m_Lookup;

    public bool TryGetTwin(Material source, out Material twin)
    {
        if (m_Lookup == null || m_Lookup.Count != pairs.Count)
        {
            m_Lookup = new Dictionary<Material, Material>();
            foreach (Pair pair in pairs)
                if (pair.source != null && pair.twin != null) m_Lookup[pair.source] = pair.twin;
        }
        return m_Lookup.TryGetValue(source, out twin) && twin != null;
    }

    public void Set(Material source, Material twin)
    {
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].source == source)
            {
                pairs[i] = new Pair { source = source, twin = twin };
                m_Lookup = null;
                return;
            }
        }
        pairs.Add(new Pair { source = source, twin = twin });
        m_Lookup = null;
    }

    public void RemoveMissing()
    {
        pairs.RemoveAll(p => p.source == null || p.twin == null);
        m_Lookup = null;
    }
}

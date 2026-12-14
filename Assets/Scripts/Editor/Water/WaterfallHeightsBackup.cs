using System.Collections.Generic;
using UnityEngine;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// Heights of the terrain patches edited by the waterfall placement (plunge
    /// pools, outflow channels, lip notches): the original heights, to restore,
    /// and the carved heights, to detect patches changed since by another tool
    /// (those are left alone on restore). Patches are applied and restored in order.
    /// </summary>
    public class WaterfallHeightsBackup : ScriptableObject
    {
        [System.Serializable]
        public class Patch
        {
            public string terrainDataGuid;
            public int x, y, width, height;
            public float[] original;
            public float[] carved;
        }

        public List<Patch> patches = new List<Patch>();
    }
}

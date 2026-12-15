using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.Paths
{
    /// <summary>
    /// Collects the props Dress Paths would have instantiated and writes them, chunked, into a
    /// <see cref="PathPropSet"/> asset (drawn at runtime by <see cref="PathPropRenderer"/>).
    /// </summary>
    public class PathPropDataBuilder
    {
        readonly float chunkSize;
        readonly List<GameObject> prefabs = new List<GameObject>();
        readonly Dictionary<GameObject, int> prefabIndex = new Dictionary<GameObject, int>();
        readonly Dictionary<GameObject, bool> hasCollider = new Dictionary<GameObject, bool>();
        readonly Dictionary<int, PathPropSet.ColliderBox> boxes = new Dictionary<int, PathPropSet.ColliderBox>();
        readonly Dictionary<long, List<PathPropSet.Instance>> cells = new Dictionary<long, List<PathPropSet.Instance>>();

        public int Count { get; private set; }
        public int Solid { get; private set; }

        public PathPropDataBuilder(float chunkSize) { this.chunkSize = chunkSize; }

        /// <param name="story">Roadside vignette id (PathVignetteSet), PathPropSet.NoStory for ordinary dressing.</param>
        public void Add(GameObject prefab, Vector3 position, Quaternion rotation, Vector3 scale, bool solid,
                        byte story = PathPropSet.NoStory)
        {
            int index;
            if (!prefabIndex.TryGetValue(prefab, out index))
            {
                index = prefabs.Count;
                prefabs.Add(prefab);
                prefabIndex[prefab] = index;
                hasCollider[prefab] = prefab.GetComponentInChildren<Collider>(true) != null;
            }
            // Ordinary dressing: solid only through the prefab's own colliders. A vignette piece marked solid without any
            // (third-party logs, benches: BUG-20261214-195924, the footbridge you walked through) gets a fitted box.
            bool keep = solid && hasCollider[prefab];
            if (solid && !keep && story != PathPropSet.NoStory)
            {
                if (!boxes.ContainsKey(index))
                {
                    Bounds b;
                    boxes[index] = PathColliderBox.Fit(prefab, out b)
                        ? new PathPropSet.ColliderBox { center = b.center, size = b.size }
                        : default(PathPropSet.ColliderBox);
                }
                keep = boxes[index].IsSet;
            }
            long key = PathSectionSampler.Key(Mathf.FloorToInt(position.x / chunkSize), Mathf.FloorToInt(position.z / chunkSize));
            List<PathPropSet.Instance> list;
            if (!cells.TryGetValue(key, out list)) cells[key] = list = new List<PathPropSet.Instance>();
            list.Add(new PathPropSet.Instance
            {
                prefab = index, flags = keep ? PathPropSet.FlagSolid : (byte)0, story = story,
                position = position, rotation = rotation, scale = scale
            });
            Count++;
            if (keep) Solid++;
        }

        /// <summary>
        /// Removes the ordinary dressing (no story) within radius of centre whose height (mesh height x scale, from
        /// `height`) is above minHeight: the edge plants and tree ferns that would hide a vignette. Returns the count.
        /// </summary>
        public int RemoveTall(Vector3 centre, float radius, float minHeight, System.Func<GameObject, float> height)
        {
            int removed = 0;
            int x0 = Mathf.FloorToInt((centre.x - radius) / chunkSize), x1 = Mathf.FloorToInt((centre.x + radius) / chunkSize);
            int z0 = Mathf.FloorToInt((centre.z - radius) / chunkSize), z1 = Mathf.FloorToInt((centre.z + radius) / chunkSize);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    List<PathPropSet.Instance> list;
                    if (!cells.TryGetValue(PathSectionSampler.Key(cx, cz), out list)) continue;
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        PathPropSet.Instance it = list[i];
                        if (it.story != PathPropSet.NoStory) continue;
                        float dx = it.position.x - centre.x, dz = it.position.z - centre.z;
                        if (dx * dx + dz * dz > radius * radius) continue;
                        if (height(prefabs[it.prefab]) * Mathf.Abs(it.scale.y) <= minHeight) continue;
                        list.RemoveAt(i);
                        Count--;
                        if ((it.flags & PathPropSet.FlagSolid) != 0) Solid--;
                        removed++;
                    }
                }
            return removed;
        }

        /// <summary>Writes (creates or overwrites) the asset; returns it.</summary>
        public PathPropSet Save(string assetPath)
        {
            PathPropSet set = AssetDatabase.LoadAssetAtPath<PathPropSet>(assetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<PathPropSet>();
                PathAssetBuilder.EnsureFolder(System.IO.Path.GetDirectoryName(assetPath).Replace('\\', '/'));
                AssetDatabase.CreateAsset(set, assetPath);
            }
            set.prefabs = new List<GameObject>(prefabs);
            set.colliderBoxes = new List<PathPropSet.ColliderBox>(prefabs.Count);
            for (int i = 0; i < prefabs.Count; i++)
                set.colliderBoxes.Add(boxes.TryGetValue(i, out PathPropSet.ColliderBox box) ? box : default(PathPropSet.ColliderBox));
            set.chunks = new List<PathPropSet.Chunk>();
            var buffer = new List<byte>(Count * PathPropSet.Stride);
            int start = 0;
            foreach (var list in cells.Values)
            {
                var bounds = new Bounds(list[0].position, Vector3.zero);
                foreach (PathPropSet.Instance i in list)
                {
                    bounds.Encapsulate(i.position);
                    PathPropSet.Write(buffer, i.prefab, i.flags, i.position, i.rotation, i.scale, i.story);
                }
                bounds.Expand(8f);   // the props' own size (tree ferns ~4 m high, roadside vignettes ~3.5 m wide)
                set.chunks.Add(new PathPropSet.Chunk { bounds = bounds, start = start, count = list.Count });
                start += list.Count;
            }
            set.data = buffer.ToArray();
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            return set;
        }
    }
}

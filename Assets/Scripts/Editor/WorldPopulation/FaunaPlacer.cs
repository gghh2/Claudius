using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Claudius.EditorTools.WorldPopulation
{
    /// <summary>
    /// Puts the planned fauna groups in the scene. Creatures already placed by
    /// hand are moved into the first groups of their species (pose and roam
    /// radius remembered on the root so Clear can restore them); the rest are new
    /// prefab instances under WorldPopulation/Fauna.
    /// </summary>
    public static class FaunaPlacer
    {
        const string RoamProperty = "roamRadius";
        const string LeashProperty = "leashRadius";
        const float LeashPerRoam = 2.5f;

        public static void Place(WorldPopulationPlan plan, WorldPopulationRoot root, WorldPopulationSettings s,
                                 IWorldHeightField ground, System.Random rng, StringBuilder report)
        {
            Transform fauna = ScenePlacement.CreateEmpty("Fauna", root.transform, root.transform.position).transform;
            Dictionary<FaunaSpecies, Queue<CreatureBrain>> existing = s.reuseExistingCreatures
                ? ExistingCreatures(root)
                : new Dictionary<FaunaSpecies, Queue<CreatureBrain>>();
            var perSpecies = new Dictionary<FaunaSpecies, int>();
            int created = 0, moved = 0;

            foreach (FaunaGroupPlan group in plan.Fauna)
            {
                int n;
                perSpecies.TryGetValue(group.Species, out n);
                perSpecies[group.Species] = n + 1;
                Transform groupRoot = ScenePlacement.CreateEmpty(group.GroupName(n), fauna, Grounded(group.Center, ground)).transform;

                foreach (Vector3 member in group.Members)
                {
                    Vector3 pos = Grounded(member, ground);
                    Quaternion rot = Quaternion.Euler(0f, WorldPopulationPlanner.Range(rng, 0f, 360f), 0f);
                    CreatureBrain brain;
                    Queue<CreatureBrain> pool;
                    if (existing.TryGetValue(group.Species, out pool) && pool.Count > 0)
                    {
                        brain = pool.Dequeue();
                        Move(brain, pos, rot, root);
                        report.AppendFormat("  moved existing {0} to {1} ({2:0}, {3:0}, {4:0})\n", brain.name, groupRoot.name, pos.x, pos.y, pos.z);
                        moved++;
                    }
                    else
                    {
                        brain = Spawn(Prefab(group.Species, s), groupRoot, pos, rot);
                        if (brain == null) { report.AppendFormat("  ! no prefab for {0}\n", group.Species); continue; }
                        created++;
                    }
                    SetRoam(brain, group.RoamRadius, root, brain.transform.IsChildOf(root.transform));
                }
            }

            foreach (KeyValuePair<FaunaSpecies, Queue<CreatureBrain>> left in existing)
                foreach (CreatureBrain c in left.Value)
                    report.AppendFormat("  ! existing {0} at {1} not reused (more hand-placed {2} than planned slots)\n", c.name, c.transform.position, left.Key);
            report.AppendFormat("Fauna: {0} creatures created, {1} existing moved.\n", created, moved);
        }

        static Vector3 Grounded(Vector3 p, IWorldHeightField ground) => new Vector3(p.x, ground.Height(p.x, p.z), p.z);

        /// <summary>Dry-run line: the hand-placed creatures Populate would move.</summary>
        public static string DescribeExisting(WorldPopulationSettings s)
        {
            if (!s.reuseExistingCreatures) return "Existing creatures are left where they are (reuseExistingCreatures off).";
            var sb = new StringBuilder("Existing creatures moved into the first groups of their species:");
            int n = 0;
            foreach (KeyValuePair<FaunaSpecies, Queue<CreatureBrain>> pool in ExistingCreatures(null))
                foreach (CreatureBrain c in pool.Value)
                {
                    sb.AppendFormat(" {0} at ({1:0}, {2:0}, {3:0});", c.name, c.transform.position.x, c.transform.position.y, c.transform.position.z);
                    n++;
                }
            return n == 0 ? "No existing creature to move." : sb.ToString();
        }

        /// <summary>Hand-placed creatures of the open scene (outside root), by species, in a stable order.</summary>
        static Dictionary<FaunaSpecies, Queue<CreatureBrain>> ExistingCreatures(WorldPopulationRoot root)
        {
            var found = new List<CreatureBrain>(Object.FindObjectsByType<CreatureBrain>(FindObjectsSortMode.None));
            found.Sort((a, b) => a.transform.position.x != b.transform.position.x
                ? a.transform.position.x.CompareTo(b.transform.position.x)
                : a.transform.position.z.CompareTo(b.transform.position.z)); // deterministic order
            var pools = new Dictionary<FaunaSpecies, Queue<CreatureBrain>>();
            foreach (CreatureBrain c in found)
            {
                if (root != null && (c.transform.IsChildOf(root.transform) || c.gameObject.scene != root.gameObject.scene)) continue;
                if (root == null && c.GetComponentInParent<WorldPopulationRoot>() != null) continue;
                FaunaSpecies species;
                if (!TryMap(CreatureSpecies.Identify(c), out species)) continue;
                Queue<CreatureBrain> q;
                if (!pools.TryGetValue(species, out q)) pools[species] = q = new Queue<CreatureBrain>();
                q.Enqueue(c);
            }
            return pools;
        }

        static bool TryMap(CreatureSpeciesId id, out FaunaSpecies species)
        {
            species = FaunaSpecies.Velociraptor;
            switch (id)
            {
                case CreatureSpeciesId.Velociraptor: species = FaunaSpecies.Velociraptor; return true;
                case CreatureSpeciesId.TRex: species = FaunaSpecies.TRex; return true;
                case CreatureSpeciesId.Brachiosaurus: species = FaunaSpecies.Brachiosaurus; return true;
                default: return false;
            }
        }

        static GameObject Prefab(FaunaSpecies species, WorldPopulationSettings s)
        {
            switch (species)
            {
                case FaunaSpecies.Velociraptor: return s.velociraptorPrefab;
                case FaunaSpecies.TRex: return s.trexPrefab;
                default: return s.brachiosaurusPrefab;
            }
        }

        static void Move(CreatureBrain brain, Vector3 pos, Quaternion rot, WorldPopulationRoot root)
        {
            Transform t = brain.transform;
            root.movedObjects.Add(new WorldPopulationRoot.MovedObject { target = t, position = t.position, rotation = t.rotation });
            Undo.RecordObject(t, ScenePlacement.UndoName);
            t.SetPositionAndRotation(pos, rot);
        }

        static CreatureBrain Spawn(GameObject prefab, Transform parent, Vector3 pos, Quaternion rot)
        {
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, ScenePlacement.UndoName);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, rot);
            return go.GetComponent<CreatureBrain>();
        }

        /// <summary>Roam radius of the group; the leash grows with it so the creature does not give up at once.</summary>
        static void SetRoam(CreatureBrain brain, float roam, WorldPopulationRoot root, bool ownedByRoot)
        {
            var so = new SerializedObject(brain);
            SerializedProperty roamProp = so.FindProperty(RoamProperty);
            SerializedProperty leashProp = so.FindProperty(LeashProperty);
            if (roamProp == null) return;

            if (!ownedByRoot) Remember(root, brain, roamProp);
            roamProp.floatValue = roam;
            if (leashProp != null && leashProp.floatValue < roam * LeashPerRoam)
            {
                if (!ownedByRoot) Remember(root, brain, leashProp);
                leashProp.floatValue = roam * LeashPerRoam;
            }
            so.ApplyModifiedProperties();
        }

        static void Remember(WorldPopulationRoot root, Object target, SerializedProperty prop)
        {
            root.floatOverrides.Add(new WorldPopulationRoot.FloatOverride
            {
                target = target, propertyPath = prop.propertyPath, originalValue = prop.floatValue
            });
        }
    }
}

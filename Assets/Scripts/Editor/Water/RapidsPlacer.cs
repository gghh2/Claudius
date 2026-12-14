using System.Collections.Generic;
using Claudius.EditorTools.WorldPopulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Claudius.EditorTools.Water
{
    /// <summary>
    /// White water around the rocks that break the surface of narrow, shallow
    /// rivers (river stones, boulders): an elongated foam patch trailing
    /// downstream and, on the bigger rocks, a small splash particle system.
    /// Cheap: one quad per rock, particles only within 120 m.
    /// </summary>
    public static class RapidsPlacer
    {
        public const string RootName = "Rapids";
        const string UndoName = "Place rapids";
        const int MaxPatches = 160;
        const float FoamCullDistance = 260f, SplashCullDistance = 120f;

        static readonly string[] RockPrefixes =
            { "JungleRiverStones", "JungleBoulder", "JungleRockCluster", "JungleMossSlab", "JungleStrataRock", "Rock" };

        public static string PlaceAll(float waterLevel)
        {
            Clear();
            SceneTerrainHeightField field = SceneTerrainHeightField.FromOpenScene();
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, UndoName);

            var rng = new System.Random(9091);
            int patches = 0, splashes = 0, seen = 0;
            var used = new List<Vector3>();
            foreach (Transform rock in CandidateRocks())
            {
                seen++;
                if (patches >= MaxPatches) break;
                Bounds b;
                if (!ScenePlacement.TryGetBounds(rock.gameObject, out b)) continue;
                // breaks the surface, sits in shallow water
                if (b.min.y > waterLevel - 0.05f || b.max.y < waterLevel + 0.1f) continue;
                Vector3 c = b.center;
                if (field.Height(c.x, c.z) < waterLevel - 2.5f) continue;
                Vector3 flow;
                if (!NarrowRiver(field, waterLevel, c, out flow)) continue;
                bool tooClose = false;
                foreach (Vector3 u in used) if ((u - c).sqrMagnitude < 9f) { tooClose = true; break; }
                if (tooClose) continue;
                used.Add(c);

                float size = Mathf.Max(b.size.x, b.size.z);
                bool splash = size > 1.4f && rng.NextDouble() < 0.4;
                SpawnFoam(root.transform, new Vector3(c.x, waterLevel, c.z), flow, size, splash, waterLevel);
                patches++;
                if (splash) splashes++;
            }
            return string.Format("[Water] Rapids: {0} foam patches ({1} with splash) on {2} scene rocks checked.", patches, splashes, seen);
        }

        public static void Clear()
        {
            GameObject old = GameObject.Find("/" + RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);
        }

        static IEnumerable<Transform> CandidateRocks()
        {
            foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                Transform t = PrefabRootOrSelf(r.transform);
                if (t.root.name == WaterfallBuilder.RootName || t.root.name == RootName) continue;
                if (r.transform != FirstRenderer(t)) continue; // one entry per object
                foreach (string prefix in RockPrefixes)
                    if (t.name.StartsWith(prefix)) { yield return t; break; }
            }
        }

        static Transform PrefabRootOrSelf(Transform t)
        {
            GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject);
            return root != null ? root.transform : t;
        }

        static Transform FirstRenderer(Transform t)
        {
            MeshRenderer r = t.GetComponentInChildren<MeshRenderer>();
            return r != null ? r.transform : null;
        }

        /// <summary>
        /// True when dry ground is close on two opposite sides (a river, not a lake);
        /// flow = along the river (perpendicular to the bank-to-bank line).
        /// </summary>
        static bool NarrowRiver(IWorldHeightField field, float waterLevel, Vector3 c, out Vector3 flow)
        {
            flow = Vector3.forward;
            float best = float.MaxValue;
            const float maxHalfWidth = 22f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 8f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float w = DryDistance(field, waterLevel, c, d, maxHalfWidth) + DryDistance(field, waterLevel, c, -d, maxHalfWidth);
                if (w < best) { best = w; flow = new Vector3(-d.z, 0f, d.x); }
            }
            if (flow.x + flow.z * 0.3f < 0f) flow = -flow;
            return best < maxHalfWidth * 2f;
        }

        static float DryDistance(IWorldHeightField field, float waterLevel, Vector3 c, Vector3 d, float max)
        {
            for (float r = 1.5f; r <= max; r += 1.5f)
                if (field.Height(c.x + d.x * r, c.z + d.z * r) > waterLevel + 0.1f) return r;
            return max * 2f;
        }

        /// <summary>Foam patch trailing downstream of a rock (+ optional splash), culled with distance.</summary>
        public static GameObject SpawnFoam(Transform parent, Vector3 at, Vector3 flow, float size, bool splash, float waterLevel)
        {
            if (flow.sqrMagnitude < 1e-4f) flow = Vector3.forward;
            var patch = new GameObject("RapidsFoam");
            Undo.RegisterCreatedObjectUndo(patch, UndoName);
            patch.transform.SetParent(parent, false);
            patch.transform.SetPositionAndRotation(new Vector3(at.x, waterLevel + 0.03f, at.z) + flow.normalized * size * 0.7f,
                                                   Quaternion.LookRotation(flow.normalized, Vector3.up));

            var quad = new GameObject("Foam");
            quad.transform.SetParent(patch.transform, false);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(size * 1.7f + 1f, size * 3.2f + 2f, 1f);
            quad.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var mr = quad.AddComponent<MeshRenderer>();
            mr.sharedMaterial = WaterfallAssets.RapidsFoamMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            var near = new List<GameObject> { quad };
            if (splash)
            {
                var holder = new GameObject("SplashLod");
                holder.transform.SetParent(patch.transform, false);
                holder.transform.position = at;
                var ps = NewSplash(holder.transform, size);
                var inner = holder.AddComponent<WaterFxCuller>();
                inner.cullDistance = SplashCullDistance;
                inner.nearOnly = new[] { ps };
                near.Add(holder);
            }
            var culler = patch.AddComponent<WaterFxCuller>();
            culler.cullDistance = FoamCullDistance;
            culler.nearOnly = near.ToArray();
            return patch;
        }

        static GameObject NewSplash(Transform parent, float size)
        {
            var go = new GameObject("Splash");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.1f, 0f);
            go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 3f;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.4f, 1.1f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.3f), new Color(1f, 1f, 1f, 0.55f));
            main.gravityModifier = 0.8f;
            main.maxParticles = 25;

            var emission = ps.emission;
            emission.rateOverTime = 10f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 30f;
            shape.radius = Mathf.Max(0.4f, size * 0.45f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = WaterfallParticles.Fade(0.05f, 0.5f);

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = WaterfallAssets.SplashMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            ps.Play();
            return go;
        }
    }
}

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic biome tree generator for OpenWorldCar (Batch 2 upgraded).
    /// - Enforces high-density Riverbank Palm Belt (3–30 m from waterY=14.5 m), low inland jungle palms (5–8% < 36 m),
    ///   and 0% palms in Mountain Foothills & East Meadow away from the river corridor.
    /// - Carves 2 meandering drivable jungle trails (~12 m wide) from Z=0 and Z=-250 bridge landings.
    /// - Builds dense interlocking broadleaf jungle canopy (Big Oak, Trees Collection PBR, Ash, Chestnut, Birch, Willow, Maple, Poplar),
    ///   dense Pine + Conifer foothills, and denser multi-species East/South-East meadow groves framing the Hub clearing.
    /// </summary>
    public static class TerrainTreeGenerator
    {
        public const int DefaultSeed = 1337;
        public const string DefaultTerrainName = "MainTerrain";
        public const float WaterLevelY = 14.50f;
        const string MenuPath = "Tools/OpenWorldCar/Generate Biome Trees";

        public struct PrototypeSpec
        {
            public string Path;
            public float MinScale;
            public float MaxScale;
            public float YOffsetMeters;
            public float BendFactor;
            public float ExtraSpacing;
        }

        // 28 verified URP-only tree prototypes (GPU instancing enabled)
        public static PrototypeSpec[] GetSpecs() => new[]
        {
            // 0..2: Coconut Palms (LOD) — varied heights 0.60–1.35x
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree01_LOD.prefab", MinScale = 0.60f, MaxScale = 1.10f, YOffsetMeters = -0.30f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree04_LOD.prefab", MinScale = 0.72f, MaxScale = 1.35f, YOffsetMeters = -0.30f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree07_LOD.prefab", MinScale = 0.70f, MaxScale = 1.32f, YOffsetMeters = -0.30f, BendFactor = 0.25f },

            // 3..5: Forst Conifers [BOTD] URP — native 8.2–27.7 m
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Small BOTD URP.prefab",  MinScale = 0.90f, MaxScale = 1.30f, YOffsetMeters = -0.25f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Medium BOTD URP.prefab", MinScale = 0.78f, MaxScale = 1.10f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Tall BOTD URP.prefab",   MinScale = 0.70f, MaxScale = 0.98f, YOffsetMeters = -0.32f, BendFactor = 0.15f },

            // 6..7: Realistic Tree URP Ash — generous interlocking broadleaf crowns (~13–19 m)
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 1.prefab", MinScale = 1.70f, MaxScale = 2.40f, YOffsetMeters = -0.30f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 4.prefab", MinScale = 1.80f, MaxScale = 2.55f, YOffsetMeters = -0.30f, BendFactor = 0.20f },

            // 8..9: Realistic Tree URP Birch — scaled to ~10–15 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 1.prefab", MinScale = 1.90f, MaxScale = 2.65f, YOffsetMeters = -0.25f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 5.prefab", MinScale = 2.25f, MaxScale = 3.00f, YOffsetMeters = -0.25f, BendFactor = 0.25f },

            // 10..11: Realistic Tree URP Chestnut — full interlocking crowns (~13–18 m)
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 1.prefab", MinScale = 2.15f, MaxScale = 2.90f, YOffsetMeters = -0.30f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 4.prefab", MinScale = 2.05f, MaxScale = 2.75f, YOffsetMeters = -0.30f, BendFactor = 0.18f },

            // 12..13: Realistic Tree URP Spruce — scaled to ~10–16 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 1.prefab", MinScale = 2.15f, MaxScale = 2.95f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 5.prefab", MinScale = 1.90f, MaxScale = 2.60f, YOffsetMeters = -0.28f, BendFactor = 0.18f },

            // 14..15: Realistic Tree URP Weeping Willow — lush wide crowns (~12–17 m)
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 1.prefab", MinScale = 1.45f, MaxScale = 1.95f, YOffsetMeters = -0.35f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 4.prefab", MinScale = 1.15f, MaxScale = 1.60f, YOffsetMeters = -0.35f, BendFactor = 0.25f },

            // 16..17: Rocks and Vegetation Pack Maples (Maple 1 has minY=+0.51 m so sink deeper)
            new PrototypeSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Maple Tree 1.prefab", MinScale = 1.85f, MaxScale = 2.55f, YOffsetMeters = -1.15f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Maple Tree 2.prefab", MinScale = 1.65f, MaxScale = 2.30f, YOffsetMeters = -0.30f, BendFactor = 0.20f },

            // 18: ALP Big Oak Tree Free (native 37.9 m, 5 LODs down to 4t -> scale 0.50–0.78x = 19–29.5 m majestic interlocking crowns!)
            new PrototypeSpec { Path = "Assets/ALP_Assets/Big Oak Tree FREE/Prefabs/OakBigTree01_pr.prefab", MinScale = 0.50f, MaxScale = 0.78f, YOffsetMeters = -0.45f, BendFactor = 0.12f, ExtraSpacing = 5.0f },

            // 19: ALP Big Poplar Tree Free (native 23.2 m, 5 LODs down to 4t -> scale 0.72–1.12x = 16.5–26 m)
            new PrototypeSpec { Path = "Assets/ALP_Assets/Big Oak Tree FREE/Prefabs/PoplarTree001_pr.prefab", MinScale = 0.72f, MaxScale = 1.12f, YOffsetMeters = -0.35f, BendFactor = 0.18f, ExtraSpacing = 1.5f },

            // 20..24: Trees Collection Asset PBR (lightweight URP-upgraded broadleafs: 5.4k–9.9k tris)
            new PrototypeSpec { Path = "Assets/Trees Collection Asset PBR/Prefabs/Tree_3.prefab",  MinScale = 1.20f, MaxScale = 1.65f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Trees Collection Asset PBR/Prefabs/Tree_5.prefab",  MinScale = 1.10f, MaxScale = 1.50f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Trees Collection Asset PBR/Prefabs/Tree_7.prefab",  MinScale = 0.98f, MaxScale = 1.38f, YOffsetMeters = -0.28f, BendFactor = 0.16f },
            new PrototypeSpec { Path = "Assets/Trees Collection Asset PBR/Prefabs/Tree_9.prefab",  MinScale = 0.85f, MaxScale = 1.20f, YOffsetMeters = -0.30f, BendFactor = 0.16f },
            new PrototypeSpec { Path = "Assets/Trees Collection Asset PBR/Prefabs/Tree_12.prefab", MinScale = 0.72f, MaxScale = 1.05f, YOffsetMeters = -0.32f, BendFactor = 0.16f },

            // 25..27: Hipernt Realistic Pine Tree Pack (URP-upgraded lightweight pines: 3.6k–4.8k tris)
            new PrototypeSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Pine3.prefab", MinScale = 1.85f, MaxScale = 2.70f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Pine5.prefab", MinScale = 1.65f, MaxScale = 2.40f, YOffsetMeters = -0.28f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Pine6.prefab", MinScale = 1.25f, MaxScale = 1.85f, YOffsetMeters = -0.30f, BendFactor = 0.16f },
        };

        public struct Result
        {
            public int RiverbankPalms;
            public int RiverbankWillows;
            public int InlandJunglePalms;
            public int JungleBroadleafAndEdge;
            public int FoothillsCount;
            public int MeadowCount;
            public int TotalCount;
            public int PrototypeCount;

            public override string ToString() =>
                $"total={TotalCount} | Palms(Riverbank={RiverbankPalms}, InlandJungle={InlandJunglePalms}, Elsewhere=0) | " +
                $"JungleTotal={JungleBroadleafAndEdge + InlandJunglePalms}, Foothills={FoothillsCount}, Meadow={MeadowCount}, RiverWillows={RiverbankWillows}, protos={PrototypeCount}";
        }

        // --- Shared Spatial Exclusion & Trail Geometry (reused by TerrainRockGenerator & JungleLayerGenerator) ---

        static readonly Vector2[] TrailNorth =
        {
            new Vector2(-78f,   0f),
            new Vector2(-132f, -14f),
            new Vector2(-190f, -34f),
            new Vector2(-248f, -18f),
            new Vector2(-305f, -52f),
            new Vector2(-355f, -112f),
            new Vector2(-372f, -182f),
        };

        static readonly Vector2[] TrailSouth =
        {
            new Vector2(-20f, -250f),
            new Vector2(-86f, -264f),
            new Vector2(-155f, -242f),
            new Vector2(-225f, -268f),
            new Vector2(-296f, -254f),
            new Vector2(-350f, -220f),
            new Vector2(-372f, -182f),
        };

        public static bool IsHubClearing(float wx, float wz, float padMeters = 0f)
        {
            float rx = 68f + padMeters;
            float rz = 72f + padMeters;
            float dx = (wx - 155f) / rx;
            float dz = (wz - 15f) / rz;
            return dx * dx + dz * dz < 1.0f;
        }

        public static bool IsBridgeCorridor(float wx, float wz)
        {
            if (Mathf.Abs(wz - 0f) < 16f && wx > -105f && wx < 18f) return true;
            if (Mathf.Abs(wz - (-250f)) < 16f && wx > -40f && wx < 90f) return true;
            return false;
        }

        public static float DistanceToJungleTrail(float wx, float wz)
        {
            Vector2 p = new Vector2(wx, wz);
            float best = DistanceToPolyline(p, TrailNorth);
            float d2 = DistanceToPolyline(p, TrailSouth);
            return d2 < best ? d2 : best;
        }

        public static bool IsOnJungleTrail(float wx, float wz, float halfWidth = 6.2f)
        {
            return DistanceToJungleTrail(wx, wz) < halfWidth;
        }

        static float DistanceToPolyline(Vector2 p, Vector2[] pts)
        {
            float bestSq = float.MaxValue;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[i + 1];
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 1e-5f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                Vector2 proj = a + ab * t;
                float sq = (p - proj).sqrMagnitude;
                if (sq < bestSq) bestSq = sq;
            }
            return Mathf.Sqrt(bestSq);
        }

        /// <summary>Builds a list of exact shoreline edge points (terrainY crosses WaterLevelY) for accurate horizontal river distance.</summary>
        public static List<Vector2> BuildShorelinePoints(TerrainData td, Vector3 origin, Vector3 size)
        {
            const int res = 256;
            bool[,] wet = new bool[res, res];
            for (int zi = 0; zi < res; zi++)
            {
                float v = (zi + 0.5f) / res;
                for (int xi = 0; xi < res; xi++)
                {
                    float u = (xi + 0.5f) / res;
                    float wy = td.GetInterpolatedHeight(u, v) + origin.y;
                    wet[zi, xi] = wy <= WaterLevelY;
                }
            }

            var shore = new List<Vector2>(1024);
            for (int zi = 1; zi < res - 1; zi++)
            {
                for (int xi = 1; xi < res - 1; xi++)
                {
                    if (!wet[zi, xi]) continue;
                    if (!wet[zi - 1, xi] || !wet[zi + 1, xi] || !wet[zi, xi - 1] || !wet[zi, xi + 1])
                    {
                        float wx = origin.x + ((xi + 0.5f) / res) * size.x;
                        float wz = origin.z + ((zi + 0.5f) / res) * size.z;
                        shore.Add(new Vector2(wx, wz));
                    }
                }
            }
            return shore;
        }

        public static float DistanceToShoreline(List<Vector2> shore, float wx, float wz)
        {
            float bestSq = float.MaxValue;
            for (int i = 0; i < shore.Count; i++)
            {
                float dx = shore[i].x - wx;
                float dz = shore[i].y - wz;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) bestSq = sq;
            }
            return Mathf.Sqrt(bestSq);
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate Biome Trees",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Generate(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[TerrainTreeGenerator] '{terrain.name}' populated (seed {DefaultSeed}): {result}", terrain);
        }

        [MenuItem(MenuPath, true)]
        static bool GenerateFromMenuValidate() => FindTarget() != null;

        public static Terrain FindTarget()
        {
            foreach (var t in Terrain.activeTerrains)
                if (t != null && t.name == DefaultTerrainName) return t;
            var go = GameObject.Find(DefaultTerrainName);
            if (go != null && go.TryGetComponent(out Terrain found)) return found;
            return Terrain.activeTerrain;
        }

        public static Result Generate(Terrain terrain, int seed = DefaultSeed, bool saveScene = true)
        {
            var td = terrain.terrainData;
            Vector3 size = td.size;
            Vector3 origin = terrain.transform.position;

            var specs = GetSpecs();
            var prototypes = new TreePrototype[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(specs[i].Path);
                if (prefab == null)
                    throw new System.Exception($"Missing tree prefab at '{specs[i].Path}'.");

                // Fix OakBigTree01_pr NULL LOD0 renderer slot (enables GPU instancing!) and keep 3D crowns visible across valley
                if (specs[i].Path.Contains("OakBigTree01_pr") || specs[i].Path.Contains("PoplarTree001_pr"))
                {
                    var lg = prefab.GetComponentInChildren<LODGroup>(true);
                    if (lg != null)
                    {
                        var lods = lg.GetLODs();
                        bool changed = false;
                        for (int li = 0; li < lods.Length; li++)
                        {
                            var valid = new List<Renderer>();
                            foreach (var r in lods[li].renderers)
                                if (r != null) valid.Add(r);
                            if (valid.Count != lods[li].renderers.Length)
                            {
                                lods[li].renderers = valid.ToArray();
                                changed = true;
                            }
                        }
                        if (lods.Length >= 5)
                        {
                            if (lods[3].screenRelativeTransitionHeight > 0.04f) { lods[3].screenRelativeTransitionHeight = 0.032f; changed = true; }
                            if (lods[4].screenRelativeTransitionHeight > 0.010f) { lods[4].screenRelativeTransitionHeight = 0.005f; changed = true; }
                        }
                        if (changed)
                        {
                            lg.SetLODs(lods);
                            EditorUtility.SetDirty(prefab);
                            PrefabUtility.SavePrefabAsset(prefab);
                        }
                    }
                }

                prototypes[i] = new TreePrototype
                {
                    prefab = prefab,
                    bendFactor = specs[i].BendFactor,
                };
            }

            Undo.RegisterCompleteObjectUndo(td, "Generate Biome Trees");
            Undo.RegisterCompleteObjectUndo(terrain, "Configure Terrain Tree Settings");

            td.treeInstances = System.Array.Empty<TreeInstance>();
            td.treePrototypes = prototypes;

            var rng = new System.Random(seed);
            var nOff1 = new Vector2((float)(rng.NextDouble() * 2000.0 + 100.0), (float)(rng.NextDouble() * 2000.0 + 100.0));
            var nOff2 = new Vector2((float)(rng.NextDouble() * 2000.0 + 100.0), (float)(rng.NextDouble() * 2000.0 + 100.0));

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            int alphaLayers = td.alphamapLayers;
            float[,,] alphamaps = alphaLayers > 1 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;

            var shore = BuildShorelinePoints(td, origin, size);
            var instances = new List<TreeInstance>(2800);
            var spatial = new SpatialGrid(cellSize: 10f);

            int[] palmPool      = { 0, 1, 2 };
            int[] coniferBotd   = { 3, 4, 5 };
            int[] sprucePool    = { 12, 13 };
            int[] pinePool      = { 25, 26, 27 };
            int[] willowPool    = { 14, 15 };
            int[] realBroadleaf = { 6, 7, 8, 9, 10, 11 };
            int[] maplePool     = { 16, 17 };
            int[] treesCollPool = { 20, 21, 22, 23, 24 };
            const int bigOakIdx = 18;
            const int poplarIdx = 19;

            int riverbankPalms = 0;
            int riverbankWillows = 0;
            int inlandJunglePalms = 0;
            int jungleOther = 0;
            int foothillsCount = 0;
            int meadowCount = 0;

            // =========================================================================
            // PASS 1: Riverbank Palm Belt (HIGH — 3..30 m from water, BOTH banks)
            // =========================================================================
            const int targetRiverPalms = 260;
            int attempts = 0;
            while (riverbankPalms < targetRiverPalms && attempts < 45000)
            {
                attempts++;
                // Sample near a random shoreline point so we cover the full S-curve evenly
                Vector2 sp = shore[rng.Next(shore.Count)];
                float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Lerp(3.5f, 30.0f, (float)rng.NextDouble());
                float wx = sp.x + Mathf.Cos(ang) * r;
                float wz = sp.y + Mathf.Sin(ang) * r;

                if (!TrySampleBase(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;

                if (wy < 17.5f || wy > 26.0f) continue;
                if (sandW > 0.45f) continue;
                if (slope > 30f) continue;

                float distW = DistanceToShoreline(shore, wx, wz);
                if (distW < 3.0f || distW > 30.0f) continue;

                // Slight Perlin clumping along banks so palms form scenic groves
                float bankCluster = Mathf.PerlinNoise(wx * 0.022f + nOff1.x, wz * 0.022f + nOff1.y);
                if ((float)rng.NextDouble() > Mathf.Clamp01(0.35f + bankCluster * 0.85f)) continue;

                // 82% Coconut Palms, 18% Weeping Willows right along water edge
                bool placeWillow = distW < 18f && rng.NextDouble() < 0.18;
                int proto = placeWillow ? Pick(rng, willowPool) : Pick(rng, palmPool);
                float spacing = placeWillow ? 7.0f : 4.8f;

                if (!spatial.TryInsert(wx, wz, spacing)) continue;
                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                if (placeWillow) riverbankWillows++;
                else riverbankPalms++;
            }

            // =========================================================================
            // PASS 2: West & South-West Dense 3-Layer Jungle Canopy (Layer A)
            // Broadleaf interlocking crowns (Big Oak, Trees Collection, Ash/Chestnut/Birch/Willow, Maple, Poplar)
            // Rare inland Coconut Palms (5–8% ONLY where wy < 36 m & distW > 35 m)
            // =========================================================================
            const int targetJungle = 1620;
            attempts = 0;
            while ((jungleOther + inlandJunglePalms) < targetJungle && attempts < 160000)
            {
                attempts++;
                float wx = Lerp(-485f, -30f, (float)rng.NextDouble());
                float wz = Lerp(-485f, 165f, (float)rng.NextDouble());
                if (wx > -55f && wz < -120f) continue; // keep SE side for Meadow

                if (!TrySampleBase(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.2f || wy >= 60f || sandW > 0.35f || slope > 31f) continue;

                float distW = DistanceToShoreline(shore, wx, wz);
                if (distW < 16f) continue; // riverbank belt handled in Pass 1

                // Strong density boost framing the meandering drivable trails so trails tunnel under interlocking canopy
                float trailDist = DistanceToJungleTrail(wx, wz);
                float cluster = Mathf.PerlinNoise(wx * 0.013f + nOff1.x, wz * 0.013f + nOff1.y);
                float trailEdgeBoost = (trailDist >= 6.2f && trailDist <= 22f) ? 0.45f : 0f;
                float interiorBoost = (wx > -420f && wx < -80f && wz > -340f && wz < 125f) ? 0.25f : 0f;
                if ((float)rng.NextDouble() > Mathf.Clamp01((cluster - 0.05f) * 1.50f + trailEdgeBoost + interiorBoost))
                    continue;

                int proto;
                bool isInlandPalm = false;

                // Blend Pine/Conifer/Spruce up onto colder NW/North edges
                bool coldEdge = (wy > 42f) || (wz > 95f && wy > 32f);
                if (coldEdge && rng.NextDouble() < 0.60)
                {
                    double cr = rng.NextDouble();
                    if (cr < 0.42) proto = Pick(rng, pinePool);
                    else if (cr < 0.72) proto = Pick(rng, coniferBotd);
                    else proto = Pick(rng, sprucePool);
                }
                else
                {
                    // Check rare 5.5–7% inland Coconut Palm budget ONLY below 36 m and > 35 m from water
                    float curPalmRatio = (jungleOther + inlandJunglePalms) > 20
                        ? (float)inlandJunglePalms / (jungleOther + inlandJunglePalms) : 0f;
                    if (wy < 36f && distW > 35f && curPalmRatio < 0.062f && rng.NextDouble() < 0.072)
                    {
                        proto = Pick(rng, palmPool);
                        isInlandPalm = true;
                    }
                    else
                    {
                        double roll = rng.NextDouble();
                        if (roll < 0.20)      proto = bigOakIdx;                // Wide interlocking Big Oak crowns
                        else if (roll < 0.45) proto = Pick(rng, treesCollPool); // Trees Collection PBR broadleafs
                        else if (roll < 0.74) proto = Pick(rng, realBroadleaf); // Ash, Birch, Chestnut
                        else if (roll < 0.86) proto = Pick(rng, willowPool);    // Weeping Willow
                        else if (roll < 0.94) proto = Pick(rng, maplePool);     // Maple
                        else                  proto = poplarIdx;                // Occasional Big Poplar accent
                    }
                }

                float spacing = 4.5f + specs[proto].ExtraSpacing;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                if (isInlandPalm) inlandJunglePalms++;
                else jungleOther++;
            }

            // =========================================================================
            // PASS 3: North & North-West Mountain Foothills (~840 trees, 0% Palms)
            // Dense mixed pockets of Realistic Pine Pack + Forst Conifers + Spruce
            // =========================================================================
            const int targetFoothills = 840;
            attempts = 0;
            while (foothillsCount < targetFoothills && attempts < 95000)
            {
                attempts++;
                float wx = Lerp(-485f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-120f, 485f, (float)rng.NextDouble());

                if (!TrySampleBase(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 22f || wy > 90f || sandW > 0.30f || slope > 34f) continue;

                bool inFoothills = (wz > 115f && wy <= 90f) || (wy >= 35f && wy <= 90f && wz > -70f);
                if (!inFoothills) continue;

                float altitudeKeep = wy <= 74f ? 1f : Mathf.Clamp01(1f - (wy - 74f) / 16f);
                float cluster = Mathf.PerlinNoise(wx * 0.013f + nOff2.x, wz * 0.013f + nOff2.y);
                if ((float)rng.NextDouble() > altitudeKeep * Mathf.Clamp01((cluster - 0.08f) * 1.55f))
                    continue;

                if (!spatial.TryInsert(wx, wz, 5.6f)) continue;

                double roll = rng.NextDouble();
                int proto;
                if (roll < 0.42)      proto = Pick(rng, pinePool);
                else if (roll < 0.76) proto = wy > 74f ? 3 : Pick(rng, coniferBotd);
                else                  proto = Pick(rng, sprucePool);

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                foothillsCount++;
            }

            // =========================================================================
            // PASS 4: East & South-East Meadow & Groves (~820 trees, 0% Palms!)
            // Big Oak + Big Poplar + Trees Collection PBR + Birch/Ash/Chestnut/Maple
            // Tightly framing Hub/Flower Garden oval (interior stays open)
            // =========================================================================
            const int targetMeadow = 820;
            attempts = 0;
            while (meadowCount < targetMeadow && attempts < 100000)
            {
                attempts++;
                float wx = Lerp(-35f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-485f, 195f, (float)rng.NextDouble());

                if (!TrySampleBase(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.5f || wy > 44f || sandW > 0.35f || slope > 30f) continue;

                float distW = DistanceToShoreline(shore, wx, wz);
                if (distW < 22f) continue; // riverbanks already palm-lined in Pass 1

                // Frame the compact Hub/Flower Garden oval (centered at 155, 15, radii 68 x 72)
                float dxH = (wx - 155f) / 68f;
                float dzH = (wz - 15f) / 72f;
                float hubDistSq = dxH * dxH + dzH * dzH;
                bool onHubRim = hubDistSq >= 1.0f && hubDistSq <= 2.35f;

                float groveNoise = Mathf.PerlinNoise(wx * 0.011f + nOff1.y, wz * 0.011f + nOff2.x);
                float prob = Mathf.Clamp01((groveNoise - 0.18f) * 1.85f);
                if (onHubRim) prob = Mathf.Max(prob, 0.72f);

                if ((float)rng.NextDouble() > prob) continue;

                double roll = rng.NextDouble();
                int proto;
                if (roll < 0.22)      proto = bigOakIdx;
                else if (roll < 0.38) proto = poplarIdx;
                else if (roll < 0.60) proto = Pick(rng, treesCollPool);
                else if (roll < 0.86) proto = Pick(rng, realBroadleaf);
                else                  proto = Pick(rng, maplePool);

                float spacing = 5.6f + specs[proto].ExtraSpacing;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                meadowCount++;
            }

            td.SetTreeInstances(instances.ToArray(), false);

            // Clean PC distance visibility (billboardDistance == treeDistance avoids missing billboards on non-SpeedTree prefabs)
            // Mobile runtime recommendation: treeDistance=220, treeMaximumFullLODCount=850
            terrain.treeDistance = 460f;
            terrain.treeBillboardDistance = 460f;
            terrain.treeCrossFadeLength = 15f;
            terrain.treeMaximumFullLODCount = Mathf.Max(3800, instances.Count + 150);

            terrain.Flush();
            EditorUtility.SetDirty(td);
            EditorUtility.SetDirty(terrain);
            AssetDatabase.SaveAssets();

            if (saveScene)
            {
                var scene = terrain.gameObject.scene;
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            return new Result
            {
                RiverbankPalms = riverbankPalms,
                RiverbankWillows = riverbankWillows,
                InlandJunglePalms = inlandJunglePalms,
                JungleBroadleafAndEdge = jungleOther,
                FoothillsCount = foothillsCount,
                MeadowCount = meadowCount,
                TotalCount = instances.Count,
                PrototypeCount = prototypes.Length,
            };
        }

        static bool TrySampleBase(
            Terrain terrain, TerrainData td, Vector3 origin, Vector3 size,
            float[,,] alphamaps, int alphaW, int alphaH,
            float wx, float wz,
            out float u, out float v, out float wy, out float slope, out float sandW)
        {
            u = (wx - origin.x) / size.x;
            v = (wz - origin.z) / size.z;
            wy = 0f;
            slope = 90f;
            sandW = 0f;
            if (u < 0.012f || u > 0.988f || v < 0.012f || v > 0.988f) return false;

            if (IsHubClearing(wx, wz)) return false;
            if (IsBridgeCorridor(wx, wz)) return false;
            if (IsOnJungleTrail(wx, wz)) return false;

            wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;
            slope = td.GetSteepness(u, v);

            if (alphamaps != null)
            {
                int ax = Mathf.Clamp(Mathf.FloorToInt(u * alphaW), 0, alphaW - 1);
                int az = Mathf.Clamp(Mathf.FloorToInt(v * alphaH), 0, alphaH - 1);
                sandW = alphamaps[az, ax, 1];
            }
            return true;
        }

        static TreeInstance BuildInstance(
            PrototypeSpec[] specs, int protoIndex, float u, float v, float worldY, float originY, float sizeY, System.Random rng)
        {
            var spec = specs[protoIndex];
            float scale = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble());
            float widthScale = scale * Lerp(0.93f, 1.08f, (float)rng.NextDouble());
            float normY = Mathf.Clamp01((worldY - originY + spec.YOffsetMeters) / sizeY);

            byte baseTone = (byte)rng.Next(220, 256);
            byte gTone = (byte)Mathf.Clamp(baseTone + rng.Next(-6, 8), 212, 255);
            byte bTone = (byte)Mathf.Clamp(baseTone + rng.Next(-10, 5), 205, 255);
            var tint = new Color32(baseTone, gTone, bTone, 255);

            return new TreeInstance
            {
                prototypeIndex = protoIndex,
                position = new Vector3(u, normY, v),
                widthScale = widthScale,
                heightScale = scale,
                rotation = (float)(rng.NextDouble() * Mathf.PI * 2.0),
                color = tint,
                lightmapColor = Color.white,
            };
        }

        static int Pick(System.Random rng, int[] pool) => pool[rng.Next(pool.Length)];
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        sealed class SpatialGrid
        {
            readonly float invCell;
            readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>(4096);

            public SpatialGrid(float cellSize) { invCell = 1f / cellSize; }
            static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

            public bool TryInsert(float x, float z, float minDist)
            {
                int cx = Mathf.FloorToInt(x * invCell);
                int cz = Mathf.FloorToInt(z * invCell);
                float minSq = minDist * minDist;

                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!cells.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        float ox = list[i].x - x;
                        float oz = list[i].y - z;
                        if (ox * ox + oz * oz < minSq) return false;
                    }
                }

                long k = Key(cx, cz);
                if (!cells.TryGetValue(k, out var bucket))
                {
                    bucket = new List<Vector2>(4);
                    cells[k] = bucket;
                }
                bucket.Add(new Vector2(x, z));
                return true;
            }
        }
    }
}

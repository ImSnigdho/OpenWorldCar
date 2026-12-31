using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic biome tree generator for the OpenWorldCar main terrain.
    /// Uses exclusively verified URP prefabs across Coconut Palm Tree Pack (LOD),
    /// Forst Conifers [BOTD] URP, Realistic Tree URP, and Rocks and Vegetation Pack Maples.
    /// </summary>
    public static class TerrainTreeGenerator
    {
        public const int DefaultSeed = 1337;
        public const string DefaultTerrainName = "MainTerrain";
        const string MenuPath = "Tools/OpenWorldCar/Generate Biome Trees";

        public struct PrototypeSpec
        {
            public string Path;
            public float MinScale;
            public float MaxScale;
            public float YOffsetMeters; // negative sinks slightly so trunks never float on slopes
            public float BendFactor;
        }

        // 18 verified URP-only tree prototypes (GPU instancing enabled)
        public static PrototypeSpec[] GetSpecs() => new[]
        {
            // 0..2: Coconut Palms (LOD) — native 12.6–19.6 m, varied canopy heights (0.65–1.30x)
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree01_LOD.prefab", MinScale = 0.65f, MaxScale = 1.05f, YOffsetMeters = -0.25f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree04_LOD.prefab", MinScale = 0.80f, MaxScale = 1.30f, YOffsetMeters = -0.25f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree07_LOD.prefab", MinScale = 0.80f, MaxScale = 1.30f, YOffsetMeters = -0.25f, BendFactor = 0.25f },

            // 3..5: Forst Conifers [BOTD] URP — native 8.2–27.7 m
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Small BOTD URP.prefab",  MinScale = 0.90f, MaxScale = 1.25f, YOffsetMeters = -0.20f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Medium BOTD URP.prefab", MinScale = 0.75f, MaxScale = 1.05f, YOffsetMeters = -0.25f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Forst/Conifers [BOTD]/Render Pipeline Support/URP/Prefabs/PF Conifer Tall BOTD URP.prefab",   MinScale = 0.70f, MaxScale = 0.95f, YOffsetMeters = -0.30f, BendFactor = 0.15f },

            // 6..7: Realistic Tree URP Ash — native 6.8–7.8 m -> scaled to ~10–14 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 1.prefab", MinScale = 1.35f, MaxScale = 1.80f, YOffsetMeters = -0.20f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 4.prefab", MinScale = 1.45f, MaxScale = 1.95f, YOffsetMeters = -0.20f, BendFactor = 0.20f },

            // 8..9: Realistic Tree URP Birch — native 3.8–5.2 m -> scaled to ~8–11.5 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 1.prefab", MinScale = 1.65f, MaxScale = 2.25f, YOffsetMeters = -0.20f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 5.prefab", MinScale = 2.00f, MaxScale = 2.65f, YOffsetMeters = -0.20f, BendFactor = 0.25f },

            // 10..11: Realistic Tree URP Chestnut — native 5.6–6.1 m -> scaled to ~9.5–12.5 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 1.prefab", MinScale = 1.65f, MaxScale = 2.15f, YOffsetMeters = -0.20f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 4.prefab", MinScale = 1.55f, MaxScale = 2.05f, YOffsetMeters = -0.20f, BendFactor = 0.18f },

            // 12..13: Realistic Tree URP Spruce — native 4.3–5.7 m -> scaled to ~8.5–13 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 1.prefab", MinScale = 1.90f, MaxScale = 2.60f, YOffsetMeters = -0.20f, BendFactor = 0.18f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 5.prefab", MinScale = 1.65f, MaxScale = 2.30f, YOffsetMeters = -0.20f, BendFactor = 0.18f },

            // 14..15: Realistic Tree URP Weeping Willow — native 7.6–10.5 m -> scaled to ~9–13 m
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 1.prefab", MinScale = 1.15f, MaxScale = 1.55f, YOffsetMeters = -0.25f, BendFactor = 0.25f },
            new PrototypeSpec { Path = "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 4.prefab", MinScale = 0.90f, MaxScale = 1.25f, YOffsetMeters = -0.25f, BendFactor = 0.25f },

            // 16..17: Rocks and Vegetation Pack Maples — native 5.2–6.8 m (Maple 1 has minY=+0.51m, so sink deeper)
            new PrototypeSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Maple Tree 1.prefab", MinScale = 1.55f, MaxScale = 2.05f, YOffsetMeters = -0.95f, BendFactor = 0.20f },
            new PrototypeSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Maple Tree 2.prefab", MinScale = 1.30f, MaxScale = 1.75f, YOffsetMeters = -0.20f, BendFactor = 0.20f },
        };

        public struct Result
        {
            public int JungleCount;
            public int FoothillsCount;
            public int MeadowCount;
            public int TotalCount;
            public int PrototypeCount;

            public override string ToString() =>
                $"total={TotalCount} (Jungle={JungleCount}, Foothills={FoothillsCount}, Meadow/Groves={MeadowCount}), prototypes={PrototypeCount}";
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

            // Load prototypes and verify URP safety
            var specs = GetSpecs();
            var prototypes = new TreePrototype[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(specs[i].Path);
                if (prefab == null)
                    throw new System.Exception($"Missing tree prefab at '{specs[i].Path}'.");
                prototypes[i] = new TreePrototype
                {
                    prefab = prefab,
                    bendFactor = specs[i].BendFactor,
                };
            }

            Undo.RegisterCompleteObjectUndo(td, "Generate Biome Trees");
            Undo.RegisterCompleteObjectUndo(terrain, "Configure Terrain Tree Settings");

            // Clear existing instances first so re-runs are deterministic
            td.treeInstances = System.Array.Empty<TreeInstance>();
            td.treePrototypes = prototypes;

            var rng = new System.Random(seed);
            var noiseOff = new Vector2((float)(rng.NextDouble() * 2000.0 + 100.0), (float)(rng.NextDouble() * 2000.0 + 100.0));
            var noiseOff2 = new Vector2((float)(rng.NextDouble() * 2000.0 + 100.0), (float)(rng.NextDouble() * 2000.0 + 100.0));

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            int alphaLayers = td.alphamapLayers;
            float[,,] alphamaps = alphaLayers > 1 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;

            var instances = new List<TreeInstance>(2100);
            var spatial = new SpatialGrid(cellSize: 10f);

            const int targetJungle = 1100;
            const int targetFoothills = 440;
            const int targetMeadow = 440;

            int jungleCount = 0;
            int foothillsCount = 0;
            int meadowCount = 0;

            // --- 1. West & South-West Jungle Basin (~1,100 trees — dense multi-layered canopy) ---
            int[] junglePalms = { 0, 1, 2 };
            int[] jungleWillows = { 14, 15 };
            int[] jungleBroadleaf = { 6, 7, 10, 11 };
            int[] jungleConifers = { 3, 4, 12, 13 };

            int attempts = 0;
            while (jungleCount < targetJungle && attempts < 90000)
            {
                attempts++;
                float wx = Lerp(-485f, -35f, (float)rng.NextDouble());
                float wz = Lerp(-485f, 165f, (float)rng.NextDouble());
                if (wx > -55f && wz < -120f) continue; // keep SE side for Meadow biome

                if (!TrySampleValid(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz, out float u, out float v, out float wy, out float slope))
                    continue;
                if (wy >= 58f) continue;

                // Perlin clustering focused through the jungle interior and around palm hills
                float cluster = Mathf.PerlinNoise(wx * 0.012f + noiseOff.x, wz * 0.012f + noiseOff.y);
                float hillBoost = (wx > -340f && wx < -90f && wz > -260f && wz < 110f) ? 0.22f : 0f;
                float nearRiver = (wy < 24f && wx > -160f) ? 0.20f : 0f;
                if ((float)rng.NextDouble() > Mathf.Clamp01((cluster - 0.12f) * 1.45f + hillBoost + nearRiver))
                    continue;

                float minSpacing = 5.4f;
                if (!spatial.TryInsert(wx, wz, minSpacing)) continue;

                // Multi-layered canopy mix: Palms (~42%), Weeping Willows (~18%), Ash/Chestnut (~24%), Spruce/Conifers (~16%)
                double roll = rng.NextDouble();
                int proto;
                if (wy < 23.5f && roll < 0.35) proto = Pick(rng, jungleWillows);
                else if (roll < 0.42) proto = Pick(rng, junglePalms);
                else if (roll < 0.60) proto = Pick(rng, jungleWillows);
                else if (roll < 0.84) proto = Pick(rng, jungleBroadleaf);
                else proto = Pick(rng, jungleConifers);

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                jungleCount++;
            }

            // --- 2. North & North-West Mountain Foothills (~440 trees) ---
            int[] conifersBotd = { 3, 4, 5 };
            int[] sprucesUrp = { 12, 13 };

            attempts = 0;
            while (foothillsCount < targetFoothills && attempts < 45000)
            {
                attempts++;
                float wx = Lerp(-485f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-100f, 485f, (float)rng.NextDouble());

                if (!TrySampleValid(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz, out float u, out float v, out float wy, out float slope))
                    continue;

                bool inFoothills = (wz > 120f && wy <= 90f) || (wy >= 35f && wy <= 90f && wz > -60f);
                if (!inFoothills) continue;

                // Thin out naturally above ~80 m so snowy peaks stay open
                float altitudeKeep = wy <= 72f ? 1f : Mathf.Clamp01(1f - (wy - 72f) / 18f);
                float cluster = Mathf.PerlinNoise(wx * 0.012f + noiseOff2.x, wz * 0.012f + noiseOff2.y);
                if ((float)rng.NextDouble() > altitudeKeep * Mathf.Clamp01((cluster - 0.15f) * 1.35f))
                    continue;

                if (!spatial.TryInsert(wx, wz, 8.2f)) continue;

                // 60% Conifers [BOTD] URP, 40% Spruce URP (smaller conifers higher up)
                int proto;
                if (rng.NextDouble() < 0.60)
                    proto = wy > 74f ? 3 : Pick(rng, conifersBotd);
                else
                    proto = Pick(rng, sprucesUrp);

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                foothillsCount++;
            }

            // --- 3. East & South-East Meadow & Groves (~440 trees) ---
            int[] meadowBirch = { 8, 9 };
            int[] meadowAshChestnut = { 6, 7, 10, 11 };
            int[] meadowMaples = { 16, 17 };
            int[] riverAccents = { 14, 15, 1, 2 }; // Weeping Willows & lighter Palms hugging eastern riverbank

            attempts = 0;
            while (meadowCount < targetMeadow && attempts < 50000)
            {
                attempts++;
                float wx = Lerp(-40f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-485f, 190f, (float)rng.NextDouble());

                if (!TrySampleValid(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz, out float u, out float v, out float wy, out float slope))
                    continue;
                if (wy > 42f) continue;

                // Frame the compact Hub/Flower Garden oval nicely (centered at 155, 15, radii 70 x 75)
                float dxH = (wx - 155f) / 70f;
                float dzH = (wz - 15f) / 75f;
                float hubDistSq = dxH * dxH + dzH * dzH;
                bool onHubRim = hubDistSq >= 1.0f && hubDistSq <= 1.85f;

                // Perlin-clustered groves breaking up the wide flat eastern field
                float groveNoise = Mathf.PerlinNoise(wx * 0.010f + noiseOff.y, wz * 0.010f + noiseOff2.x);
                float prob = Mathf.Clamp01((groveNoise - 0.30f) * 1.75f);
                if (onHubRim) prob = Mathf.Max(prob, 0.55f);

                // Eastern riverbank accents (low ground near the river's east side)
                bool nearEastBank = wy < 21.5f && wx < 220f && wz < 120f;
                if (nearEastBank) prob = Mathf.Max(prob, 0.45f);

                if ((float)rng.NextDouble() > prob) continue;

                if (!spatial.TryInsert(wx, wz, 8.0f)) continue;

                int proto;
                if (nearEastBank && rng.NextDouble() < 0.55)
                {
                    proto = Pick(rng, riverAccents);
                }
                else
                {
                    double roll = rng.NextDouble();
                    if (roll < 0.32) proto = Pick(rng, meadowBirch);
                    else if (roll < 0.72) proto = Pick(rng, meadowAshChestnut);
                    else proto = Pick(rng, meadowMaples);
                }

                instances.Add(BuildInstance(specs, proto, u, v, wy, origin.y, size.y, rng));
                meadowCount++;
            }

            td.SetTreeInstances(instances.ToArray(), false);

            // Mobile-friendly Terrain tree rendering settings (billboardDistance == treeDistance prevents non-SpeedTree prefabs from switching to blank billboards)
            // Note for Mobile runtime: lower treeMaximumFullLODCount / treeDistance at runtime on low-end phones.
            terrain.treeDistance = 400f;
            terrain.treeBillboardDistance = 400f;
            terrain.treeCrossFadeLength = 15f;
            terrain.treeMaximumFullLODCount = 2050;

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
                JungleCount = jungleCount,
                FoothillsCount = foothillsCount,
                MeadowCount = meadowCount,
                TotalCount = instances.Count,
                PrototypeCount = prototypes.Length,
            };
        }

        static bool TrySampleValid(
            Terrain terrain, TerrainData td, Vector3 origin, Vector3 size,
            float[,,] alphamaps, int alphaW, int alphaH,
            float wx, float wz, out float u, out float v, out float wy, out float slope)
        {
            u = (wx - origin.x) / size.x;
            v = (wz - origin.z) / size.z;
            wy = 0f;
            slope = 90f;
            if (u < 0.012f || u > 0.988f || v < 0.012f || v > 0.988f) return false;

            // Global exclusion: compact Hub & Flower Garden clearing (oval at X=155, Z=15, radii 70 x 75)
            float dxH = (wx - 155f) / 70f;
            float dzH = (wz - 15f) / 75f;
            if (dxH * dxH + dzH * dzH < 1.0f) return false;

            // Global exclusion: future bridge crossings across the river near Z=0 (river ~X=-50) and Z=-250 (river ~X=25)
            if (Mathf.Abs(wz - 0f) < 18f && wx > -105f && wx < 10f) return false;
            if (Mathf.Abs(wz - (-250f)) < 18f && wx > -35f && wx < 85f) return false;

            wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;

            // Global exclusion: riverbed & open sandy channel (worldY < 19.5 m or Layer_Sand weight > 0.35)
            if (wy < 19.5f) return false;
            if (alphamaps != null)
            {
                int ax = Mathf.Clamp(Mathf.FloorToInt(u * alphaW), 0, alphaW - 1);
                int az = Mathf.Clamp(Mathf.FloorToInt(v * alphaH), 0, alphaH - 1);
                if (alphamaps[az, ax, 1] > 0.35f) return false;
            }

            // Global exclusion: sheer cliffs
            slope = td.GetSteepness(u, v);
            if (slope > 32f) return false;

            return true;
        }

        static TreeInstance BuildInstance(
            PrototypeSpec[] specs, int protoIndex, float u, float v, float worldY, float originY, float sizeY, System.Random rng)
        {
            var spec = specs[protoIndex];
            float scale = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble());
            float widthScale = scale * Lerp(0.94f, 1.06f, (float)rng.NextDouble());
            float normY = Mathf.Clamp01((worldY - originY + spec.YOffsetMeters) / sizeY);

            // Subtle natural tint variation
            byte baseTone = (byte)rng.Next(224, 256);
            byte gTone = (byte)Mathf.Clamp(baseTone + rng.Next(-6, 7), 215, 255);
            byte bTone = (byte)Mathf.Clamp(baseTone + rng.Next(-10, 5), 210, 255);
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
            readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>(2048);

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

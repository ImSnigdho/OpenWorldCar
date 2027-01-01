using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Block 7 Overhauled — Mother-Tree + Satellites natural clustered grove & prop generator across all 15 outer tiles.
    /// - Replaces sparse random single-tree scattering with dense interlocking multi-species forest groves (6–14 trees/grove)
    ///   plus skirt bushes/ferns/shrubs (castShadows=Off, zero colliders), stacked canyon/coastal boulder formations,
    ///   and CrackedTree mossy logs & driftwood (Rendering Layer 1, CapsuleCollider only).
    /// - Enforces strict Coconut Palm rule: organic coastal/delta clusters ONLY (0% palms in Alpine, Pine Lake, Meadows, Canyon).
    /// - Preserves ~30 m wide curved highway corridors across tile seams for Block 8 roads.
    /// - Leaves MainTerrain (Tile_1_1) 100% untouched.
    /// </summary>
    public static class OuterTileBiomeGenerator
    {
        public const int DefaultSeed = 7077;
        const string MenuPath = "Tools/OpenWorldCar/Block 7/Populate Outer Tiles";

        struct ShrubSpec
        {
            public string Path;
            public float MinScale;
            public float MaxScale;
            public float Embed;
        }

        static ShrubSpec[] GetShrubSpecs() => new[]
        {
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Bush_A.prefab",          MinScale = 1.5f, MaxScale = 2.6f, Embed = 0.08f },
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Bush_B.prefab",          MinScale = 1.5f, MaxScale = 2.5f, Embed = 0.08f },
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/BushDry_A.prefab",       MinScale = 1.4f, MaxScale = 2.4f, Embed = 0.08f },
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Fern_A.prefab",          MinScale = 1.8f, MaxScale = 3.1f, Embed = 0.06f },
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Fern_B.prefab",          MinScale = 1.8f, MaxScale = 3.0f, Embed = 0.06f },
            new ShrubSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Heather_A.prefab",       MinScale = 1.3f, MaxScale = 2.2f, Embed = 0.08f },
            new ShrubSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Bush.prefab",     MinScale = 0.9f, MaxScale = 1.6f, Embed = 0.10f },
            new ShrubSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Fern_Tall.prefab",MinScale = 1.1f, MaxScale = 1.9f, Embed = 0.06f },
            new ShrubSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Plant1.prefab",           MinScale = 1.4f, MaxScale = 2.3f, Embed = 0.06f },
            new ShrubSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Plant2.prefab",           MinScale = 1.4f, MaxScale = 2.2f, Embed = 0.06f },
        };

        [MenuItem(MenuPath)]
        public static void PopulateFromMenu()
        {
            string report = PopulateAllOuterTiles(DefaultSeed);
            Debug.Log(report);
        }

        public static string PopulateAllOuterTiles(int seed = DefaultSeed)
        {
            var coords = new List<(int, int)>(15);
            for (int tx = 0; tx < TileWorldGenerator.GridSize; tx++)
            for (int tz = 0; tz < TileWorldGenerator.GridSize; tz++)
                if (!(tx == 1 && tz == 1)) coords.Add((tx, tz));
            return PopulateTileSubset(coords.ToArray(), seed);
        }

        public static string PopulateTileSubset((int tx, int tz)[] coords, int seed = DefaultSeed)
        {
            var sb = new StringBuilder();
            TileWorldGenerator.UnloadOuterTiles();

            var mainTD = AssetDatabase.LoadAssetAtPath<TerrainData>(TileWorldGenerator.MainTerrainDataPath);
            if (mainTD == null) throw new System.Exception("MainTerrainData.asset not found.");

            var treeSpecs = TerrainTreeGenerator.GetSpecs();
            var treeProtos = new TreePrototype[treeSpecs.Length];
            for (int i = 0; i < treeSpecs.Length; i++)
            {
                var pref = AssetDatabase.LoadAssetAtPath<GameObject>(treeSpecs[i].Path);
                if (pref == null) throw new System.Exception($"Missing tree prefab: {treeSpecs[i].Path}");
                treeProtos[i] = new TreePrototype { prefab = pref, bendFactor = treeSpecs[i].BendFactor };
            }

            var rockSpecs = TerrainRockGenerator.GetSpecs();
            var rockPrefabs = new GameObject[rockSpecs.Length];
            for (int i = 0; i < rockSpecs.Length; i++)
                rockPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(rockSpecs[i].Path);

            var shrubSpecs = GetShrubSpecs();
            var shrubPrefabs = new GameObject[shrubSpecs.Length];
            for (int i = 0; i < shrubSpecs.Length; i++)
                shrubPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(shrubSpecs[i].Path);

            var crackedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CrackedTree/prefabs/URP/crackedOldTree.prefab");

            int decalLayer = RenderingLayerMask.NameToRenderingLayer("Receive Decals");
            uint rockRenderMask = decalLayer >= 0 ? ((1u << 0) | (1u << decalLayer)) : 1u;

            int grandTrees = 0, grandPalms = 0, grandRocks = 0, grandShrubs = 0, grandLogs = 0;

            foreach (var (tx, tz) in coords)
            {
                if (tx == 1 && tz == 1) continue;
                int tileSeed = seed + tx * 997 + tz * 313;
                var res = PopulateSingleTile(tx, tz, tileSeed, treeSpecs, treeProtos, rockSpecs, rockPrefabs, shrubSpecs, shrubPrefabs, crackedPrefab, rockRenderMask);
                grandTrees  += res.trees;
                grandPalms  += res.palms;
                grandRocks  += res.rocks;
                grandShrubs += res.shrubs;
                grandLogs   += res.logs;
                sb.AppendLine($"  Tile_{tx}_{tz} ({res.biome,-19}): trees={res.trees,4} (palms={res.palms,3}), rocks={res.rocks,3}, shrubs={res.shrubs,3}, logs={res.logs,2}");
            }

            AssetDatabase.SaveAssets();
            int mainTrees = mainTD.treeInstances.Length;
            sb.Insert(0, $"=== BLOCK 7 OUTER TILES POLISHED ({coords.Length} Tile(s)) ===\n" +
                         $"Batch Totals: trees={grandTrees} (palms={grandPalms}), rocks={grandRocks}, shrubs/dryScrub={grandShrubs}, logs={grandLogs} (MainTerrain={mainTrees} untouched)\n");
            return sb.ToString();
        }

        struct TileResult
        {
            public string biome;
            public int trees;
            public int palms;
            public int rocks;
            public int shrubs;
            public int logs;
        }

        static TileResult PopulateSingleTile(
            int tx, int tz, int seed,
            TerrainTreeGenerator.PrototypeSpec[] treeSpecs, TreePrototype[] treeProtos,
            TerrainRockGenerator.RockSpec[] rockSpecs, GameObject[] rockPrefabs,
            ShrubSpec[] shrubSpecs, GameObject[] shrubPrefabs,
            GameObject crackedPrefab, uint rockRenderMask)
        {
            string dataPath = TileWorldGenerator.GetTileDataPath(tx, tz);
            string scenePath = TileWorldGenerator.GetTileScenePath(tx, tz);
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
            float originX = TileWorldGenerator.GridOriginX + tx * TileWorldGenerator.TileSizeXZ;
            float originZ = TileWorldGenerator.GridOriginZ + tz * TileWorldGenerator.TileSizeXZ;

            td.treeInstances = System.Array.Empty<TreeInstance>();
            td.treePrototypes = treeProtos;

            int aw = td.alphamapWidth;
            int ah = td.alphamapHeight;
            float[,,] alphamaps = td.GetAlphamaps(0, 0, aw, ah);

            var rng = new System.Random(seed);
            float nOffX = (float)(rng.NextDouble() * 1500.0 + 100.0);
            float nOffZ = (float)(rng.NextDouble() * 1500.0 + 100.0);

            string biome = ClassifyTile(tx, tz);
            float localWaterY = (tx == 2 && tz == 2) ? OuterTileWaterGenerator.PineLakeWaterY : OuterTileWaterGenerator.OceanWaterY;

            // Prototype index pools
            int[] palmPool      = { 0, 1, 2 };
            int[] coniferBotd   = { 3, 4, 5 };
            int[] sprucePool    = { 12, 13 };
            int[] pinePool      = { 25, 26, 27 };
            int[] willowPool    = { 14, 15 };
            int[] realBroadleaf = { 6, 7, 8, 9, 10, 11 };
            int[] birchPool     = { 8, 9 };
            int[] maplePool     = { 16, 17 };
            int[] treesCollPool = { 20, 21, 22, 23, 24 };
            const int bigOakIdx = 18;
            const int poplarIdx = 19;

            int targetTrees  = GetTargetTreeCount(tx, tz);
            int targetRocks  = GetTargetRockCount(tx, tz);
            int targetShrubs = GetTargetShrubCount(tx, tz);
            int targetLogs   = (tx == 0 && tz <= 2) ? 20 : ((tx == 2 && tz == 2) ? 14 : (tx == 3 && tz <= 2 ? (tz == 0 ? 18 : 24) : 0));

            var treeList = new List<TreeInstance>(targetTrees + 64);
            var groveCenters = new List<Vector2>(96);
            var rockCenters  = new List<Vector2>(160);
            var treeGrid = new SpatialGrid(9f);
            int palmCount = 0;

            // Open additive scene early so we can place grove-skirt shrubs/rocks directly around Mother-Tree groves!
            var sc = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            Terrain tileTerrain = null;
            string propsName = $"TileProps_{tx}_{tz}";
            foreach (var root in sc.GetRootGameObjects())
            {
                if (root.name == propsName) Object.DestroyImmediate(root);
                if (tileTerrain == null) tileTerrain = root.GetComponent<Terrain>();
            }
            var propsRoot = new GameObject(propsName);
            SceneManager.MoveGameObjectToScene(propsRoot, sc);

            var propGrid = new SpatialGrid(9f);
            int rockCount = 0, shrubCount = 0, logCount = 0;

            // =========================================================================
            // 1. COASTAL PALM CLUSTERS (Row 0 ONLY: organic 4–8 palm clumps, NOT single-file ruler!)
            // =========================================================================
            if (tz == 0)
            {
                int coastalPalmQuota = tx == 1 ? 260 : (tx == 0 ? 150 : (tx == 2 ? 130 : 90));
                int pAttempts = 0;
                while (palmCount < coastalPalmQuota && pAttempts < 12000)
                {
                    pAttempts++;
                    float u = Lerp(0.02f, 0.98f, (float)rng.NextDouble());
                    float v = Lerp(0.02f, 0.98f, (float)rng.NextDouble());
                    float wx = originX + u * 1000f;
                    float wz = originZ + v * 1000f;

                    if (IsHighwayCorridor(wx, wz)) continue;
                    float wy = td.GetInterpolatedHeight(u, v);
                    if (wy < 15.4f || wy > 23.5f || td.GetSteepness(u, v) > 28f) continue;
                    if (!IsNearWater(td, u, v, OuterTileWaterGenerator.OceanWaterY, 0.055f)) continue;

                    float cl = Mathf.PerlinNoise(wx * 0.015f + nOffX, wz * 0.015f + nOffZ);
                    if ((float)rng.NextDouble() > Mathf.Clamp01(0.25f + cl * 0.95f)) continue;

                    // Spawn an organic cluster of 4–7 palms around this beach cove center!
                    int clusterSize = rng.Next(4, 8);
                    int placed = 0;
                    for (int k = 0; k < clusterSize * 3 && placed < clusterSize && palmCount < coastalPalmQuota; k++)
                    {
                        float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                        float d = k == 0 ? 0f : Lerp(3.8f, 19.0f, (float)rng.NextDouble());
                        float px = wx + Mathf.Cos(a) * d;
                        float pz = wz + Mathf.Sin(a) * d;
                        float pu = (px - originX) / 1000f;
                        float pv = (pz - originZ) / 1000f;
                        if (pu < 0.015f || pu > 0.985f || pv < 0.015f || pv > 0.985f || IsHighwayCorridor(px, pz)) continue;
                        float pwy = td.GetInterpolatedHeight(pu, pv);
                        if (pwy < 15.3f || pwy > 23.8f || td.GetSteepness(pu, pv) > 29f) continue;
                        if (!treeGrid.TryInsert(px, pz, 4.4f)) continue;

                        int proto = Pick(rng, palmPool);
                        treeList.Add(BuildTree(treeSpecs, proto, pu, pv, pwy, rng, 0.85f, 1.15f));
                        palmCount++;
                        placed++;
                    }
                    if (placed >= 2) groveCenters.Add(new Vector2(wx, wz));
                }
            }

            // =========================================================================
            // 1B. PINE LAKE UPPER RIM CONIFER & POPLAR CROWN (Tile_2_2 ONLY — thicker rim woods, 0 on ramps/cliffs!)
            // =========================================================================
            if (tx == 2 && tz == 2)
            {
                int rimTarget = 220;
                int rimPlaced = 0;
                for (int att = 0; att < 5000 && rimPlaced < rimTarget && treeList.Count < targetTrees; att++)
                {
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float rad = Lerp(205f, 305f, (float)rng.NextDouble());
                    float wx = TileWorldGenerator.PineLakeCenter.x + Mathf.Cos(ang) * rad;
                    float wz = TileWorldGenerator.PineLakeCenter.y + Mathf.Sin(ang) * rad * 0.88f;
                    if (TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 7f) || IsHighwayCorridor(wx, wz)) continue;
                    float u = (wx - originX) / 1000f;
                    float v = (wz - originZ) / 1000f;
                    if (u < 0.02f || u > 0.98f || v < 0.02f || v > 0.98f) continue;
                    float wy = td.GetInterpolatedHeight(u, v);
                    float sl = td.GetSteepness(u, v);
                    if (wy < 31.0f || sl > 22.5f) continue; // Strictly grounded on upper rim plateau, zero cliff floaters!
                    int ax = Mathf.Clamp(Mathf.FloorToInt(u * aw), 0, aw - 1);
                    int az = Mathf.Clamp(Mathf.FloorToInt(v * ah), 0, ah - 1);
                    if (alphamaps[az, ax, 1] > 0.40f) continue;

                    // Cluster 3–6 crisp Forst Conifers / Hipernt Pines / Poplars along rim pockets
                    int clump = rng.Next(3, 7);
                    int made = 0;
                    for (int k = 0; k < clump * 3 && made < clump && rimPlaced < rimTarget && treeList.Count < targetTrees; k++)
                    {
                        float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                        float cd = k == 0 ? 0f : Lerp(4.2f, 15.0f, (float)rng.NextDouble());
                        float px = wx + Mathf.Cos(ca) * cd;
                        float pz = wz + Mathf.Sin(ca) * cd;
                        if (TileWorldGenerator.IsOnPineLakeRamp(px, pz, 6f) || IsHighwayCorridor(px, pz)) continue;
                        float pu = (px - originX) / 1000f;
                        float pv = (pz - originZ) / 1000f;
                        if (pu < 0.02f || pu > 0.98f || pv < 0.02f || pv > 0.98f) continue;
                        float pwy = td.GetInterpolatedHeight(pu, pv);
                        float psl = td.GetSteepness(pu, pv);
                        if (pwy < 30.5f || psl > 22.5f) continue;
                        if (!treeGrid.TryInsert(px, pz, 4.4f)) continue;

                        double r = rng.NextDouble();
                        int proto = r < 0.40 ? Pick(rng, coniferBotd) : (r < 0.75 ? Pick(rng, pinePool) : (r < 0.88 ? poplarIdx : Pick(rng, sprucePool)));
                        treeList.Add(BuildTree(treeSpecs, proto, pu, pv, pwy, rng, 0.92f, 1.24f));
                        rimPlaced++;
                        made++;
                    }
                    if (made >= 2) groveCenters.Add(new Vector2(wx, wz));
                }
            }

            // =========================================================================
            // 2. MOTHER-TREE + SATELLITES DENSE GROVES (6–14 interlocking trees per grove!)
            // =========================================================================
            int groveAttempts = 0;
            int maxGroveAttempts = targetTrees * 14;
            while (treeList.Count < targetTrees && groveAttempts < maxGroveAttempts)
            {
                groveAttempts++;
                float u = Lerp(0.02f, 0.98f, (float)rng.NextDouble());
                float v = Lerp(0.02f, 0.98f, (float)rng.NextDouble());
                float wx = originX + u * 1000f;
                float wz = originZ + v * 1000f;

                if (IsHighwayCorridor(wx, wz)) continue;
                if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 5f)) continue; // Keep both Pine Lake car ramps clear!

                float wy = td.GetInterpolatedHeight(u, v);
                float slope = td.GetSteepness(u, v);
                float minDryY = localWaterY + 1.8f;
                if (tx == 1 && tz == 2 && wz < 1200f) minDryY = 17.5f;
                if (wy < minDryY) continue;

                int ax = Mathf.Clamp(Mathf.FloorToInt(u * aw), 0, aw - 1);
                int az = Mathf.Clamp(Mathf.FloorToInt(v * ah), 0, ah - 1);
                float sandW = alphamaps[az, ax, 1];
                float snowW = alphamaps[az, ax, 3];

                // Global sand exclusion: ZERO non-palm trees on pure sandy beaches/washes!
                if (sandW > 0.45f) continue;

                float densityMask = Mathf.PerlinNoise(wx * 0.0085f + nOffX, wz * 0.0085f + nOffZ);

                // Biome validity & grove size
                int groveMin = 6, groveMax = 14;
                float groveRadius = 24f;
                if (tz == 3 || (tx == 1 && tz == 2))
                {
                    if (slope > 34f || wy > 92f || snowW > 0.35f) continue;
                    float altKeep = wy <= 74f ? 1f : Mathf.Clamp01(1f - (wy - 74f) / 18f);
                    if ((float)rng.NextDouble() > altKeep * Mathf.Clamp01((densityMask - 0.14f) * 1.5f)) continue;
                    groveMin = 6; groveMax = 13; groveRadius = 25f;
                }
                else if (tx == 2 && tz == 2)
                {
                    // Keep steep Pine Lake cliff walls clean; lush pine/poplar woods crown the upper plateau rim!
                    if (slope > 26f || wy > 86f) continue;
                    float distCenter = Vector2.Distance(new Vector2(wx, wz), TileWorldGenerator.PineLakeCenter);
                    float prob = distCenter < 440f ? 0.88f : Mathf.Clamp01((densityMask - 0.15f) * 1.5f);
                    if ((float)rng.NextDouble() > prob) continue;
                    groveMin = 7; groveMax = 14; groveRadius = 26f;
                }
                else if (tx == 0)
                {
                    if (slope > 31f || wy > 74f || sandW > 0.42f) continue;
                    if ((float)rng.NextDouble() > Mathf.Clamp01((densityMask - 0.10f) * 1.65f)) continue;
                    groveMin = 8; groveMax = 15; groveRadius = 28f;
                }
                else if (tx == 3)
                {
                    // East Red-Rock Canyon: STRICTLY ZERO green trees on flat open sand!
                    // Allow sparse hardy pines ONLY on elevated rocky plateau rims/ledges (worldY > 36 m AND Layer_Sand < 0.25f)
                    if (wy <= 36.0f || sandW >= 0.25f || slope > 27f || wy > 84f) continue;
                    if ((float)rng.NextDouble() > Mathf.Clamp01((densityMask - 0.18f) * 1.6f)) continue;
                    groveMin = 3; groveMax = 6; groveRadius = 16f;
                }
                else if (tx == 2)
                {
                    // Rolling Race Meadows: bold tight forest islands framing wide driving vistas
                    if (slope > 29f || wy > 56f || sandW > 0.40f) continue;
                    if ((float)rng.NextDouble() > Mathf.Clamp01((densityMask - 0.34f) * 2.1f)) continue;
                    groveMin = 7; groveMax = 14; groveRadius = 26f;
                }
                else
                {
                    // Tile_1_0 South Delta inland broadleaf groves (fills empty foreground grass!)
                    if (slope > 28f || sandW > 0.45f) continue;
                    if ((float)rng.NextDouble() > Mathf.Clamp01((densityMask - 0.18f) * 1.75f)) continue;
                    groveMin = 6; groveMax = 12; groveRadius = 24f;
                }

                // Spawn dense Mother-Tree + Satellites core!
                int coreTarget = rng.Next(groveMin, groveMax + 1);
                int corePlaced = 0;
                for (int k = 0; k < coreTarget * 3 && corePlaced < coreTarget && treeList.Count < targetTrees; k++)
                {
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float dist = k == 0 ? 0f : Lerp(4.2f, groveRadius, Mathf.Sqrt((float)rng.NextDouble()));
                    float px = wx + Mathf.Cos(a) * dist;
                    float pz = wz + Mathf.Sin(a) * dist;
                    float pu = (px - originX) / 1000f;
                    float pv = (pz - originZ) / 1000f;
                    if (pu < 0.014f || pu > 0.986f || pv < 0.014f || pv > 0.986f || IsHighwayCorridor(px, pz)) continue;
                    if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(px, pz, 4f)) continue;

                    float pwy = td.GetInterpolatedHeight(pu, pv);
                    float psl = td.GetSteepness(pu, pv);
                    float maxSatelliteSlope = (tx == 2 && tz == 2) ? 26f : 34f;
                    if (pwy < minDryY || psl > maxSatelliteSlope || pwy > 92f) continue;

                    int pax = Mathf.Clamp(Mathf.FloorToInt(pu * aw), 0, aw - 1);
                    int paz = Mathf.Clamp(Mathf.FloorToInt(pv * ah), 0, ah - 1);
                    float psand = alphamaps[paz, pax, 1];
                    float psnow = alphamaps[paz, pax, 3];
                    if (psnow > 0.35f) continue;
                    if (tx == 3 && tz <= 2 && (pwy <= 36.0f || psand >= 0.25f)) continue;

                    int proto = PickBiomeTreeProto(tx, tz, px, pz, pwy, td, pu, pv, rng, k == 0,
                        palmPool, coniferBotd, sprucePool, pinePool, willowPool, realBroadleaf, birchPool, maplePool, treesCollPool, bigOakIdx, poplarIdx);
                    // Enforce global sand exclusion on every satellite non-palm tree!
                    if (proto > 2 && psand > 0.45f) continue;
                    float minSp = (proto == bigOakIdx ? 8.2f : 4.8f);
                    if (!treeGrid.TryInsert(px, pz, minSp)) continue;

                    // Generous varied scale (0.88–1.28x multiplier over baseline) so crowns interlock naturally
                    float scLo = k == 0 ? 1.05f : 0.85f;
                    float scHi = k == 0 ? 1.28f : 1.18f;
                    treeList.Add(BuildTree(treeSpecs, proto, pu, pv, pwy, rng, scLo, scHi));
                    if (proto <= 2) palmCount++;
                    corePlaced++;
                }

                if (corePlaced >= 3)
                    groveCenters.Add(new Vector2(wx, wz));
            }

            td.SetTreeInstances(treeList.ToArray(), false);
            EditorUtility.SetDirty(td);

            // Sync crisp PC terrain tree rendering settings (zero bare sticks at distance!)
            if (tileTerrain != null)
            {
                tileTerrain.drawInstanced = true;
                tileTerrain.treeDistance = 460f;
                tileTerrain.treeBillboardDistance = 460f;
                tileTerrain.treeCrossFadeLength = 15f;
                tileTerrain.treeMaximumFullLODCount = Mathf.Max(1500, treeList.Count + 250);
                tileTerrain.renderingLayerMask = rockRenderMask;
                tileTerrain.Flush();
                EditorUtility.SetDirty(tileTerrain);
            }

            // =========================================================================
            // 3. STACKED BOULDER FORMATIONS, CANYON SCREE & PINE LAKE RAMP LANDMARKS
            //    (Placed BEFORE shrubs so canyon dry scrub hugs boulders & mesa bases!)
            // =========================================================================
            int[] rockPool;
            if (tx == 0 || (tx == 2 && tz == 2)) rockPool = new[] { 10, 11, 12, 13, 14, 5, 6, 0 };
            else if (tx == 3)                    rockPool = new[] { 2, 3, 5, 6, 7, 8, 9, 0 }; // Strictly dry/non-mossy rocks on Red-Rock Canyon!
            else if (tz == 3)                    rockPool = new[] { 0, 1, 2, 3, 5, 6, 7, 8, 9 };
            else                                 rockPool = new[] { 0, 4, 5, 6, 9, 10, 12 };

            // Frame the two carved Pine Lake car ramp mouths AND break up the upper cliff lip with rugged rock outcrops!
            if (tx == 2 && tz == 2)
            {
                Vector2[] dirs = { TileWorldGenerator.PineRampSWDir, TileWorldGenerator.PineRampSEDir };
                float[] sMarks = { 165f, 225f, 285f };
                foreach (var dir in dirs)
                {
                    Vector2 perp = new Vector2(-dir.y, dir.x);
                    foreach (float s in sMarks)
                    {
                        for (int side = -1; side <= 1; side += 2)
                        {
                            float bx = TileWorldGenerator.PineLakeCenter.x + dir.x * s + perp.x * (side * 23.0f);
                            float bz = TileWorldGenerator.PineLakeCenter.y + dir.y * s + perp.y * (side * 23.0f);
                            float bu = (bx - originX) / 1000f;
                            float bv = (bz - originZ) / 1000f;
                            if (bu < 0.02f || bu > 0.98f || bv < 0.02f || bv > 0.98f) continue;
                            float bwy = td.GetInterpolatedHeight(bu, bv);
                            if (bwy < localWaterY + 0.6f) continue;
                            int rIdx = Pick(rng, rockPool);
                            PlaceRock(rockPrefabs[rIdx], rockSpecs[rIdx], td, bx, bz, bu, bv, bwy, propsRoot.transform, rockRenderMask, rng, Lerp(1.05f, 1.40f, (float)rng.NextDouble()));
                            rockCenters.Add(new Vector2(bx, bz));
                            rockCount++;
                        }
                    }
                }

                // Rugged boulder outcrops breaking up the smooth oval upper cliff lip (strictly skipping both SW & SE car ramps!)
                int rimOutcrops = 26;
                for (int o = 0; o < rimOutcrops; o++)
                {
                    float baseAng = ((o + Lerp(0.15f, 0.85f, (float)rng.NextDouble())) / rimOutcrops) * Mathf.PI * 2f;
                    // Walk outward from lake center until we hit the upper cliff lip (y >= 34 m and slope drops below 28 deg)
                    float lipR = 212f;
                    for (float r = 165f; r <= 265f; r += 4f)
                    {
                        float txw = TileWorldGenerator.PineLakeCenter.x + Mathf.Cos(baseAng) * r;
                        float tzw = TileWorldGenerator.PineLakeCenter.y + Mathf.Sin(baseAng) * r * 0.89f;
                        float ty = td.GetInterpolatedHeight((txw - originX) / 1000f, (tzw - originZ) / 1000f);
                        if (ty >= 35.5f) { lipR = r + Lerp(2f, 12f, (float)rng.NextDouble()); break; }
                    }
                    float ox = TileWorldGenerator.PineLakeCenter.x + Mathf.Cos(baseAng) * lipR;
                    float oz = TileWorldGenerator.PineLakeCenter.y + Mathf.Sin(baseAng) * lipR * 0.89f;
                    if (TileWorldGenerator.IsOnPineLakeRamp(ox, oz, 7f)) continue;
                    float ou = (ox - originX) / 1000f;
                    float ov = (oz - originZ) / 1000f;
                    if (ou < 0.02f || ou > 0.98f || ov < 0.02f || ov > 0.98f) continue;
                    float owy = td.GetInterpolatedHeight(ou, ov);
                    if (owy < 31.0f || td.GetSteepness(ou, ov) > 33f) continue;

                    int mainIdx = Pick(rng, rockPool);
                    PlaceRock(rockPrefabs[mainIdx], rockSpecs[mainIdx], td, ox, oz, ou, ov, owy, propsRoot.transform, rockRenderMask, rng, Lerp(1.15f, 1.70f, (float)rng.NextDouble()));
                    rockCenters.Add(new Vector2(ox, oz));
                    rockCount++;

                    // 1–3 rugged companion boulders nestled right against the cliff lip
                    int extra = rng.Next(1, 4);
                    for (int k = 0; k < extra; k++)
                    {
                        float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                        float cd = Lerp(2.2f, 6.2f, (float)rng.NextDouble());
                        float cx = ox + Mathf.Cos(ca) * cd;
                        float cz = oz + Mathf.Sin(ca) * cd;
                        if (TileWorldGenerator.IsOnPineLakeRamp(cx, cz, 5f)) continue;
                        float cu = (cx - originX) / 1000f;
                        float cv = (cz - originZ) / 1000f;
                        if (cu < 0.02f || cu > 0.98f || cv < 0.02f || cv > 0.98f) continue;
                        float cwy = td.GetInterpolatedHeight(cu, cv);
                        if (cwy < 28.0f || td.GetSteepness(cu, cv) > 36f) continue;
                        int cIdx = Pick(rng, rockPool);
                        PlaceRock(rockPrefabs[cIdx], rockSpecs[cIdx], td, cx, cz, cu, cv, cwy, propsRoot.transform, rockRenderMask, rng, Lerp(0.62f, 1.10f, (float)rng.NextDouble()));
                        rockCount++;
                    }
                }
            }

            int rAttempts = 0;
            while (rockCount < targetRocks && rAttempts < targetRocks * 35)
            {
                rAttempts++;
                float wx, wz;
                // Anchor ~40% of rocks near groves in lush biomes; scatter boldly across canyon midground sand flats, washes & mesa aprons!
                if (tx != 3 && tz != 3 && groveCenters.Count > 0 && rng.NextDouble() < 0.45)
                {
                    var gc = groveCenters[rng.Next(groveCenters.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(8f, 32f, (float)rng.NextDouble());
                    wx = gc.x + Mathf.Cos(a) * d;
                    wz = gc.y + Mathf.Sin(a) * d;
                }
                else
                {
                    wx = originX + Lerp(0.02f, 0.98f, (float)rng.NextDouble()) * 1000f;
                    wz = originZ + Lerp(0.02f, 0.98f, (float)rng.NextDouble()) * 1000f;
                }

                float u = (wx - originX) / 1000f;
                float v = (wz - originZ) / 1000f;
                if (u < 0.02f || u > 0.98f || v < 0.02f || v > 0.98f || IsHighwayCorridor(wx, wz)) continue;
                if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 3f)) continue;
                float wy = td.GetInterpolatedHeight(u, v);
                float slope = td.GetSteepness(u, v);
                if (wy < localWaterY + 0.5f || slope > 38f) continue;

                // In East Red-Rock Canyon, populate BOTH mesa scree aprons AND wide midground sand flats (keeping 38 m highway corridors clear!)
                if (tx == 3 && slope < 4f && wy < 25f && rng.NextDouble() > 0.78) continue;
                if (!propGrid.TryInsert(wx, wz, tx == 3 ? 10.5f : 13f)) continue;

                int rIdx = Pick(rng, rockPool);
                float mainScale = tx == 3 ? Lerp(1.05f, 1.68f, (float)rng.NextDouble()) : Lerp(0.85f, 1.25f, (float)rng.NextDouble());
                PlaceRock(rockPrefabs[rIdx], rockSpecs[rIdx], td, wx, wz, u, v, wy, propsRoot.transform, rockRenderMask, rng, mainScale);
                rockCenters.Add(new Vector2(wx, wz));
                rockCount++;

                // Build bold 3–5 desert scree / boulder piles in Canyon (1–2 in other biomes)!
                int companions = tx == 3 ? rng.Next(3, 6) : rng.Next(1, 3);
                for (int k = 0; k < companions && rockCount < targetRocks; k++)
                {
                    float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float cd = Lerp(2.2f, 6.8f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ca) * cd;
                    float cz = wz + Mathf.Sin(ca) * cd;
                    float cu = (cx - originX) / 1000f;
                    float cv = (cz - originZ) / 1000f;
                    if (cu < 0.02f || cu > 0.98f || cv < 0.02f || cv > 0.98f || IsHighwayCorridor(cx, cz)) continue;
                    if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(cx, cz, 2f)) continue;
                    float cwy = td.GetInterpolatedHeight(cu, cv);
                    if (cwy < localWaterY + 0.5f) continue;
                    int cIdx = Pick(rng, rockPool);
                    PlaceRock(rockPrefabs[cIdx], rockSpecs[cIdx], td, cx, cz, cu, cv, cwy, propsRoot.transform, rockRenderMask, rng, Lerp(0.55f, 0.98f, (float)rng.NextDouble()));
                    rockCount++;
                }
            }

            // =========================================================================
            // 4. GROVE SKIRT BUSHES, FERNS & DRY CANYON SCRUB (GPU instanced, castShadows=Off, zero colliders)
            // =========================================================================
            // Canyon uses STRICTLY dry scrub (BushDry_A=2, Heather_A=5) tucked tightly around boulders & cliff bases!
            int[] shrubPool = tx == 3 ? new[] { 2, 5 } : (tx == 0 ? new[] { 0, 1, 3, 4, 6, 7, 8 } : new[] { 0, 1, 2, 3, 5, 6, 8, 9 });
            int sAttempts = 0;
            while (shrubCount < targetShrubs && sAttempts < targetShrubs * 16)
            {
                sAttempts++;
                float wx, wz;
                if (tx == 3 && rockCenters.Count > 0 && rng.NextDouble() < 0.88)
                {
                    var rc = rockCenters[rng.Next(rockCenters.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(2.0f, 9.5f, (float)rng.NextDouble());
                    wx = rc.x + Mathf.Cos(a) * d;
                    wz = rc.y + Mathf.Sin(a) * d;
                }
                else if (groveCenters.Count > 0 && rng.NextDouble() < 0.78)
                {
                    var gc = groveCenters[rng.Next(groveCenters.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(4.0f, 26.0f, (float)rng.NextDouble());
                    wx = gc.x + Mathf.Cos(a) * d;
                    wz = gc.y + Mathf.Sin(a) * d;
                }
                else
                {
                    wx = originX + Lerp(0.03f, 0.97f, (float)rng.NextDouble()) * 1000f;
                    wz = originZ + Lerp(0.03f, 0.97f, (float)rng.NextDouble()) * 1000f;
                }
                float u = (wx - originX) / 1000f;
                float v = (wz - originZ) / 1000f;
                if (u < 0.02f || u > 0.98f || v < 0.02f || v > 0.98f || IsHighwayCorridor(wx, wz)) continue;
                if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 2f)) continue;
                float wy = td.GetInterpolatedHeight(u, v);
                if (wy < localWaterY + 1.2f || wy > 78f || td.GetSteepness(u, v) > 29f) continue;
                if (!propGrid.TryInsert(wx, wz, tx == 3 ? 2.6f : 3.6f)) continue;

                int sIdx = Pick(rng, shrubPool);
                PlaceShrub(shrubPrefabs[sIdx], shrubSpecs[sIdx], td, wx, wz, u, v, wy, propsRoot.transform, rng);
                shrubCount++;
            }

            // =========================================================================
            // 5. CRACKED TREE LOGS & SUN-BLEACHED CANYON DRIFTWOOD (West Rainforest, Pine Lake, Canyon)
            // =========================================================================
            if (targetLogs > 0 && crackedPrefab != null)
            {
                int lAttempts = 0;
                while (logCount < targetLogs && lAttempts < 3000)
                {
                    lAttempts++;
                    float wx, wz;
                    if (tx == 3 && rockCenters.Count > 0 && rng.NextDouble() < 0.72)
                    {
                        var rc = rockCenters[rng.Next(rockCenters.Count)];
                        float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                        float d = Lerp(3.5f, 14.0f, (float)rng.NextDouble());
                        wx = rc.x + Mathf.Cos(a) * d;
                        wz = rc.y + Mathf.Sin(a) * d;
                    }
                    else if (groveCenters.Count > 0 && rng.NextDouble() < 0.70)
                    {
                        var gc = groveCenters[rng.Next(groveCenters.Count)];
                        float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                        float d = Lerp(4f, 22f, (float)rng.NextDouble());
                        wx = gc.x + Mathf.Cos(a) * d;
                        wz = gc.y + Mathf.Sin(a) * d;
                    }
                    else
                    {
                        wx = originX + Lerp(0.03f, 0.97f, (float)rng.NextDouble()) * 1000f;
                        wz = originZ + Lerp(0.03f, 0.97f, (float)rng.NextDouble()) * 1000f;
                    }
                    float u = (wx - originX) / 1000f;
                    float v = (wz - originZ) / 1000f;
                    if (u < 0.03f || u > 0.97f || v < 0.03f || v > 0.97f || IsHighwayCorridor(wx, wz)) continue;
                    if (tx == 2 && tz == 2 && TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 3f)) continue;
                    float wy = td.GetInterpolatedHeight(u, v);
                    if (wy < localWaterY + 1.5f || wy > 64f || td.GetSteepness(u, v) > 22f) continue;
                    if (!propGrid.TryInsert(wx, wz, tx == 3 ? 14f : 18f)) continue;

                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(crackedPrefab, propsRoot.transform);
                    SetStaticRecursive(inst, 0);
                    foreach (var mc in inst.GetComponentsInChildren<MeshCollider>(true))
                        Object.DestroyImmediate(mc);
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                        r.renderingLayerMask = 1u << 0; // Default ONLY (no moss decals on bark!)

                    Vector3 normal = td.GetInterpolatedNormal(u, v);
                    float yaw = (float)(rng.NextDouble() * 360.0);
                    bool fallen = rng.NextDouble() < 0.58;
                    float scMul = Lerp(0.85f, 1.28f, (float)rng.NextDouble());
                    inst.transform.localScale = new Vector3(scMul, scMul * (fallen ? 1.22f : 1.0f), scMul);

                    if (fallen)
                    {
                        Quaternion slopeRot = Quaternion.FromToRotation(Vector3.up, normal);
                        inst.transform.rotation = slopeRot * Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(Lerp(86f, 92f, (float)rng.NextDouble()), 0f, 0f);
                        inst.transform.position = new Vector3(wx, wy + 0.08f * scMul, wz);
                    }
                    else
                    {
                        Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.35f);
                        inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, yaw, 0f);
                        inst.transform.position = new Vector3(wx, wy - 0.18f * scMul, wz);
                    }
                    logCount++;
                }
            }

            EditorSceneManager.MarkSceneDirty(sc);
            EditorSceneManager.SaveScene(sc);
            EditorSceneManager.CloseScene(sc, removeScene: true);

            return new TileResult { biome = biome, trees = treeList.Count, palms = palmCount, rocks = rockCount, shrubs = shrubCount, logs = logCount };
        }

        static int PickBiomeTreeProto(
            int tx, int tz, float wx, float wz, float wy, TerrainData td, float u, float v, System.Random rng, bool isMother,
            int[] palmPool, int[] coniferBotd, int[] sprucePool, int[] pinePool, int[] willowPool,
            int[] realBroadleaf, int[] birchPool, int[] maplePool, int[] treesCollPool, int bigOakIdx, int poplarIdx)
        {
            if (tz == 3 || (tx == 1 && tz == 2))
            {
                // North Headwaters warm low bank allows occasional palms; Alpine strictly 0% palms!
                if (tx == 1 && tz == 2 && wy < 25.0f && wz < 1000f && IsNearWater(td, u, v, 15.2f, 0.032f) && rng.NextDouble() < 0.45)
                    return Pick(rng, palmPool);
                double r = rng.NextDouble();
                if (r < 0.44)      return Pick(rng, pinePool);
                if (r < 0.78)      return wy > 74f ? 3 : Pick(rng, coniferBotd);
                return Pick(rng, sprucePool);
            }
            if (tx == 2 && tz == 2)
            {
                // Pine Lake: lush conifer/pine ring + Poplar & Birch shoreline groves (0% palms)
                float distC = Vector2.Distance(new Vector2(wx, wz), new Vector2(980f, 1020f));
                double r = rng.NextDouble();
                if (distC < 400f && wy < 32f && r < 0.40) return rng.NextDouble() < 0.55 ? poplarIdx : Pick(rng, birchPool);
                if (r < 0.45) return Pick(rng, pinePool);
                if (r < 0.78) return Pick(rng, coniferBotd);
                return Pick(rng, sprucePool);
            }
            if (tx == 0)
            {
                // West Rainforest: dense interlocking broadleaf groves (Mother = Big Oak / TreesColl)
                if (wy > 52f && rng.NextDouble() < 0.45) return Pick(rng, pinePool);
                if (isMother && rng.NextDouble() < 0.55) return bigOakIdx;
                double r = rng.NextDouble();
                if (r < 0.22) return bigOakIdx;
                if (r < 0.48) return Pick(rng, treesCollPool);
                if (r < 0.78) return Pick(rng, realBroadleaf);
                if (r < 0.89) return Pick(rng, willowPool);
                return Pick(rng, maplePool);
            }
            if (tx == 3)
            {
                // East Red-Rock Canyon: dry pines & hardy scrub/conifers tucked into washes & ledges (0% palms)
                double r = rng.NextDouble();
                if (r < 0.60) return Pick(rng, pinePool);
                if (r < 0.84) return 3;
                return Pick(rng, realBroadleaf);
            }
            if (tx == 2)
            {
                // Rolling Race Meadows: bold Big Oak + Poplar + Maple forest islands
                if (isMother && rng.NextDouble() < 0.50) return rng.NextDouble() < 0.65 ? bigOakIdx : poplarIdx;
                double r = rng.NextDouble();
                if (r < 0.26) return bigOakIdx;
                if (r < 0.48) return poplarIdx;
                if (r < 0.70) return Pick(rng, treesCollPool);
                if (r < 0.88) return Pick(rng, realBroadleaf);
                return Pick(rng, maplePool);
            }
            // Tile_1_0 South Delta inland broadleaf groves
            {
                if (isMother && rng.NextDouble() < 0.50) return bigOakIdx;
                double r = rng.NextDouble();
                if (r < 0.28) return Pick(rng, willowPool);
                if (r < 0.52) return bigOakIdx;
                if (r < 0.78) return Pick(rng, treesCollPool);
                return Pick(rng, realBroadleaf);
            }
        }

        static string ClassifyTile(int tx, int tz)
        {
            if (tz == 3) return "Alpine Snow/Ridges";
            if (tx == 2 && tz == 2) return "Pine Lake";
            if (tx == 1 && tz == 2) return "North Headwaters";
            if (tx == 0) return tz == 0 ? "SW Rainforest/Coast" : "West Rainforest";
            if (tx == 3) return tz == 0 ? "SE Canyon/Coast" : "East Red-Rock Canyon";
            if (tz == 0) return tx == 1 ? "South River Delta" : "SE Meadow/Coast";
            return "Race Meadows";
        }

        static int GetTargetTreeCount(int tx, int tz)
        {
            if (tx == 0 && tz == 1) return 1050; // Deep West Rainforest
            if (tx == 0 && tz == 2) return 860;  // NW Rainforest/Spur
            if (tx == 0 && tz == 0) return 760;  // SW Rainforest + Coastal Palm Coves
            if (tx == 2 && tz == 2) return 1000; // Pine Lake: lush rim conifers/pines/poplars crowning the cliff bowl
            if (tx == 1 && tz == 2) return 680;  // North Headwaters timberline
            if (tz == 3)            return 520;  // Alpine Row 3 (4 tiles = 2,080 timberline conifers)
            if (tx == 2 && tz == 1) return 620;  // Rolling Race Meadows bold grove islands
            if (tx == 2 && tz == 0) return 540;  // SE Meadow + Coastal Palms
            if (tx == 1 && tz == 0) return 560;  // South Delta palms + inland broadleaf clumps
            if (tx == 3 && tz == 1) return 110;  // East Red-Rock Canyon: sparse hardy pines ONLY on elevated rock plateaus (0 on sand!)
            if (tx == 3 && tz == 2) return 130;  // NE Canyon rocky rims & alpine transition
            if (tx == 3 && tz == 0) return 140;  // SE Canyon coastal palms + sparse elevated plateau pines
            return 450;
        }

        static int GetTargetRockCount(int tx, int tz)
        {
            if (tx == 3 && tz <= 2) return 235; // Rich dry Red-Rock Canyon scree aprons, midground boulder piles & outcrops!
            if (tz == 3)            return 72;  // Alpine cliff scree
            if (tx == 2 && tz == 2) return 145; // Pine Lake rugged cliff-lip outcrops + ramp-mouth landmarks & shore boulders
            if (tx == 0)            return 72;  // Rainforest mossy outcrops
            if (tz == 0)            return 70;  // Coastal headland & delta rocks
            return 60;
        }

        static int GetTargetShrubCount(int tx, int tz)
        {
            if (tx == 0)            return 140; // Lush rainforest understory skirts
            if (tx == 2 && tz == 2) return 120; // Pine Lake wooded rim skirts
            if (tx == 3 && tz <= 2) return 185; // Dry BushDry_A & Heather_A tucked tightly around canyon boulders & scree bases
            if (tz == 0)            return 105; // Coastal & delta foreground scrub/ferns
            if (tx == 2 && tz == 1) return 90;  // Meadow grove skirts
            return 65;
        }

        /// <summary>Keeps ~30 m wide curved highway corridors open across tile seams for Block 8 roads.</summary>
        static bool IsHighwayCorridor(float wx, float wz)
        {
            if (wx > 465f && wx < 2380f)
            {
                float ewZ = -10f + Mathf.Sin(wx * 0.0021f) * 82f;
                if (Mathf.Abs(wz - ewZ) < 16f) return true;
            }
            if (wx < -465f && wx > -1350f)
            {
                float wZ = -180f + Mathf.Sin(wx * 0.0025f) * 85f;
                if (Mathf.Abs(wz - wZ) < 16f) return true;
            }
            if (wz > 1640f && wz < 2260f && wx > -1240f && wx < 2260f)
            {
                float passZ = 1920f + Mathf.Sin(wx * 0.0018f) * 190f + Mathf.Cos(wx * 0.0037f) * 75f;
                if (Mathf.Abs(wz - passZ) < 16f) return true;
            }
            if (wz < -520f && wz > -850f)
            {
                float coastZ = -680f + Mathf.Sin(wx * 0.0022f) * 45f;
                if (Mathf.Abs(wz - coastZ) < 15f) return true;
            }
            if (wx > 1540f && wx < 2280f && wz > -760f && wz < 1740f)
            {
                float canyonX = 1910f + Mathf.Sin(wz * 0.0024f) * 245f + Mathf.Cos(wz * 0.0052f) * 85f;
                if (Mathf.Abs(wx - canyonX) < 19f) return true;
            }
            if (Mathf.Abs(wx - 500f) < 16f && Mathf.Abs(wz + 10f) < 42f) return true;
            if (Mathf.Abs(wx + 500f) < 16f && Mathf.Abs(wz + 180f) < 42f) return true;
            if (Mathf.Abs(wz + 500f) < 16f && Mathf.Abs(wx - 50f) < 42f) return true;
            if (Mathf.Abs(wz - 500f) < 16f && Mathf.Abs(wx - 520f) < 42f) return true;
            return false;
        }

        static bool IsNearWater(TerrainData td, float u, float v, float waterY, float radiusUV)
        {
            const int dirs = 8;
            for (int d = 0; d < dirs; d++)
            {
                float a = (d / (float)dirs) * Mathf.PI * 2f;
                float su = Mathf.Clamp01(u + Mathf.Cos(a) * radiusUV);
                float sv = Mathf.Clamp01(v + Mathf.Sin(a) * radiusUV);
                if (td.GetInterpolatedHeight(su, sv) <= waterY) return true;
            }
            return false;
        }

        static TreeInstance BuildTree(TerrainTreeGenerator.PrototypeSpec[] specs, int protoIdx, float u, float v, float worldY, System.Random rng, float scaleMulMin, float scaleMulMax)
        {
            var s = specs[protoIdx];
            float mul = Lerp(scaleMulMin, scaleMulMax, (float)rng.NextDouble());
            float scale = Lerp(s.MinScale, s.MaxScale, (float)rng.NextDouble()) * mul;
            float wScale = scale * Lerp(0.93f, 1.07f, (float)rng.NextDouble());
            float normY = Mathf.Clamp01((worldY + s.YOffsetMeters) / TileWorldGenerator.TileHeightY);
            byte tone = (byte)rng.Next(218, 256);
            return new TreeInstance
            {
                prototypeIndex = protoIdx,
                position = new Vector3(u, normY, v),
                widthScale = wScale,
                heightScale = scale,
                rotation = (float)(rng.NextDouble() * Mathf.PI * 2.0),
                color = new Color32(tone, (byte)Mathf.Clamp(tone + rng.Next(-6, 7), 208, 255), (byte)Mathf.Clamp(tone + rng.Next(-10, 5), 202, 255), 255),
                lightmapColor = Color.white,
            };
        }

        static void PlaceShrub(GameObject prefab, ShrubSpec spec, TerrainData td, float wx, float wz, float u, float v, float groundY, Transform parent, System.Random rng)
        {
            if (prefab == null) return;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;
            SetStaticRecursive(inst, 0);

            float sc = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble());
            inst.transform.localScale = new Vector3(sc * Lerp(0.88f, 1.15f, (float)rng.NextDouble()), sc * Lerp(0.84f, 1.14f, (float)rng.NextDouble()), sc * Lerp(0.88f, 1.15f, (float)rng.NextDouble()));
            Vector3 normal = td.GetInterpolatedNormal(u, v);
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.65f);
            inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
            inst.transform.position = new Vector3(wx, groundY - spec.Embed * sc, wz);

            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.renderingLayerMask = 1u << 0;
            }
            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);
        }

        static void PlaceRock(
            GameObject prefab, TerrainRockGenerator.RockSpec spec, TerrainData td,
            float wx, float wz, float u, float v, float groundY,
            Transform parent, uint renderMask, System.Random rng, float scaleMul = 1f)
        {
            if (prefab == null) return;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;
            SetStaticRecursive(inst, 0);

            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                r.renderingLayerMask = renderMask;

            float baseSc = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble()) * scaleMul;
            float sx = baseSc * Lerp(0.88f, 1.14f, (float)rng.NextDouble());
            float sy = baseSc * Lerp(0.82f, 1.12f, (float)rng.NextDouble());
            float sz = baseSc * Lerp(0.88f, 1.14f, (float)rng.NextDouble());
            inst.transform.localScale = new Vector3(sx, sy, sz);

            Vector3 normal = td.GetInterpolatedNormal(u, v);
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.55f);
            inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);

            float embed = Lerp(0.25f, 0.35f, (float)rng.NextDouble());
            float pivotY = groundY - (spec.MinY + spec.Height * embed) * sy;
            inst.transform.position = new Vector3(wx, pivotY, wz);

            // Unified real-world rock collider rule (pebbles <0.35m high AND <1.10m wide passable; wide slabs convex MeshCollider; boulders tight 20%-inset BoxCollider)
            TerrainRockGenerator.ConfigureRockCollider(inst, td, groundY, spec.StripMeshCollider);
        }

        static void SetStaticRecursive(GameObject go, StaticEditorFlags flags)
        {
            GameObjectUtility.SetStaticEditorFlags(go, flags);
            var tr = go.transform;
            for (int i = 0; i < tr.childCount; i++)
                SetStaticRecursive(tr.GetChild(i).gameObject, flags);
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
                if (!cells.TryGetValue(k, out var bucket)) { bucket = new List<Vector2>(4); cells[k] = bucket; }
                bucket.Add(new Vector2(x, z));
                return true;
            }
        }
    }
}

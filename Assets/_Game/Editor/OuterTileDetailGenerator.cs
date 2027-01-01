using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Block 7 — Mobile-friendly biome grass, wildflowers, rainforest ferns & dry canyon scrub
    /// generator for all 15 outer Terrain tiles (Tile_0_0 .. Tile_3_3, skipping Tile_1_1 / MainTerrain).
    /// Uses 256x256 / 32 patch resolution, InstanceCountMode, lightweight 2D cutout ALP_Assets textures,
    /// and sparse GPU-instanced 3D ferns/bushes strictly in West Rainforest hollows.
    /// Leaves MainTerrainData.asset 100% untouched.
    /// </summary>
    public static class OuterTileDetailGenerator
    {
        public const int DefaultSeed = 8088;
        const string MenuPath = "Tools/OpenWorldCar/Block 7/Populate Outer Tile Details";

        struct DetailSpec
        {
            public string Label;
            public string Path;
            public bool IsMesh;
            public float MinWidth, MaxWidth;
            public float MinHeight, MaxHeight;
            public Color HealthyColor;
            public Color DryColor;
        }

        // 11 mobile-friendly prototypes:
        //  0 = Grass_Lush (grass01)
        //  1 = Grass_Tall (grass02)
        //  2 = Grass_DryScrub (warm straw/dry-tan tinted grass02 strictly for Red-Rock Canyon!)
        //  3..8 = 6 tasteful ALP wildflowers (Blue, Rose, Orange, Lavender, White, Yellow)
        //  9 = Fern_3D (Rainforest only)
        // 10 = Bush_3D (Rainforest only)
        static DetailSpec[] GetSpecs() => new[]
        {
            new DetailSpec { Label = "Grass_Lush",      Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grass01.tga",       IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.45f, MinHeight = 0.55f, MaxHeight = 1.05f, HealthyColor = new Color(0.86f, 0.94f, 0.80f, 1f), DryColor = new Color(0.74f, 0.80f, 0.62f, 1f) },
            new DetailSpec { Label = "Grass_Tall",      Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grass02.tga",       IsMesh = false, MinWidth = 0.90f, MaxWidth = 1.50f, MinHeight = 0.72f, MaxHeight = 1.30f, HealthyColor = new Color(0.84f, 0.93f, 0.76f, 1f), DryColor = new Color(0.72f, 0.78f, 0.60f, 1f) },
            new DetailSpec { Label = "Grass_DryScrub",  Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grass02.tga",       IsMesh = false, MinWidth = 0.75f, MaxWidth = 1.30f, MinHeight = 0.42f, MaxHeight = 0.85f, HealthyColor = new Color(0.96f, 0.70f, 0.36f, 1f), DryColor = new Color(0.80f, 0.54f, 0.28f, 1f) },

            new DetailSpec { Label = "Flower_Blue",     Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower01.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.92f, 0.94f, 0.96f, 1f) },
            new DetailSpec { Label = "Flower_Rose",     Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower02.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.92f, 0.92f, 1f) },
            new DetailSpec { Label = "Flower_Orange",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower03.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.93f, 0.88f, 1f) },
            new DetailSpec { Label = "Flower_Lavender", Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower06.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.94f, 0.92f, 0.96f, 1f) },
            new DetailSpec { Label = "Flower_White",    Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower07.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.94f, 0.94f, 0.92f, 1f) },
            new DetailSpec { Label = "Flower_Yellow",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower08.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.30f, MinHeight = 0.58f, MaxHeight = 0.98f, HealthyColor = Color.white, DryColor = new Color(0.95f, 0.95f, 0.86f, 1f) },

            new DetailSpec { Label = "Fern_3D",         Path = "Assets/Terrain Asset Pack/Prefabs/Fern_A.prefab",                            IsMesh = true,  MinWidth = 1.15f, MaxWidth = 1.85f, MinHeight = 1.05f, MaxHeight = 1.75f, HealthyColor = new Color(0.76f, 0.88f, 0.68f, 1f), DryColor = new Color(0.66f, 0.76f, 0.56f, 1f) },
            new DetailSpec { Label = "Bush_3D",         Path = "Assets/Terrain Asset Pack/Prefabs/Bush_B.prefab",                            IsMesh = true,  MinWidth = 1.10f, MaxWidth = 1.75f, MinHeight = 1.00f, MaxHeight = 1.65f, HealthyColor = new Color(0.78f, 0.88f, 0.70f, 1f), DryColor = new Color(0.68f, 0.76f, 0.58f, 1f) },
        };

        [MenuItem(MenuPath)]
        public static void PopulateFromMenu()
        {
            string report = PopulateAllOuterTileDetails(DefaultSeed);
            Debug.Log(report);
        }

        public static string PopulateAllOuterTileDetails(int seed = DefaultSeed)
        {
            var coords = new List<(int, int)>(15);
            for (int tx = 0; tx < TileWorldGenerator.GridSize; tx++)
            for (int tz = 0; tz < TileWorldGenerator.GridSize; tz++)
                if (!(tx == 1 && tz == 1)) coords.Add((tx, tz));
            return PopulateTileDetailSubset(coords.ToArray(), seed);
        }

        public static string PopulateTileDetailSubset((int tx, int tz)[] coords, int seed = DefaultSeed)
        {
            var sb = new StringBuilder();
            TileWorldGenerator.UnloadOuterTiles();

            var specs = GetSpecs();
            var protos = BuildPrototypes(specs);
            int grandCells = 0;

            sb.AppendLine($"=== BLOCK 7 OUTER TILE DETAILS ({coords.Length} Tile(s), 256x256 / 32, InstanceCountMode) ===");
            foreach (var (tx, tz) in coords)
            {
                if (tx == 1 && tz == 1) continue;
                int tileSeed = seed + tx * 541 + tz * 223;
                string info = PopulateSingleTile(tx, tz, tileSeed, protos, out int paintedCells);
                grandCells += paintedCells;
                sb.AppendLine(info);
            }

            AssetDatabase.SaveAssets();
            sb.AppendLine($"Painted detail cells across {coords.Length} tile(s): {grandCells:N0} (MainTerrain untouched).");
            return sb.ToString();
        }

        static DetailPrototype[] BuildPrototypes(DetailSpec[] specs)
        {
            var prototypes = new DetailPrototype[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                if (s.IsMesh)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(s.Path);
                    if (prefab == null) throw new System.Exception($"Missing detail prefab: {s.Path}");
                    prototypes[i] = new DetailPrototype
                    {
                        usePrototypeMesh = true,
                        prototype = prefab,
                        useInstancing = true,
                        renderMode = DetailRenderMode.VertexLit,
                        minWidth = s.MinWidth,
                        maxWidth = s.MaxWidth,
                        minHeight = s.MinHeight,
                        maxHeight = s.MaxHeight,
                        healthyColor = s.HealthyColor,
                        dryColor = s.DryColor,
                        noiseSpread = 0.25f,
                        alignToGround = 0.65f,
                        positionJitter = 0.85f,
                    };
                }
                else
                {
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(s.Path);
                    if (tex == null) throw new System.Exception($"Missing detail texture: {s.Path}");
                    prototypes[i] = new DetailPrototype
                    {
                        usePrototypeMesh = false,
                        prototypeTexture = tex,
                        renderMode = DetailRenderMode.GrassBillboard,
                        minWidth = s.MinWidth,
                        maxWidth = s.MaxWidth,
                        minHeight = s.MinHeight,
                        maxHeight = s.MaxHeight,
                        healthyColor = s.HealthyColor,
                        dryColor = s.DryColor,
                        noiseSpread = 0.25f,
                    };
                }
            }
            return prototypes;
        }

        static string PopulateSingleTile(int tx, int tz, int seed, DetailPrototype[] prototypes, out int paintedCells)
        {
            string dataPath = TileWorldGenerator.GetTileDataPath(tx, tz);
            string scenePath = TileWorldGenerator.GetTileScenePath(tx, tz);
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
            float originX = TileWorldGenerator.GridOriginX + tx * TileWorldGenerator.TileSizeXZ;
            float originZ = TileWorldGenerator.GridOriginZ + tz * TileWorldGenerator.TileSizeXZ;

            // Open additive scene to collect canyon rock positions & configure Terrain detail distance/density
            var sc = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            Terrain tileTerrain = null;
            var canyonRockAnchors = new List<Vector2>(200);
            bool isCanyon = (tx == 3 && tz <= 2);

            foreach (var root in sc.GetRootGameObjects())
            {
                if (tileTerrain == null) tileTerrain = root.GetComponent<Terrain>();
                if (isCanyon && root.name.StartsWith("TileProps_"))
                {
                    var tr = root.transform;
                    for (int i = 0; i < tr.childCount; i++)
                    {
                        var child = tr.GetChild(i);
                        string n = child.name;
                        if (n.Contains("Rock") || n.Contains("rock") || n.Contains("cracked"))
                            canyonRockAnchors.Add(new Vector2(child.position.x, child.position.z));
                    }
                }
            }

            // Configure mobile-friendly outer tile detail settings (preserves heights, alphamaps & trees!)
            td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            td.SetDetailResolution(256, 32);
            td.detailPrototypes = prototypes;
            td.wavingGrassStrength = 0.35f;
            td.wavingGrassSpeed = 0.35f;
            td.wavingGrassAmount = 0.25f;
            td.wavingGrassTint = isCanyon ? new Color(0.78f, 0.68f, 0.50f, 1f) : new Color(0.76f, 0.84f, 0.68f, 1f);

            int dw = td.detailWidth;
            int dh = td.detailHeight;
            int pCount = prototypes.Length;
            var layers = new int[pCount][,];
            for (int p = 0; p < pCount; p++)
                layers[p] = new int[dh, dw];

            // Build fast boolean proximity grid for canyon boulders/driftwood so dry scrub hugs landmarks tightly!
            bool[,] nearCanyonProp = null;
            if (isCanyon && canyonRockAnchors.Count > 0)
            {
                nearCanyonProp = new bool[dh, dw];
                float cellMeters = TileWorldGenerator.TileSizeXZ / dw;
                int radCells = Mathf.CeilToInt(11.5f / cellMeters);
                foreach (var pos in canyonRockAnchors)
                {
                    int cx = Mathf.FloorToInt(((pos.x - originX) / TileWorldGenerator.TileSizeXZ) * dw);
                    int cz = Mathf.FloorToInt(((pos.y - originZ) / TileWorldGenerator.TileSizeXZ) * dh);
                    for (int dz = -radCells; dz <= radCells; dz++)
                    {
                        int zz = cz + dz;
                        if (zz < 0 || zz >= dh) continue;
                        for (int dx = -radCells; dx <= radCells; dx++)
                        {
                            int xx = cx + dx;
                            if (xx < 0 || xx >= dw) continue;
                            if (dx * dx + dz * dz <= radCells * radCells)
                                nearCanyonProp[zz, xx] = true;
                        }
                    }
                }
            }

            int aw = td.alphamapWidth;
            int ah = td.alphamapHeight;
            float[,,] alphamaps = td.GetAlphamaps(0, 0, aw, ah);

            var rng = new System.Random(seed);
            float ox1 = (float)(rng.NextDouble() * 1500.0 + 100.0);
            float oz1 = (float)(rng.NextDouble() * 1500.0 + 100.0);
            float ox2 = (float)(rng.NextDouble() * 1500.0 + 100.0);
            float oz2 = (float)(rng.NextDouble() * 1500.0 + 100.0);

            bool isRainforest = (tx == 0 && tz <= 2);
            bool isPineLake   = (tx == 2 && tz == 2);
            bool isMeadow     = (tx == 2 && tz <= 1);
            bool isAlpine     = (tz == 3 || (tx == 1 && tz == 2));
            bool isDelta      = (tx == 1 && tz == 0);
            float waterY      = isPineLake ? OuterTileWaterGenerator.PineLakeWaterY : OuterTileWaterGenerator.OceanWaterY;

            paintedCells = 0;
            int grassCells = 0, flowerCells = 0, scrubCells = 0, fernCells = 0;

            for (int zi = 0; zi < dh; zi++)
            {
                float v = (zi + 0.5f) / dh;
                float wz = originZ + v * TileWorldGenerator.TileSizeXZ;
                for (int xi = 0; xi < dw; xi++)
                {
                    float u = (xi + 0.5f) / dw;
                    float wx = originX + u * TileWorldGenerator.TileSizeXZ;

                    float wy = td.GetInterpolatedHeight(u, v);
                    float slope = td.GetSteepness(u, v);
                    if (wy < waterY + 0.25f || slope > 28f) continue;

                    int ax = Mathf.Clamp(Mathf.FloorToInt(u * aw), 0, aw - 1);
                    int az = Mathf.Clamp(Mathf.FloorToInt(v * ah), 0, ah - 1);
                    float sandW = alphamaps[az, ax, 1];
                    float rockW = alphamaps[az, ax, 2];
                    float snowW = alphamaps[az, ax, 3];

                    // Keep future Block 8 highway centerlines clean
                    if (IsHighwayCenter(wx, wz)) continue;

                    float nBroad = Mathf.PerlinNoise(wx * 0.014f + ox1, wz * 0.014f + oz1);
                    float nFine  = Mathf.PerlinNoise(wx * 0.052f + ox2, wz * 0.052f + oz2);

                    bool wrote = false;

                    if (isCanyon)
                    {
                        // East Red-Rock Canyon: ZERO green grass or flowers on open sand!
                        // Paint ONLY warm straw/dry-tan Grass_DryScrub (proto 2) tucked around boulders, mesa aprons & rocky ledges.
                        if (snowW > 0.15f || wy > 80f) continue;
                        bool nearProp = nearCanyonProp != null && nearCanyonProp[zi, xi];
                        bool cliffApron = (rockW >= 0.14f && rockW <= 0.72f) || (sandW > 0.15f && sandW < 0.72f && slope >= 6.5f);
                        if (!nearProp && !cliffApron) continue;

                        if (nearProp && nFine > 0.34f)
                        {
                            layers[2][zi, xi] = nFine > 0.68f ? 3 : 2;
                            scrubCells++; wrote = true;
                        }
                        else if (cliffApron && nBroad > 0.48f && nFine > 0.45f)
                        {
                            layers[2][zi, xi] = nFine > 0.74f ? 2 : 1;
                            scrubCells++; wrote = true;
                        }
                    }
                    else if (isPineLake)
                    {
                        // Pine Lake: 0 grass on steep cliff walls (>28 deg already excluded) or open water.
                        // Tall shore reeds edging the 2 sandy ramps + mossy plateau grass crowning the upper cliff rim.
                        if (snowW > 0.15f || wy > 76f || rockW > 0.60f) continue;
                        bool onRamp = TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 0f);
                        bool onRampEdge = !onRamp && TileWorldGenerator.IsOnPineLakeRamp(wx, wz, 12f);

                        if (wy < 22.8f)
                        {
                            // Shore reeds strictly along beach/ramp edges (leave inner sandy driving lane clear!)
                            if (onRampEdge && sandW < 0.72f && nFine > 0.35f)
                            {
                                layers[1][zi, xi] = nFine > 0.68f ? 3 : 2;
                                grassCells++; wrote = true;
                            }
                        }
                        else if (!onRamp && sandW <= 0.45f)
                        {
                            // Mossy pine-plateau grass framing the upper cliff rim
                            if (nBroad > 0.24f)
                            {
                                int cnt = nBroad > 0.64f ? 3 : (nBroad > 0.42f ? 2 : 1);
                                layers[nFine > 0.55f ? 1 : 0][zi, xi] = cnt;
                                grassCells++; wrote = true;
                            }
                        }
                    }
                    else if (isRainforest)
                    {
                        // West Rainforest: lush tall green grass + sparse Fern_A / Bush_B in damp hollows (0 bright flowers!)
                        if (sandW > 0.45f || rockW > 0.58f || snowW > 0.15f || wy > 72f) continue;
                        if (nBroad > 0.18f)
                        {
                            int cnt = nBroad > 0.68f ? 4 : (nBroad > 0.44f ? 3 : 2);
                            layers[nFine > 0.45f ? 1 : 0][zi, xi] = cnt;
                            grassCells++; wrote = true;

                            // Sparse GPU-instanced 3D ferns/bushes tucked into forested hollows
                            if (wy < 54f && nBroad > 0.58f && nFine > 0.78f && rng.NextDouble() < 0.35)
                            {
                                layers[rng.NextDouble() < 0.68 ? 9 : 10][zi, xi] = 1;
                                fernCells++;
                            }
                        }
                    }
                    else if (isMeadow)
                    {
                        // East Rolling Meadows: lush grass drifts + tasteful small wildflower clusters framing groves
                        if (sandW > 0.45f || rockW > 0.55f || snowW > 0.15f || wy > 68f) continue;
                        if (nBroad > 0.14f)
                        {
                            int cnt = nBroad > 0.62f ? 5 : (nBroad > 0.36f ? 4 : 3);
                            layers[nFine > 0.58f ? 1 : 0][zi, xi] = cnt;
                            grassCells++; wrote = true;

                            // Tasteful wildflower clusters (lighter than MainTerrain's hero Flower Garden)
                            float fPatch = Mathf.PerlinNoise(wx * 0.028f + ox2 * 0.7f, wz * 0.028f + oz1 * 0.7f);
                            if (fPatch > 0.64f && nFine > 0.46f)
                            {
                                int flIdx = 3 + (Mathf.FloorToInt((wx * 0.015f + wz * 0.015f + 100f)) % 6);
                                layers[flIdx][zi, xi] = fPatch > 0.76f ? 3 : 2;
                                flowerCells++;
                            }
                        }
                    }
                    else if (isAlpine)
                    {
                        // North Alpine & Headwaters: short hardy grass strictly below snow (Layer_Snow < 0.15, worldY < 75 m)
                        if (snowW >= 0.15f || wy >= 75f || sandW > 0.45f || rockW > 0.58f) continue;
                        if (nBroad > 0.32f && nFine > 0.34f)
                        {
                            layers[0][zi, xi] = nBroad > 0.65f ? 3 : (nBroad > 0.48f ? 2 : 1);
                            grassCells++; wrote = true;
                        }
                    }
                    else if (isDelta)
                    {
                        // South Delta & Coast: lush inland grass stopping cleanly where beach sand starts (Layer_Sand > 0.45)
                        if (sandW > 0.45f || rockW > 0.55f || wy < 15.6f) continue;
                        if (nBroad > 0.22f)
                        {
                            int cnt = nBroad > 0.62f ? 3 : 2;
                            layers[nFine > 0.52f ? 1 : 0][zi, xi] = cnt;
                            grassCells++; wrote = true;
                        }
                    }

                    if (wrote) paintedCells++;
                }
            }

            for (int p = 0; p < pCount; p++)
                td.SetDetailLayer(0, 0, p, layers[p]);

            EditorUtility.SetDirty(td);

            if (tileTerrain != null)
            {
                tileTerrain.detailObjectDistance = 85f;
                tileTerrain.detailObjectDensity = 0.72f;
                tileTerrain.Flush();
                EditorUtility.SetDirty(tileTerrain);
            }

            EditorSceneManager.MarkSceneDirty(sc);
            EditorSceneManager.SaveScene(sc);
            EditorSceneManager.CloseScene(sc, removeScene: true);

            return $"  Tile_{tx}_{tz}: painted={paintedCells,5} (grass={grassCells,5}, flowers={flowerCells,4}, dryScrub={scrubCells,4}, ferns3D={fernCells,3})";
        }

        static bool IsHighwayCenter(float wx, float wz)
        {
            if (wx > 465f && wx < 2380f)
            {
                float ewZ = -10f + Mathf.Sin(wx * 0.0021f) * 82f;
                if (Mathf.Abs(wz - ewZ) < 11f) return true;
            }
            if (wx < -465f && wx > -1350f)
            {
                float wZ = -180f + Mathf.Sin(wx * 0.0025f) * 85f;
                if (Mathf.Abs(wz - wZ) < 11f) return true;
            }
            if (wx > 1540f && wx < 2280f && wz > -760f && wz < 1740f)
            {
                float canyonX = 1910f + Mathf.Sin(wz * 0.0024f) * 245f + Mathf.Cos(wz * 0.0052f) * 85f;
                if (Mathf.Abs(wx - canyonX) < 14f) return true;
            }
            return false;
        }
    }
}

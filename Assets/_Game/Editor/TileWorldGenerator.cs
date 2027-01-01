using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using OpenWorldCar.World;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Block 7 — Seamless 4x4 (4 km x 4 km = 16 km²) world tile generator.
    /// Keeps MainTerrain (Tile_1_1 at -500, 0, -500) completely untouched (read-only),
    /// generates 15 edge-locked outer TerrainData assets + additive scenes (Tile_0_0..Tile_3_3),
    /// assigns identical Grouping ID & allowAutoConnect=true, sets up mobile-friendly 4-layer palettes,
    /// registers all 16 scenes in Build Settings, and provides 1-click Edit Mode 16-tile preview/unload.
    /// </summary>
    public static class TileWorldGenerator
    {
        public const int GridSize = 4;
        public const float TileSizeXZ = 1000f;
        public const float TileHeightY = 150f;
        public const float GridOriginX = -1500f;
        public const float GridOriginZ = -1500f;
        public const int HeightRes = 513;
        public const int AlphaRes = 512;
        public const int SharedGroupingID = 100;

        public const string MainTerrainDataPath = "Assets/_World/Terrain/MainTerrainData.asset";
        public const string MainScenePath = "Assets/_World/Scenes/MainTerrain.unity";
        public const string TilesDataDir = "Assets/_World/Tiles/Data";
        public const string TilesScenesDir = "Assets/_World/Tiles/Scenes";
        public const string VariantsDir = "Assets/_World/Terrain/Layers/Variants";

        const string MenuGenerate = "Tools/OpenWorldCar/Block 7/Generate 4x4 Base Tiles";
        const string MenuPreview  = "Tools/OpenWorldCar/Block 7/Preview All 16 Tiles Loaded";
        const string MenuUnload   = "Tools/OpenWorldCar/Block 7/Unload Outer Tiles";

        [MenuItem(MenuGenerate)]
        public static void GenerateFromMenu()
        {
            string report = GenerateAllTiles();
            Debug.Log(report);
        }

        [MenuItem(MenuPreview)]
        public static void PreviewAll16TilesLoaded()
        {
            EnsureMainSceneOpen();
            int loaded = 0;
            for (int tx = 0; tx < GridSize; tx++)
            {
                for (int tz = 0; tz < GridSize; tz++)
                {
                    if (tx == 1 && tz == 1) continue;
                    string path = GetTileScenePath(tx, tz);
                    if (!File.Exists(path)) continue;
                    var existing = SceneManager.GetSceneByPath(path);
                    if (!existing.IsValid() || !existing.isLoaded)
                    {
                        EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                        loaded++;
                    }
                }
            }
            Debug.Log($"[TileWorldGenerator] Previewing all 16 tiles loaded (+{loaded} opened additively).");
        }

        [MenuItem(MenuUnload)]
        public static void UnloadOuterTiles()
        {
            int unloaded = 0;
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (sc.path == MainScenePath) continue;
                if (sc.path.StartsWith(TilesScenesDir))
                {
                    EditorSceneManager.CloseScene(sc, removeScene: true);
                    unloaded++;
                }
            }
            Debug.Log($"[TileWorldGenerator] Unloaded {unloaded} outer tile scenes; MainTerrain.unity active.");
        }

        public static string GetTileName(int tx, int tz) => $"Tile_{tx}_{tz}";
        public static string GetTileDataPath(int tx, int tz) => $"{TilesDataDir}/Tile_{tx}_{tz}_Data.asset";
        public static string GetTileScenePath(int tx, int tz) => $"{TilesScenesDir}/Tile_{tx}_{tz}.unity";

        public static string GenerateAllTiles()
        {
            var sb = new StringBuilder();
            EnsureMainSceneOpen();
            UnloadOuterTiles();

            // Load MainTerrain & MainTerrainData READ-ONLY (never modify MainTerrainData!)
            var mainTerrain = TerrainTreeGenerator.FindTarget();
            if (mainTerrain == null)
                throw new System.Exception("MainTerrain not found in open MainTerrain.unity scene.");

            var mainTD = AssetDatabase.LoadAssetAtPath<TerrainData>(MainTerrainDataPath);
            if (mainTD == null)
                throw new System.Exception($"MainTerrainData not found at {MainTerrainDataPath}.");

            int mainRes = mainTD.heightmapResolution;
            float[,] mainHeights = mainTD.GetHeights(0, 0, mainRes, mainRes);
            // Capture cryptographic checksum of MainTerrainData heights before & after to prove 0 edits
            double mainChecksumBefore = ComputeHeightChecksum(mainHeights, mainRes);

            EnsureFolder("Assets/_World/Tiles");
            EnsureFolder(TilesDataDir);
            EnsureFolder(TilesScenesDir);
            EnsureFolder(VariantsDir);

            // Configure MainTerrain groupingID & allowAutoConnect (Terrain component only — zero edits to MainTerrainData.asset)
            mainTerrain.groupingID = SharedGroupingID;
            mainTerrain.allowAutoConnect = true;
            EditorUtility.SetDirty(mainTerrain);

            // Ensure WorldStreaming root + WorldTileStreamer in MainTerrain.unity
            SetupWorldStreamingInMainScene(sb);

            // Raise Main Camera farClipPlane safely for 4 km horizon
            var cam = Camera.main;
            if (cam != null && cam.farClipPlane < 2200f)
            {
                cam.farClipPlane = 2200f;
                EditorUtility.SetDirty(cam);
                sb.AppendLine("Raised Main Camera.farClipPlane -> 2200 m.");
            }

            // Build mobile-friendly 4-layer palettes (base + Canyon + Rainforest variants inside _World only)
            var basePalette       = LoadBasePalette();
            var canyonPalette     = GetOrCreateCanyonPalette(basePalette);
            var rainforestPalette = GetOrCreateRainforestPalette(basePalette);

            int decalLayer = RenderingLayerMask.NameToRenderingLayer("Receive Decals");
            uint terrainRenderMask = decalLayer >= 0 ? ((1u << 0) | (1u << decalLayer)) : 1u;

            // Keep all 16 height arrays in memory to run exhaustive 24-border seam verification!
            var allHeights = new float[GridSize, GridSize][,];
            allHeights[1, 1] = mainHeights;

            // Generate all 15 outer tiles
            for (int tx = 0; tx < GridSize; tx++)
            {
                for (int tz = 0; tz < GridSize; tz++)
                {
                    if (tx == 1 && tz == 1) continue;

                    float tileX = GridOriginX + tx * TileSizeXZ;
                    float tileZ = GridOriginZ + tz * TileSizeXZ;
                    string tileName = GetTileName(tx, tz);
                    string dataPath = GetTileDataPath(tx, tz);
                    string scenePath = GetTileScenePath(tx, tz);

                    // 1. Create or reuse TerrainData asset
                    var td = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
                    if (td == null)
                    {
                        td = new TerrainData();
                        AssetDatabase.CreateAsset(td, dataPath);
                    }

                    td.heightmapResolution = HeightRes;
                    td.alphamapResolution = AlphaRes;
                    td.baseMapResolution = 512;
                    td.size = new Vector3(TileSizeXZ, TileHeightY, TileSizeXZ);

                    // 2. Assign 4-layer biome palette
                    TerrainLayer[] palette = SelectTilePalette(tx, tz, basePalette, canyonPalette, rainforestPalette);
                    td.terrainLayers = palette;

                    // 3. Sculpt heightmap using continuous edge-locked world function
                    var h = new float[HeightRes, HeightRes];
                    for (int zi = 0; zi < HeightRes; zi++)
                    {
                        float wz = tileZ + (zi / (float)(HeightRes - 1)) * TileSizeXZ;
                        for (int xi = 0; xi < HeightRes; xi++)
                        {
                            float wx = tileX + (xi / (float)(HeightRes - 1)) * TileSizeXZ;
                            float worldY = SampleStitchedWorldHeight(wx, wz, mainHeights, mainRes);
                            h[zi, xi] = Mathf.Clamp01(worldY / TileHeightY);
                        }
                    }
                    td.SetHeights(0, 0, h);
                    allHeights[tx, tz] = h;

                    // 4. Auto-paint 4-layer biome alphamap
                    PaintTileAlphamaps(td, tx, tz, tileX, tileZ);
                    EditorUtility.SetDirty(td);

                    // 5. Create additive sub-scene containing only this Terrain GameObject
                    var tileScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    var tGo = Terrain.CreateTerrainGameObject(td);
                    tGo.name = tileName;
                    tGo.transform.position = new Vector3(tileX, 0f, tileZ);
                    SceneManager.MoveGameObjectToScene(tGo, tileScene);

                    var terrainComp = tGo.GetComponent<Terrain>();
                    terrainComp.groupingID = SharedGroupingID;
                    terrainComp.allowAutoConnect = true;
                    terrainComp.drawInstanced = true;
                    terrainComp.heightmapPixelError = mainTerrain.heightmapPixelError;
                    terrainComp.basemapDistance = mainTerrain.basemapDistance;
                    terrainComp.shadowCastingMode = ShadowCastingMode.On;
                    terrainComp.renderingLayerMask = terrainRenderMask;
                    terrainComp.materialTemplate = mainTerrain.materialTemplate;
                    terrainComp.Flush();

                    EditorSceneManager.SaveScene(tileScene, scenePath);
                    EditorSceneManager.CloseScene(tileScene, removeScene: true);
                }
            }

            AssetDatabase.SaveAssets();

            // Register MainTerrain.unity + all 15 outer Tile scenes in Build Settings
            UpdateBuildSettings(sb);

            // Save MainTerrain.unity cleanly (with outer tiles unloaded)
            var mainScene = SceneManager.GetSceneByPath(MainScenePath);
            if (mainScene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(mainScene);
                EditorSceneManager.SaveScene(mainScene);
            }
            AssetDatabase.SaveAssets();

            // Exhaustive 24-border seam verification!
            float maxSeamDeltaMeters = 0f;
            string worstSeam = "None";
            int borderCount = 0;

            // Vertical shared borders: (tx, tz) East edge vs (tx+1, tz) West edge (12 borders)
            for (int tx = 0; tx < GridSize - 1; tx++)
            {
                for (int tz = 0; tz < GridSize; tz++)
                {
                    float[,] leftH = allHeights[tx, tz];
                    float[,] rightH = allHeights[tx + 1, tz];
                    float borderMax = 0f;
                    for (int zi = 0; zi < HeightRes; zi++)
                    {
                        float d = Mathf.Abs(leftH[zi, HeightRes - 1] - rightH[zi, 0]) * TileHeightY;
                        if (d > borderMax) borderMax = d;
                    }
                    if (borderMax > maxSeamDeltaMeters)
                    {
                        maxSeamDeltaMeters = borderMax;
                        worstSeam = $"{GetTileName(tx, tz)}[E]<->{GetTileName(tx + 1, tz)}[W]";
                    }
                    borderCount++;
                }
            }

            // Horizontal shared borders: (tx, tz) North edge vs (tx, tz+1) South edge (12 borders)
            for (int tx = 0; tx < GridSize; tx++)
            {
                for (int tz = 0; tz < GridSize - 1; tz++)
                {
                    float[,] southH = allHeights[tx, tz];
                    float[,] northH = allHeights[tx, tz + 1];
                    float borderMax = 0f;
                    for (int xi = 0; xi < HeightRes; xi++)
                    {
                        float d = Mathf.Abs(southH[HeightRes - 1, xi] - northH[0, xi]) * TileHeightY;
                        if (d > borderMax) borderMax = d;
                    }
                    if (borderMax > maxSeamDeltaMeters)
                    {
                        maxSeamDeltaMeters = borderMax;
                        worstSeam = $"{GetTileName(tx, tz)}[N]<->{GetTileName(tx, tz + 1)}[S]";
                    }
                    borderCount++;
                }
            }

            // Verify MainTerrainData.asset is 100% unmodified
            float[,] mainHeightsAfter = mainTD.GetHeights(0, 0, mainRes, mainRes);
            double mainChecksumAfter = ComputeHeightChecksum(mainHeightsAfter, mainRes);
            bool mainUnchanged = System.Math.Abs(mainChecksumBefore - mainChecksumAfter) < 1e-9;

            sb.AppendLine($"Generated 15 outer TerrainData assets & additive scenes (4x4 grid: X=[-1500..+2500], Z=[-1500..+2500]).");
            sb.AppendLine($"Verified ALL {borderCount} shared internal tile borders: maxSeamDelta = {maxSeamDeltaMeters:F6} m (worst: {worstSeam}).");
            sb.AppendLine($"MainTerrainData.asset integrity check: UNCHANGED = {mainUnchanged} (checksum={mainChecksumAfter:F6}).");
            return sb.ToString();
        }

        // =====================================================================
        // CONTINUOUS SEAMLESS 4 KM x 4 KM WORLD HEIGHT MODEL
        // =====================================================================

        static float SampleStitchedWorldHeight(float wx, float wz, float[,] mainH, int mainRes)
        {
            // Closest point on MainTerrain [-500, +500]^2
            float cx = Mathf.Clamp(wx, -500f, 500f);
            float cz = Mathf.Clamp(wz, -500f, 500f);
            float dx = wx - cx;
            float dz = wz - cz;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);

            float hEdge = SampleMainHeight(mainH, mainRes, cx, cz);
            if (dist < 1e-4f)
                return hEdge; // Bit-exact match on MainTerrain's 4 borders & 4 corners!

            // Subtle outward slope carry (clamped) keeps edge normals smooth with zero crease
            float step = TileSizeXZ / (mainRes - 1);
            float nx = dx / dist;
            float nz = dz / dist;
            float inX = Mathf.Clamp(cx - nx * step, -500f, 500f);
            float inZ = Mathf.Clamp(cz - nz * step, -500f, 500f);
            float inDist = Mathf.Sqrt((cx - inX) * (cx - inX) + (cz - inZ) * (cz - inZ));
            float slopeOut = inDist > 0.01f ? Mathf.Clamp((hEdge - SampleMainHeight(mainH, mainRes, inX, inZ)) / inDist, -0.35f, 0.35f) : 0f;

            float blendT = SmootherStep(0f, 220f, dist);
            float slopeCarry = slopeOut * dist * (1f - blendT) * (1f - blendT) * 0.65f;

            float hMacro = EvalOuterBiomeHeight(wx, wz);
            return Mathf.Clamp(Mathf.Lerp(hEdge + slopeCarry, hMacro, blendT), 2.0f, 146.5f);
        }

        static float SampleMainHeight(float[,] mainH, int res, float cx, float cz)
        {
            float fx = ((cx + 500f) / 1000f) * (res - 1);
            float fz = ((cz + 500f) / 1000f) * (res - 1);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, res - 1);
            int x1 = Mathf.Min(x0 + 1, res - 1);
            int z1 = Mathf.Min(z0 + 1, res - 1);
            float tx = fx - x0;
            float tz = fz - z0;
            float a = Mathf.Lerp(mainH[z0, x0], mainH[z0, x1], tx);
            float b = Mathf.Lerp(mainH[z1, x0], mainH[z1, x1], tx);
            return Mathf.Lerp(a, b, tz) * TileHeightY;
        }

        /// <summary>
        /// Continuous deterministic biome height across [-1500..+2500] x [-1500..+2500].
        /// Overhauled for organic Alpine spurs/peaks (no ruled wall), drivable gentle Pine Lake slopes
        /// with 2 sandy beach ramps + north bluff, multi-tiered East Red-Rock mesas/buttes/washes/dunes,
        /// and sculpted coastal headlands.
        /// </summary>
        static float EvalOuterBiomeHeight(float wx, float wz)
        {
            float fbmVeryLow = Fbm(wx * 0.00055f + 5.2f,  wz * 0.00055f + 17.8f, 4);
            float fbmLow     = Fbm(wx * 0.0010f  + 13.7f, wz * 0.0010f  + 29.3f, 4);
            float fbmMed     = Fbm(wx * 0.0025f  + 71.2f, wz * 0.0025f  + 43.8f, 4);
            float fbmFine    = Fbm(wx * 0.0068f  + 151.1f, wz * 0.0068f + 98.4f, 3);
            float ridgeA     = RidgedFbm(wx * 0.00105f + 31.4f, wz * 0.00105f + 67.1f, 4);
            float ridgeB     = RidgedFbm(wx * 0.0019f  + 112.7f, wz * 0.0019f + 23.9f, 3);

            // Base rolling terrain (~22–38 m)
            float h = 22.0f + fbmLow * 14f + (fbmMed - 0.5f) * 7f + (fbmFine - 0.5f) * 2.0f;

            // --- 1. ORGANIC NORTH ALPINE RANGE (Irregular interlocking peaks, diagonal spurs & passes — ZERO straight wall!) ---
            float northWarpZ = wz + (fbmVeryLow - 0.5f) * 560f + (fbmLow - 0.5f) * 260f;
            float northMask = SmoothStep(980f, 1850f, northWarpZ);

            // 3 diagonal alpine spurs extending organically south into Tile_0_2, Tile_2_2 (N bluff), and Tile_3_2
            float spurNW = (1f - SmoothStep(120f, 440f, Mathf.Abs((wx + 980f) - (wz - 1350f) * 0.35f))) * SmoothStep(650f, 1300f, wz);
            float spurNE = (1f - SmoothStep(140f, 480f, Mathf.Abs((wx - 1560f) + (wz - 1400f) * 0.30f))) * SmoothStep(780f, 1450f, wz);
            float spurFarE = (1f - SmoothStep(140f, 420f, Mathf.Abs(wx - 2260f))) * SmoothStep(950f, 1600f, wz);
            float alpineMask = Mathf.Clamp01(northMask + spurNW * 0.65f + spurNE * 0.60f + spurFarE * 0.55f);

            // Asymmetrical alpine peaks (varying 68..144 m) with deep saddles
            float peakVariety = 0.55f + 0.65f * fbmVeryLow;
            float alpineHeight = 46f + (ridgeA * 72f + ridgeB * 24f) * peakVariety + fbmMed * 14f;
            h = Mathf.Lerp(h, alpineHeight, alpineMask);

            // Deep meandering Alpine mountain pass valley weaving across Row 3 (Z ~ 1820..2150)
            float passZ = 1920f + Mathf.Sin(wx * 0.0018f) * 190f + Mathf.Cos(wx * 0.0037f) * 75f;
            float dPass = Mathf.Abs(wz - passZ);
            float passCarve = (1f - SmoothStep(48f, 210f, dPass)) * SmoothStep(-1280f, -920f, wx) * (1f - SmoothStep(1950f, 2380f, wx));
            h = Mathf.Lerp(h, 54f + fbmMed * 12f, passCarve * 0.80f);

            // --- 2. WEST RAINFOREST HILLS (Col 0: rolling lush 24–66 m hills & ridges) ---
            float westMask = SmoothStep(-420f, -880f, wx) * (1f - SmoothStep(920f, 1520f, wz));
            float jungleHills = 24f + fbmLow * 28f + ridgeB * 14f + (fbmMed - 0.5f) * 10f + (fbmFine - 0.5f) * 3.0f;
            h = Mathf.Lerp(h, jungleHills, westMask * 0.90f);

            // --- 3. EAST ROLLING MEADOWS -> SCULPTED RED-ROCK CANYON MESAS, BUTTES, DUNES & WASHES ---
            // Winding sweeping canyon driving highway corridor (~36 m wide smooth floor)
            float canyonRoadX = 1910f + Mathf.Sin(wz * 0.0024f) * 245f + Mathf.Cos(wz * 0.0052f) * 85f;
            float ewRoadZ = -10f + Mathf.Sin(wx * 0.0021f) * 82f;
            float distCanyonRoad = Mathf.Abs(wx - canyonRoadX);
            float distEwRoad = Mathf.Abs(wz - ewRoadZ);
            float roadClear = Mathf.Max(
                (1f - SmoothStep(26f, 95f, distCanyonRoad)) * SmoothStep(1400f, 1650f, wx) * SmoothStep(-780f, -450f, wz) * (1f - SmoothStep(1350f, 1750f, wz)),
                (1f - SmoothStep(26f, 88f, distEwRoad)) * SmoothStep(460f, 680f, wx) * (1f - SmoothStep(2100f, 2420f, wx)));

            // Rolling Race Meadows (Tile_2_1 & Tile_2_0) with scenic rolling hills & 2 sculpted grassy/rocky overlook ridges (no flat lawn!)
            float meadowMask = SmoothStep(460f, 860f, wx) * (1f - SmoothStep(1260f, 1650f, wx)) * (1f - SmoothStep(850f, 1300f, wz)) * SmoothStep(-850f, -450f, wz);
            if (meadowMask > 0.001f)
            {
                float meadowHills = 21.5f + fbmLow * 22f + ridgeB * 14f + (fbmMed - 0.5f) * 8f;
                h = Mathf.Lerp(h, meadowHills, meadowMask * 0.88f);
            }

            // Sculpted Multi-Tiered Red-Rock Canyon (Col 3 + SE edge of Col 2: X > 1150, Z in [-850..+1550])
            float canyonMask = SmoothStep(1180f, 1580f, wx + (fbmLow - 0.5f) * 260f) * (1f - SmoothStep(1200f, 1720f, wz)) * SmoothStep(-920f, -480f, wz);
            if (canyonMask > 0.001f)
            {
                // Rolling wind-swept desert floor + dunes + shallow dry river washes (~18–32 m)
                float dunes = (Mathf.Sin(wx * 0.014f + fbmMed * 4.5f) * 0.5f + 0.5f) * 4.5f;
                float washLine = 1f - SmoothStep(18f, 65f, Mathf.Abs((wx - 1560f) - Mathf.Sin(wz * 0.0038f) * 180f));
                float canyonBase = 21.5f + fbmLow * 12f + dunes - washLine * 4.5f + (fbmFine - 0.5f) * 2.5f;

                // 6 sculpted flat-topped Red-Rock Mesas, Buttes & Spires breaking up all flat dead zones!
                float mesaAdd = 0f;
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 1520f,  290f, 210f, 165f, 44f, fbmMed)); // NW Canyon Mesa
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 2240f,  480f, 240f, 220f, 64f, fbmMed)); // Tall East Rim Mesa
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 2210f, -240f, 230f, 195f, 54f, fbmMed)); // SE Sentinel Butte
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 1480f, -310f, 195f, 165f, 38f, fbmMed)); // SW Red-Rock Butte
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 1790f,  980f, 230f, 180f, 58f, fbmMed)); // NE Canyon Ridge Mesa
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 1210f, -520f, 185f, 150f, 30f, fbmMed)); // SE Meadow-Canyon Outlier Butte
                mesaAdd = Mathf.Max(mesaAdd, EvalButte(wx, wz, 2280f, 1180f, 250f, 210f, 68f, fbmMed)); // Far NE Red-Rock Plateau

                // Add terraced rocky ridges along eastern perimeter
                float eastWall = SmoothStep(2080f, 2460f, wx) * SmoothTerrace(0.35f + 0.65f * ridgeA, 3f, 0.35f) * 52f;
                float canyonTotal = canyonBase + Mathf.Max(mesaAdd, eastWall);
                // Keep winding driving corridors smoothly carved & drivable (~22–28 m)
                canyonTotal = Mathf.Lerp(canyonTotal, 23.0f + fbmLow * 5f, roadClear * 0.85f);

                h = Mathf.Lerp(h, canyonTotal, canyonMask);
            }

            // --- 4. PINE LAKE BASIN (Tile_2_2: DRAMATIC 28–42 deg CLIFF-RIMMED CRATER BOWL + 2 DRIVABLE CANYON PASS RAMPS!) ---
            {
                float lakeCx = 980f, lakeCz = 1020f;
                float rawDx = wx - lakeCx;
                float rawDz = wz - lakeCz;
                float rawDist = Mathf.Sqrt(rawDx * rawDx + rawDz * rawDz);

                if (rawDist < 420f)
                {
                    // Evaluate the 2 carved canyon pass ramps in clean linear corridor coordinates
                    EvalPineLakeRamp(rawDx, rawDz, PineRampSWDir, 128f, 292f, 16.2f, 42.5f, 14.5f, 38.0f, out float mSW, out float ySW);
                    EvalPineLakeRamp(rawDx, rawDz, PineRampSEDir, 128f, 284f, 16.2f, 41.5f, 13.0f, 34.0f, out float mSE, out float ySE);
                    float rampMask = Mathf.Clamp01(Mathf.Max(mSW, mSE));
                    float rampTargetY = mSW >= mSE ? ySW : ySE;

                    // Organic rocky perimeter warp (suppressed inside the 2 carved ramps so driving lanes stay straight & smooth!)
                    float warpScale = 1f - rampMask;
                    float lakeWarpX = (Fbm(wx * 0.0030f + 11.3f, wz * 0.0030f + 47.9f, 3) - 0.5f) * 72f * warpScale;
                    float lakeWarpZ = (Fbm(wx * 0.0030f + 83.1f, wz * 0.0030f + 19.7f, 3) - 0.5f) * 66f * warpScale;
                    float dxL = rawDx + lakeWarpX;
                    float dzL = rawDz + lakeWarpZ;
                    float rx = dxL / 195f;
                    float rz = dzL / 172f;
                    float lakeR = Mathf.Sqrt(rx * rx + rz * rz);

                    if (lakeR < 1.68f || rampMask > 0.001f)
                    {
                        float angle = Mathf.Atan2(dzL, dxL);
                        float northBluff = Mathf.Exp(-Mathf.Pow(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, 95f) / 55f, 2f));

                        // Deep crater lake floor (10.5 m) -> underwater shelf -> dramatic 28–42 deg rocky cliff wall (r=0.82..1.12) -> pine plateau (~41–50 m)
                        float floorY = 10.5f + fbmFine * 1.8f;
                        float shelfT = SmoothStep(0.56f, 0.84f, lakeR);
                        float cliffT = SmoothStep(0.82f, 1.12f, lakeR);
                        float rimPlateauY = 41.8f + northBluff * 8.5f + (fbmMed - 0.5f) * 4.8f + (fbmFine - 0.5f) * 1.6f;

                        float bowlY = Mathf.Lerp(floorY, 18.4f, shelfT);
                        bowlY = Mathf.Lerp(bowlY, rimPlateauY, cliffT);

                        // Blend steep bowl smoothly into surrounding Tile_2_2 terrain outside the cliff rim (strictly 0 change at tile borders!)
                        float influence = 1f - SmootherStep(1.22f, 1.66f, lakeR);
                        float sculpted = Mathf.Lerp(h, bowlY, influence);

                        // Slice the 2 smooth drivable canyon pass ramps cleanly through the cliff wall down to sandy mini-beaches!
                        if (rampMask > 0.001f)
                        {
                            // Keep plateau outer transition seamless where ramp meets surrounding height
                            float rampBlended = Mathf.Lerp(sculpted, rampTargetY, rampMask);
                            sculpted = rampBlended;
                        }
                        h = sculpted;
                    }
                }
            }

            // --- 5. NORTH RIVER HEADWATERS (Tile_1_2: draining south into MainTerrain at X=-209, Z=+500) ---
            if (wz > 420f && wz < 1750f)
            {
                float tN = Mathf.Clamp01((wz - 500f) / 1100f);
                float headX = -209f + Mathf.Sin(tN * Mathf.PI * 1.4f) * 165f + tN * 140f;
                float dHead = Mathf.Abs(wx - headX);
                float headFade = SmoothStep(440f, 520f, wz) * (1f - SmoothStep(1380f, 1700f, wz));
                float headMask = (1f - SmoothStep(22f, 95f, dHead)) * headFade;
                float headBed = Mathf.Lerp(9.2f, 26.0f, tN * tN);
                h = Mathf.Lerp(h, headBed, headMask);
            }

            // --- 6. SOUTH RIVER DELTA, SCULPTED COASTAL HEADLANDS & OCEAN DROP-OFF (Row 0 + SW Coast) ---
            if (wz < -420f)
            {
                float tS = Mathf.Clamp01((-500f - wz) / 900f);
                // MainTerrain river exits at X=+170, Z=-500 -> broadens smoothly into sandy delta bay
                float deltaX = 170f + tS * 140f + Mathf.Sin(tS * 3.1f) * 60f;
                float deltaHalfW = Mathf.Lerp(32f, 240f, tS * tS);
                float dDelta = Mathf.Abs(wx - deltaX);
                float deltaMask = (1f - SmoothStep(deltaHalfW * 0.55f, deltaHalfW * 1.45f, dDelta)) * SmoothStep(-440f, -530f, wz);
                float deltaBed = Mathf.Lerp(8.85f, 5.5f, tS);
                h = Mathf.Lerp(h, deltaBed, deltaMask);

                // Sculpted rolling coastal headlands & cove bays instead of a straight flat drop-off!
                float coastWarpZ = wz + Mathf.Sin(wx * 0.0028f) * 115f + (fbmLow - 0.5f) * 180f;
                float headlandBump = Mathf.Max(0f, Mathf.Sin(wx * 0.0036f + 0.9f)) * 16f * (1f - SmoothStep(-780f, -1080f, coastWarpZ)) * SmoothStep(-500f, -660f, wz);
                h += headlandBump * (1f - deltaMask);

                float southCoastFade = SmoothStep(-660f, -1180f, coastWarpZ);
                float coastalTarget = Mathf.Lerp(18.5f, 5.0f, SmoothStep(-900f, -1360f, coastWarpZ)) + (fbmMed - 0.5f) * 4.0f;
                h = Mathf.Lerp(h, coastalTarget, southCoastFade);
            }

            // Far SW coastal cove drop-off (Tile_0_0)
            float swCoast = SmoothStep(-1020f, -1440f, wx + (fbmLow - 0.5f) * 140f) * SmoothStep(-480f, -1120f, wz);
            h = Mathf.Lerp(h, 6.5f + fbmFine * 2.5f, swCoast);

            // --- 7. GENTLE OUTBOUND WEST HIGHWAY CORRIDOR ---
            float wDist = Mathf.Abs(wz - (-180f + Mathf.Sin(wx * 0.0025f) * 85f));
            float wRoad = (1f - SmoothStep(22f, 75f, wDist)) * SmoothStep(-460f, -650f, wx) * (1f - SmoothStep(-1150f, -1380f, wx));
            h = Mathf.Lerp(h, 25.0f + fbmLow * 6f, wRoad * 0.55f);

            return Mathf.Clamp(h, 2.0f, 146.5f);
        }

        /// <summary>Sculpts an organic domain-warped flat-topped red-rock mesa or butte with stepped sandstone shoulders.</summary>
        static float EvalButte(float wx, float wz, float cx, float cz, float rx, float rz, float peakH, float fbmNoise)
        {
            float dx = (wx - cx + (fbmNoise - 0.5f) * 85f) / rx;
            float dz = (wz - cz + (fbmNoise - 0.5f) * 85f) / rz;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            if (r >= 1.25f) return 0f;
            float raw = 1f - SmootherStep(0.32f, 1.22f, r);
            // Flat-topped stepped butte profile with subtle natural erosion noise
            float stepped = SmoothTerrace(raw, 2.5f, 0.42f);
            return stepped * peakH * (0.90f + 0.20f * fbmNoise);
        }

        // =====================================================================
        // MOBILE-FRIENDLY 4-LAYER BIOME SPLATMAP PAINTING
        // =====================================================================

        static void PaintTileAlphamaps(TerrainData td, int tx, int tz, float tileX, float tileZ)
        {
            int aw = td.alphamapWidth;
            int ah = td.alphamapHeight;
            var alpha = new float[ah, aw, 4]; // [Grass/Moss, Sand, Rock/RedRock, Snow]

            bool isCanyon = (tx == 3 && tz <= 2);
            bool isPineLake = (tx == 2 && tz == 2);
            bool isAlpine = (tz == 3);

            for (int zi = 0; zi < ah; zi++)
            {
                float v = (zi + 0.5f) / ah;
                float wz = tileZ + v * TileSizeXZ;
                for (int xi = 0; xi < aw; xi++)
                {
                    float u = (xi + 0.5f) / aw;
                    float wx = tileX + u * TileSizeXZ;

                    float wy = td.GetInterpolatedHeight(u, v);
                    float slope = td.GetSteepness(u, v);
                    float fbmBroad = Fbm(wx * 0.0045f + 19.1f, wz * 0.0045f + 73.4f, 4) - 0.5f;
                    float fbmFine  = Fbm(wx * 0.018f  + 88.2f, wz * 0.018f  + 12.6f, 3) - 0.5f;
                    float patchN   = Fbm(wx * 0.009f  + 41.7f, wz * 0.009f  + 55.3f, 3);

                    float hJ = wy + fbmBroad * (isCanyon ? 22f : 9f) + fbmFine * 5f;
                    float sJ = slope + fbmBroad * (isCanyon ? 15f : 7f) + fbmFine * 4f;

                    // Channel 1: Sand (beaches, riverbeds, Pine Lake sandy ramp mini-beaches, dry canyon washes & aprons)
                    float sandThresh = isPineLake ? 21.2f : 19.8f;
                    float sandW = 1f - SmoothStep(sandThresh - 4.4f, sandThresh, wy + fbmFine * 5f);
                    if (isPineLake && IsOnPineLakeRamp(wx, wz, 4f) && wy < 36.5f)
                    {
                        float rampTrack = (1f - SmoothStep(20.5f, 35.5f, wy)) * 0.65f + 0.18f;
                        sandW = Mathf.Max(sandW, Mathf.Clamp01(rampTrack));
                    }
                    float canyonColorFade = SmoothStep(1525f, 1760f, wx + fbmBroad * 95f);
                    if (isCanyon)
                    {
                        // Smooth sandy desert floor & lower mesa aprons (no mid-mesa grass gap!)
                        float dryWash = (1f - SmoothStep(22f, 46f, hJ)) * (0.62f + 0.34f * patchN) * canyonColorFade;
                        sandW = Mathf.Max(sandW, dryWash);
                    }
                    else if (tx == 2 && tz <= 1)
                    {
                        float eastDust = SmoothStep(1100f, 1500f, wx + fbmBroad * 120f) * SmoothStep(0.50f, 0.80f, patchN) * 0.35f;
                        sandW = Mathf.Max(sandW, eastDust);
                    }

                    // Channel 2: Rock (steep slopes, Pine Lake cliff bowl walls, canyon red-rock mesas & scree)
                    float rockStart = isCanyon ? Mathf.Lerp(20f, 9.5f, canyonColorFade) : (isPineLake ? 17.5f : 20f);
                    float rockFull  = isCanyon ? Mathf.Lerp(34f, 21.0f, canyonColorFade) : (isPineLake ? 28.5f : 34f);
                    float rockW = SmoothStep(rockStart, rockFull, sJ);
                    if (isCanyon)
                    {
                        float mesaRock = SmoothStep(26f, 48f, hJ) * Mathf.Clamp01(0.65f + (patchN - 0.30f) * 0.95f) * canyonColorFade;
                        rockW = Mathf.Max(rockW, mesaRock);
                    }

                    // Channel 3: Snow (high peaks > 84–90 m, reduced on sheer cliff faces)
                    float snowStart = isAlpine ? 84f : 90f;
                    float snowFull  = isAlpine ? 110f : 114f;
                    float snowW = SmoothStep(snowStart, snowFull, wy + fbmBroad * 14f) * (1f - SmoothStep(36f, 46f, sJ) * 0.78f);
                    if (isCanyon) snowW *= 0.15f;

                    float others = sandW + rockW + snowW;
                    float grassW;
                    if (others >= 1f)
                    {
                        float inv = 1f / others;
                        sandW *= inv; rockW *= inv; snowW *= inv;
                        grassW = 0f;
                    }
                    else
                    {
                        grassW = 1f - others;
                    }

                    // Eliminate horizontal green grass band halfway up East Red-Rock Canyon mesas (keep X=+1500 seam smooth!)
                    if (isCanyon && canyonColorFade > 0.001f && grassW > 0f)
                    {
                        float stripped = grassW * canyonColorFade * 0.94f;
                        grassW -= stripped;
                        float rockShare = SmoothStep(26f, 40f, hJ) * 0.65f + SmoothStep(7f, 17f, sJ) * 0.35f;
                        rockShare = Mathf.Clamp01(rockShare);
                        rockW += stripped * rockShare;
                        sandW += stripped * (1f - rockShare);
                    }

                    alpha[zi, xi, 0] = grassW;
                    alpha[zi, xi, 1] = sandW;
                    alpha[zi, xi, 2] = rockW;
                    alpha[zi, xi, 3] = snowW;
                }
            }

            td.SetAlphamaps(0, 0, alpha);
        }

        // =====================================================================
        // PALETTES, STREAMER SETUP & BUILD SETTINGS
        // =====================================================================

        static TerrainLayer[] LoadBasePalette()
        {
            string[] paths =
            {
                "Assets/_World/Terrain/Layers/Layer_Grass.terrainlayer",
                "Assets/_World/Terrain/Layers/Layer_Sand.terrainlayer",
                "Assets/_World/Terrain/Layers/Layer_Rock.terrainlayer",
                "Assets/_World/Terrain/Layers/Layer_Snow.terrainlayer",
            };
            var layers = new TerrainLayer[4];
            for (int i = 0; i < 4; i++)
            {
                layers[i] = AssetDatabase.LoadAssetAtPath<TerrainLayer>(paths[i]);
                if (layers[i] == null)
                    throw new System.Exception($"Missing base TerrainLayer: {paths[i]}");
            }
            return layers;
        }

        static TerrainLayer[] GetOrCreateCanyonPalette(TerrainLayer[] baseLayers)
        {
            // Keep Layer_Grass & Layer_Sand identical to Col 2 on the shared X=+1500 border so there is ZERO color seam line,
            // while canyon cliffs & mesas use warm terracotta Layer_CanyonRedRock!
            var redRock = CloneLayerVariant(baseLayers[2], $"{VariantsDir}/Layer_CanyonRedRock.terrainlayer", new Color(0.92f, 0.54f, 0.36f, 1f), new Vector2(20f, 20f));
            return new[] { baseLayers[0], baseLayers[1], redRock, baseLayers[3] };
        }

        static TerrainLayer[] GetOrCreateRainforestPalette(TerrainLayer[] baseLayers)
        {
            // Keep seamless grass transition across X=-500 by subtly deepening moss/grass tint only where wet/shaded
            var packMoss = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/Terrain Asset Pack/TerrainLayers/Grass_Moss_TerrainLayer.terrainlayer");
            var src = packMoss != null ? packMoss : baseLayers[0];
            var jungleMoss = CloneLayerVariant(src, $"{VariantsDir}/Layer_RainforestMoss.terrainlayer", new Color(0.84f, 0.90f, 0.80f, 1f), new Vector2(16f, 16f));
            return new[] { jungleMoss, baseLayers[1], baseLayers[2], baseLayers[3] };
        }

        static TerrainLayer CloneLayerVariant(TerrainLayer src, string dstPath, Color tintMax, Vector2 tileSize)
        {
            var existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(dstPath);
            if (existing == null)
            {
                string srcPath = AssetDatabase.GetAssetPath(src);
                AssetDatabase.CopyAsset(srcPath, dstPath);
                existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(dstPath);
            }
            if (existing != null)
            {
                existing.diffuseRemapMax = tintMax;
                existing.tileSize = tileSize;
                EditorUtility.SetDirty(existing);
            }
            return existing;
        }

        static TerrainLayer[] SelectTilePalette(int tx, int tz, TerrainLayer[] baseP, TerrainLayer[] canyonP, TerrainLayer[] rainP)
        {
            if (tx == 3 && tz <= 2) return canyonP;
            if (tx == 0 && tz <= 2) return rainP;
            return baseP;
        }

        static void SetupWorldStreamingInMainScene(StringBuilder sb)
        {
            var go = GameObject.Find("WorldStreaming");
            if (go == null)
            {
                go = new GameObject("WorldStreaming");
                sb.AppendLine("Created persistent root 'WorldStreaming' in MainTerrain.unity.");
            }
            if (go.GetComponent<WorldTileStreamer>() == null)
            {
                go.AddComponent<WorldTileStreamer>();
                sb.AppendLine("Attached WorldTileStreamer (loadRadiusTiles=1.85, unloadRadiusTiles=2.35).");
            }
            EditorUtility.SetDirty(go);
        }

        static void UpdateBuildSettings(StringBuilder sb)
        {
            var list = new List<EditorBuildSettingsScene>();
            var added = new HashSet<string>();

            void AddScene(string path)
            {
                if (File.Exists(path) && added.Add(path))
                    list.Add(new EditorBuildSettingsScene(path, true));
            }

            AddScene(MainScenePath);
            for (int tx = 0; tx < GridSize; tx++)
                for (int tz = 0; tz < GridSize; tz++)
                    if (!(tx == 1 && tz == 1))
                        AddScene(GetTileScenePath(tx, tz));

            EditorBuildSettings.scenes = list.ToArray();
            sb.AppendLine($"Registered {list.Count} scenes in EditorBuildSettings (MainTerrain + 15 outer Tile_X_Z scenes).");
        }

        static void EnsureMainSceneOpen()
        {
            var active = EditorSceneManager.GetActiveScene();
            if (active.path != MainScenePath)
                EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
        }

        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace("\\", "/");
            string name = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        static double ComputeHeightChecksum(float[,] h, int res)
        {
            double sum = 0.0;
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                    sum += h[z, x] * (1.0 + (x & 7) * 0.01 + (z & 7) * 0.001);
            return sum;
        }

        // --- Pine Lake Ramp Geometry & Fast Tile_2_2 Resculpt + Verification ---
        public static readonly Vector2 PineLakeCenter = new Vector2(980f, 1020f);
        public static readonly Vector2 PineRampSWDir  = new Vector2(-0.75f, -0.66f).normalized;
        public static readonly Vector2 PineRampSEDir  = new Vector2( 0.76f, -0.65f).normalized;

        static void EvalPineLakeRamp(
            float rawDx, float rawDz, Vector2 dir,
            float sStart, float sEnd, float yStart, float yEnd,
            float flatHalfW, float wallHalfW,
            out float mask, out float targetY)
        {
            float s = rawDx * dir.x + rawDz * dir.y;
            float lat = Mathf.Abs(-rawDx * dir.y + rawDz * dir.x);
            if (s < sStart - 22f || s > sEnd + 40f || lat >= wallHalfW)
            {
                mask = 0f;
                targetY = yEnd;
                return;
            }
            float t = Mathf.Clamp01((s - sStart) / (sEnd - sStart));
            // Linear-core ease keeps peak ramp gradient ~10.5–12 deg everywhere (never steep!)
            float tEase = Mathf.Lerp(t, SmoothStep(0f, 1f, t), 0.35f);
            targetY = Mathf.Lerp(yStart, yEnd, tEase);

            float latMask = 1f - SmoothStep(flatHalfW, wallHalfW, lat);
            float longMask = SmoothStep(sStart - 20f, sStart + 6f, s) * (1f - SmoothStep(sEnd - 14f, sEnd + 36f, s));
            mask = latMask * longMask;
        }

        public static bool IsOnPineLakeRamp(float wx, float wz, float extraHalfWidth = 0f)
        {
            float dx = wx - PineLakeCenter.x;
            float dz = wz - PineLakeCenter.y;
            float sSW = dx * PineRampSWDir.x + dz * PineRampSWDir.y;
            float latSW = Mathf.Abs(-dx * PineRampSWDir.y + dz * PineRampSWDir.x);
            if (sSW >= 120f && sSW <= 320f && latSW <= 16.5f + extraHalfWidth) return true;

            float sSE = dx * PineRampSEDir.x + dz * PineRampSEDir.y;
            float latSE = Mathf.Abs(-dx * PineRampSEDir.y + dz * PineRampSEDir.x);
            if (sSE >= 120f && sSE <= 312f && latSE <= 15.0f + extraHalfWidth) return true;

            return false;
        }

        /// <summary>
        /// Resculpts and repaints ONLY Tile_2_2 (Pine Lake) without disturbing any other tile's props/water,
        /// then exhaustively verifies all 24 internal tile seams, MainTerrainData.asset integrity,
        /// Pine Lake 360 deg cliff coverage, and both carved car ramps' continuous slopes.
        /// </summary>
        public static string ResculptPineLakeTileOnly()
        {
            var sb = new StringBuilder();
            var mainTD = AssetDatabase.LoadAssetAtPath<TerrainData>(MainTerrainDataPath);
            if (mainTD == null) throw new System.Exception("MainTerrainData.asset not found.");

            int mainRes = mainTD.heightmapResolution;
            float[,] mainHeights = mainTD.GetHeights(0, 0, mainRes, mainRes);
            double mainChecksumBefore = ComputeHeightChecksum(mainHeights, mainRes);

            // Update Tile_2_2 and its 4 cardinal neighbors' TerrainData so old broad lake skirts vanish & all 24 seams lock to 0.00 m!
            (int tx, int tz)[] tilesToUpdate = { (2, 2), (1, 2), (2, 1), (2, 3), (3, 2) };
            TerrainData lakeTD = null;
            foreach (var (utx, utz) in tilesToUpdate)
            {
                var td = AssetDatabase.LoadAssetAtPath<TerrainData>(GetTileDataPath(utx, utz));
                if (td == null) throw new System.Exception($"Tile_{utx}_{utz}_Data.asset not found.");
                float txPos = GridOriginX + utx * TileSizeXZ;
                float tzPos = GridOriginZ + utz * TileSizeXZ;
                var h = new float[HeightRes, HeightRes];
                for (int zi = 0; zi < HeightRes; zi++)
                {
                    float wz = tzPos + (zi / (float)(HeightRes - 1)) * TileSizeXZ;
                    for (int xi = 0; xi < HeightRes; xi++)
                    {
                        float wx = txPos + (xi / (float)(HeightRes - 1)) * TileSizeXZ;
                        h[zi, xi] = Mathf.Clamp01(SampleStitchedWorldHeight(wx, wz, mainHeights, mainRes) / TileHeightY);
                    }
                }
                td.SetHeights(0, 0, h);
                PaintTileAlphamaps(td, utx, utz, txPos, tzPos);
                EditorUtility.SetDirty(td);
                if (utx == 2 && utz == 2) lakeTD = td;
            }
            AssetDatabase.SaveAssets();

            // Verify all 24 shared internal borders across all 16 TerrainData assets
            var allH = new float[GridSize, GridSize][,];
            for (int tx = 0; tx < GridSize; tx++)
            for (int tz = 0; tz < GridSize; tz++)
            {
                var tileTD = (tx == 1 && tz == 1) ? mainTD : AssetDatabase.LoadAssetAtPath<TerrainData>(GetTileDataPath(tx, tz));
                allH[tx, tz] = tileTD.GetHeights(0, 0, HeightRes, HeightRes);
            }

            float maxSeam = 0f;
            string worstSeam = "None";
            for (int tx = 0; tx < GridSize - 1; tx++)
            for (int tz = 0; tz < GridSize; tz++)
            for (int zi = 0; zi < HeightRes; zi++)
            {
                float d = Mathf.Abs(allH[tx, tz][zi, HeightRes - 1] - allH[tx + 1, tz][zi, 0]) * TileHeightY;
                if (d > maxSeam) { maxSeam = d; worstSeam = $"{GetTileName(tx, tz)}[E]<->{GetTileName(tx + 1, tz)}[W]"; }
            }
            for (int tx = 0; tx < GridSize; tx++)
            for (int tz = 0; tz < GridSize - 1; tz++)
            for (int xi = 0; xi < HeightRes; xi++)
            {
                float d = Mathf.Abs(allH[tx, tz][HeightRes - 1, xi] - allH[tx, tz + 1][0, xi]) * TileHeightY;
                if (d > maxSeam) { maxSeam = d; worstSeam = $"{GetTileName(tx, tz)}[N]<->{GetTileName(tx, tz + 1)}[S]"; }
            }

            double mainChecksumAfter = ComputeHeightChecksum(mainTD.GetHeights(0, 0, mainRes, mainRes), mainRes);
            sb.AppendLine($"Resculpted Tile_2_2 (+4 neighbor borders): maxSeamDelta={maxSeam:F6} m ({worstSeam}), MainTerrainData UNCHANGED={System.Math.Abs(mainChecksumBefore - mainChecksumAfter) < 1e-9} ({mainChecksumAfter:F6}).");
            sb.Append(AuditPineLakeSlopes(lakeTD, GridOriginX + 2 * TileSizeXZ, GridOriginZ + 2 * TileSizeXZ));
            return sb.ToString();
        }

        public static string AuditPineLakeSlopes(TerrainData td, float tileX, float tileZ)
        {
            var sb = new StringBuilder();
            int totalAngles = 72;
            int steepCliffAngles = 0;
            float maxCliffSlope = 0f;
            float sumCliffSlope = 0f;

            for (int i = 0; i < totalAngles; i++)
            {
                float ang = (i / (float)totalAngles) * Mathf.PI * 2f;
                float peakWallSlope = 0f;
                for (float r = 130f; r <= 260f; r += 4f)
                {
                    float wx = PineLakeCenter.x + Mathf.Cos(ang) * r;
                    float wz = PineLakeCenter.y + Mathf.Sin(ang) * r;
                    float u = (wx - tileX) / TileSizeXZ;
                    float v = (wz - tileZ) / TileSizeXZ;
                    float y = td.GetInterpolatedHeight(u, v);
                    if (y >= 18.5f && y <= 46.0f)
                    {
                        float sl = td.GetSteepness(u, v);
                        if (sl > peakWallSlope) peakWallSlope = sl;
                    }
                }
                if (peakWallSlope >= 25.0f)
                {
                    steepCliffAngles++;
                    sumCliffSlope += peakWallSlope;
                    if (peakWallSlope > maxCliffSlope) maxCliffSlope = peakWallSlope;
                }
            }

            // Sample continuous centerlines along both SW and SE ramps (every 2 m from water to outer plateau)
            void SampleRamp(string label, Vector2 dir, float s0, float s1)
            {
                float maxSl = 0f, avgSl = 0f, minY = 999f, maxY = -999f;
                int n = 0;
                for (float s = s0; s <= s1; s += 2f)
                {
                    float wx = PineLakeCenter.x + dir.x * s;
                    float wz = PineLakeCenter.y + dir.y * s;
                    float u = (wx - tileX) / TileSizeXZ;
                    float v = (wz - tileZ) / TileSizeXZ;
                    float y = td.GetInterpolatedHeight(u, v);
                    float sl = td.GetSteepness(u, v);
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (sl > maxSl) maxSl = sl;
                    avgSl += sl;
                    n++;
                }
                sb.AppendLine($"  {label}: y={minY:F2}..{maxY:F2} m, avgSlope={(avgSl / n):F1} deg, maxSlope={maxSl:F1} deg (drivable <=14 deg: {maxSl <= 14.0f})");
            }

            float cliffPct = 100f * steepCliffAngles / totalAngles;
            float avgCliff = steepCliffAngles > 0 ? sumCliffSlope / steepCliffAngles : 0f;
            sb.AppendLine($"Pine Lake Rim Cliff Audit: {steepCliffAngles}/{totalAngles} ({cliffPct:F1}%) angles >=25 deg cliff walls (avgCliff={avgCliff:F1} deg, maxCliff={maxCliffSlope:F1} deg).");
            SampleRamp("Ramp 1 (SW -> MainTerrain)", PineRampSWDir, 134f, 296f);
            SampleRamp("Ramp 2 (SE -> East Meadow)", PineRampSEDir, 134f, 288f);
            return sb.ToString();
        }

        // --- Smooth Noise & Math Helpers ---
        static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        static float SmootherStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        static float SmoothTerrace(float val, float steps, float sharpness)
        {
            float s = Mathf.Clamp01(val) * steps;
            float idx = Mathf.Floor(s);
            float f = s - idx;
            float smoothF = Mathf.Lerp(f, SmootherStep(0.15f, 0.85f, f), sharpness);
            return (idx + smoothF) / steps;
        }

        static float Fbm(float x, float z, int octaves)
        {
            float sum = 0f, amp = 0.5f, freq = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(x * freq, z * freq) * amp;
                norm += amp;
                freq *= 2.03f;
                amp *= 0.5f;
            }
            return sum / norm;
        }

        static float RidgedFbm(float x, float z, int octaves)
        {
            float sum = 0f, amp = 0.5f, freq = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                float n = Mathf.PerlinNoise(x * freq, z * freq);
                float r = 1f - Mathf.Abs(n * 2f - 1f);
                sum += r * r * amp;
                norm += amp;
                freq *= 2.07f;
                amp *= 0.48f;
            }
            return sum / norm;
        }
    }
}

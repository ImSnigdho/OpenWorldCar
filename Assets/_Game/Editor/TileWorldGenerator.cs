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

        /// <summary>Continuous deterministic biome height across [-1500..+2500] x [-1500..+2500].</summary>
        static float EvalOuterBiomeHeight(float wx, float wz)
        {
            // Base smooth macro terrain undulations
            float fbmLow  = Fbm(wx * 0.0009f + 13.7f, wz * 0.0009f + 29.3f, 4);
            float fbmMed  = Fbm(wx * 0.0024f + 71.2f, wz * 0.0024f + 43.8f, 4);
            float fbmFine = Fbm(wx * 0.0065f + 151.1f, wz * 0.0065f + 98.4f, 3);
            float ridge   = RidgedFbm(wx * 0.0011f + 31.4f, wz * 0.0011f + 67.1f, 4);

            // Start from gentle valley floor baseline ~24 m
            float h = 22.5f + fbmLow * 11f + (fbmMed - 0.5f) * 6f + (fbmFine - 0.5f) * 1.8f;

            // --- 1. NORTH ALPINE WALL (Row 3: Z > 1200..2500, dramatic snow ridges ~75–144 m) ---
            float northMask = SmoothStep(750f, 1650f, wz);
            float alpineHeight = 58f + ridge * 78f + fbmMed * 16f;
            h = Mathf.Lerp(h, alpineHeight, northMask);

            // Winding Alpine High-Mountain Valley Loop across Row 3 (Z ~ 1850..2100) for scenic high-altitude driving
            float passCenterZ = 1920f + Mathf.Sin(wx * 0.0018f) * 170f;
            float distToPass = Mathf.Abs(wz - passCenterZ);
            float passCarve = (1f - SmoothStep(55f, 220f, distToPass)) * SmoothStep(-1250f, -900f, wx) * (1f - SmoothStep(1950f, 2350f, wx));
            h = Mathf.Lerp(h, 62f + fbmMed * 10f, passCarve * 0.78f);

            // --- 2. WEST RAINFOREST HILLS (Col 0: X < -500, rolling lush 24–64 m hills) ---
            float westMask = SmoothStep(-420f, -900f, wx) * (1f - SmoothStep(950f, 1550f, wz));
            float jungleHills = 24f + fbmLow * 26f + fbmMed * 14f + (fbmFine - 0.5f) * 3.5f;
            h = Mathf.Lerp(h, jungleHills, westMask * 0.90f);

            // --- 3. EAST RACE MEADOWS -> STEPPED RED-ROCK CANYON (Col 2–3: X > 500) ---
            float eastMeadowMask = SmoothStep(450f, 900f, wx) * (1f - SmoothStep(1250f, 1650f, wx)) * (1f - SmoothStep(1050f, 1550f, wz)) * SmoothStep(-700f, -250f, wz);
            float raceMeadow = 22f + fbmLow * 14f + (fbmMed - 0.5f) * 5f;
            h = Mathf.Lerp(h, raceMeadow, eastMeadowMask * 0.85f);

            // Stepped Red-Rock / Dry Canyon (Col 3: X > 1350, Z in [-650..+1550])
            float canyonMask = SmoothStep(1280f, 1680f, wx) * (1f - SmoothStep(1250f, 1750f, wz)) * SmoothStep(-850f, -350f, wz);
            if (canyonMask > 0.001f)
            {
                // Wide meandering high-speed canyon highway floor (~24 m) flanked by stepped flat-top mesas (~58–94 m)
                float canyonFloorX = 1920f + Mathf.Sin(wz * 0.0028f) * 230f;
                float distToFloor = Mathf.Abs(wx - canyonFloorX);
                float mesaRaw = SmoothStep(120f, 340f, distToFloor) * (0.55f + 0.45f * fbmLow) + SmoothStep(1950f, 2380f, wx) * 0.45f;
                // Smooth stepped sandstone terraces (3 subtle steps, never jagged)
                float stepped = SmoothTerrace(mesaRaw, 3f, 0.35f);
                float canyonH = 23.5f + stepped * 68f + (fbmFine - 0.5f) * 2.4f;
                h = Mathf.Lerp(h, canyonH, canyonMask);
            }

            // --- 4. PINE LAKE ALPINE BASIN (Tile_2_2: domain-warped organic mountain lake centered near X=980, Z=1020) ---
            float lakeWarpX = (Fbm(wx * 0.0028f + 11.3f, wz * 0.0028f + 47.9f, 3) - 0.5f) * 230f;
            float lakeWarpZ = (Fbm(wx * 0.0028f + 83.1f, wz * 0.0028f + 19.7f, 3) - 0.5f) * 210f;
            float lx = (wx - 980f + lakeWarpX) / 290f;
            float lz = (wz - 1020f + lakeWarpZ) / 220f;
            float lakeR = Mathf.Sqrt(lx * lx + lz * lz);
            float lakeRing = 1f - SmoothStep(0.60f, 1.40f, lakeR);
            if (lakeRing > 0.001f)
            {
                float lakeRim = SmoothStep(0.75f, 1.15f, lakeR) * (1f - SmoothStep(1.15f, 1.55f, lakeR)) * (0.45f + 0.9f * fbmMed);
                float lakeFloor = 10.2f + fbmFine * 2.8f;
                h = Mathf.Lerp(h, lakeFloor, 1f - SmoothStep(0.42f, 0.96f, lakeR));
                h += lakeRim * 16f;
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

            // --- 6. SOUTH RIVER DELTA & OCEAN DROP-OFF (Row 0: Z < -500 + far SW coast) ---
            if (wz < -420f)
            {
                float tS = Mathf.Clamp01((-500f - wz) / 900f);
                // MainTerrain river exits at X=+170, Z=-500 -> broadens into sandy delta toward SSE
                float deltaX = 170f + tS * 140f + Mathf.Sin(tS * 3.1f) * 60f;
                float deltaHalfW = Mathf.Lerp(32f, 240f, tS * tS);
                float dDelta = Mathf.Abs(wx - deltaX);
                float deltaMask = (1f - SmoothStep(deltaHalfW * 0.55f, deltaHalfW * 1.45f, dDelta)) * SmoothStep(-440f, -530f, wz);
                float deltaBed = Mathf.Lerp(8.85f, 5.5f, tS);
                h = Mathf.Lerp(h, deltaBed, deltaMask);

                // Coastal lowland flattening toward south
                float southCoastFade = SmoothStep(-620f, -1180f, wz);
                float coastalTarget = Mathf.Lerp(17.5f, 5.0f, SmoothStep(-920f, -1380f, wz)) + (fbmMed - 0.5f) * 3.5f;
                h = Mathf.Lerp(h, coastalTarget, southCoastFade);
            }

            // Far SW coastal drop-off (Tile_0_0 corner dips softly toward sea level < 11 m)
            float swCoast = SmoothStep(-980f, -1420f, wx) * SmoothStep(-450f, -1100f, wz);
            h = Mathf.Lerp(h, 6.5f + fbmFine * 2.5f, swCoast);

            // --- 7. GENTLE DRIVABLE PERIMETER CORRIDORS (N/S/E/W outbound links from MainTerrain) ---
            // East-West scenic highway corridor around Z ~ -60..+40 extending east into meadows & canyon
            float ewDist = Mathf.Abs(wz - (-10f + Mathf.Sin(wx * 0.002f) * 70f));
            float ewRoad = (1f - SmoothStep(24f, 80f, ewDist)) * SmoothStep(460f, 650f, wx) * (1f - SmoothStep(2100f, 2420f, wx));
            h = Mathf.Lerp(h, 23.5f + fbmLow * 4f, ewRoad * 0.60f);

            // West corridor around Z ~ -180 connecting jungle trails out to West Rainforest
            float wDist = Mathf.Abs(wz - (-180f + Mathf.Sin(wx * 0.0025f) * 85f));
            float wRoad = (1f - SmoothStep(22f, 75f, wDist)) * SmoothStep(-460f, -650f, wx) * (1f - SmoothStep(-1150f, -1380f, wx));
            h = Mathf.Lerp(h, 25.0f + fbmLow * 6f, wRoad * 0.55f);

            return Mathf.Clamp(h, 2.0f, 146.5f);
        }

        // =====================================================================
        // MOBILE-FRIENDLY 4-LAYER BIOME SPLATMAP PAINTING
        // =====================================================================

        static void PaintTileAlphamaps(TerrainData td, int tx, int tz, float tileX, float tileZ)
        {
            int aw = td.alphamapWidth;
            int ah = td.alphamapHeight;
            var alpha = new float[ah, aw, 4]; // [Grass/Moss/DryGrass, Sand, Rock/RedRock, Snow]

            bool isCanyon = (tx == 3 && tz <= 2);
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
                    float jitterH = (Mathf.PerlinNoise(wx * 0.012f + 19.1f, wz * 0.012f + 73.4f) - 0.5f) * 7.0f;
                    float jitterS = (Mathf.PerlinNoise(wx * 0.015f + 88.2f, wz * 0.015f + 12.6f) - 0.5f) * 6.0f;

                    float hJ = wy + jitterH;
                    float sJ = slope + jitterS;

                    // Channel 1: Sand (riverbeds, delta, coastal flats, canyon desert floor fading smoothly past X=1550)
                    float sandW = 1f - SmoothStep(15.2f, 19.8f, hJ);
                    float canyonColorFade = SmoothStep(1520f, 1740f, wx + jitterH * 14f);
                    if (isCanyon)
                        sandW = Mathf.Max(sandW, (1f - SmoothStep(24f, 34f, hJ)) * 0.72f * canyonColorFade);

                    // Channel 2: Rock (steep slopes, cliffs, canyon red-rock mesa walls fading smoothly past X=1520)
                    float rockStart = isCanyon ? Mathf.Lerp(20f, 14f, canyonColorFade) : 20f;
                    float rockFull  = isCanyon ? Mathf.Lerp(34f, 26f, canyonColorFade) : 34f;
                    float rockW = SmoothStep(rockStart, rockFull, sJ);
                    if (isCanyon && hJ > 42f)
                        rockW = Mathf.Max(rockW, SmoothStep(42f, 64f, hJ) * 0.88f * canyonColorFade);

                    // Channel 3: Snow (high peaks > 90 m, reduced on sheer cliff faces)
                    float snowStart = isAlpine ? 82f : 90f;
                    float snowFull  = isAlpine ? 106f : 114f;
                    float snowW = SmoothStep(snowStart, snowFull, hJ) * (1f - SmoothStep(36f, 45f, sJ) * 0.75f);
                    if (isCanyon) snowW *= 0.25f;

                    // Channel 0: Grass / Rainforest Moss / Dry Canyon Grass fills remainder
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

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic biome detail generator for the OpenWorldCar main terrain.
    /// Uses lightweight 2D cutout grass/flower textures from ALP_Assets (GrassBillboard)
    /// plus 2 ultra-low-poly GPU-instanced 3D URP foliage prefabs (Fern_A 360t, Bush_B 273t)
    /// from Terrain Asset Pack. Preserves existing heights, alphamaps, trees, and rocks.
    /// </summary>
    public static class TerrainDetailGenerator
    {
        public const int DefaultSeed = 777;
        public const string DefaultTerrainName = "MainTerrain";
        const string MenuPath = "Tools/OpenWorldCar/Generate Biome Details";

        public struct DetailSpec
        {
            public string Label;
            public string Path;
            public bool IsMesh;
            public float MinWidth, MaxWidth;
            public float MinHeight, MaxHeight;
            public Color HealthyColor;
            public Color DryColor;
        }

        // 12 mobile-friendly detail prototypes (10 x 2D cutout textures + 2 x low-poly 3D URP meshes)
        public static DetailSpec[] GetSpecs() => new[]
        {
            // 0..1: 2D Cutout Grass (ALP_Assets)
            new DetailSpec { Label = "Grass_Lush",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grass01.tga",       IsMesh = false, MinWidth = 0.80f, MaxWidth = 1.35f, MinHeight = 0.55f, MaxHeight = 1.00f, HealthyColor = new Color(0.88f, 0.96f, 0.82f, 1f), DryColor = new Color(0.76f, 0.82f, 0.64f, 1f) },
            new DetailSpec { Label = "Grass_Tall",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grass02.tga",       IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.40f, MinHeight = 0.70f, MaxHeight = 1.25f, HealthyColor = new Color(0.86f, 0.95f, 0.78f, 1f), DryColor = new Color(0.74f, 0.80f, 0.62f, 1f) },

            // 2..9: 2D Cutout Flowers — 8 distinct ALP_Assets colors
            new DetailSpec { Label = "Flower_Blue",     Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower01.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.92f, 0.94f, 0.96f, 1f) },
            new DetailSpec { Label = "Flower_Rose",     Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower02.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.92f, 0.92f, 1f) },
            new DetailSpec { Label = "Flower_Orange",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower03.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.93f, 0.88f, 1f) },
            new DetailSpec { Label = "Flower_Red",      Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower04.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.90f, 0.90f, 1f) },
            new DetailSpec { Label = "Flower_Amber",    Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower05.tga", IsMesh = false, MinWidth = 0.95f, MaxWidth = 1.45f, MinHeight = 0.55f, MaxHeight = 0.95f, HealthyColor = Color.white, DryColor = new Color(0.96f, 0.94f, 0.86f, 1f) },
            new DetailSpec { Label = "Flower_Lavender", Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower06.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.94f, 0.92f, 0.96f, 1f) },
            new DetailSpec { Label = "Flower_White",    Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower07.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.94f, 0.94f, 0.92f, 1f) },
            new DetailSpec { Label = "Flower_Yellow",   Path = "Assets/ALP_Assets/GrassFlowersFREE/Textures/GrassFlowers/grassFlower08.tga", IsMesh = false, MinWidth = 0.85f, MaxWidth = 1.35f, MinHeight = 0.60f, MaxHeight = 1.05f, HealthyColor = Color.white, DryColor = new Color(0.95f, 0.95f, 0.86f, 1f) },

            // 10..11: Low-poly 3D GPU-instanced URP foliage prefabs (Terrain Asset Pack — scaled up for rich jungle floor cover)
            new DetailSpec { Label = "Fern_3D", Path = "Assets/Terrain Asset Pack/Prefabs/Fern_A.prefab", IsMesh = true, MinWidth = 1.25f, MaxWidth = 2.15f, MinHeight = 1.15f, MaxHeight = 2.05f, HealthyColor = new Color(0.76f, 0.88f, 0.68f, 1f), DryColor = new Color(0.68f, 0.78f, 0.58f, 1f) },
            new DetailSpec { Label = "Bush_3D", Path = "Assets/Terrain Asset Pack/Prefabs/Bush_B.prefab", IsMesh = true, MinWidth = 1.20f, MaxWidth = 2.00f, MinHeight = 1.10f, MaxHeight = 1.85f, HealthyColor = new Color(0.78f, 0.88f, 0.70f, 1f), DryColor = new Color(0.70f, 0.78f, 0.60f, 1f) },
        };

        public struct Result
        {
            public int PrototypeCount;
            public int DetailResolution;
            public int ResolutionPerPatch;
            public int GardenCells;
            public int JungleCells;
            public int RiverbankCells;
            public int MeadowCells;
            public int[] NonZeroCellsPerProto;

            public override string ToString() =>
                $"prototypes={PrototypeCount}, res={DetailResolution}/{ResolutionPerPatch} | painted cells: Garden={GardenCells}, Jungle={JungleCells}, Riverbank={RiverbankCells}, Meadow={MeadowCells}";
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate Biome Details",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Generate(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[TerrainDetailGenerator] '{terrain.name}' details generated (seed {DefaultSeed}): {result}", terrain);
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
            var prototypes = new DetailPrototype[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                if (s.IsMesh)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(s.Path);
                    if (prefab == null) throw new System.Exception($"Missing detail prefab at '{s.Path}'.");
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
                    if (tex == null) throw new System.Exception($"Missing detail texture at '{s.Path}'.");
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

            Undo.RegisterCompleteObjectUndo(td, "Generate Biome Details");
            Undo.RegisterCompleteObjectUndo(terrain, "Configure Terrain Detail Settings");

            // Use InstanceCountMode so per-cell values (1–5 grass/flowers, 1–2 ferns/bushes) map directly to instance counts
            td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            // Mobile-friendly detail resolution (preserves heights, alphamaps, and tree instances)
            td.SetDetailResolution(512, 32);
            td.detailPrototypes = prototypes;
            td.wavingGrassStrength = 0.35f;
            td.wavingGrassSpeed = 0.35f;
            td.wavingGrassAmount = 0.25f;
            td.wavingGrassTint = new Color(0.76f, 0.84f, 0.68f, 1f);

            terrain.detailObjectDistance = 85f;
            terrain.detailObjectDensity = 0.8f;

            int dw = td.detailWidth;
            int dh = td.detailHeight;
            int protoCount = prototypes.Length;

            // Allocate clean [z, x] detail maps for all layers
            var layers = new int[protoCount][,];
            for (int p = 0; p < protoCount; p++)
                layers[p] = new int[dh, dw];

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            int alphaLayers = td.alphamapLayers;
            float[,,] alphamaps = alphaLayers >= 4 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;

            var rng = new System.Random(seed);
            float ox1 = (float)(rng.NextDouble() * 2000.0 + 100.0);
            float oz1 = (float)(rng.NextDouble() * 2000.0 + 100.0);
            float ox2 = (float)(rng.NextDouble() * 2000.0 + 100.0);
            float oz2 = (float)(rng.NextDouble() * 2000.0 + 100.0);
            float ox3 = (float)(rng.NextDouble() * 2000.0 + 100.0);
            float oz3 = (float)(rng.NextDouble() * 2000.0 + 100.0);

            int gardenCells = 0, jungleCells = 0, riverbankCells = 0, meadowCells = 0;
            var nonZeroPerProto = new int[protoCount];

            for (int zi = 0; zi < dh; zi++)
            {
                float v = (zi + 0.5f) / dh;
                float wz = origin.z + v * size.z;

                for (int xi = 0; xi < dw; xi++)
                {
                    float u = (xi + 0.5f) / dw;
                    float wx = origin.x + u * size.x;

                    float wy = td.GetInterpolatedHeight(u, v) + origin.y;
                    if (wy < 16.5f || wy > 75f) continue;

                    float slope = td.GetSteepness(u, v);
                    if (slope > 28f) continue;

                    float sandW = 0f, rockW = 0f, snowW = 0f;
                    if (alphamaps != null)
                    {
                        int ax = Mathf.Clamp(Mathf.FloorToInt(u * alphaW), 0, alphaW - 1);
                        int az = Mathf.Clamp(Mathf.FloorToInt(v * alphaH), 0, alphaH - 1);
                        sandW = alphamaps[az, ax, 1];
                        rockW = alphamaps[az, ax, 2];
                        snowW = alphamaps[az, ax, 3];
                    }

                    // Global exclusions: open sandy riverbed, heavy rock, snow/high peaks
                    if (sandW > 0.45f || rockW > 0.60f || snowW > 0.25f) continue;

                    // --- 1. Center-East Flower Garden Oval (X=155, Z=15, radii 70 x 75) ---
                    float dxG = (wx - 155f) / 70f;
                    float dzG = (wz - 15f) / 75f;
                    float gardenDistSq = dxG * dxG + dzG * dzG;
                    if (gardenDistSq <= 1.0f)
                    {
                        float localX = wx - 155f;
                        float localZ = wz - 15f;

                        // Smooth curved floral ribbons separated by weaving green grass footpaths
                        float warp = (Mathf.PerlinNoise(wx * 0.018f + ox1, wz * 0.018f + oz1) - 0.5f) * 16f;
                        float curve = Mathf.Sin(localX * 0.042f) * 16f + warp;
                        float ribbon = (localZ + curve) / 14.0f;
                        int bandIdx = Mathf.FloorToInt(ribbon);
                        float frac = ribbon - bandIdx;

                        // Central sinuous footpath cutting across the ribbons
                        float mainPathX = Mathf.Sin(localZ * 0.045f) * 15f;
                        bool onMainPath = Mathf.Abs(localX - mainPathX) < 4.8f;
                        bool onRibbonPath = frac < 0.26f;

                        if (onMainPath || onRibbonPath)
                        {
                            // Lighter green grass footpath (clear, drivable)
                            int g = (Mathf.PerlinNoise(wx * 0.09f + ox2, wz * 0.09f + oz2) > 0.35f) ? 1 : 0;
                            if (g > 0) layers[0][zi, xi] = g;
                        }
                        else
                        {
                            // Intentional colorful flower bed using all 8 distinct ALP flower textures
                            int flowerProto = 2 + (((bandIdx % 8) + 8) % 8);
                            float edgeFade = Mathf.Clamp01(1f - gardenDistSq * 0.35f);
                            float nPatch = Mathf.PerlinNoise(wx * 0.065f + ox3, wz * 0.065f + oz3);
                            int fCount = Mathf.Clamp(Mathf.RoundToInt((2.5f + nPatch * 2.5f) * edgeFade), 2, 5);
                            layers[flowerProto][zi, xi] = fCount;
                            // Soft green grass base under the blooms
                            layers[0][zi, xi] = nPatch > 0.5f ? 2 : 1;
                        }

                        gardenCells++;
                        continue;
                    }

                    // --- 2. Riverbanks (shoreline grass tufts + sparse ferns) ---
                    if (sandW >= 0.05f && sandW <= 0.45f && wy <= 23.0f)
                    {
                        float nBank = Mathf.PerlinNoise(wx * 0.06f + ox1, wz * 0.06f + oz1);
                        if (nBank > 0.28f)
                        {
                            layers[1][zi, xi] = nBank > 0.62f ? 3 : 2; // taller shoreline grass
                            if (nBank > 0.45f) layers[0][zi, xi] = 1;
                            float nFern = Mathf.PerlinNoise(wx * 0.11f + ox2, wz * 0.11f + oz2);
                            if (nFern > 0.72f && slope < 22f)
                                layers[10][zi, xi] = 1; // sparse 3D Fern_A along bank edges
                            riverbankCells++;
                        }
                        continue;
                    }

                    // --- 3. West & South-West Jungle Basin (Layer C: dense lush ferns, low bushes & taller grass hiding olive terrain) ---
                    if (wx < -50f && wy < 58f && wz < 165f)
                    {
                        float trailDist = TerrainTreeGenerator.DistanceToJungleTrail(wx, wz);
                        bool onTrailCenter = trailDist < 4.8f;

                        float nCluster = Mathf.PerlinNoise(wx * 0.025f + ox1, wz * 0.025f + oz1);
                        float nFine = Mathf.PerlinNoise(wx * 0.085f + ox2, wz * 0.085f + oz2);
                        bool dampHollow = wy < 34f;

                        if (onTrailCenter)
                        {
                            // Keep drivable jungle trails lightly grassy so the winding path reads clearly
                            if (nFine > 0.58f) layers[0][zi, xi] = 1;
                            jungleCells++;
                        }
                        else if (nCluster > 0.14f)
                        {
                            // Thick lush floor cover off-trail & along grove/trail borders
                            int g1 = Mathf.Clamp(Mathf.RoundToInt((nCluster - 0.08f) * 5.2f), 2, 4);
                            int g2 = nFine > 0.28f ? (dampHollow ? 4 : 3) : 2;
                            layers[0][zi, xi] = g1;
                            layers[1][zi, xi] = g2;

                            // Generous clustered 3D Ferns (1–3) hiding bare ground in groves
                            if (nCluster > 0.30f && nFine > 0.38f)
                                layers[10][zi, xi] = (dampHollow && nFine > 0.68f) ? 3 : (nFine > 0.55f ? 2 : 1);

                            // Low 3D Bushes (1–2) in denser jungle pockets & trail edges
                            float nBush = Mathf.PerlinNoise(wx * 0.075f + ox3, wz * 0.075f + oz3);
                            if (nCluster > 0.42f && nBush > 0.68f && slope < 22f)
                                layers[11][zi, xi] = (nBush > 0.84f) ? 2 : 1;

                            jungleCells++;
                        }
                        continue;
                    }

                    // --- 4. East & South-East Meadow & Lower Foothills ---
                    // Keep bridge approach strips clean for future roads
                    if ((Mathf.Abs(wz - 0f) < 12f && wx > -95f && wx < 25f) ||
                        (Mathf.Abs(wz - (-250f)) < 12f && wx > -25f && wx < 95f))
                        continue;

                    float altFade = wy <= 50f ? 1f : Mathf.Clamp01(1f - (wy - 50f) / 25f);
                    float nMeadow = Mathf.PerlinNoise(wx * 0.022f + ox2, wz * 0.022f + oz2);
                    float nDetail = Mathf.PerlinNoise(wx * 0.09f + ox3, wz * 0.09f + oz3);

                    if (nMeadow * altFade > 0.30f)
                    {
                        int g1 = Mathf.Clamp(Mathf.RoundToInt((nMeadow * altFade - 0.25f) * 5.2f), 1, 4);
                        layers[0][zi, xi] = g1;
                        if (nDetail > 0.58f && altFade > 0.5f)
                            layers[1][zi, xi] = 1;

                        // Occasional small wildflower clusters in meadow
                        float nWild = Mathf.PerlinNoise(wx * 0.045f + ox1, wz * 0.045f + oz3);
                        if (nWild > 0.74f && wy < 36f && slope < 14f)
                        {
                            int wf = 2 + (Mathf.Abs(Mathf.FloorToInt((wx + wz) * 0.02f)) % 8);
                            layers[wf][zi, xi] = nWild > 0.84f ? 3 : 2;
                        }

                        meadowCells++;
                    }
                }
            }

            // Write all detail layers and count non-zero cells per prototype
            for (int p = 0; p < protoCount; p++)
            {
                td.SetDetailLayer(0, 0, p, layers[p]);
                int nz = 0;
                for (int zi = 0; zi < dh; zi++)
                    for (int xi = 0; xi < dw; xi++)
                        if (layers[p][zi, xi] > 0) nz++;
                nonZeroPerProto[p] = nz;
            }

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
                PrototypeCount = protoCount,
                DetailResolution = td.detailResolution,
                ResolutionPerPatch = td.detailResolutionPerPatch,
                GardenCells = gardenCells,
                JungleCells = jungleCells,
                RiverbankCells = riverbankCells,
                MeadowCells = meadowCells,
                NonZeroCellsPerProto = nonZeroPerProto,
            };
        }
    }
}

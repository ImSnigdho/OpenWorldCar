using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic base splatmap painter for the OpenWorldCar main terrain.
    /// Assigns the 4 duplicated TerrainLayers in Assets/_World/Terrain/Layers/ ([Grass, Sand, Rock, Snow])
    /// and writes normalized alphamaps using [z, x, layer] indexing with smoothstep + Perlin noise jitter.
    /// </summary>
    public static class TerrainPaintGenerator
    {
        public const int DefaultSeed = 42;
        public const string DefaultTerrainName = "MainTerrain";
        const string MenuPath = "Tools/OpenWorldCar/Paint Base Terrain Layers";

        public static readonly string[] LayerPaths =
        {
            "Assets/_World/Terrain/Layers/Layer_Grass.terrainlayer",
            "Assets/_World/Terrain/Layers/Layer_Sand.terrainlayer",
            "Assets/_World/Terrain/Layers/Layer_Rock.terrainlayer",
            "Assets/_World/Terrain/Layers/Layer_Snow.terrainlayer",
        };

        public struct Result
        {
            public float GrassPercent;
            public float SandPercent;
            public float RockPercent;
            public float SnowPercent;
            public int LayerCount;
            public int Width;
            public int Height;

            public override string ToString() =>
                $"layers={LayerCount}, map={Width}x{Height} | Grass {GrassPercent:F1}%, Sand {SandPercent:F1}%, Rock {RockPercent:F1}%, Snow {SnowPercent:F1}%";
        }

        [MenuItem(MenuPath)]
        static void PaintFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Paint Base Terrain Layers",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Paint(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[TerrainPaintGenerator] '{terrain.name}' painted (seed {DefaultSeed}): {result}", terrain);
        }

        [MenuItem(MenuPath, true)]
        static bool PaintFromMenuValidate() => FindTarget() != null;

        public static Terrain FindTarget()
        {
            foreach (var t in Terrain.activeTerrains)
                if (t != null && t.name == DefaultTerrainName) return t;
            var go = GameObject.Find(DefaultTerrainName);
            if (go != null && go.TryGetComponent(out Terrain found)) return found;
            return Terrain.activeTerrain;
        }

        /// <summary>Assigns the 4 base layers and paints normalized splatmaps into TerrainData. Undoable.</summary>
        public static Result Paint(Terrain terrain, int seed = DefaultSeed, bool saveScene = true)
        {
            var td = terrain.terrainData;

            var layers = new TerrainLayer[LayerPaths.Length];
            for (int i = 0; i < LayerPaths.Length; i++)
            {
                layers[i] = AssetDatabase.LoadAssetAtPath<TerrainLayer>(LayerPaths[i]);
                if (layers[i] == null)
                    throw new System.Exception($"Missing TerrainLayer asset at '{LayerPaths[i]}'.");
            }

            Undo.RegisterCompleteObjectUndo(td, "Paint Base Terrain Layers");

            // 1. Assign layers and save/dirty first so alphamapLayers updates safely to 4 before SetAlphamaps.
            td.terrainLayers = layers;
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssets();

            int w = td.alphamapWidth;
            int h = td.alphamapHeight;
            int layerCount = td.alphamapLayers;
            if (layerCount != 4)
                throw new System.Exception($"Expected 4 alphamap layers after assigning terrainLayers, got {layerCount}.");

            Vector3 size = td.size;
            Vector3 origin = terrain.transform.position;
            var noise = new SeededNoise(seed, 6);

            // 2. Build [z, x, layer] alphamap array: 0=Grass, 1=Sand, 2=Rock, 3=Snow
            var alphamaps = new float[h, w, 4];
            double sumGrass = 0, sumSand = 0, sumRock = 0, sumSnow = 0;

            for (int zi = 0; zi < h; zi++)
            {
                float v = (zi + 0.5f) / h;
                float wz = origin.z + v * size.z;

                for (int xi = 0; xi < w; xi++)
                {
                    float u = (xi + 0.5f) / w;
                    float wx = origin.x + u * size.x;

                    float heightMeters = td.GetInterpolatedHeight(u, v);
                    float steepnessDeg = td.GetSteepness(u, v);

                    // Subtle seeded Perlin jitter (±3–4 m on height thresholds, ±3° on slope thresholds)
                    float snowHeightJitter = (noise.Fbm(0, wx, wz, 1f / 55f, 3) - 0.5f) * 7.0f; // ±3.5 m
                    float sandHeightJitter = (noise.Fbm(1, wx, wz, 1f / 40f, 3) - 0.5f) * 3.6f; // ±1.8 m (keeps 20.4+ m meadow grassy)
                    float slopeJitter      = (noise.Fbm(2, wx, wz, 1f / 45f, 3) - 0.5f) * 6.0f; // ±3.0°

                    float slopeEff = steepnessDeg + slopeJitter;

                    // Sand: strong in carved riverbed (< ~15.5 m), fading smoothly to 0 by ~19.5 m
                    float sand = 1f - SmoothStep(15.5f, 19.5f, heightMeters + sandHeightJitter);

                    // Rock: strong on steep slopes (~20°–34°), plus light exposure on steep carved riverbanks
                    float slopeRock = SmoothStep(20f, 34f, slopeEff);
                    float bankMask = 1f - SmoothStep(18f, 23f, heightMeters);
                    float bankRock = SmoothStep(12f, 24f, slopeEff) * bankMask * 0.45f;
                    float rock = Mathf.Clamp01(Mathf.Max(slopeRock, bankRock));

                    // Snow: high peaks (~90 m to ~114 m), reduced on steep cliffs (> ~36°–44°) so rock breaks through
                    float snowHeight = SmoothStep(90f, 114f, heightMeters + snowHeightJitter);
                    float cliffBreak = SmoothStep(36f, 44f, slopeEff);
                    float snow = snowHeight * (1f - cliffBreak);

                    // Layer composition: Grass base -> Sand -> Rock -> Snow
                    float wGrass = 1f;
                    float wSand = sand;
                    wGrass *= (1f - wSand);

                    float wRock = rock;
                    wGrass *= (1f - wRock);
                    wSand  *= (1f - wRock * 0.85f);

                    float wSnow = snow;
                    float rem = 1f - wSnow;
                    wGrass *= rem;
                    wSand  *= rem;
                    wRock  *= rem;

                    // 3. Normalize so all 4 channels sum to exactly 1.0f
                    float total = wGrass + wSand + wRock + wSnow;
                    if (total > 1e-6f)
                    {
                        float inv = 1f / total;
                        wGrass *= inv;
                        wSand  *= inv;
                        wRock  *= inv;
                        wSnow  *= inv;
                    }
                    else
                    {
                        wGrass = 1f;
                        wSand = wRock = wSnow = 0f;
                    }

                    alphamaps[zi, xi, 0] = wGrass;
                    alphamaps[zi, xi, 1] = wSand;
                    alphamaps[zi, xi, 2] = wRock;
                    alphamaps[zi, xi, 3] = wSnow;

                    sumGrass += wGrass;
                    sumSand  += wSand;
                    sumRock  += wRock;
                    sumSnow  += wSnow;
                }
            }

            td.SetAlphamaps(0, 0, alphamaps);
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

            double count = (double)w * h;
            return new Result
            {
                GrassPercent = (float)(sumGrass / count * 100.0),
                SandPercent  = (float)(sumSand  / count * 100.0),
                RockPercent  = (float)(sumRock  / count * 100.0),
                SnowPercent  = (float)(sumSnow  / count * 100.0),
                LayerCount   = td.terrainLayers.Length,
                Width        = w,
                Height       = h,
            };
        }

        static float SmoothStep(float edge0, float edge1, float v)
        {
            float t = Mathf.Clamp01((v - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        sealed class SeededNoise
        {
            readonly Vector2[] offsets;

            public SeededNoise(int seed, int layers)
            {
                var rng = new System.Random(seed);
                offsets = new Vector2[layers];
                for (int i = 0; i < layers; i++)
                    offsets[i] = new Vector2((float)(rng.NextDouble() * 2000.0 + 100.0),
                                             (float)(rng.NextDouble() * 2000.0 + 100.0));
            }

            public float Fbm(int layer, float x, float z, float freq, int octaves)
            {
                float sum = 0f, amp = 1f, norm = 0f, f = freq;
                for (int o = 0; o < octaves; o++)
                {
                    sum += amp * Mathf.PerlinNoise(x * f + offsets[layer].x + o * 31.7f,
                                                   z * f + offsets[layer].y + o * 17.3f);
                    norm += amp;
                    amp *= 0.5f;
                    f *= 2f;
                }
                return sum / norm;
            }
        }
    }
}

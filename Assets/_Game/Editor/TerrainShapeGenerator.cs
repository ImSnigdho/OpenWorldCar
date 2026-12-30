using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic base-shape sculptor for the OpenWorldCar main terrain.
    /// Works in world space (meters), so it adapts to any terrain position / size / heightmap resolution.
    ///
    /// Biome layout (world X/Z, terrain spanning -500..+500 by default):
    ///   - Raised valley floor ~20–24 m
    ///   - Mountains on the North rim (Z > ~150), far West edge and North-East corner, ~85–135 m
    ///   - S-curve river NW (-220, 500) -> (-50, 0) -> SE (180, -500), bed ~8–10 m, narrower at Z = 0 and Z = -250
    ///   - Jungle basin (X < -100, Z < 150): soft-terraced rolling hills ~22–52 m
    ///   - Hub / flower-garden clearing (X 40..280, Z -120..160): gentle ~20–26 m
    ///   - Gentle south / east perimeter (~20–35 m) for a future driving loop
    ///
    /// Heights are written with TerrainData.SetHeights(0, 0, heights) where heights is indexed [z, x].
    /// </summary>
    public static class TerrainShapeGenerator
    {
        public const int DefaultSeed = 42;
        public const string DefaultTerrainName = "MainTerrain";
        const string MenuPath = "Tools/OpenWorldCar/Generate Base Terrain Shape";

        // Hard safety ceiling (normalized). Mountains are soft-capped well below it, so it never clips.
        const float MaxNormalizedHeight = 0.92f;

        public struct Result
        {
            public float MinMeters, MaxMeters, AverageMeters, MaxSlopeDegrees;
            public int Cells;
            public override string ToString() =>
                $"min {MinMeters:F2} m, max {MaxMeters:F2} m, avg {AverageMeters:F2} m, max slope {MaxSlopeDegrees:F1}°, cells {Cells}";
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate Base Terrain Shape",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Generate(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[TerrainShapeGenerator] '{terrain.name}' sculpted (seed {DefaultSeed}): {result}", terrain);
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

        /// <summary>Sculpts the base shape into the terrain's TerrainData. Undoable.</summary>
        public static Result Generate(Terrain terrain, int seed = DefaultSeed, bool saveScene = true)
        {
            var td = terrain.terrainData;
            int res = td.heightmapResolution;
            Vector3 size = td.size;
            Vector3 origin = terrain.transform.position;

            var noise = new SeededNoise(seed, 16);
            var river = RiverPath.Build();
            var heights = new float[res, res]; // [z, x]

            float min = float.MaxValue, max = float.MinValue;
            double sum = 0;

            for (int zi = 0; zi < res; zi++)
            {
                float wz = origin.z + (float)zi / (res - 1) * size.z;
                for (int xi = 0; xi < res; xi++)
                {
                    float wx = origin.x + (float)xi / (res - 1) * size.x;
                    float hMeters = SampleHeightMeters(wx, wz, noise, river);
                    float n = Mathf.Clamp(hMeters / size.y, 0f, MaxNormalizedHeight);
                    heights[zi, xi] = n;

                    float m = n * size.y;
                    if (m < min) min = m;
                    if (m > max) max = m;
                    sum += m;
                }
            }

            // Max slope check (harsh-step detector).
            float cellX = size.x / (res - 1), cellZ = size.z / (res - 1);
            float maxSlope = 0f;
            for (int zi = 0; zi < res - 1; zi++)
            for (int xi = 0; xi < res - 1; xi++)
            {
                float h = heights[zi, xi] * size.y;
                float dx = Mathf.Abs(heights[zi, xi + 1] * size.y - h) / cellX;
                float dz = Mathf.Abs(heights[zi + 1, xi] * size.y - h) / cellZ;
                float s = Mathf.Max(dx, dz);
                if (s > maxSlope) maxSlope = s;
            }

            Undo.RegisterCompleteObjectUndo(td, "Generate Base Terrain Shape");
            td.SetHeights(0, 0, heights);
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
                MinMeters = min,
                MaxMeters = max,
                AverageMeters = (float)(sum / (res * res)),
                MaxSlopeDegrees = Mathf.Atan(maxSlope) * Mathf.Rad2Deg,
                Cells = res * res
            };
        }

        // ------------------------------------------------------------------ height model

        static float SampleHeightMeters(float x, float z, SeededNoise n, RiverPath river)
        {
            // 1. Raised valley floor: ~20–24 m.
            float h = 22f + (n.Fbm(0, x, z, 1f / 220f, 4) - 0.5f) * 8f;

            // 4. Jungle basin (west / south-west): soft-terraced rolling hills + shallow dips, ~22–52 m.
            float jungle = SmoothStep(-60f, -150f, x) * SmoothStep(190f, 110f, z);
            if (jungle > 0f)
            {
                float hill = Mathf.Clamp01((n.Fbm(1, x, z, 1f / 210f, 3) - 0.28f) / 0.44f);
                hill = hill * hill * (3f - 2f * hill);
                float terraced = SoftTerrace(hill, 3, 0.35f);
                float dips = SmoothStep(0.52f, 0.75f, n.Fbm(2, x, z, 1f / 130f, 3));
                float jungleH = 22f + 30f * terraced * (1f - 0.6f * dips);
                h = Mathf.Lerp(h, jungleH, jungle);
            }

            // 2. Mountains: North rim, far West edge, North-East corner. Soft union of masks.
            float mN = SmoothStep(140f, 360f, z);
            float mW = SmoothStep(-360f, -490f, x) * SmoothStep(-150f, 120f, z);
            float mNE = SmoothStep(220f, 420f, x) * SmoothStep(170f, 380f, z);
            float mask = 1f - (1f - mN) * (1f - mW) * (1f - mNE);
            // Wobble only the transition zone (keeps exact 0 / 1 outside it) for natural foothills.
            mask += (n.Fbm(3, x, z, 1f / 160f, 3) - 0.5f) * 0.35f * mask * (1f - mask) * 4f;
            if (mask > 0f)
            {
                float ridge = n.Ridged(4, x, z, 1f / 280f, 4);
                float broad = n.Fbm(5, x, z, 1f / 500f, 2);
                float m01 = 0.65f * ridge + 0.35f * broad;
                float mountainH = SoftCap(36f + 145f * m01, 126f, 137f); // never above 137 m (0.913)
                float blend = mask * mask * (3f - 2f * mask);
                h = Mathf.Lerp(h, mountainH, blend);
            }

            // 5. Hub / flower-garden clearing (center-east): wide, gentle ~20–26 m.
            float hub = SmoothStep(-30f, 50f, x) * SmoothStep(340f, 270f, x)
                      * SmoothStep(-190f, -110f, z) * SmoothStep(230f, 150f, z);
            if (hub > 0f)
            {
                float hubH = 23f + (n.Fbm(6, x, z, 1f / 180f, 3) - 0.5f) * 7f;
                h = Mathf.Lerp(h, hubH, hub);
            }

            // 6. Gentle south / east perimeter (~20–35 m) for a future driving loop.
            float south = SmoothStep(-400f, -470f, z);
            float east = SmoothStep(400f, 470f, x) * SmoothStep(330f, 120f, z);
            float perimeter = 1f - (1f - south) * (1f - east);
            if (perimeter > 0f)
            {
                float pathH = 20f + 15f * SmoothStep(0.25f, 0.75f, n.Fbm(7, x, z, 1f / 200f, 3));
                h = Mathf.Lerp(h, pathH, perimeter);
            }

            // 3. River channel (carved last so it cuts through everything).
            river.Nearest(x, z, out float dist, out float centerZ);
            float halfW = 20f - 6.5f * (Bump(centerZ, 0f, 70f) + Bump(centerZ, -250f, 70f)); // 40 m -> ~27 m at crossings
            halfW += (n.Perlin(8, centerZ, 0f, 1f / 80f) - 0.5f) * 4f * (1f - Bump(centerZ, 0f, 90f) - Bump(centerZ, -250f, 90f));
            float bankW = 16f + Mathf.Max(0f, h - 24f) * 1.6f; // wider valley walls through high ground
            float carve = 1f - SmoothStep(halfW * 0.5f, halfW + bankW, dist);
            if (carve > 0f)
            {
                float bedH = 9f + (n.Perlin(9, x, z, 1f / 60f) - 0.5f) * 2f; // 8–10 m
                h = Mathf.Min(h, Mathf.Lerp(h, bedH, carve));
            }

            return h;
        }

        // ------------------------------------------------------------------ helpers

        static float SmoothStep(float edge0, float edge1, float v)
        {
            float t = Mathf.Clamp01((v - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        static float SmootherStep(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        static float Bump(float v, float center, float width)
        {
            float d = (v - center) / width;
            return Mathf.Exp(-d * d);
        }

        /// <summary>C1-continuous terraces: flat-ish shelves joined by smooth ramps (no steps).</summary>
        static float SoftTerrace(float v, int steps, float shelfStrength)
        {
            float t = v * steps;
            float f = Mathf.Floor(t);
            float fr = t - f;
            return (f + Mathf.Lerp(fr, SmootherStep(fr), shelfStrength)) / steps;
        }

        /// <summary>Smoothly compresses values above knee so they approach (never exceed) ceiling.</summary>
        static float SoftCap(float v, float knee, float ceiling)
        {
            if (v <= knee) return v;
            float range = ceiling - knee;
            return knee + range * (1f - Mathf.Exp(-(v - knee) / range));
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

            public float Perlin(int layer, float x, float z, float freq) =>
                Mathf.PerlinNoise(x * freq + offsets[layer].x, z * freq + offsets[layer].y);

            /// <summary>Fractal Brownian motion, roughly 0..1 (clusters around 0.5).</summary>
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

            /// <summary>Ridged multi-octave noise 0..1 with softened crests (no knife-edge kinks).</summary>
            public float Ridged(int layer, float x, float z, float freq, int octaves)
            {
                float sum = 0f, amp = 1f, norm = 0f, f = freq;
                for (int o = 0; o < octaves; o++)
                {
                    float p = Mathf.PerlinNoise(x * f + offsets[layer].x + o * 47.1f,
                                                z * f + offsets[layer].y + o * 23.9f);
                    float u = p * 2f - 1f;
                    float r = 1f - Mathf.Sqrt(u * u + 0.01f); // smooth |u|
                    r = Mathf.Max(0f, r);
                    sum += amp * r * r;
                    norm += amp;
                    amp *= 0.5f;
                    f *= 2f;
                }
                return sum / norm;
            }
        }

        /// <summary>Dense Catmull-Rom polyline of the river centerline (world X/Z).</summary>
        sealed class RiverPath
        {
            readonly Vector2[] pts;

            RiverPath(Vector2[] p) { pts = p; }

            public static RiverPath Build()
            {
                // (x, z) control points, north -> south. Outer points extend past the edges so the bed reaches them.
                var ctrl = new[]
                {
                    new Vector2(-235f, 630f),
                    new Vector2(-220f, 500f),
                    new Vector2(-250f, 380f),
                    new Vector2(-185f, 255f),
                    new Vector2(-130f, 130f),
                    new Vector2(-50f, 0f),
                    new Vector2(10f, -120f),
                    new Vector2(25f, -250f),
                    new Vector2(110f, -385f),
                    new Vector2(180f, -500f),
                    new Vector2(215f, -630f),
                };
                const int samplesPerSegment = 48;
                var list = new List<Vector2>();
                for (int i = 0; i < ctrl.Length - 1; i++)
                {
                    Vector2 p0 = ctrl[Mathf.Max(i - 1, 0)], p1 = ctrl[i], p2 = ctrl[i + 1],
                            p3 = ctrl[Mathf.Min(i + 2, ctrl.Length - 1)];
                    for (int s = 0; s < samplesPerSegment; s++)
                        list.Add(CatmullRom(p0, p1, p2, p3, (float)s / samplesPerSegment));
                }
                list.Add(ctrl[ctrl.Length - 1]);
                return new RiverPath(list.ToArray());
            }

            static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
            {
                float t2 = t * t, t3 = t2 * t;
                return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                               (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
            }

            public void Nearest(float x, float z, out float distance, out float nearestZ)
            {
                var q = new Vector2(x, z);
                float best = float.MaxValue;
                nearestZ = z;
                const float window = 260f; // only test segments near this Z
                for (int i = 0; i < pts.Length - 1; i++)
                {
                    Vector2 a = pts[i], b = pts[i + 1];
                    if (Mathf.Abs(a.y - z) > window && Mathf.Abs(b.y - z) > window) continue;
                    Vector2 ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                    Vector2 c = a + ab * t;
                    float d = (q - c).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        nearestZ = c.y;
                    }
                }
                distance = Mathf.Sqrt(best);
            }
        }
    }
}

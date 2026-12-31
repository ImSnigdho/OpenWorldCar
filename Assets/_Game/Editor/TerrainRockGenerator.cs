using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic biome rock generator for the OpenWorldCar main terrain.
    /// Uses only lightweight, GPU-instanced URP rock prefabs from Rocks and Vegetation Pack
    /// (excludes heavy Rock 4, 5, 6, 7, 9). Rebuilds a single "WorldRocks" root GameObject
    /// with Static Batching disabled so GPU instancing stays active on mobile.
    /// </summary>
    public static class TerrainRockGenerator
    {
        public const int DefaultSeed = 2026;
        public const string DefaultTerrainName = "MainTerrain";
        public const string RootName = "WorldRocks";
        const string MenuPath = "Tools/OpenWorldCar/Generate Biome Rocks";

        public struct RockSpec
        {
            public string Path;
            public float Height;
            public float MinY;
            public float MinScale;
            public float MaxScale;
            public float MinRadius; // approximate footprint radius at scale 1
        }

        // 5 lightweight, URP-safe, GPU-instanced rock prefabs (all use BoxCollider; Rock 4, 5, 6, 7, 9 excluded)
        public static RockSpec[] GetSpecs() => new[]
        {
            // 0: Rock 1 — LOD0 5,120t -> LOD4 20t
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 1.prefab",  Height = 1.76f, MinY =  0.04f, MinScale = 0.85f, MaxScale = 1.85f, MinRadius = 1.0f },
            // 1: Rock 2 — LOD0 23,552t -> LOD4 92t
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 2.prefab",  Height = 1.92f, MinY =  0.03f, MinScale = 0.85f, MaxScale = 1.75f, MinRadius = 1.1f },
            // 2: Rock 3 — LOD0 10,752t -> LOD3 168t (large cliff / bank boulder)
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 3.prefab",  Height = 8.70f, MinY =  1.11f, MinScale = 0.40f, MaxScale = 0.90f, MinRadius = 4.2f },
            // 3: Rock 8 — LOD0 28,672t -> LOD5 28t (medium-large angular boulder)
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 8.prefab",  Height = 3.04f, MinY = -0.53f, MinScale = 0.80f, MaxScale = 1.60f, MinRadius = 1.5f },
            // 4: Rock 10 — LOD0 10,240t -> LOD5 10t (flat shore slab)
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 10.prefab", Height = 1.95f, MinY = -0.70f, MinScale = 0.90f, MaxScale = 1.90f, MinRadius = 1.0f },
        };

        public struct Result
        {
            public int RiverbankCount;
            public int CliffBaseCount;
            public int AccentCount;
            public int TotalCount;

            public override string ToString() =>
                $"total={TotalCount} (Riverbank={RiverbankCount}, CliffBase={CliffBaseCount}, Jungle/Meadow={AccentCount})";
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate Biome Rocks",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Generate(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[TerrainRockGenerator] '{RootName}' rebuilt (seed {DefaultSeed}): {result}", terrain);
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
            var prefabs = new GameObject[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(specs[i].Path);
                if (prefabs[i] == null)
                    throw new System.Exception($"Missing rock prefab at '{specs[i].Path}'.");
            }

            // Clear any existing WorldRocks root so re-runs stay clean
            var existing = GameObject.Find(RootName);
            if (existing != null)
                Undo.DestroyObjectImmediate(existing);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Generate Biome Rocks");
            var riverGroup = CreateSubGroup("RiverbankBoulders", root.transform);
            var cliffGroup = CreateSubGroup("CliffBaseScree", root.transform);
            var accentGroup = CreateSubGroup("JungleMeadowAccents", root.transform);

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            int alphaLayers = td.alphamapLayers;
            float[,,] alphamaps = alphaLayers > 1 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;

            var rng = new System.Random(seed);
            var spatial = new SpatialGrid(cellSize: 10f);

            const int targetRiver = 90;
            const int targetCliff = 70;
            const int targetAccent = 50;

            int riverCount = 0;
            int cliffCount = 0;
            int accentCount = 0;

            // --- A. Riverbank boulders & shore accents (~90 rocks) ---
            int[] riverPool = { 0, 1, 2, 3, 4 };
            int attempts = 0;
            while (riverCount < targetRiver && attempts < 30000)
            {
                attempts++;
                float wx = Lerp(-360f, 300f, (float)rng.NextDouble());
                float wz = Lerp(-480f, 480f, (float)rng.NextDouble());

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW, out float rockW))
                    continue;

                // Keep inner riverbed center clear for water, stay on lower riverbanks (~15–23 m)
                if (wy < 14.8f || wy > 23.0f) continue;
                if (sandW > 0.68f) continue; // open inner sandy bed stays clear
                if (slope < 6f && sandW < 0.08f) continue; // stick to actual riverbanks / shore edges
                if (IsBridgeCorridor(wx, wz)) continue;

                int idx = Pick(rng, riverPool);
                float scaleMul = idx == 2 ? Lerp(0.42f, 0.72f, (float)rng.NextDouble()) : Lerp(0.90f, 1.30f, (float)rng.NextDouble());
                float spacing = idx == 2 ? 9.0f : 5.5f;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                PlaceRock(prefabs[idx], specs[idx], scaleMul, terrain, td, origin, size, wx, wz, u, v, wy, riverGroup.transform, rng);
                riverCount++;

                // Occasional companion shore stone tucked beside a boulder
                if (riverCount < targetRiver && rng.NextDouble() < 0.35)
                {
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float dist = Lerp(2.6f, 5.0f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ang) * dist;
                    float cz = wz + Mathf.Sin(ang) * dist;
                    if (SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand, out float _) &&
                        cwy >= 14.8f && cwy <= 23.2f && csand <= 0.68f && !IsBridgeCorridor(cx, cz) &&
                        spatial.TryInsert(cx, cz, 2.4f))
                    {
                        int cIdx = rng.NextDouble() < 0.55 ? 0 : 4;
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.65f, 1.05f, (float)rng.NextDouble()),
                            terrain, td, origin, size, cx, cz, cu, cv, cwy, riverGroup.transform, rng);
                        riverCount++;
                    }
                }
            }

            // --- B. Mountain cliff bases & scree (~70 rocks) ---
            int[] cliffPool = { 0, 1, 2, 3 };
            attempts = 0;
            while (cliffCount < targetCliff && attempts < 30000)
            {
                attempts++;
                float wx = Lerp(-485f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-220f, 485f, (float)rng.NextDouble());
                if (wz < 80f && wx > -320f) continue; // focus on N / NW / far W mountain bases

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW, out float rockW))
                    continue;

                if (wy < 28f || wy > 60f) continue;
                if (slope < 13f || slope > 38f) continue;
                if (sandW > 0.20f) continue;

                int idx = Pick(rng, cliffPool);
                float spacing = idx == 2 ? 10.5f : 6.0f;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                float scaleMul = idx == 2 ? Lerp(0.55f, 1.00f, (float)rng.NextDouble()) : Lerp(0.95f, 1.35f, (float)rng.NextDouble());
                PlaceRock(prefabs[idx], specs[idx], scaleMul, terrain, td, origin, size, wx, wz, u, v, wy, cliffGroup.transform, rng);
                cliffCount++;

                // Add 1–2 scree stones around the main boulder
                int clusterExtra = rng.Next(1, 3);
                for (int k = 0; k < clusterExtra && cliffCount < targetCliff; k++)
                {
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float dist = Lerp(2.8f, 6.5f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ang) * dist;
                    float cz = wz + Mathf.Sin(ang) * dist;
                    if (SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand, out float _) &&
                        cwy >= 25f && cwy <= 64f && cslope <= 40f && csand <= 0.20f &&
                        spatial.TryInsert(cx, cz, 2.5f))
                    {
                        int cIdx = rng.NextDouble() < 0.6 ? 0 : 1;
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.65f, 1.10f, (float)rng.NextDouble()),
                            terrain, td, origin, size, cx, cz, cu, cv, cwy, cliffGroup.transform, rng);
                        cliffCount++;
                    }
                }
            }

            // --- C. Jungle & meadow accents (~50 rocks in small 2–3 rock outcrops) ---
            int[] accentPool = { 0, 1, 3, 4 };
            attempts = 0;
            while (accentCount < targetAccent && attempts < 25000)
            {
                attempts++;
                bool westJungle = rng.NextDouble() < 0.55;
                float wx = westJungle ? Lerp(-460f, -65f, (float)rng.NextDouble()) : Lerp(20f, 465f, (float)rng.NextDouble());
                float wz = Lerp(-455f, 155f, (float)rng.NextDouble());

                if (IsHubClearing(wx, wz) || IsBridgeCorridor(wx, wz)) continue;

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW, out float rockW))
                    continue;

                if (wy < 20.5f || wy > 50f) continue;
                if (slope > 26f || sandW > 0.15f) continue;

                if (!spatial.TryInsert(wx, wz, 14.0f)) continue;

                int mainIdx = Pick(rng, accentPool);
                PlaceRock(prefabs[mainIdx], specs[mainIdx], Lerp(0.80f, 1.25f, (float)rng.NextDouble()),
                    terrain, td, origin, size, wx, wz, u, v, wy, accentGroup.transform, rng);
                accentCount++;

                int outcropExtra = rng.Next(1, 3); // 2–3 rock outcrop total
                for (int k = 0; k < outcropExtra && accentCount < targetAccent; k++)
                {
                    float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float dist = Lerp(2.0f, 4.5f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ang) * dist;
                    float cz = wz + Mathf.Sin(ang) * dist;
                    if (!IsHubClearing(cx, cz) && !IsBridgeCorridor(cx, cz) &&
                        SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand, out float _) &&
                        cwy >= 20.0f && cslope <= 28f && csand <= 0.15f &&
                        spatial.TryInsert(cx, cz, 2.0f))
                    {
                        int cIdx = rng.NextDouble() < 0.65 ? 0 : 4;
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.55f, 0.95f, (float)rng.NextDouble()),
                            terrain, td, origin, size, cx, cz, cu, cv, cwy, accentGroup.transform, rng);
                        accentCount++;
                    }
                }
            }

            AssetDatabase.SaveAssets();
            if (saveScene)
            {
                var scene = terrain.gameObject.scene;
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            return new Result
            {
                RiverbankCount = riverCount,
                CliffBaseCount = cliffCount,
                AccentCount = accentCount,
                TotalCount = riverCount + cliffCount + accentCount,
            };
        }

        static GameObject CreateSubGroup(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static bool SamplePoint(
            Terrain terrain, TerrainData td, Vector3 origin, Vector3 size,
            float[,,] alphamaps, int alphaW, int alphaH,
            float wx, float wz,
            out float u, out float v, out float wy, out float slope, out float sandW, out float rockW)
        {
            u = (wx - origin.x) / size.x;
            v = (wz - origin.z) / size.z;
            wy = 0f;
            slope = 90f;
            sandW = 0f;
            rockW = 0f;
            if (u < 0.015f || u > 0.985f || v < 0.015f || v > 0.985f) return false;

            wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;
            slope = td.GetSteepness(u, v);
            if (alphamaps != null)
            {
                int ax = Mathf.Clamp(Mathf.FloorToInt(u * alphaW), 0, alphaW - 1);
                int az = Mathf.Clamp(Mathf.FloorToInt(v * alphaH), 0, alphaH - 1);
                sandW = alphamaps[az, ax, 1];
                rockW = alphamaps.GetLength(2) > 2 ? alphamaps[az, ax, 2] : 0f;
            }
            return true;
        }

        static bool IsHubClearing(float wx, float wz)
        {
            float dx = (wx - 155f) / 70f;
            float dz = (wz - 15f) / 75f;
            return dx * dx + dz * dz < 1.0f;
        }

        static bool IsBridgeCorridor(float wx, float wz)
        {
            if (Mathf.Abs(wz - 0f) < 18f && wx > -105f && wx < 10f) return true;
            if (Mathf.Abs(wz - (-250f)) < 18f && wx > -35f && wx < 85f) return true;
            return false;
        }

        static void PlaceRock(
            GameObject prefab, RockSpec spec, float scaleMul,
            Terrain terrain, TerrainData td, Vector3 origin, Vector3 size,
            float wx, float wz, float u, float v, float groundY,
            Transform parent, System.Random rng)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;

            // Keep Static Batching OFF so GPU instancing stays active on mobile
            SetStaticRecursive(inst, 0);

            float baseScale = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble()) * scaleMul;
            float sx = baseScale * Lerp(0.88f, 1.15f, (float)rng.NextDouble());
            float sy = baseScale * Lerp(0.82f, 1.12f, (float)rng.NextDouble());
            float sz = baseScale * Lerp(0.88f, 1.15f, (float)rng.NextDouble());
            inst.transform.localScale = new Vector3(sx, sy, sz);

            // Tilt slightly to match terrain normal + random yaw
            Vector3 normal = td.GetInterpolatedNormal(u, v);
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.55f);
            float yaw = (float)(rng.NextDouble() * 360.0);
            inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, yaw, 0f);

            // Embed 25–35% deep into the terrain (accounting for prefab minY) so zero rocks float
            float embedFrac = Lerp(0.25f, 0.35f, (float)rng.NextDouble());
            float pivotY = groundY - (spec.MinY + spec.Height * embedFrac) * sy;
            inst.transform.position = new Vector3(wx, pivotY, wz);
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
            readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>(512);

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

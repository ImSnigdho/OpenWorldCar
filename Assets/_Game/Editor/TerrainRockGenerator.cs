using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Seeded, deterministic biome rock generator for OpenWorldCar (Batch 2 upgraded).
    /// Blends lightweight GPU-instanced URP rock prefabs across:
    /// - Rocks and Vegetation Pack (Rock 1, 2, 3, 8, 10; heavy Rock 4, 5, 6, 7, 9 strictly excluded)
    /// - Rocks Free Pack (rock1_LOD0, rock2_LOD0, rock3_LOD0, rock5_LOD0 — 4 LODs down to 12t)
    /// - Realistic Rock Pack / Pizza&Games (SM_LittleRock_01..05 + GreenMoss variants — MeshColliders stripped/replaced with primitive SphereCollider or none)
    /// Rebuilds "WorldRocks" with Static Batching OFF so GPU instancing stays active on mobile.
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
            public bool StripMeshCollider;
            public bool AddPrimitiveColliderIfLarge;
        }

        // 15 verified lightweight URP rock prefabs (all GPU instanced)
        public static RockSpec[] GetSpecs() => new[]
        {
            // 0..4: Rocks and Vegetation Pack (BoxCollider)
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 1.prefab",  Height = 1.76f, MinY =  0.04f, MinScale = 0.85f, MaxScale = 1.75f },
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 2.prefab",  Height = 1.92f, MinY =  0.03f, MinScale = 0.85f, MaxScale = 1.65f },
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 3.prefab",  Height = 8.70f, MinY =  1.11f, MinScale = 0.36f, MaxScale = 0.80f },
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 8.prefab",  Height = 3.04f, MinY = -0.53f, MinScale = 0.78f, MaxScale = 1.45f },
            new RockSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Rock 10.prefab", Height = 1.95f, MinY = -0.70f, MinScale = 0.88f, MaxScale = 1.80f },

            // 5..8: Rocks Free Pack (4 LODs down to 12t, BoxCollider — native 7.6–30 m so scaled down)
            new RockSpec { Path = "Assets/RockFREE/LODGroups/rock1_LOD0.prefab", Height =  7.63f, MinY = -3.77f, MinScale = 0.28f, MaxScale = 0.56f },
            new RockSpec { Path = "Assets/RockFREE/LODGroups/rock2_LOD0.prefab", Height =  7.67f, MinY = -3.84f, MinScale = 0.26f, MaxScale = 0.54f },
            new RockSpec { Path = "Assets/RockFREE/LODGroups/rock3_LOD0.prefab", Height =  5.67f, MinY = -0.56f, MinScale = 0.24f, MaxScale = 0.46f },
            new RockSpec { Path = "Assets/RockFREE/LODGroups/rock5_LOD0.prefab", Height = 10.67f, MinY = -1.86f, MinScale = 0.18f, MaxScale = 0.34f },

            // 9..14: Pizza&Games Realistic Rock Pack (472t..2,202t, GreenMoss & bare — strip MeshCollider, use primitive SphereCollider only on larger boulders)
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_01.prefab",           Height = 1.70f, MinY = -0.01f, MinScale = 0.75f, MaxScale = 1.45f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_01_GreenMoss.prefab", Height = 1.70f, MinY = -0.01f, MinScale = 0.80f, MaxScale = 1.60f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_02_GreenMoss.prefab", Height = 2.61f, MinY = -0.04f, MinScale = 0.70f, MaxScale = 1.35f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_03_GreenMoss.prefab", Height = 0.89f, MinY = -0.18f, MinScale = 0.75f, MaxScale = 1.40f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_04_GreenMoss.prefab", Height = 3.13f, MinY = -0.18f, MinScale = 0.65f, MaxScale = 1.25f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
            new RockSpec { Path = "Assets/Pizza&Games/Realistic Rocks/Prefabs/SM_LittleRock_05_GreenMoss.prefab", Height = 3.39f, MinY = -0.07f, MinScale = 0.62f, MaxScale = 1.20f, StripMeshCollider = true, AddPrimitiveColliderIfLarge = true },
        };

        public struct Result
        {
            public int RiverbankCount;
            public int CliffBaseCount;
            public int JungleCount;
            public int MeadowCount;
            public int TotalCount;

            public override string ToString() =>
                $"total={TotalCount} (Riverbank={RiverbankCount}, CliffBase={CliffBaseCount}, Jungle={JungleCount}, Meadow={MeadowCount})";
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

            var existing = GameObject.Find(RootName);
            if (existing != null)
                Undo.DestroyObjectImmediate(existing);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Generate Biome Rocks");
            var riverGroup  = CreateSubGroup("RiverbankBoulders", root.transform);
            var cliffGroup  = CreateSubGroup("CliffBaseScree", root.transform);
            var jungleGroup = CreateSubGroup("JungleMossyOutcrops", root.transform);
            var meadowGroup = CreateSubGroup("MeadowGroveAccents", root.transform);

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            int alphaLayers = td.alphamapLayers;
            float[,,] alphamaps = alphaLayers > 1 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;

            var shore = TerrainTreeGenerator.BuildShorelinePoints(td, origin, size);
            var rng = new System.Random(seed);
            var spatial = new SpatialGrid(cellSize: 10f);

            const int targetRiver  = 135;
            const int targetCliff  = 85;
            const int targetJungle = 65;
            const int targetMeadow = 40;

            int riverCount = 0, cliffCount = 0, jungleCount = 0, meadowCount = 0;

            // --- A. Riverbank mossy boulders & shore clusters (~135 rocks) ---
            int[] riverPool = { 0, 4, 5, 6, 7, 10, 11, 12, 13, 14 };
            int[] smallMossy = { 0, 4, 10, 12 };
            int attempts = 0;
            while (riverCount < targetRiver && attempts < 35000)
            {
                attempts++;
                Vector2 sp = shore[rng.Next(shore.Count)];
                float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Lerp(1.5f, 16.0f, (float)rng.NextDouble());
                float wx = sp.x + Mathf.Cos(ang) * r;
                float wz = sp.y + Mathf.Sin(ang) * r;

                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz) || TerrainTreeGenerator.IsOnJungleTrail(wx, wz, 7.0f)) continue;
                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;

                if (wy < 14.8f || wy > 23.5f || sandW > 0.65f) continue;

                int idx = Pick(rng, riverPool);
                float spacing = (idx == 2 || idx == 7 || idx == 8) ? 7.5f : 4.8f;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                PlaceRock(prefabs[idx], specs[idx], Lerp(0.85f, 1.20f, (float)rng.NextDouble()),
                    td, wx, wz, u, v, wy, riverGroup.transform, rng);
                riverCount++;

                // Companion mossy shore stone tucked beside main boulder
                if (riverCount < targetRiver && rng.NextDouble() < 0.45)
                {
                    float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float cd = Lerp(2.2f, 4.6f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ca) * cd;
                    float cz = wz + Mathf.Sin(ca) * cd;
                    if (!TerrainTreeGenerator.IsBridgeCorridor(cx, cz) && !TerrainTreeGenerator.IsOnJungleTrail(cx, cz, 7.0f) &&
                        SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float _, out float csand) &&
                        cwy >= 14.8f && cwy <= 23.8f && csand <= 0.65f &&
                        spatial.TryInsert(cx, cz, 2.2f))
                    {
                        int cIdx = Pick(rng, smallMossy);
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.60f, 0.95f, (float)rng.NextDouble()),
                            td, cx, cz, cu, cv, cwy, riverGroup.transform, rng);
                        riverCount++;
                    }
                }
            }

            // --- B. Mountain cliff bases & scree (~85 rocks) ---
            int[] cliffPool = { 0, 1, 2, 3, 5, 6, 7, 8, 9 };
            attempts = 0;
            while (cliffCount < targetCliff && attempts < 35000)
            {
                attempts++;
                float wx = Lerp(-485f, 485f, (float)rng.NextDouble());
                float wz = Lerp(-220f, 485f, (float)rng.NextDouble());
                if (wz < 80f && wx > -320f) continue;

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 28f || wy > 64f || slope < 13f || slope > 38f || sandW > 0.20f) continue;

                int idx = Pick(rng, cliffPool);
                float spacing = (idx == 2 || idx == 8) ? 9.5f : 5.8f;
                if (!spatial.TryInsert(wx, wz, spacing)) continue;

                PlaceRock(prefabs[idx], specs[idx], Lerp(0.90f, 1.30f, (float)rng.NextDouble()),
                    td, wx, wz, u, v, wy, cliffGroup.transform, rng);
                cliffCount++;

                int extra = rng.Next(1, 3);
                for (int k = 0; k < extra && cliffCount < targetCliff; k++)
                {
                    float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float cd = Lerp(2.6f, 6.0f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ca) * cd;
                    float cz = wz + Mathf.Sin(ca) * cd;
                    if (SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand) &&
                        cwy >= 25f && cwy <= 66f && cslope <= 40f && csand <= 0.20f &&
                        spatial.TryInsert(cx, cz, 2.4f))
                    {
                        int cIdx = rng.NextDouble() < 0.5 ? 9 : 0;
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.65f, 1.05f, (float)rng.NextDouble()),
                            td, cx, cz, cu, cv, cwy, cliffGroup.transform, rng);
                        cliffCount++;
                    }
                }
            }

            // --- C. Jungle mossy rock clusters along groves & trail edges (~65 rocks) ---
            int[] junglePool = { 10, 11, 12, 13, 14, 5, 6, 0 };
            attempts = 0;
            while (jungleCount < targetJungle && attempts < 30000)
            {
                attempts++;
                float wx = Lerp(-460f, -65f, (float)rng.NextDouble());
                float wz = Lerp(-455f, 145f, (float)rng.NextDouble());
                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz) || TerrainTreeGenerator.IsOnJungleTrail(wx, wz, 7.2f)) continue;

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 20.0f || wy > 52f || slope > 26f || sandW > 0.20f) continue;

                // Favor trail borders & grove pockets
                float tdDist = TerrainTreeGenerator.DistanceToJungleTrail(wx, wz);
                if (tdDist > 26f && rng.NextDouble() > 0.45) continue;

                if (!spatial.TryInsert(wx, wz, 11.0f)) continue;
                int mainIdx = Pick(rng, junglePool);
                PlaceRock(prefabs[mainIdx], specs[mainIdx], Lerp(0.85f, 1.25f, (float)rng.NextDouble()),
                    td, wx, wz, u, v, wy, jungleGroup.transform, rng);
                jungleCount++;

                int extra = rng.Next(1, 3);
                for (int k = 0; k < extra && jungleCount < targetJungle; k++)
                {
                    float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float cd = Lerp(1.9f, 4.2f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ca) * cd;
                    float cz = wz + Mathf.Sin(ca) * cd;
                    if (!TerrainTreeGenerator.IsOnJungleTrail(cx, cz, 7.0f) &&
                        SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand) &&
                        cwy >= 19.5f && cslope <= 28f && csand <= 0.20f &&
                        spatial.TryInsert(cx, cz, 1.9f))
                    {
                        int cIdx = Pick(rng, smallMossy);
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.55f, 0.90f, (float)rng.NextDouble()),
                            td, cx, cz, cu, cv, cwy, jungleGroup.transform, rng);
                        jungleCount++;
                    }
                }
            }

            // --- D. East & South-East Meadow grove skirt rocks (~40 rocks, Hub interior open) ---
            int[] meadowPool = { 0, 4, 5, 9, 10, 12 };
            attempts = 0;
            while (meadowCount < targetMeadow && attempts < 20000)
            {
                attempts++;
                float wx = Lerp(15f, 465f, (float)rng.NextDouble());
                float wz = Lerp(-455f, 165f, (float)rng.NextDouble());
                if (TerrainTreeGenerator.IsHubClearing(wx, wz, 2f) || TerrainTreeGenerator.IsBridgeCorridor(wx, wz)) continue;

                if (!SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 20.5f || wy > 42f || slope > 24f || sandW > 0.15f) continue;

                if (!spatial.TryInsert(wx, wz, 15.0f)) continue;
                int mainIdx = Pick(rng, meadowPool);
                PlaceRock(prefabs[mainIdx], specs[mainIdx], Lerp(0.75f, 1.15f, (float)rng.NextDouble()),
                    td, wx, wz, u, v, wy, meadowGroup.transform, rng);
                meadowCount++;

                if (meadowCount < targetMeadow && rng.NextDouble() < 0.65)
                {
                    float ca = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float cd = Lerp(1.8f, 3.8f, (float)rng.NextDouble());
                    float cx = wx + Mathf.Cos(ca) * cd;
                    float cz = wz + Mathf.Sin(ca) * cd;
                    if (!TerrainTreeGenerator.IsHubClearing(cx, cz, 2f) &&
                        SamplePoint(terrain, td, origin, size, alphamaps, alphaW, alphaH, cx, cz,
                            out float cu, out float cv, out float cwy, out float cslope, out float csand) &&
                        cwy >= 20.0f && cslope <= 25f &&
                        spatial.TryInsert(cx, cz, 1.8f))
                    {
                        int cIdx = Pick(rng, smallMossy);
                        PlaceRock(prefabs[cIdx], specs[cIdx], Lerp(0.50f, 0.85f, (float)rng.NextDouble()),
                            td, cx, cz, cu, cv, cwy, meadowGroup.transform, rng);
                        meadowCount++;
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
                JungleCount = jungleCount,
                MeadowCount = meadowCount,
                TotalCount = riverCount + cliffCount + jungleCount + meadowCount,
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
            out float u, out float v, out float wy, out float slope, out float sandW)
        {
            u = (wx - origin.x) / size.x;
            v = (wz - origin.z) / size.z;
            wy = 0f;
            slope = 90f;
            sandW = 0f;
            if (u < 0.015f || u > 0.985f || v < 0.015f || v > 0.985f) return false;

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

        static void PlaceRock(
            GameObject prefab, RockSpec spec, float scaleMul,
            TerrainData td, float wx, float wz, float u, float v, float groundY,
            Transform parent, System.Random rng)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;

            // Keep Static Batching OFF so GPU instancing stays active on mobile, and allow moss decals on rocks
            SetStaticRecursive(inst, 0);
            int decalLayer = RenderingLayerMask.NameToRenderingLayer("Receive Decals");
            if (decalLayer >= 0)
            {
                uint mask = (1u << 0) | (1u << decalLayer);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    r.renderingLayerMask = mask;
            }

            float baseScale = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble()) * scaleMul;
            float sx = baseScale * Lerp(0.88f, 1.14f, (float)rng.NextDouble());
            float sy = baseScale * Lerp(0.82f, 1.10f, (float)rng.NextDouble());
            float sz = baseScale * Lerp(0.88f, 1.14f, (float)rng.NextDouble());
            inst.transform.localScale = new Vector3(sx, sy, sz);

            Vector3 normal = td.GetInterpolatedNormal(u, v);
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.55f);
            float yaw = (float)(rng.NextDouble() * 360.0);
            inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, yaw, 0f);

            // Embed 25–35% deep into the terrain (accounting for exact prefab minY) so zero rocks float
            float embedFrac = Lerp(0.25f, 0.35f, (float)rng.NextDouble());
            float pivotY = groundY - (spec.MinY + spec.Height * embedFrac) * sy;
            inst.transform.position = new Vector3(wx, pivotY, wz);

            // Unified real-world collider rule (pebbles <0.35m high AND <1.10m wide passable; wide slabs get convex MeshCollider; boulders get tight 20%-inset BoxCollider)
            ConfigureRockCollider(inst, td, groundY, spec.StripMeshCollider);
        }

        /// <summary>
        /// Applies the unified mobile-friendly rock collider policy to a placed rock instance:
        /// - Tiny flat pebbles ONLY (exposedH &lt; 0.35 m AND maxXZ &lt; 1.10 m): colliders disabled/removed.
        /// - Wide low sloped boulder slabs (maxXZ &gt;= 2.2 m AND exposedH / maxXZ &lt; 0.38): lightweight convex MeshCollider on lowest-tri mesh.
        /// - Blocky/rounded boulders: tight 20%-inset BoxCollider on MeshFilter (for StripMeshCollider packs) or enabled native BoxColliders.
        /// Returns: 0 = pebble (no collider), 1 = BoxCollider(s), 2 = convex MeshCollider.
        /// </summary>
        public static int ConfigureRockCollider(GameObject inst, TerrainData td, float groundY, bool stripNativeMeshCollider)
        {
            if (inst == null) return 0;

            // Measure actual world-space visible bounds of all enabled non-particle Renderers
            var rends = inst.GetComponentsInChildren<Renderer>(false);
            Bounds? vb = null;
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (vb == null) vb = r.bounds;
                else { var b = vb.Value; b.Encapsulate(r.bounds); vb = b; }
            }

            float exposedH = vb.HasValue ? (vb.Value.max.y - groundY) : 0f;
            float maxXZ = vb.HasValue ? Mathf.Max(vb.Value.size.x, vb.Value.size.z) : 0f;

            // Tiny flat pebbles ONLY: leave passable so wheels roll smoothly over ankle-high pebbles
            if (exposedH < 0.35f && maxXZ < 1.10f)
            {
                foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                {
                    if (stripNativeMeshCollider) Object.DestroyImmediate(col);
                    else col.enabled = false;
                }
                return 0;
            }

            // Check if this is a wide, low sloped boulder slab (e.g. SM_LittleRock_03_GreenMoss 9m x 6m x 0.9m)
            bool isWideSlopedSlab = (maxXZ >= 2.20f && (exposedH / Mathf.Max(0.01f, maxXZ)) < 0.38f);

            if (stripNativeMeshCollider)
            {
                foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                    Object.DestroyImmediate(col);

                MeshFilter bestMf = FindBestColliderMeshFilter(inst);
                if (bestMf == null || bestMf.sharedMesh == null) return 0;

                if (isWideSlopedSlab)
                {
                    var mc = bestMf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = bestMf.sharedMesh;
                    mc.convex = true;
                    return 2;
                }
                else
                {
                    var mb = bestMf.sharedMesh.bounds;
                    var bc = bestMf.gameObject.AddComponent<BoxCollider>();
                    bc.center = mb.center;
                    bc.size = mb.size * 0.80f;
                    return 1;
                }
            }
            else
            {
                // Native prefab primitive colliders (RockFREE, Rock 1/2/3/8/10): ensure enabled & solid!
                var cols = inst.GetComponentsInChildren<Collider>(true);
                int enabledCount = 0;
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null) continue;
                    cols[i].enabled = true;
                    enabledCount++;
                }
                if (enabledCount > 0) return 1;

                // Fallback if a rock prefab shipped without any collider at all
                MeshFilter bestMf = FindBestColliderMeshFilter(inst);
                if (bestMf == null || bestMf.sharedMesh == null) return 0;
                if (isWideSlopedSlab)
                {
                    var mc = bestMf.gameObject.AddComponent<MeshCollider>();
                    mc.sharedMesh = bestMf.sharedMesh;
                    mc.convex = true;
                    return 2;
                }
                var mb = bestMf.sharedMesh.bounds;
                var bc = bestMf.gameObject.AddComponent<BoxCollider>();
                bc.center = mb.center;
                bc.size = mb.size * 0.80f;
                return 1;
            }
        }

        static MeshFilter FindBestColliderMeshFilter(GameObject inst)
        {
            // Prefer lowest-triangle active/valid MeshFilter (e.g. LOD1/LOD2 on multi-LOD packs, or single mesh on Pizza&Games)
            var mfs = inst.GetComponentsInChildren<MeshFilter>(true);
            MeshFilter best = null;
            int bestTris = int.MaxValue;
            for (int i = 0; i < mfs.Length; i++)
            {
                var mf = mfs[i];
                if (mf == null || mf.sharedMesh == null) continue;
                int tris = mf.sharedMesh.triangles.Length / 3;
                if (tris < 12) continue; // skip billboard cards
                if (tris < bestTris)
                {
                    bestTris = tris;
                    best = mf;
                }
            }
            return best;
        }

        /// <summary>
        /// Audits and upgrades ALL placed rocks & CrackedTree logs across MainTerrain (WorldRocks, JungleMidstory)
        /// and all 15 outer tile scenes (TileProps_*) in-place without changing heights, trees, water, or prop positions!
        /// </summary>
        [MenuItem("Tools/OpenWorldCar/Fix All 16-Scene Rock Colliders")]
        public static void FixAll16ScenesRockCollidersMenu()
        {
            Debug.Log(FixAll16ScenesRockColliders());
        }

        public static string FixAll16ScenesRockColliders()
        {
            var sb = new System.Text.StringBuilder();
            TileWorldGenerator.UnloadOuterTiles();

            int mainAddedOrFixed = 0, mainBox = 0, mainConvex = 0, mainPebbles = 0, mainLogsFixed = 0;
            int outerAddedOrFixed = 0, outerBox = 0, outerConvex = 0, outerPebbles = 0, outerLogsFixed = 0;

            void ProcessPropRoot(GameObject root, Terrain terrain, bool isMain, ref int addedOrFixed, ref int boxCnt, ref int convexCnt, ref int pebbleCnt, ref int logCnt)
            {
                if (root == null || terrain == null) return;
                var td = terrain.terrainData;
                var items = new List<Transform>();
                for (int g = 0; g < root.transform.childCount; g++)
                {
                    var ch = root.transform.GetChild(g);
                    if (ch.GetComponent<MeshFilter>() != null || ch.GetComponent<LODGroup>() != null || ch.GetComponent<Collider>() != null ||
                        PrefabUtility.IsAnyPrefabInstanceRoot(ch.gameObject))
                    {
                        items.Add(ch);
                    }
                    else
                    {
                        for (int c = 0; c < ch.childCount; c++)
                            items.Add(ch.GetChild(c));
                    }
                }

                for (int i = 0; i < items.Count; i++)
                {
                    var tr = items[i];
                    if (tr == null) continue;
                    string n = tr.name;
                    string nl = n.ToLowerInvariant();

                    // Skip shrubs/bushes/ferns/heather/plants/palms (must stay at 0 colliders!)
                    if (nl.Contains("bush") || nl.Contains("fern") || nl.Contains("heather") || nl.Contains("plant") || nl.Contains("grass") || nl.Contains("palm"))
                        continue;

                    // CrackedTree logs/stumps: ensure active CapsuleCollider (no MeshCollider)
                    if (nl.Contains("cracked"))
                    {
                        bool hadActive = false;
                        foreach (var c in tr.GetComponentsInChildren<Collider>(true))
                            if (c.enabled && !(c is MeshCollider)) hadActive = true;
                        if (!hadActive)
                        {
                            foreach (var mc in tr.GetComponentsInChildren<MeshCollider>(true))
                                Object.DestroyImmediate(mc);
                            var cap = tr.GetComponent<CapsuleCollider>();
                            if (cap == null) cap = tr.gameObject.AddComponent<CapsuleCollider>();
                            cap.enabled = true;
                            logCnt++;
                        }
                        continue;
                    }

                    // Rocks / boulders
                    if (!nl.Contains("rock")) continue;

                    bool hadEnabledBefore = false;
                    foreach (var c in tr.GetComponentsInChildren<Collider>(false))
                        if (c != null && c.enabled) { hadEnabledBefore = true; break; }

                    bool stripNative = nl.Contains("sm_littlerock");
                    var rends = tr.GetComponentsInChildren<Renderer>(false);
                    Bounds? vb = null;
                    for (int r = 0; r < rends.Length; r++)
                    {
                        if (rends[r] == null || !rends[r].enabled || rends[r] is ParticleSystemRenderer) continue;
                        if (vb == null) vb = rends[r].bounds; else { var b = vb.Value; b.Encapsulate(rends[r].bounds); vb = b; }
                    }
                    Vector3 samplePos = vb.HasValue ? vb.Value.center : tr.position;
                    float gY = terrain.SampleHeight(samplePos) + terrain.transform.position.y;

                    int mode = ConfigureRockCollider(tr.gameObject, td, gY, stripNative);
                    if (mode == 0) pebbleCnt++;
                    else if (mode == 1) { boxCnt++; if (!hadEnabledBefore) addedOrFixed++; }
                    else if (mode == 2) { convexCnt++; if (!hadEnabledBefore) addedOrFixed++; }
                }
            }

            // 1. MainTerrain (WorldRocks & JungleMidstory)
            var mainT = FindTarget();
            if (mainT != null)
            {
                ProcessPropRoot(GameObject.Find(RootName), mainT, true, ref mainAddedOrFixed, ref mainBox, ref mainConvex, ref mainPebbles, ref mainLogsFixed);
                ProcessPropRoot(GameObject.Find(JungleLayerGenerator.MidstoryRootName), mainT, true, ref mainAddedOrFixed, ref mainBox, ref mainConvex, ref mainPebbles, ref mainLogsFixed);
                var sc = mainT.gameObject.scene;
                EditorSceneManager.MarkSceneDirty(sc);
                EditorSceneManager.SaveScene(sc);
            }

            // 2. All 15 outer Tile_X_Z scenes (TileProps_*)
            for (int tx = 0; tx < TileWorldGenerator.GridSize; tx++)
            for (int tz = 0; tz < TileWorldGenerator.GridSize; tz++)
            {
                if (tx == 1 && tz == 1) continue;
                string scenePath = TileWorldGenerator.GetTileScenePath(tx, tz);
                var sc = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                Terrain tileT = null;
                GameObject propsRoot = null;
                foreach (var root in sc.GetRootGameObjects())
                {
                    if (tileT == null) tileT = root.GetComponent<Terrain>();
                    if (root.name == $"TileProps_{tx}_{tz}") propsRoot = root;
                }
                if (tileT != null && propsRoot != null)
                {
                    ProcessPropRoot(propsRoot, tileT, false, ref outerAddedOrFixed, ref outerBox, ref outerConvex, ref outerPebbles, ref outerLogsFixed);
                    EditorSceneManager.MarkSceneDirty(sc);
                    EditorSceneManager.SaveScene(sc);
                }
                EditorSceneManager.CloseScene(sc, removeScene: true);
            }

            AssetDatabase.SaveAssets();
            sb.AppendLine("=== 16-SCENE ROCK & LOG COLLIDER FIX COMPLETE ===");
            sb.AppendLine($"MainTerrain: newlySolidified={mainAddedOrFixed} (total Box={mainBox}, ConvexSlab={mainConvex}, PassablePebbles={mainPebbles}, LogsFixed={mainLogsFixed})");
            sb.AppendLine($"15 Outer Tiles: newlySolidified={outerAddedOrFixed} (total Box={outerBox}, ConvexSlab={outerConvex}, PassablePebbles={outerPebbles}, LogsFixed={outerLogsFixed})");
            sb.AppendLine($"Grand Total: newlySolidified={mainAddedOrFixed + outerAddedOrFixed}, SolidRocks={mainBox + mainConvex + outerBox + outerConvex} (Box={mainBox + outerBox}, ConvexSlabs={mainConvex + outerConvex}), TinyPassablePebbles={mainPebbles + outerPebbles}");
            return sb.ToString();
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
            readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>(1024);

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

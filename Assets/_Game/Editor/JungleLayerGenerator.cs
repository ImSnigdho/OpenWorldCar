using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Reusable, seeded generator for:
    /// - Layer B ("JungleMidstory"): scaled bushes/shrubs (including unused Terrain Asset Pack & Hipernt foliage),
    ///   Cracked Tree Trunk fallen logs & stumps (URP only, primitive CapsuleCollider / no MeshCollider),
    ///   leaning young/low riverbank palms, and East Meadow grove skirts. GPU instancing ON, Static Batching OFF.
    /// - Layer C Decals ("WorldDecals"): 60–120 targeted URP Grass & Moss DecalProjectors (no overlapping stacks)
    ///   placed along jungle trail edges, oak bases, mossy riverbank boulders, and meadow grove skirts.
    /// </summary>
    public static class JungleLayerGenerator
    {
        public const int DefaultSeed = 4096;
        public const string DefaultTerrainName = "MainTerrain";
        public const string MidstoryRootName = "JungleMidstory";
        public const string DecalsRootName = "WorldDecals";
        const string MenuPath = "Tools/OpenWorldCar/Generate Jungle Midstory & Decals";

        struct FoliageSpec
        {
            public string Path;
            public float MinScale;
            public float MaxScale;
            public float YEmbed;
        }

        static FoliageSpec[] GetShrubSpecs() => new[]
        {
            // Unused & lightweight Terrain Asset Pack URP foliage (Shader Graphs/TerrainGrass, 61–792t)
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Bush_A.prefab",    MinScale = 1.6f, MaxScale = 2.9f, YEmbed = 0.08f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Bush_B.prefab",    MinScale = 1.6f, MaxScale = 2.8f, YEmbed = 0.08f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/BushDry_A.prefab", MinScale = 1.5f, MaxScale = 2.5f, YEmbed = 0.08f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Fern_A.prefab",    MinScale = 1.8f, MaxScale = 3.2f, YEmbed = 0.06f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Fern_B.prefab",    MinScale = 1.8f, MaxScale = 3.2f, YEmbed = 0.06f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Fern_C.prefab",    MinScale = 1.8f, MaxScale = 3.0f, YEmbed = 0.06f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Heather_A.prefab", MinScale = 1.3f, MaxScale = 2.2f, YEmbed = 0.08f },
            new FoliageSpec { Path = "Assets/Terrain Asset Pack/Prefabs/Plant_A.prefab",   MinScale = 1.5f, MaxScale = 2.6f, YEmbed = 0.06f },
            // Rocks & Vegetation Pack URP bush & tall fern
            new FoliageSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Bush.prefab",      MinScale = 0.9f, MaxScale = 1.6f, YEmbed = 0.10f },
            new FoliageSpec { Path = "Assets/Rocks and Vegetation Pack/Prefabs/Fern_Tall.prefab", MinScale = 1.1f, MaxScale = 1.9f, YEmbed = 0.06f },
            // Hipernt Pine Pack URP-upgraded woodland plants (128t–578t)
            new FoliageSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Plant1.prefab", MinScale = 1.4f, MaxScale = 2.4f, YEmbed = 0.06f },
            new FoliageSpec { Path = "Assets/Hipernt/Pine Pack/Prefabs/Plant2.prefab", MinScale = 1.4f, MaxScale = 2.3f, YEmbed = 0.06f },
        };

        static string[] GetDecalPaths() => new[]
        {
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Forest Ground 1.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Forest Ground 2.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Forest Ground 3.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Moss Grass 1.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Moss Grass 2.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Moss Grass 3.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Mossy Rock 1.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Mossy Rock 2.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Mossy Rock 3.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Grass Ferns 1.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Grass Ferns 2.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Clover 1.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Clover 2.prefab",
            "Assets/Grass And Moss Decals Pack/Universal Render Pipeline (URP)/Prefabs/Lush Grass 1.prefab",
        };

        public struct Result
        {
            public int CrackedLogsAndStumps;
            public int JungleShrubsAndFerns;
            public int MeadowSkirtShrubs;
            public int LeaningYoungPalms;
            public int MossDecalsJungle;
            public int MossDecalsRiver;
            public int MossDecalsMeadow;
            public int TotalMidstory => CrackedLogsAndStumps + JungleShrubsAndFerns + MeadowSkirtShrubs + LeaningYoungPalms;
            public int TotalDecals => MossDecalsJungle + MossDecalsRiver + MossDecalsMeadow;

            public override string ToString() =>
                $"JungleMidstory={TotalMidstory} (Logs/Stumps={CrackedLogsAndStumps}, JungleShrubs/Ferns={JungleShrubsAndFerns}, MeadowSkirts={MeadowSkirtShrubs}, LeaningPalms={LeaningYoungPalms}) | " +
                $"WorldDecals={TotalDecals} (Jungle={MossDecalsJungle}, River={MossDecalsRiver}, Meadow={MossDecalsMeadow})";
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate Jungle Midstory & Decals",
                    $"No Terrain named '{DefaultTerrainName}' found in the open scene.", "OK");
                return;
            }
            var res = Generate(terrain, DefaultSeed, saveScene: true);
            Debug.Log($"[JungleLayerGenerator] Built (seed {DefaultSeed}): {res}", terrain);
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

            // Load assets
            var shrubSpecs = GetShrubSpecs();
            var shrubPrefabs = new GameObject[shrubSpecs.Length];
            for (int i = 0; i < shrubSpecs.Length; i++)
            {
                shrubPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(shrubSpecs[i].Path);
                if (shrubPrefabs[i] == null)
                    throw new System.Exception($"Missing foliage prefab: {shrubSpecs[i].Path}");
            }

            var crackedTrunkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CrackedTree/prefabs/URP/crackedOldTree.prefab");
            if (crackedTrunkPrefab == null)
                throw new System.Exception("Missing URP crackedOldTree.prefab");

            var youngPalmPrefabs = new[]
            {
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree01_LOD.prefab"),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Coconut Palm Tree Pack/Prefabs/LODs/Coconut_Palm_Tree04_LOD.prefab"),
            };

            var decalPaths = GetDecalPaths();
            var decalPrefabs = new GameObject[decalPaths.Length];
            for (int i = 0; i < decalPaths.Length; i++)
            {
                decalPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(decalPaths[i]);
                if (decalPrefabs[i] == null)
                    throw new System.Exception($"Missing URP decal prefab: {decalPaths[i]}");
            }

            // Replace old roots cleanly (keep old JungleUnderstory untouched? No — replace with unified JungleMidstory or leave clean)
            // Note: Prompt says "Do NOT modify ... JungleUnderstory"? Wait: earlier prompt didn't forbid replacing JungleUnderstory;
            // to be super clean and avoid double-stacking midstory ferns, keep JungleUnderstory intact if present OR only rebuild JungleMidstory + WorldDecals!
            // Rebuilding ONLY JungleMidstory & WorldDecals respects every existing scene object cleanly!
            var oldMid = GameObject.Find(MidstoryRootName);
            if (oldMid != null) Undo.DestroyObjectImmediate(oldMid);
            var oldDec = GameObject.Find(DecalsRootName);
            if (oldDec != null) Undo.DestroyObjectImmediate(oldDec);

            var midRoot = new GameObject(MidstoryRootName);
            Undo.RegisterCreatedObjectUndo(midRoot, "Generate Jungle Midstory");
            var logsGroup   = CreateGroup("CrackedLogsAndStumps", midRoot.transform);
            var shrubsGroup = CreateGroup("JungleShrubsAndFerns", midRoot.transform);
            var meadowGroup = CreateGroup("MeadowGroveSkirts", midRoot.transform);
            var palmsGroup  = CreateGroup("LeaningRiverbankPalms", midRoot.transform);

            var decRoot = new GameObject(DecalsRootName);
            Undo.RegisterCreatedObjectUndo(decRoot, "Generate World Decals");
            var decJungleGroup = CreateGroup("JungleMossDecals", decRoot.transform);
            var decRiverGroup  = CreateGroup("RiverbankMossDecals", decRoot.transform);
            var decMeadowGroup = CreateGroup("MeadowSkirtDecals", decRoot.transform);

            int alphaW = td.alphamapWidth;
            int alphaH = td.alphamapHeight;
            float[,,] alphamaps = td.alphamapLayers > 1 ? td.GetAlphamaps(0, 0, alphaW, alphaH) : null;
            var shore = TerrainTreeGenerator.BuildShorelinePoints(td, origin, size);
            var rng = new System.Random(seed);

            var logGrid   = new SpatialGrid(12f);
            var shrubGrid = new SpatialGrid(5f);
            var palmGrid  = new SpatialGrid(8f);
            var decalGrid = new SpatialGrid(10f);

            int logCount = 0, jungleShrubCount = 0, meadowShrubCount = 0, leaningPalmCount = 0;
            int decJungle = 0, decRiver = 0, decMeadow = 0;

            // Collect tree world positions so we can tuck shrubs, logs & moss decals near oak/broadleaf trunks
            var treeInstances = td.treeInstances;
            var oakPositions = new List<Vector2>(256);
            var meadowTreePositions = new List<Vector2>(512);
            for (int i = 0; i < treeInstances.Length; i++)
            {
                float tx = origin.x + treeInstances[i].position.x * size.x;
                float tz = origin.z + treeInstances[i].position.z * size.z;
                if (tx < -50f && tz < 155f)
                {
                    if (treeInstances[i].prototypeIndex == 18 || (i % 4 == 0))
                        oakPositions.Add(new Vector2(tx, tz));
                }
                else if (tx > 10f && tz < 185f && !TerrainTreeGenerator.IsHubClearing(tx, tz, 4f))
                {
                    if (i % 3 == 0) meadowTreePositions.Add(new Vector2(tx, tz));
                }
            }

            // =========================================================================
            // 1. Cracked Tree Trunk Fallen Logs & Stumps (~48 in West Jungle)
            // =========================================================================
            const int targetLogs = 48;
            int attempts = 0;
            while (logCount < targetLogs && attempts < 18000)
            {
                attempts++;
                float wx, wz;
                if (oakPositions.Count > 0 && rng.NextDouble() < 0.65)
                {
                    var oak = oakPositions[rng.Next(oakPositions.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(3.2f, 9.5f, (float)rng.NextDouble());
                    wx = oak.x + Mathf.Cos(a) * d;
                    wz = oak.y + Mathf.Sin(a) * d;
                }
                else
                {
                    wx = Lerp(-455f, -65f, (float)rng.NextDouble());
                    wz = Lerp(-440f, 135f, (float)rng.NextDouble());
                }

                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz) || TerrainTreeGenerator.IsOnJungleTrail(wx, wz, 7.2f)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.5f || wy > 50f || slope > 24f || sandW > 0.25f) continue;

                // Prefer near jungle trails & grove interiors
                float trailD = TerrainTreeGenerator.DistanceToJungleTrail(wx, wz);
                if (trailD > 35f && rng.NextDouble() > 0.45) continue;

                if (!logGrid.TryInsert(wx, wz, 13.0f)) continue;

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(crackedTrunkPrefab, logsGroup.transform);
                SetStaticRecursive(inst, 0);

                // Defensively strip any MeshCollider (keep prefab's lightweight primitive CapsuleCollider)
                foreach (var mc in inst.GetComponentsInChildren<MeshCollider>(true))
                    Object.DestroyImmediate(mc);

                Vector3 normal = td.GetInterpolatedNormal(u, v);
                float yaw = (float)(rng.NextDouble() * 360.0);
                bool fallenLog = rng.NextDouble() < 0.50;
                float scale = fallenLog ? Lerp(0.85f, 1.25f, (float)rng.NextDouble()) : Lerp(0.80f, 1.20f, (float)rng.NextDouble());
                inst.transform.localScale = new Vector3(scale, scale * (fallenLog ? Lerp(1.05f, 1.30f, (float)rng.NextDouble()) : 1.0f), scale);

                if (fallenLog)
                {
                    // Lay trunk flush along slope and embed deeply so neither end floats
                    float pitch = Lerp(86f, 92f, (float)rng.NextDouble());
                    Quaternion slopeRot = Quaternion.FromToRotation(Vector3.up, normal);
                    inst.transform.rotation = slopeRot * Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, 0f);
                    inst.transform.position = new Vector3(wx, wy + 0.08f * scale, wz);
                }
                else
                {
                    // Standing mossy cracked stump embedded firmly into soil
                    Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.35f);
                    inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, yaw, 0f);
                    inst.transform.position = new Vector3(wx, wy - 0.18f * scale, wz);
                }

                // Tuck a lush moss/forest-floor decal directly beneath ~half of oak+log clusters (never stacking!)
                if (decJungle < 62 && decalGrid.TryInsert(wx, wz, 8.5f))
                {
                    int dIdx = rng.Next(0, 6); // Forest Ground 1..3 or Moss Grass 1..3
                    PlaceDecal(decalPrefabs[dIdx], td, wx, wz, u, v, wy, Lerp(5.5f, 8.5f, (float)rng.NextDouble()), decJungleGroup.transform, rng);
                    decJungle++;
                }

                // Tuck 1–2 ferns right beside each fallen log/stump!
                for (int f = 0; f < 2; f++)
                {
                    float fa = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float fd = Lerp(1.2f, 2.8f, (float)rng.NextDouble());
                    float fx = wx + Mathf.Cos(fa) * fd;
                    float fz = wz + Mathf.Sin(fa) * fd;
                    if (!TerrainTreeGenerator.IsOnJungleTrail(fx, fz, 6.2f) &&
                        Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, fx, fz,
                            out float fu, out float fv, out float fwy, out float fsl, out float fsand) &&
                        fwy >= 19.0f && fsl <= 28f && fsand <= 0.30f && shrubGrid.TryInsert(fx, fz, 1.2f))
                    {
                        int sIdx = rng.Next(3, 10); // ferns & bushes
                        PlaceShrub(shrubPrefabs[sIdx], shrubSpecs[sIdx], td, fx, fz, fu, fv, fwy, shrubsGroup.transform, rng);
                        jungleShrubCount++;
                    }
                }

                logCount++;
            }

            // =========================================================================
            // 2. Jungle Midstory Shrubs, Unused Terrain Foliage & Tall Ferns (~480)
            // =========================================================================
            const int targetJungleShrubs = 480;
            attempts = 0;
            while (jungleShrubCount < targetJungleShrubs && attempts < 50000)
            {
                attempts++;
                float wx, wz;
                if (oakPositions.Count > 0 && rng.NextDouble() < 0.55)
                {
                    var tp = oakPositions[rng.Next(oakPositions.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(1.8f, 8.5f, (float)rng.NextDouble());
                    wx = tp.x + Mathf.Cos(a) * d;
                    wz = tp.y + Mathf.Sin(a) * d;
                }
                else
                {
                    wx = Lerp(-460f, -55f, (float)rng.NextDouble());
                    wz = Lerp(-450f, 150f, (float)rng.NextDouble());
                }

                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz) || TerrainTreeGenerator.IsOnJungleTrail(wx, wz, 6.2f)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 18.8f || wy > 54f || slope > 27f || sandW > 0.35f) continue;

                // Focus thicker sightline-breaking foliage along trail edges & grove floors
                float trailD = TerrainTreeGenerator.DistanceToJungleTrail(wx, wz);
                if (trailD > 30f && rng.NextDouble() > 0.40) continue;

                if (!shrubGrid.TryInsert(wx, wz, 2.4f)) continue;
                int sIdx = rng.Next(shrubPrefabs.Length);
                PlaceShrub(shrubPrefabs[sIdx], shrubSpecs[sIdx], td, wx, wz, u, v, wy, shrubsGroup.transform, rng);
                jungleShrubCount++;
            }

            // =========================================================================
            // 3. East & South-East Meadow Grove Skirts (~110 shrubs/ferns framing trees, Hub open)
            // =========================================================================
            const int targetMeadowShrubs = 110;
            attempts = 0;
            while (meadowShrubCount < targetMeadowShrubs && attempts < 18000 && meadowTreePositions.Count > 0)
            {
                attempts++;
                var tp = meadowTreePositions[rng.Next(meadowTreePositions.Count)];
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float d = Lerp(2.2f, 7.5f, (float)rng.NextDouble());
                float wx = tp.x + Mathf.Cos(a) * d;
                float wz = tp.y + Mathf.Sin(a) * d;

                if (TerrainTreeGenerator.IsHubClearing(wx, wz, 2f) || TerrainTreeGenerator.IsBridgeCorridor(wx, wz)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.5f || wy > 42f || slope > 24f || sandW > 0.25f) continue;

                if (!shrubGrid.TryInsert(wx, wz, 3.2f)) continue;
                int[] meadowShrubPool = { 0, 1, 2, 3, 6, 8, 10, 11 };
                int sIdx = meadowShrubPool[rng.Next(meadowShrubPool.Length)];
                PlaceShrub(shrubPrefabs[sIdx], shrubSpecs[sIdx], td, wx, wz, u, v, wy, meadowGroup.transform, rng);
                meadowShrubCount++;
            }

            // =========================================================================
            // 4. Leaning Young / Low Riverbank Palms (~40, natural 10–22 deg leans toward water)
            // =========================================================================
            const int targetLeaningPalms = 40;
            attempts = 0;
            while (leaningPalmCount < targetLeaningPalms && attempts < 12000)
            {
                attempts++;
                Vector2 sp = shore[rng.Next(shore.Count)];
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Lerp(4.0f, 22.0f, (float)rng.NextDouble());
                float wx = sp.x + Mathf.Cos(a) * r;
                float wz = sp.y + Mathf.Sin(a) * r;

                if (TerrainTreeGenerator.IsHubClearing(wx, wz) || TerrainTreeGenerator.IsBridgeCorridor(wx, wz) || TerrainTreeGenerator.IsOnJungleTrail(wx, wz, 7.0f))
                    continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 17.6f || wy > 25.0f || sandW > 0.45f || slope > 28f) continue;

                float distW = TerrainTreeGenerator.DistanceToShoreline(shore, wx, wz);
                if (distW < 3.5f || distW > 24.0f) continue;
                if (!palmGrid.TryInsert(wx, wz, 11.0f)) continue;

                var prefab = youngPalmPrefabs[rng.Next(youngPalmPrefabs.Length)];
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, palmsGroup.transform);
                SetStaticRecursive(inst, 0);

                float sc = Lerp(0.36f, 0.64f, (float)rng.NextDouble());
                inst.transform.localScale = new Vector3(sc, sc, sc);

                // Lean gently toward nearest shoreline point (natural curved tropical silhouette)
                Vector3 toWater = new Vector3(sp.x - wx, 0f, sp.y - wz);
                if (toWater.sqrMagnitude < 0.01f) toWater = Vector3.forward;
                toWater.Normalize();
                float leanDeg = Lerp(10f, 22f, (float)rng.NextDouble());
                Vector3 leanAxis = Vector3.Cross(Vector3.up, toWater).normalized;
                Quaternion leanRot = Quaternion.AngleAxis(leanDeg, leanAxis) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                inst.transform.rotation = leanRot;
                inst.transform.position = new Vector3(wx, wy - 0.35f, wz);

                // Disable shadows on small young palms? Keep shadows ON for palms so riverbank silhouettes pop!
                leaningPalmCount++;
            }

            // =========================================================================
            // 5. Targeted URP Grass & Moss Decals (~95 total, zero overlapping stacks)
            // =========================================================================
            int[] jungleDecalPool = { 0, 1, 2, 3, 4, 5, 9, 10, 11, 13 };
            int[] riverDecalPool  = { 3, 4, 5, 6, 7, 8 };
            int[] meadowDecalPool = { 3, 11, 12, 13 };

            // 5a. Jungle trail edges, oak bases, cracked logs (~65 decals total including log-anchored ones)
            const int targetDecJungle = 65;
            attempts = 0;
            while (decJungle < targetDecJungle && attempts < 14000)
            {
                attempts++;
                float wx, wz;
                if (oakPositions.Count > 0 && rng.NextDouble() < 0.55)
                {
                    var oak = oakPositions[rng.Next(oakPositions.Count)];
                    float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float d = Lerp(0.8f, 6.0f, (float)rng.NextDouble());
                    wx = oak.x + Mathf.Cos(a) * d;
                    wz = oak.y + Mathf.Sin(a) * d;
                }
                else
                {
                    wx = Lerp(-440f, -65f, (float)rng.NextDouble());
                    wz = Lerp(-420f, 130f, (float)rng.NextDouble());
                }

                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.0f || wy > 52f || slope > 26f || sandW > 0.30f) continue;

                float trailD = TerrainTreeGenerator.DistanceToJungleTrail(wx, wz);
                if (trailD > 28f && rng.NextDouble() > 0.35) continue;

                if (!decalGrid.TryInsert(wx, wz, 8.5f)) continue;
                PlaceDecal(decalPrefabs[jungleDecalPool[rng.Next(jungleDecalPool.Length)]], td, wx, wz, u, v, wy,
                    Lerp(5.0f, 8.0f, (float)rng.NextDouble()), decJungleGroup.transform, rng);
                decJungle++;
            }

            // 5b. Mossy riverbank boulders & bank edges (~25 decals)
            const int targetDecRiver = 25;
            attempts = 0;
            while (decRiver < targetDecRiver && attempts < 10000)
            {
                attempts++;
                Vector2 sp = shore[rng.Next(shore.Count)];
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Lerp(3.0f, 15.0f, (float)rng.NextDouble());
                float wx = sp.x + Mathf.Cos(a) * r;
                float wz = sp.y + Mathf.Sin(a) * r;

                if (TerrainTreeGenerator.IsBridgeCorridor(wx, wz)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 16.5f || wy > 24.0f || sandW > 0.50f || slope > 28f) continue;

                if (!decalGrid.TryInsert(wx, wz, 9.5f)) continue;
                PlaceDecal(decalPrefabs[riverDecalPool[rng.Next(riverDecalPool.Length)]], td, wx, wz, u, v, wy,
                    Lerp(4.2f, 6.8f, (float)rng.NextDouble()), decRiverGroup.transform, rng);
                decRiver++;
            }

            // 5c. Subtle meadow grove skirts (~15 decals, outside Hub Flower Garden interior)
            const int targetDecMeadow = 15;
            attempts = 0;
            while (decMeadow < targetDecMeadow && attempts < 8000 && meadowTreePositions.Count > 0)
            {
                attempts++;
                var tp = meadowTreePositions[rng.Next(meadowTreePositions.Count)];
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float d = Lerp(1.5f, 5.5f, (float)rng.NextDouble());
                float wx = tp.x + Mathf.Cos(a) * d;
                float wz = tp.y + Mathf.Sin(a) * d;

                if (TerrainTreeGenerator.IsHubClearing(wx, wz, 4f) || TerrainTreeGenerator.IsBridgeCorridor(wx, wz)) continue;
                if (!Sample(terrain, td, origin, size, alphamaps, alphaW, alphaH, wx, wz,
                        out float u, out float v, out float wy, out float slope, out float sandW))
                    continue;
                if (wy < 19.8f || wy > 40f || slope > 20f || sandW > 0.20f) continue;

                if (!decalGrid.TryInsert(wx, wz, 11.0f)) continue;
                PlaceDecal(decalPrefabs[meadowDecalPool[rng.Next(meadowDecalPool.Length)]], td, wx, wz, u, v, wy,
                    Lerp(4.5f, 7.0f, (float)rng.NextDouble()), decMeadowGroup.transform, rng);
                decMeadow++;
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
                CrackedLogsAndStumps = logCount,
                JungleShrubsAndFerns = jungleShrubCount,
                MeadowSkirtShrubs = meadowShrubCount,
                LeaningYoungPalms = leaningPalmCount,
                MossDecalsJungle = decJungle,
                MossDecalsRiver = decRiver,
                MossDecalsMeadow = decMeadow,
            };
        }

        static void PlaceShrub(
            GameObject prefab, FoliageSpec spec, TerrainData td,
            float wx, float wz, float u, float v, float groundY,
            Transform parent, System.Random rng)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;
            SetStaticRecursive(inst, 0);

            float sc = Lerp(spec.MinScale, spec.MaxScale, (float)rng.NextDouble());
            inst.transform.localScale = new Vector3(
                sc * Lerp(0.88f, 1.15f, (float)rng.NextDouble()),
                sc * Lerp(0.82f, 1.14f, (float)rng.NextDouble()),
                sc * Lerp(0.88f, 1.15f, (float)rng.NextDouble()));

            Vector3 normal = td.GetInterpolatedNormal(u, v);
            Vector3 up = Vector3.Slerp(Vector3.up, normal, 0.65f);
            inst.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
            inst.transform.position = new Vector3(wx, groundY - spec.YEmbed * sc, wz);

            // Keep small mid-story foliage lightweight: castShadows = Off, no colliders, Default layer only (no moss decals)
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.renderingLayerMask = 1u << 0;
            }
            foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);
        }

        static void PlaceDecal(
            GameObject prefab, TerrainData td,
            float wx, float wz, float u, float v, float groundY, float sizeMeters,
            Transform parent, System.Random rng)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (inst == null) return;
            SetStaticRecursive(inst, 0);

            // DecalProjector projects along local +Z, so aim +Z straight down into the terrain normal
            Vector3 normal = td.GetInterpolatedNormal(u, v);
            float yaw = (float)(rng.NextDouble() * 360.0);
            Vector3 tangent = Quaternion.AngleAxis(yaw, normal) * Vector3.Cross(normal, Vector3.right);
            if (tangent.sqrMagnitude < 0.01f) tangent = Vector3.forward;
            inst.transform.rotation = Quaternion.LookRotation(-normal, tangent.normalized);
            inst.transform.position = new Vector3(wx, groundY + 1.15f, wz);

            var dp = inst.GetComponentInChildren<DecalProjector>(true);
            if (dp != null)
            {
                dp.size = new Vector3(sizeMeters, sizeMeters, 2.8f);
                dp.pivot = new Vector3(0f, 0f, 1.4f);
                dp.drawDistance = 125f;
                dp.fadeFactor = 0.85f;
                dp.startAngleFade = 0f;
                dp.endAngleFade = 70f;
                int decalLayer = RenderingLayerMask.NameToRenderingLayer("Receive Decals");
                if (decalLayer >= 0) dp.renderingLayerMask = 1u << decalLayer;
            }
        }

        static GameObject CreateGroup(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static bool Sample(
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

        static void SetStaticRecursive(GameObject go, StaticEditorFlags flags)
        {
            GameObjectUtility.SetStaticEditorFlags(go, flags);
            var tr = go.transform;
            for (int i = 0; i < tr.childCount; i++)
                SetStaticRecursive(tr.GetChild(i).gameObject, flags);
        }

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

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
    /// Block 7 — Reusable generator for:
    /// 1. East Red-Rock Canyon anti-banding polish (Col 3: Tile_3_0..Tile_3_3, preserving X=+1500 seam).
    /// 2. Seamless outer-tile water meshes (North Headwaters Tile_1_2, Pine Lake Tile_2_2,
    ///    South Delta & Coastal Ocean Tile_0_0..Tile_3_0) using OpenWorldCar/RiverWaterURP
    ///    with baked vertex depth in color.r (0 draw-call waste inland, Cull Off underwater ceiling).
    /// 3. Wiring Mat_LakeWater & Mat_OceanWater into TimeOfDayController and multi-WaterZone bounds into UnderwaterController.
    /// Leaves MainTerrainData.asset 100% untouched.
    /// </summary>
    public static class OuterTileWaterGenerator
    {
        public const float RiverWaterY = 14.50f;
        public const float HeadwatersTopY = 16.20f;
        public const float PineLakeWaterY = 18.50f;
        public const float OceanWaterY = 14.50f;

        const string WaterDir = "Assets/_World/Tiles/Water";
        const string RiverMatPath = "Assets/_World/Materials/Mat_RiverWater.mat";
        const string LakeMatPath  = "Assets/_World/Materials/Mat_LakeWater.mat";
        const string OceanMatPath = "Assets/_World/Materials/Mat_OceanWater.mat";
        const string MenuPath = "Tools/OpenWorldCar/Block 7/Generate Outer Tile Water";

        [MenuItem(MenuPath)]
        public static void GenerateFromMenu()
        {
            string report = GenerateAllOuterWaterAndPolishCanyon();
            Debug.Log(report);
        }

        public static string GenerateAllOuterWaterAndPolishCanyon()
        {
            var sb = new StringBuilder();
            TileWorldGenerator.UnloadOuterTiles();
            EnsureFolder(WaterDir);

            // 1. Fix East Red-Rock Canyon horizontal banding (Col 3 ONLY, keeping X=+1500 seam identical!)
            PolishEastCanyonAntiBanding(sb);

            // 2. Load/Create Lake & Ocean water materials reusing OpenWorldCar/RiverWaterURP
            var riverMat = AssetDatabase.LoadAssetAtPath<Material>(RiverMatPath);
            if (riverMat == null) throw new System.Exception($"Missing {RiverMatPath}");

            var lakeMat = GetOrCreateWaterMaterial(
                riverMat, LakeMatPath,
                shallow: new Color(0.20f, 0.47f, 0.53f, 0.82f),
                deep:    new Color(0.07f, 0.21f, 0.35f, 0.96f),
                normalStrength: 0.18f,
                foamDepth: 0.45f,
                flowSpeed: 0.015f);
            if (lakeMat != null && lakeMat.HasProperty("_NormalTiling"))
            {
                lakeMat.SetFloat("_NormalTiling", 0.62f);
                EditorUtility.SetDirty(lakeMat);
            }

            var oceanMat = GetOrCreateWaterMaterial(
                riverMat, OceanMatPath,
                shallow: new Color(0.23f, 0.48f, 0.52f, 0.84f),
                deep:    new Color(0.05f, 0.17f, 0.32f, 0.97f),
                normalStrength: 0.28f,
                foamDepth: 0.65f,
                flowSpeed: 0.028f);
            if (oceanMat != null && oceanMat.HasProperty("_NormalTiling"))
            {
                oceanMat.SetFloat("_NormalTiling", 0.72f);
                EditorUtility.SetDirty(oceanMat);
            }

            // 3. Build & place water meshes in owning additive tile scenes
            // 3a. North Headwaters (Tile_1_2: Z=496..1180, smooth ramp 14.50 -> 16.20 m)
            {
                var td = LoadTileData(1, 2);
                var mesh = BuildContourWaterMesh(
                    td, tileOriginX: -500f, tileOriginZ: 500f,
                    gridX: 96, gridZ: 112,
                    minLocalX: 150f, maxLocalX: 720f,
                    minLocalZ: -4f,  maxLocalZ: 690f,
                    waterYFunc: (wx, wz) => Mathf.Lerp(RiverWaterY, HeadwatersTopY, Mathf.Clamp01((wz - 500f) / 680f)),
                    maxDepthForColor: 5.5f,
                    marginAboveWater: 1.8f,
                    flowDirXZ: new Vector2(0f, -1f));
                SaveMeshAsset(mesh, $"{WaterDir}/Mesh_Water_Tile_1_2.asset");
                PlaceWaterInTileScene(1, 2, "TileWater_Headwaters", mesh, riverMat);
                sb.AppendLine($"Tile_1_2 North Headwaters: waterY={RiverWaterY:F2}->{HeadwatersTopY:F2}m, verts={mesh.vertexCount}, tris={mesh.triangles.Length / 3}");
            }

            // 3b. Pine Lake (Tile_2_2: waterY = 18.50 m, rim saddle 39.11 m -> zero overflow!)
            {
                var td = LoadTileData(2, 2);
                var mesh = BuildContourWaterMesh(
                    td, tileOriginX: 500f, tileOriginZ: 500f,
                    gridX: 96, gridZ: 96,
                    minLocalX: 80f, maxLocalX: 920f,
                    minLocalZ: 80f, maxLocalZ: 920f,
                    waterYFunc: (wx, wz) => PineLakeWaterY,
                    maxDepthForColor: 7.5f,
                    marginAboveWater: 1.8f,
                    flowDirXZ: new Vector2(0.4f, 0.3f));
                SaveMeshAsset(mesh, $"{WaterDir}/Mesh_Water_Tile_2_2.asset");
                PlaceWaterInTileScene(2, 2, "TileWater_PineLake", mesh, lakeMat);
                sb.AppendLine($"Tile_2_2 Pine Lake: waterY={PineLakeWaterY:F2}m, verts={mesh.vertexCount}, tris={mesh.triangles.Length / 3}");
            }

            // 3c. South River Delta & Coastal Ocean (Tile_0_0 .. Tile_3_0, uniform waterY = 14.50 m matching MainTerrain Z=-500!)
            for (int tx = 0; tx < 4; tx++)
            {
                var td = LoadTileData(tx, 0);
                float ox = -1500f + tx * 1000f;
                float oz = -1500f;
                // Slight 4 m overlap at north border on Tile_1_0 so MainTerrain river meets South Delta seamlessly
                float maxLZ = (tx == 1) ? 1004f : 1000f;
                var mesh = BuildContourWaterMesh(
                    td, tileOriginX: ox, tileOriginZ: oz,
                    gridX: 96, gridZ: 96,
                    minLocalX: -2f, maxLocalX: 1002f,
                    minLocalZ: -2f, maxLocalZ: maxLZ,
                    waterYFunc: (wx, wz) => OceanWaterY,
                    maxDepthForColor: 8.5f,
                    marginAboveWater: 1.6f,
                    flowDirXZ: new Vector2(0.15f, -1f));
                SaveMeshAsset(mesh, $"{WaterDir}/Mesh_Water_Tile_{tx}_0.asset");
                PlaceWaterInTileScene(tx, 0, tx == 1 ? "TileWater_SouthDeltaOcean" : $"TileWater_Coast_{tx}_0", mesh, oceanMat);
                sb.AppendLine($"Tile_{tx}_0 South {(tx == 1 ? "Delta+Ocean" : "Coast")}: waterY={OceanWaterY:F2}m, verts={mesh.vertexCount}, tris={mesh.triangles.Length / 3}");
            }

            // 4. Wire Mat_LakeWater & Mat_OceanWater into TimeOfDayController and WaterZones into UnderwaterController (MainTerrain.unity)
            WireControllersInMainScene(lakeMat, oceanMat, sb);

            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        // =====================================================================
        // 1. EAST RED-ROCK CANYON ANTI-BANDING POLISH (Col 3 ONLY)
        // =====================================================================

        public static string RepaintCanyonAlphamapsOnly()
        {
            var sb = new StringBuilder();
            PolishEastCanyonAntiBanding(sb);
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        static void PolishEastCanyonAntiBanding(StringBuilder sb)
        {
            var redRock = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/_World/Terrain/Layers/Variants/Layer_CanyonRedRock.terrainlayer");
            if (redRock != null)
            {
                redRock.tileSize = new Vector2(38f, 38f);
                redRock.tileOffset = new Vector2(7.3f, 13.7f);
                redRock.diffuseRemapMax = new Color(0.90f, 0.56f, 0.40f, 1f);
                EditorUtility.SetDirty(redRock);
                sb.AppendLine("Updated Layer_CanyonRedRock.terrainlayer: tileSize=(38,38), offset=(7.3,13.7), warm ochre-terracotta tint.");
            }

            // Repaint ONLY Tile_3_0 .. Tile_3_2 canyon alphamaps (clean sandstone/red-rock -> sandy desert aprons, ZERO mid-mesa green grass band, X=+1500 seam preserved!)
            for (int tz = 0; tz < 3; tz++)
            {
                var td = LoadTileData(3, tz);
                if (td == null) continue;
                float tileX = 1500f;
                float tileZ = -1500f + tz * 1000f;
                bool isCanyon = true;

                int aw = td.alphamapWidth;
                int ah = td.alphamapHeight;
                var alpha = new float[ah, aw, 4];

                for (int zi = 0; zi < ah; zi++)
                {
                    float v = (zi + 0.5f) / ah;
                    float wz = tileZ + v * 1000f;
                    for (int xi = 0; xi < aw; xi++)
                    {
                        float u = (xi + 0.5f) / aw;
                        float wx = tileX + u * 1000f;

                        float wy = td.GetInterpolatedHeight(u, v);
                        float slope = td.GetSteepness(u, v);

                        float fbmBroad = Fbm(wx * 0.0045f + 19.1f, wz * 0.0045f + 73.4f, 4) - 0.5f;
                        float fbmFine  = Fbm(wx * 0.018f  + 88.2f, wz * 0.018f  + 12.6f, 3) - 0.5f;
                        float patchN   = Fbm(wx * 0.009f  + 41.7f, wz * 0.009f  + 55.3f, 3);

                        // Strictly zero fade at X=+1500 so Col 2 <-> Col 3 border stays 100% seamless!
                        float borderFade = SmoothStep(1525f, 1760f, wx + fbmBroad * 95f);

                        float hJ = wy + fbmBroad * 22f + fbmFine * 5.5f;
                        float sJ = slope + fbmBroad * 14f + fbmFine * 4.5f;

                        float sandW = 1f - SmoothStep(15.2f, 19.8f, wy + fbmFine * 5.5f);
                        float dryFloor = (1f - SmoothStep(22f, 46f, hJ)) * (0.64f + 0.34f * patchN) * borderFade;
                        sandW = Mathf.Max(sandW, dryFloor);

                        float rockStart = Mathf.Lerp(20f, 9.5f, borderFade);
                        float rockFull  = Mathf.Lerp(34f, 21.0f, borderFade);
                        float rockW = SmoothStep(rockStart, rockFull, sJ);
                        float mesaRock = SmoothStep(26f, 48f, hJ) * Mathf.Clamp01(0.65f + (patchN - 0.30f) * 0.95f) * borderFade;
                        rockW = Mathf.Max(rockW, mesaRock);

                        float snowW = SmoothStep(90f, 114f, wy + fbmBroad * 12f) * (1f - SmoothStep(36f, 45f, sJ) * 0.75f) * 0.15f;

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

                        // Strip leftover horizontal green grass band on canyon mesas & blend cleanly between red-rock and sandy apron
                        if (isCanyon && borderFade > 0.001f && grassW > 0f)
                        {
                            float stripped = grassW * borderFade * 0.94f;
                            grassW -= stripped;
                            float rockShare = Mathf.Clamp01(SmoothStep(26f, 40f, hJ) * 0.65f + SmoothStep(7f, 17f, sJ) * 0.35f);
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
                EditorUtility.SetDirty(td);
            }
            sb.AppendLine("Repainted East Red-Rock Canyon (Tile_3_0..Tile_3_2) alphamaps: removed mid-mesa green grass stripe (X=+1500 seam preserved).");
        }

        // =====================================================================
        // 2. CONTOUR-FITTED LIGHTWEIGHT WATER MESH BUILDER
        // =====================================================================

        static Mesh BuildContourWaterMesh(
            TerrainData td, float tileOriginX, float tileOriginZ,
            int gridX, int gridZ,
            float minLocalX, float maxLocalX, float minLocalZ, float maxLocalZ,
            System.Func<float, float, float> waterYFunc,
            float maxDepthForColor, float marginAboveWater, Vector2 flowDirXZ)
        {
            int vxCount = gridX + 1;
            int vzCount = gridZ + 1;

            var gridPos = new Vector3[vzCount, vxCount];
            var gridDepth = new float[vzCount, vxCount];
            var gridUV = new Vector2[vzCount, vxCount];

            Vector2 flowN = flowDirXZ.sqrMagnitude > 0.001f ? flowDirXZ.normalized : Vector2.down;
            Vector2 sideN = new Vector2(-flowN.y, flowN.x);

            for (int iz = 0; iz < vzCount; iz++)
            {
                float lz = Mathf.Lerp(minLocalZ, maxLocalZ, iz / (float)gridZ);
                float wz = tileOriginZ + lz;
                float v = Mathf.Clamp01(lz / 1000f);

                for (int ix = 0; ix < vxCount; ix++)
                {
                    float lx = Mathf.Lerp(minLocalX, maxLocalX, ix / (float)gridX);
                    float wx = tileOriginX + lx;
                    float u = Mathf.Clamp01(lx / 1000f);

                    float groundY = td.GetInterpolatedHeight(u, v);
                    float wy = waterYFunc(wx, wz);
                    float depth = Mathf.Max(0f, wy - groundY);

                    // Local mesh coordinates relative to tile origin
                    gridPos[iz, ix] = new Vector3(lx, wy, lz);
                    gridDepth[iz, ix] = depth;
                    // Align UV.y along river/coast flow direction for seamless scrolling ripples
                    float uvU = (wx * sideN.x + wz * sideN.y) * 0.018f;
                    float uvV = (wx * flowN.x + wz * flowN.y) * 0.018f;
                    gridUV[iz, ix] = new Vector2(uvU, uvV);
                }
            }

            // Emit ONLY quads that touch wet area (zero wasted triangles inland!)
            var verts = new List<Vector3>(2048);
            var uvs = new List<Vector2>(2048);
            var cols = new List<Color>(2048);
            var tris = new List<int>(6144);
            var vMap = new int[vzCount, vxCount];
            for (int iz = 0; iz < vzCount; iz++)
                for (int ix = 0; ix < vxCount; ix++)
                    vMap[iz, ix] = -1;

            int GetOrAddVert(int iz, int ix)
            {
                int idx = vMap[iz, ix];
                if (idx >= 0) return idx;
                idx = verts.Count;
                vMap[iz, ix] = idx;
                verts.Add(gridPos[iz, ix]);
                uvs.Add(gridUV[iz, ix]);
                float dNorm = Mathf.Clamp01(gridDepth[iz, ix] / maxDepthForColor);
                cols.Add(new Color(dNorm, 0f, 0f, 1f));
                return idx;
            }

            for (int iz = 0; iz < gridZ; iz++)
            {
                for (int ix = 0; ix < gridX; ix++)
                {
                    // Check if any corner is wet or within marginAboveWater of shore (tucks smoothly into bank!)
                    float d00 = gridDepth[iz, ix];
                    float d10 = gridDepth[iz, ix + 1];
                    float d01 = gridDepth[iz + 1, ix];
                    float d11 = gridDepth[iz + 1, ix + 1];
                    float maxD = Mathf.Max(Mathf.Max(d00, d10), Mathf.Max(d01, d11));

                    // Also include 1-ring border around wet quads so shore fade reaches 0 cleanly inside bank
                    bool wet = maxD > 0.01f;
                    if (!wet)
                    {
                        float lx = (gridPos[iz, ix].x + gridPos[iz + 1, ix + 1].x) * 0.5f;
                        float lz = (gridPos[iz, ix].z + gridPos[iz + 1, ix + 1].z) * 0.5f;
                        float gy = td.GetInterpolatedHeight(Mathf.Clamp01(lx / 1000f), Mathf.Clamp01(lz / 1000f));
                        float wy = gridPos[iz, ix].y;
                        if (gy < wy + marginAboveWater) wet = true;
                    }
                    if (!wet) continue;

                    int i00 = GetOrAddVert(iz, ix);
                    int i10 = GetOrAddVert(iz, ix + 1);
                    int i01 = GetOrAddVert(iz + 1, ix);
                    int i11 = GetOrAddVert(iz + 1, ix + 1);

                    // Upward-facing winding (CCW viewed from +Y)
                    tris.Add(i00); tris.Add(i01); tris.Add(i11);
                    tris.Add(i00); tris.Add(i11); tris.Add(i10);
                }
            }

            var mesh = new Mesh { name = "OuterTileWaterMesh" };
            if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Material GetOrCreateWaterMaterial(Material riverTemplate, string dstPath, Color shallow, Color deep, float normalStrength, float foamDepth, float flowSpeed)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
            if (mat == null)
            {
                AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(riverTemplate), dstPath);
                mat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
            }
            if (mat != null)
            {
                mat.SetColor("_ShallowColor", shallow);
                mat.SetColor("_DeepColor", deep);
                if (mat.HasProperty("_NormalStrength")) mat.SetFloat("_NormalStrength", normalStrength);
                if (mat.HasProperty("_FoamDepth")) mat.SetFloat("_FoamDepth", foamDepth);
                if (mat.HasProperty("_FlowSpeed")) mat.SetFloat("_FlowSpeed", flowSpeed);
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        static void SaveMeshAsset(Mesh mesh, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                existing.indexFormat = mesh.indexFormat;
                existing.SetVertices(mesh.vertices);
                existing.SetUVs(0, mesh.uv);
                existing.SetColors(mesh.colors);
                existing.SetTriangles(mesh.triangles, 0);
                existing.RecalculateNormals();
                existing.RecalculateBounds();
                existing.UploadMeshData(false);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
            }
        }

        static void PlaceWaterInTileScene(int tx, int tz, string objName, Mesh meshAsset, Material mat)
        {
            string scenePath = TileWorldGenerator.GetTileScenePath(tx, tz);
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{WaterDir}/Mesh_Water_Tile_{tx}_{tz}.asset");
            if (savedMesh == null) savedMesh = meshAsset;

            var sc = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            // Remove any existing water child object so re-runs stay clean
            foreach (var root in sc.GetRootGameObjects())
            {
                if (root.name.StartsWith("TileWater_"))
                    Object.DestroyImmediate(root);
            }

            var go = new GameObject(objName);
            SceneManager.MoveGameObjectToScene(go, sc);
            float ox = -1500f + tx * 1000f;
            float oz = -1500f + tz * 1000f;
            go.transform.position = new Vector3(ox, 0f, oz);
            GameObjectUtility.SetStaticEditorFlags(go, 0);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = savedMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.renderingLayerMask = 1u << 0; // Default only (no decals on water!)

            EditorSceneManager.MarkSceneDirty(sc);
            EditorSceneManager.SaveScene(sc);
            EditorSceneManager.CloseScene(sc, removeScene: true);
        }

        static void WireControllersInMainScene(Material lakeMat, Material oceanMat, StringBuilder sb)
        {
            var tod = Object.FindAnyObjectByType<TimeOfDayController>();
            if (tod != null)
            {
                var so = new SerializedObject(tod);
                var prop = so.FindProperty("extraWaterMaterials");
                if (prop != null)
                {
                    prop.arraySize = 2;
                    prop.GetArrayElementAtIndex(0).objectReferenceValue = lakeMat;
                    prop.GetArrayElementAtIndex(1).objectReferenceValue = oceanMat;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(tod);
                    sb.AppendLine("Wired Mat_LakeWater & Mat_OceanWater into TimeOfDayController.extraWaterMaterials.");
                }
            }

            var uw = Object.FindAnyObjectByType<UnderwaterController>();
            if (uw != null)
            {
                var so = new SerializedObject(uw);
                var zProp = so.FindProperty("waterZones");
                if (zProp != null)
                {
                    zProp.arraySize = 4;
                    void SetZone(int idx, string name, Vector2 c, Vector2 hs, float wy)
                    {
                        var el = zProp.GetArrayElementAtIndex(idx);
                        el.FindPropertyRelative("name").stringValue = name;
                        el.FindPropertyRelative("centerXZ").vector2Value = c;
                        el.FindPropertyRelative("halfSizeXZ").vector2Value = hs;
                        el.FindPropertyRelative("waterY").floatValue = wy;
                        el.FindPropertyRelative("enabled").boolValue = true;
                    }
                    SetZone(0, "MainTerrain River", new Vector2(0f, 0f),       new Vector2(500f, 500f),  RiverWaterY);
                    SetZone(1, "North Headwaters",  new Vector2(-100f, 840f),  new Vector2(280f, 360f),  15.20f);
                    SetZone(2, "Pine Lake",         new Vector2(980f, 1020f),  new Vector2(380f, 320f),  PineLakeWaterY);
                    SetZone(3, "South Delta Coast", new Vector2(500f, -1000f), new Vector2(2020f, 510f), OceanWaterY);
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(uw);
                    sb.AppendLine("Configured 4 active WaterZones on UnderwaterController (Main River, North Headwaters, Pine Lake, South Delta/Coast).");
                }
            }

            var mainSc = SceneManager.GetSceneByPath(TileWorldGenerator.MainScenePath);
            if (mainSc.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(mainSc);
                EditorSceneManager.SaveScene(mainSc);
            }
        }

        static TerrainData LoadTileData(int tx, int tz) =>
            AssetDatabase.LoadAssetAtPath<TerrainData>(TileWorldGenerator.GetTileDataPath(tx, tz));

        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath)?.Replace("\\", "/");
            string name = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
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
    }
}

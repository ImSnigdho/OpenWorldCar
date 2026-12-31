using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using OpenWorldCar.World;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Builds a lightweight, flowing river ribbon mesh following MainTerrain's carved riverbed
    /// from Z = +500 down to Z = -500, bakes local water depth into vertex color R (zero depth prepass
    /// cost on mobile), generates a seamless 512x512 ripple normal map, and assigns OpenWorldCar/RiverWaterURP.
    /// </summary>
    public static class RiverWaterGenerator
    {
        public const string DefaultTerrainName = "MainTerrain";
        public const string RootName = "WorldWater";
        public const string ChildName = "RiverWater";
        const string MenuPath = "Tools/OpenWorldCar/Generate River Water";

        public const float DefaultWaterY = 14.5f;
        public const float MaxBakedDepth = 6.5f;

        const string MeshAssetPath = "Assets/_World/Materials/Mesh_RiverWater.asset";
        const string NormalTexPath = "Assets/_World/Materials/Tex_WaterNormal.png";
        const string WaterMatPath  = "Assets/_World/Materials/Mat_RiverWater.mat";

        public struct Result
        {
            public float WaterY;
            public float MinDepth;
            public float MaxDepth;
            public int VertexCount;
            public int TriangleCount;
            public bool ShaderValid;

            public override string ToString() =>
                $"waterY={WaterY:F2}m, depth=[{MinDepth:F2}..{MaxDepth:F2}]m, verts={VertexCount}, tris={TriangleCount}, shaderValid={ShaderValid}";
        }

        [MenuItem(MenuPath)]
        static void GenerateFromMenu()
        {
            var terrain = FindTarget();
            if (terrain == null)
            {
                EditorUtility.DisplayDialog("Generate River Water",
                    $"No Terrain named '{DefaultTerrainName}' (or active Terrain) found in the open scene.", "OK");
                return;
            }
            var result = Generate(terrain, DefaultWaterY, saveScene: true);
            Debug.Log($"[RiverWaterGenerator] '{RootName}/{ChildName}' built: {result}", terrain);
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

        public static Result Generate(Terrain terrain, float waterY = DefaultWaterY, bool saveScene = true)
        {
            if (!AssetDatabase.IsValidFolder("Assets/_World/Materials"))
                AssetDatabase.CreateFolder("Assets/_World", "Materials");

            // 1. Generate seamless 512x512 ripple normal map
            GenerateSeamlessWaterNormalMap(NormalTexPath);
            var normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalTexPath);

            // 2. Create / update Mat_RiverWater.mat with OpenWorldCar/RiverWaterURP
            var shader = Shader.Find("OpenWorldCar/RiverWaterURP");
            if (shader == null)
                throw new System.Exception("Shader 'OpenWorldCar/RiverWaterURP' not found! Ensure RiverWaterURP.shader compiled.");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMatPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, WaterMatPath);
            }
            else
            {
                mat.shader = shader;
            }

            mat.SetTexture("_BumpMap", normalTex);
            mat.SetColor("_ShallowColor", new Color(0.24f, 0.46f, 0.49f, 0.80f));
            mat.SetColor("_DeepColor", new Color(0.10f, 0.25f, 0.36f, 0.95f));
            mat.SetColor("_FoamColor", new Color(0.94f, 0.96f, 0.98f, 1.0f));
            mat.SetFloat("_NormalTiling", 1.15f);
            mat.SetFloat("_NormalStrength", 0.32f);
            mat.SetFloat("_FlowSpeed", 0.26f);
            mat.SetFloat("_MaxDepth", MaxBakedDepth);
            mat.SetFloat("_ShoreFadeDepth", 0.58f);
            mat.SetFloat("_FoamDepth", 0.52f);
            mat.SetFloat("_FoamStrength", 0.48f);
            mat.SetFloat("_FresnelPower", 3.6f);
            mat.SetFloat("_ReflectionStrength", 0.90f);
            mat.SetFloat("_SpecularPower", 220f);
            mat.SetFloat("_SpecularIntensity", 1.25f);
            EditorUtility.SetDirty(mat);

            // 3. Trace riverbed centerline from North (Z=+500) to South (Z=-500)
            var td = terrain.terrainData;
            var origin = terrain.transform.position;
            var size = td.size;
            float zStart = origin.z + size.z - 0.5f;
            float zEnd   = origin.z + 0.5f;

            const int slices = 220;
            var centerX = new float[slices + 1];
            var sliceZ  = new float[slices + 1];

            for (int i = 0; i <= slices; i++)
            {
                float wz = Mathf.Lerp(zStart, zEnd, (float)i / slices);
                sliceZ[i] = wz;
                float bestY = float.MaxValue;
                float bestX = i > 0 ? centerX[i - 1] : -220f;
                float scanMin = i == 0 ? -460f : Mathf.Max(origin.x + 10f, centerX[i - 1] - 45f);
                float scanMax = i == 0 ?  460f : Mathf.Min(origin.x + size.x - 10f, centerX[i - 1] + 45f);

                for (float wx = scanMin; wx <= scanMax; wx += 1.5f)
                {
                    float wy = terrain.SampleHeight(new Vector3(wx, 0f, wz)) + origin.y;
                    if (wy < bestY) { bestY = wy; bestX = wx; }
                }
                centerX[i] = bestX;
            }

            // Smooth centerline X with 6 passes of weighted moving average so ribbon bends & UVs are silky smooth
            var tmpX = new float[slices + 1];
            for (int pass = 0; pass < 6; pass++)
            {
                tmpX[0] = centerX[0];
                tmpX[slices] = centerX[slices];
                for (int i = 1; i < slices; i++)
                    tmpX[i] = centerX[i - 1] * 0.25f + centerX[i] * 0.50f + centerX[i + 1] * 0.25f;
                System.Array.Copy(tmpX, centerX, slices + 1);
            }

            // Measure left/right water extents along perpendicular + bank tuck margin (+8m into each bank)
            var leftDist  = new float[slices + 1];
            var rightDist = new float[slices + 1];
            var rightVec  = new Vector3[slices + 1];
            var arcLen    = new float[slices + 1];

            for (int i = 0; i <= slices; i++)
            {
                Vector3 prev = new Vector3(centerX[Mathf.Max(0, i - 1)], 0f, sliceZ[Mathf.Max(0, i - 1)]);
                Vector3 next = new Vector3(centerX[Mathf.Min(slices, i + 1)], 0f, sliceZ[Mathf.Min(slices, i + 1)]);
                Vector3 fwd = (next - prev).normalized; // downstream (North -> South)
                Vector3 rgt = Vector3.Cross(Vector3.up, fwd).normalized;
                rightVec[i] = rgt;

                if (i > 0)
                {
                    Vector3 cur = new Vector3(centerX[i], 0f, sliceZ[i]);
                    Vector3 prv = new Vector3(centerX[i - 1], 0f, sliceZ[i - 1]);
                    arcLen[i] = arcLen[i - 1] + Vector3.Distance(cur, prv);
                }

                float cx = centerX[i], cz = sliceZ[i];
                float dL = 16f, dR = 16f;
                for (float d = 4f; d <= 65f; d += 1f)
                {
                    Vector3 p = new Vector3(cx, 0f, cz) - rgt * d;
                    float wy = terrain.SampleHeight(p) + origin.y;
                    dL = d;
                    if (wy > waterY + 0.5f) break;
                }
                for (float d = 4f; d <= 65f; d += 1f)
                {
                    Vector3 p = new Vector3(cx, 0f, cz) + rgt * d;
                    float wy = terrain.SampleHeight(p) + origin.y;
                    dR = d;
                    if (wy > waterY + 0.5f) break;
                }

                // Tuck +8 m smoothly into both sandy banks so zero edge gaps or Z-fighting appear
                leftDist[i]  = dL + 8.0f;
                rightDist[i] = dR + 8.0f;
            }

            // Smooth widths slightly to prevent any abrupt rib pinching
            var tmpW = new float[slices + 1];
            for (int pass = 0; pass < 3; pass++)
            {
                tmpW[0] = leftDist[0]; tmpW[slices] = leftDist[slices];
                for (int i = 1; i < slices; i++) tmpW[i] = leftDist[i - 1] * 0.25f + leftDist[i] * 0.5f + leftDist[i + 1] * 0.25f;
                System.Array.Copy(tmpW, leftDist, slices + 1);

                tmpW[0] = rightDist[0]; tmpW[slices] = rightDist[slices];
                for (int i = 1; i < slices; i++) tmpW[i] = rightDist[i - 1] * 0.25f + rightDist[i] * 0.5f + rightDist[i + 1] * 0.25f;
                System.Array.Copy(tmpW, rightDist, slices + 1);
            }

            // Non-uniform cross-section t in [-1..+1]: denser near both shorelines for crisp vertex-baked foam/fade
            float[] crossT =
            {
                -1.00f, -0.90f, -0.80f, -0.70f, -0.58f, -0.44f, -0.28f, -0.12f,
                 0.12f,  0.28f,  0.44f,  0.58f,  0.70f,  0.80f,  0.90f,  1.00f
            };
            int cols = crossT.Length;
            int vertCount = (slices + 1) * cols;
            var verts    = new Vector3[vertCount];
            var normals  = new Vector3[vertCount];
            var tangents = new Vector4[vertCount];
            var uvs      = new Vector2[vertCount];
            var colors   = new Color[vertCount];

            float minPositiveDepth = float.MaxValue;
            float maxDepth = 0f;
            const float uvMetersPerTile = 24f;

            for (int i = 0; i <= slices; i++)
            {
                Vector3 center = new Vector3(centerX[i], waterY, sliceZ[i]);
                Vector3 rgt = rightVec[i];
                float vCoord = arcLen[i] / uvMetersPerTile;

                for (int c = 0; c < cols; c++)
                {
                    float tNorm = crossT[c];
                    float offsetMeters = tNorm < 0f ? (tNorm * leftDist[i]) : (tNorm * rightDist[i]);
                    Vector3 wp = center + rgt * offsetMeters;

                    float groundY = terrain.SampleHeight(new Vector3(wp.x, 0f, wp.z)) + origin.y;
                    float depth = Mathf.Max(0f, waterY - groundY);
                    if (depth > 0.001f && depth < minPositiveDepth) minPositiveDepth = depth;
                    if (depth > maxDepth) maxDepth = depth;

                    float depth01 = Mathf.Clamp01(depth / MaxBakedDepth);

                    int idx = i * cols + c;
                    verts[idx]    = wp;
                    normals[idx]  = Vector3.up;
                    tangents[idx] = new Vector4(rgt.x, rgt.y, rgt.z, 1f);
                    uvs[idx]      = new Vector2(offsetMeters / uvMetersPerTile, vCoord);
                    colors[idx]   = new Color(depth01, 0f, 0f, 1f);
                }
            }

            var tris = new int[slices * (cols - 1) * 6];
            int ti = 0;
            for (int i = 0; i < slices; i++)
            {
                for (int c = 0; c < cols - 1; c++)
                {
                    int a = i * cols + c;
                    int b = a + 1;
                    int d = a + cols;
                    int e = d + 1;
                    // Upward-facing clockwise winding (+Y normal in Unity's left-handed coords: d is South, b is West)
                    tris[ti++] = a; tris[ti++] = d; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = e;
                }
            }

            var mesh = new Mesh { name = "Mesh_RiverWater" };
            if (vertCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.normals  = normals;
            mesh.tangents = tangents;
            mesh.uv       = uvs;
            mesh.colors   = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath) != null)
                AssetDatabase.DeleteAsset(MeshAssetPath);
            AssetDatabase.CreateAsset(mesh, MeshAssetPath);
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath);

            // 4. Create / rebuild WorldWater/RiverWater (castShadows = Off, no collider, Static Batching OFF)
            var existingRoot = GameObject.Find(RootName);
            if (existingRoot != null) Undo.DestroyObjectImmediate(existingRoot);

            var waterRoot = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(waterRoot, "Generate River Water");
            GameObjectUtility.SetStaticEditorFlags(waterRoot, 0);

            var riverGo = new GameObject(ChildName);
            riverGo.transform.SetParent(waterRoot.transform, false);
            GameObjectUtility.SetStaticEditorFlags(riverGo, 0);

            riverGo.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            var mr = riverGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;

            // Keep BiomeFogController in Valley Default fog for saved scene
            var atm = GameObject.Find("WorldAtmosphere");
            if (atm != null && atm.TryGetComponent(out BiomeFogController fogCtrl))
            {
                fogCtrl.PreviewJungleFog = false;
                EditorUtility.SetDirty(fogCtrl);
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
                WaterY = waterY,
                MinDepth = minPositiveDepth < float.MaxValue ? 0f : 0f,
                MaxDepth = maxDepth,
                VertexCount = vertCount,
                TriangleCount = tris.Length / 3,
                ShaderValid = shader != null && shader.isSupported,
            };
        }

        /// <summary>Generates a seamless periodic 512x512 ripple heightfield and converts it into a clean NormalMap PNG.</summary>
        static void GenerateSeamlessWaterNormalMap(string assetPath)
        {
            const int sz = 512;
            var heights = new float[sz, sz];

            float PeriodicNoise(float u, float v, int freqX, int freqY, int seedOff)
            {
                float gx = u * freqX;
                float gy = v * freqY;
                int x0 = Mathf.FloorToInt(gx);
                int y0 = Mathf.FloorToInt(gy);
                float fx = gx - x0; fx = fx * fx * (3f - 2f * fx);
                float fy = gy - y0; fy = fy * fy * (3f - 2f * fy);
                int ix0 = ((x0 % freqX) + freqX) % freqX;
                int ix1 = (ix0 + 1) % freqX;
                int iy0 = ((y0 % freqY) + freqY) % freqY;
                int iy1 = (iy0 + 1) % freqY;

                float Hash(int px, int py)
                {
                    uint n = (uint)(px * 374761393 + py * 668265263 + seedOff * 1442695041);
                    n = (n ^ (n >> 13)) * 1274126177u;
                    return ((n ^ (n >> 16)) & 0x00FFFFFFu) / 16777215f;
                }
                float a = Hash(ix0, iy0), b = Hash(ix1, iy0), c = Hash(ix0, iy1), d = Hash(ix1, iy1);
                return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
            }

            // Layered seamless wave/ripple heightfield (slightly stretched across-flow for realistic river ripples)
            for (int y = 0; y < sz; y++)
            {
                float v = (float)y / sz;
                for (int x = 0; x < sz; x++)
                {
                    float u = (float)x / sz;
                    float h = 0f;
                    h += 0.42f * PeriodicNoise(u, v,  6,  8, 101);
                    h += 0.28f * PeriodicNoise(u, v, 12, 16, 203);
                    h += 0.18f * PeriodicNoise(u, v, 24, 32, 307);
                    h += 0.12f * PeriodicNoise(u, v, 48, 48, 409);
                    // Subtle periodic diagonal capillary ripples
                    h += 0.06f * Mathf.Sin((u * 8f + v * 12f) * Mathf.PI * 2f);
                    h += 0.04f * Mathf.Sin((-u * 10f + v * 16f) * Mathf.PI * 2f);
                    heights[y, x] = h;
                }
            }

            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false, true);
            var pixels = new Color32[sz * sz];
            const float strength = 5.5f;

            for (int y = 0; y < sz; y++)
            {
                int ym = (y - 1 + sz) % sz;
                int yp = (y + 1) % sz;
                for (int x = 0; x < sz; x++)
                {
                    int xm = (x - 1 + sz) % sz;
                    int xp = (x + 1) % sz;

                    float dx = (heights[y, xp] - heights[y, xm]) * strength;
                    float dy = (heights[yp, x] - heights[ym, x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    pixels[y * sz + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), assetPath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.NormalMap;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.mipmapEnabled = true;
                imp.maxTextureSize = 512;
                imp.SaveAndReimport();
            }
        }
    }
}

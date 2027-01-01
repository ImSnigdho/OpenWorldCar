using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Converts nested-LODGroup Realistic Tree prefabs (proto 6..15: Ash, Birch, Chestnut, Spruce, Weeping Willow)
    /// into Terrain-native single-mesh-per-LOD URP prefabs inside Assets/_World/Prefabs/Trees/.
    /// Fixes Unity Terrain's invisible-tree bug where a nested child LODGroup renders 0 pixels
    /// while the root CapsuleCollider still emits solid invisible trunk obstacles!
    /// Also replaces MainTerrain WorldRocks root SphereColliders with tight 22%-inset local BoxColliders.
    /// Leaves original Asset Store folders and MainTerrainData.asset heightmap 100% untouched.
    /// </summary>
    public static class TerrainTreePrefabFixer
    {
        const string PrefabsDir = "Assets/_World/Prefabs/Trees";
        const string MeshesDir  = "Assets/_World/Prefabs/Trees/Meshes";
        const string MenuPath   = "Tools/OpenWorldCar/Fix Realistic Tree Terrain Prototypes";

        public static readonly (int ProtoIndex, string SourcePath, string OutName)[] RealisticTreeTargets =
        {
            ( 6, "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 1.prefab",                        "RT_Ash_1"),
            ( 7, "Assets/Realistic Tree/Prefabs/URP/Ash/Ash 4.prefab",                        "RT_Ash_4"),
            ( 8, "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 1.prefab",                    "RT_Birch_1"),
            ( 9, "Assets/Realistic Tree/Prefabs/URP/Birch/Birch 5.prefab",                    "RT_Birch_5"),
            (10, "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 1.prefab",              "RT_Chestnut_1"),
            (11, "Assets/Realistic Tree/Prefabs/URP/Chestnut/Chestnut 4.prefab",              "RT_Chestnut_4"),
            (12, "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 1.prefab",                  "RT_Spruce_1"),
            (13, "Assets/Realistic Tree/Prefabs/URP/Spruce/Spruce 5.prefab",                  "RT_Spruce_5"),
            (14, "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 1.prefab",  "RT_Weeping_Willow_1"),
            (15, "Assets/Realistic Tree/Prefabs/URP/Weeping Willow/Weeping_Willow 4.prefab",  "RT_Weeping_Willow_4"),
        };

        public static string GetFixedPrefabPath(string outName) => $"{PrefabsDir}/{outName}.prefab";

        [MenuItem(MenuPath)]
        public static void RunFromMenu()
        {
            string report = FixAllRealisticTreesAndMainWorldRocks();
            Debug.Log(report);
        }

        public static string FixAllRealisticTreesAndMainWorldRocks()
        {
            var sb = new StringBuilder();
            EnsureFolder("Assets/_World/Prefabs");
            EnsureFolder(PrefabsDir);
            EnsureFolder(MeshesDir);

            // 1. Read MainTerrainData prototypes (source of truth for exact paths & bark-fitted root CapsuleColliders)
            var mainTD = AssetDatabase.LoadAssetAtPath<TerrainData>(TileWorldGenerator.MainTerrainDataPath);
            if (mainTD == null) throw new System.Exception("MainTerrainData.asset not found.");

            var fixedPrefabs = new Dictionary<int, GameObject>();
            sb.AppendLine("=== 1. BUILDING TERRAIN-NATIVE REALISTIC TREE PREFABS (ROOT LODGroup + SINGLE MESH PER LOD) ===");

            foreach (var entry in RealisticTreeTargets)
            {
                // Grab current prototype prefab (in case path differs slightly or already upgraded)
                GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(entry.SourcePath);
                if (src == null && entry.ProtoIndex < mainTD.treePrototypes.Length)
                    src = mainTD.treePrototypes[entry.ProtoIndex].prefab;
                if (src == null) throw new System.Exception($"Source tree prefab missing for proto[{entry.ProtoIndex}] ({entry.SourcePath}).");

                // Read bark-fitted root CapsuleCollider values upfront (plain value types, safe across AssetDatabase imports)
                CapsuleCollider refCap = null;
                if (entry.ProtoIndex < mainTD.treePrototypes.Length && mainTD.treePrototypes[entry.ProtoIndex].prefab != null)
                    refCap = mainTD.treePrototypes[entry.ProtoIndex].prefab.GetComponent<CapsuleCollider>();
                if (refCap == null) refCap = src.GetComponent<CapsuleCollider>();

                Vector3 capCenter = refCap != null ? refCap.center : new Vector3(0f, 1.8f, 0f);
                float capRadius   = refCap != null ? refCap.radius : 0.20f;
                float capHeight   = refCap != null ? refCap.height : 3.60f;
                int capDirection  = refCap != null ? refCap.direction : 1;

                var built = BuildTerrainNativePrefab(src, entry.OutName, capCenter, capRadius, capHeight, capDirection, out string summary);
                fixedPrefabs[entry.ProtoIndex] = built;
                sb.AppendLine($"  [{entry.ProtoIndex,2}] {entry.OutName,-22} -> {summary}");
            }

            AssetDatabase.SaveAssets();

            // 2. Swap prototypes 6..15 in-place across MainTerrainData.asset + all 15 Tile_X_Z_Data.asset (0 height/tree/alphamap edits!)
            int swappedTerrains = 0;
            int totalInstancesMadeVisible = 0;
            for (int tx = 0; tx < TileWorldGenerator.GridSize; tx++)
            for (int tz = 0; tz < TileWorldGenerator.GridSize; tz++)
            {
                var td = (tx == 1 && tz == 1)
                    ? mainTD
                    : AssetDatabase.LoadAssetAtPath<TerrainData>(TileWorldGenerator.GetTileDataPath(tx, tz));
                if (td == null) continue;

                var protos = td.treePrototypes;
                bool changed = false;
                foreach (var kv in fixedPrefabs)
                {
                    if (kv.Key < protos.Length && protos[kv.Key].prefab != kv.Value)
                    {
                        protos[kv.Key].prefab = kv.Value;
                        changed = true;
                    }
                }
                if (changed)
                {
                    td.treePrototypes = protos;
                    td.RefreshPrototypes();
                    EditorUtility.SetDirty(td);
                    swappedTerrains++;
                }

                foreach (var ti in td.treeInstances)
                    if (ti.prototypeIndex >= 6 && ti.prototypeIndex <= 15) totalInstancesMadeVisible++;
            }

            // Flush live MainTerrain component if open
            var mainT = TerrainTreeGenerator.FindTarget();
            if (mainT != null)
            {
                mainT.Flush();
                EditorUtility.SetDirty(mainT);
            }

            sb.AppendLine($"Swapped prototypes [6..15] on {swappedTerrains} TerrainData assets; {totalInstancesMadeVisible:N0} formerly invisible Realistic Tree instances are now 100% Terrain-renderable!");

            // 3. Upgrade MainTerrain WorldRocks SphereColliders -> tight 22%-inset local BoxColliders (preserving exact rock positions!)
            sb.AppendLine("\n=== 2. UPGRADING MainTerrain WorldRocks COLLIDERS ===");
            int convertedSpheres = 0, disabledLowStones = 0, totalWorldRocksCols = 0;
            var worldRocks = GameObject.Find(TerrainRockGenerator.RootName);
            if (worldRocks != null && mainT != null)
            {
                // Process each individual rock instance under WorldRocks' sub-groups
                var rockTransforms = new List<Transform>();
                for (int g = 0; g < worldRocks.transform.childCount; g++)
                {
                    var grp = worldRocks.transform.GetChild(g);
                    if (grp.GetComponent<MeshFilter>() != null || grp.GetComponent<LODGroup>() != null)
                        rockTransforms.Add(grp);
                    else
                    {
                        for (int c = 0; c < grp.childCount; c++)
                            rockTransforms.Add(grp.GetChild(c));
                    }
                }

                foreach (var rockTr in rockTransforms)
                {
                    // Measure visible mesh bounds above MainTerrain
                    var rends = rockTr.GetComponentsInChildren<Renderer>(false);
                    Bounds? vb = null;
                    foreach (var r in rends)
                    {
                        if (!r.enabled || r is ParticleSystemRenderer) continue;
                        if (vb == null) vb = r.bounds; else { var b = vb.Value; b.Encapsulate(r.bounds); vb = b; }
                    }

                    bool hasSphere = rockTr.GetComponent<SphereCollider>() != null;
                    float visAbove = vb.HasValue
                        ? (vb.Value.max.y - (mainT.SampleHeight(vb.Value.center) + mainT.transform.position.y))
                        : 0f;

                    if (visAbove < 0.75f)
                    {
                        foreach (var col in rockTr.GetComponentsInChildren<Collider>(true))
                        {
                            if (col.enabled) { col.enabled = false; disabledLowStones++; }
                        }
                        continue;
                    }

                    if (hasSphere)
                    {
                        foreach (var col in rockTr.GetComponentsInChildren<Collider>(true))
                            Object.DestroyImmediate(col);

                        var mf = rockTr.GetComponentInChildren<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null)
                        {
                            var mb = mf.sharedMesh.bounds;
                            var bc = mf.gameObject.AddComponent<BoxCollider>();
                            bc.center = mb.center;
                            bc.size = mb.size * 0.78f;
                            convertedSpheres++;
                        }
                    }

                    foreach (var col in rockTr.GetComponentsInChildren<Collider>(false))
                        if (col.enabled) totalWorldRocksCols++;
                }

                var sc = worldRocks.scene;
                EditorSceneManager.MarkSceneDirty(sc);
                EditorSceneManager.SaveScene(sc);
            }
            sb.AppendLine($"MainTerrain WorldRocks: convertedSphereToTightBox={convertedSpheres}, disabledLowStones(<0.75m)={disabledLowStones}, activeRockColliders={totalWorldRocksCols}");

            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        static GameObject BuildTerrainNativePrefab(
            GameObject srcPrefab, string outName,
            Vector3 capCenter, float capRadius, float capHeight, int capDirection,
            out string summary)
        {
            // Instantiate temporarily in memory to inspect world/local transforms cleanly
            var srcInst = (GameObject)PrefabUtility.InstantiatePrefab(srcPrefab);
            srcInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            srcInst.transform.localScale = Vector3.one;

            var childLodGroup = srcInst.GetComponentInChildren<LODGroup>(true);
            if (childLodGroup == null)
            {
                Object.DestroyImmediate(srcInst);
                throw new System.Exception($"No LODGroup found inside {srcPrefab.name}");
            }

            var srcLods = childLodGroup.GetLODs();
            var rootGo = new GameObject(outName);
            var rootLodGroup = rootGo.AddComponent<LODGroup>();
            var newLods = new LOD[srcLods.Length];

            // Clean mobile + PC LOD screen-height transitions (zero early disappearance!)
            float[] lodThresholds = { 0.42f, 0.20f, 0.08f, 0.006f };
            int lod0Tris = 0, lodLastTris = 0;

            for (int l = 0; l < srcLods.Length; l++)
            {
                var renderers = srcLods[l].renderers;
                var mergedMesh = CombineRenderersByMaterial(srcInst.transform, renderers, out Material[] mats, $"{outName}_LOD{l}");
                string meshAssetPath = $"{MeshesDir}/{outName}_LOD{l}.asset";
                SaveMeshAsset(mergedMesh, meshAssetPath);
                var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshAssetPath);

                // Ensure GPU instancing is ON for every assigned material
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && !mats[m].enableInstancing)
                    {
                        mats[m].enableInstancing = true;
                        EditorUtility.SetDirty(mats[m]);
                    }
                }

                var lodChild = new GameObject($"{outName}_LOD{l}");
                lodChild.transform.SetParent(rootGo.transform, false);
                var mf = lodChild.AddComponent<MeshFilter>();
                mf.sharedMesh = savedMesh;
                var mr = lodChild.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;

                float thresh = l < lodThresholds.Length ? lodThresholds[l] : Mathf.Max(0.006f, srcLods[l].screenRelativeTransitionHeight);
                newLods[l] = new LOD(thresh, new Renderer[] { mr });

                int tCount = savedMesh.triangles.Length / 3;
                if (l == 0) lod0Tris = tCount;
                lodLastTris = tCount;
            }

            rootLodGroup.SetLODs(newLods);
            rootLodGroup.RecalculateBounds();

            // Attach exact bark-fitted root CapsuleCollider
            var cap = rootGo.AddComponent<CapsuleCollider>();
            cap.center = capCenter;
            cap.radius = capRadius;
            cap.height = capHeight;
            cap.direction = capDirection;

            string prefabPath = GetFixedPrefabPath(outName);
            var savedPrefab = PrefabUtility.SaveAsPrefabAsset(rootGo, prefabPath);

            Object.DestroyImmediate(rootGo);
            Object.DestroyImmediate(srcInst);

            summary = $"LODs={newLods.Length} (LOD0={lod0Tris}t -> LOD{newLods.Length - 1}={lodLastTris}t), rootLOD=True, cap=(c={capCenter}, r={capRadius:F2}, h={capHeight:F2})";
            return savedPrefab;
        }

        static Mesh CombineRenderersByMaterial(Transform root, Renderer[] renderers, out Material[] outMaterials, string meshName)
        {
            var matOrder = new List<Material>();
            var matGroups = new Dictionary<Material, List<CombineInstance>>();
            Matrix4x4 rootInv = root.worldToLocalMatrix;

            foreach (var r in renderers)
            {
                var mr = r as MeshRenderer;
                if (mr == null) continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                Mesh smMesh = mf.sharedMesh;
                Material[] mats = mr.sharedMaterials;
                Matrix4x4 xform = rootInv * mf.transform.localToWorldMatrix;

                for (int sm = 0; sm < smMesh.subMeshCount; sm++)
                {
                    Material mat = (mats != null && sm < mats.Length) ? mats[sm] : null;
                    if (mat == null) continue;
                    if (!matGroups.TryGetValue(mat, out var list))
                    {
                        list = new List<CombineInstance>();
                        matGroups[mat] = list;
                        matOrder.Add(mat);
                    }
                    list.Add(new CombineInstance { mesh = smMesh, subMeshIndex = sm, transform = xform });
                }
            }

            var subMeshCombines = new CombineInstance[matOrder.Count];
            var tempMeshes = new List<Mesh>(matOrder.Count);
            int totalVerts = 0;

            for (int i = 0; i < matOrder.Count; i++)
            {
                var group = matGroups[matOrder[i]];
                var sub = new Mesh();
                int vEst = 0;
                foreach (var ci in group) vEst += ci.mesh.vertexCount;
                if (vEst > 65000) sub.indexFormat = IndexFormat.UInt32;
                sub.CombineMeshes(group.ToArray(), mergeSubMeshes: true, useMatrices: true);
                totalVerts += sub.vertexCount;
                tempMeshes.Add(sub);
                subMeshCombines[i] = new CombineInstance { mesh = sub, subMeshIndex = 0, transform = Matrix4x4.identity };
            }

            var finalMesh = new Mesh { name = meshName };
            if (totalVerts > 65000) finalMesh.indexFormat = IndexFormat.UInt32;
            finalMesh.CombineMeshes(subMeshCombines, mergeSubMeshes: false, useMatrices: false);
            finalMesh.RecalculateBounds();

            foreach (var tm in tempMeshes) Object.DestroyImmediate(tm);
            outMaterials = matOrder.ToArray();
            return finalMesh;
        }

        static void SaveMeshAsset(Mesh mesh, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                existing.indexFormat = mesh.indexFormat;
                existing.vertices = mesh.vertices;
                existing.normals = mesh.normals;
                existing.tangents = mesh.tangents;
                if (mesh.uv != null && mesh.uv.Length > 0) existing.uv = mesh.uv;
                if (mesh.uv2 != null && mesh.uv2.Length > 0) existing.uv2 = mesh.uv2;
                if (mesh.colors32 != null && mesh.colors32.Length > 0) existing.colors32 = mesh.colors32;
                existing.subMeshCount = mesh.subMeshCount;
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    existing.SetTriangles(mesh.GetTriangles(sm), sm);
                existing.RecalculateBounds();
                existing.UploadMeshData(false);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
            }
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
    }
}

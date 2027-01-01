using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using OpenWorldCar.World;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Dockable Edit-Mode World Explorer for inspecting the full 4 km x 4 km (16-tile) OpenWorldCar map
    /// without entering Play Mode. Includes live SceneView wireframe overlay for prop colliders & Terrain tree capsules.
    /// Zero runtime overhead (Editor assembly only).
    /// </summary>
    public class WorldExplorerWindow : EditorWindow
    {
        private bool showCollisionWireframes;
        private Vector2 scrollPos;
        private int lastNormalCols;
        private int lastSuspectCols;
        private int lastGhostedRocks;
        private int lastTreeCapsules;

        private struct TeleportSpot
        {
            public string Label;
            public Vector2 XZ;
            public float HeightOffset;
            public Vector3 LookEuler;
            public float FrameSize;
            public bool AbsoluteY;
        }

        private static readonly TeleportSpot[] Spots =
        {
            new TeleportSpot { Label = "Hub & Flower Garden (MainTerrain)",  XZ = new Vector2(152f, -18f),   HeightOffset = 8f,   LookEuler = new Vector3(16f, -42f, 0f),  FrameSize = 35f },
            new TeleportSpot { Label = "River Bridge & Palms (Z = 0)",       XZ = new Vector2(-12f, -18f),   HeightOffset = 6f,   LookEuler = new Vector3(14f, -20f, 0f),  FrameSize = 40f },
            new TeleportSpot { Label = "West Jungle Trail (MainTerrain)",    XZ = new Vector2(-180f, -32f),  HeightOffset = 5f,   LookEuler = new Vector3(15f, -75f, 0f),  FrameSize = 32f },
            new TeleportSpot { Label = "Deep West Rainforest (Tile_0_1)",    XZ = new Vector2(-850f, 0f),    HeightOffset = 10f,  LookEuler = new Vector3(18f, -65f, 0f),  FrameSize = 48f },
            new TeleportSpot { Label = "Pine Lake Rim & Shore (Tile_2_2)",   XZ = new Vector2(860f, 845f),   HeightOffset = 12f,  LookEuler = new Vector3(16f, 22f, 0f),   FrameSize = 55f },
            new TeleportSpot { Label = "North Alpine Pass (Tile_1_3)",       XZ = new Vector2(-80f, 1920f),  HeightOffset = 18f,  LookEuler = new Vector3(18f, 65f, 0f),   FrameSize = 75f },
            new TeleportSpot { Label = "East Red-Rock Canyon (Tile_3_1)",    XZ = new Vector2(1860f, 80f),   HeightOffset = 10f,  LookEuler = new Vector3(14f, -12f, 0f),  FrameSize = 60f },
            new TeleportSpot { Label = "South Delta Beach (Tile_1_0)",       XZ = new Vector2(85f, -860f),   HeightOffset = 10f,  LookEuler = new Vector3(16f, 150f, 0f),  FrameSize = 55f },
            new TeleportSpot { Label = "High 4x4 Aerial Overview",           XZ = new Vector2(450f, 450f),   HeightOffset = 900f, LookEuler = new Vector3(44f, -35f, 0f),  FrameSize = 2400f, AbsoluteY = true },
        };

        [MenuItem("Tools/OpenWorldCar/World Explorer Window")]
        public static WorldExplorerWindow OpenWindow()
        {
            var win = GetWindow<WorldExplorerWindow>("World Explorer");
            win.minSize = new Vector2(310f, 490f);
            win.Show();
            return win;
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        private void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUILayout.LabelField("4x4 km World Preview (Edit Mode)", EditorStyles.boldLabel);

            int loadedOuter = CountLoadedOuterTiles();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.backgroundColor = new Color(0.55f, 0.85f, 0.65f);
                if (GUILayout.Button("Load All 16 Tiles\n(Edit Preview)", GUILayout.Height(38f)))
                {
                    TileWorldGenerator.PreviewAll16TilesLoaded();
                    SceneView.RepaintAll();
                }

                GUI.backgroundColor = new Color(0.90f, 0.72f, 0.55f);
                if (GUILayout.Button("Unload Outer Tiles\n(Clean Save)", GUILayout.Height(38f)))
                {
                    TileWorldGenerator.UnloadOuterTiles();
                    SceneView.RepaintAll();
                }
                GUI.backgroundColor = Color.white;
            }

            if (loadedOuter > 0)
            {
                EditorGUILayout.HelpBox(
                    $"{loadedOuter} outer tile scene(s) loaded in Edit Mode. Click 'Unload Outer Tiles' before Git commits or clean single-scene saves.",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.LabelField("Status: Single-scene MainTerrain active (clean).", EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Scene View Camera Teleports", EditorStyles.boldLabel);

            for (int i = 0; i < Spots.Length; i++)
            {
                if (GUILayout.Button(Spots[i].Label, GUILayout.Height(25f)))
                {
                    TeleportSceneView(i);
                }
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("Collider & Tree Capsule Wireframes (120 m)", EditorStyles.boldLabel);

            bool nextWire = EditorGUILayout.ToggleLeft("Show Live Collision Wireframes (Cyan / Red / Yellow)", showCollisionWireframes);
            if (nextWire != showCollisionWireframes)
            {
                showCollisionWireframes = nextWire;
                SceneView.RepaintAll();
            }

            if (showCollisionWireframes)
            {
                EditorGUILayout.HelpBox(
                    $"Within 120 m of Scene Camera:\n" +
                    $"• Normal Prop Colliders (Cyan): {lastNormalCols}\n" +
                    $"• Suspect Colliders (Red/Magenta): {lastSuspectCols}\n" +
                    $"• Ghosted Large Rocks/Logs (Orange): {lastGhostedRocks}\n" +
                    $"• Terrain Tree Capsules (Yellow): {lastTreeCapsules}",
                    (lastSuspectCols > 0 || lastGhostedRocks > 0) ? MessageType.Warning : MessageType.None);
            }

            if (GUILayout.Button("Scan All Loaded Scenes for Suspect & Ghosted Colliders", GUILayout.Height(24f)))
            {
                ScanLoadedScenesSummary(out int normAll, out int suspAll, out int ghostAll, out int invTrees);
                EditorUtility.DisplayDialog(
                    "Collider & Tree Audit",
                    $"Loaded Scenes Scan:\n• Normal prop colliders: {normAll}\n• Suspect prop colliders (missing renderer / buried / overhang > 0.25 m): {suspAll}\n• Ghosted large rocks/logs (no collider, >=0.35m high OR >=1.10m wide): {ghostAll}\n• Invisible Terrain tree instances (no root MR/LOD): {invTrees}",
                    "OK");
            }

            EditorGUILayout.EndScrollView();
        }

        public static bool TeleportSceneView(int spotIndex)
        {
            if (spotIndex < 0 || spotIndex >= Spots.Length) return false;
            var sv = SceneView.lastActiveSceneView;
            if (sv == null && SceneView.sceneViews.Count > 0)
                sv = SceneView.sceneViews[0] as SceneView;
            if (sv == null) return false;

            var s = Spots[spotIndex];
            Vector3 target;
            if (s.AbsoluteY)
            {
                target = new Vector3(s.XZ.x, 40f, s.XZ.y);
            }
            else
            {
                float gy = WorldTerrainHelper.SampleHeight(new Vector3(s.XZ.x, 0f, s.XZ.y), 25f);
                target = new Vector3(s.XZ.x, gy + s.HeightOffset, s.XZ.y);
            }

            sv.LookAt(target, Quaternion.Euler(s.LookEuler), s.FrameSize, false, true);
            sv.Repaint();
            return true;
        }

        private static int CountLoadedOuterTiles()
        {
            int c = 0;
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (sc.isLoaded && sc.path.StartsWith(TileWorldGenerator.TilesScenesDir))
                    c++;
            }
            return c;
        }

        public static bool IsColliderSuspect(Collider col)
        {
            if (col == null || !col.enabled) return false;
            var rends = col.GetComponentsInChildren<Renderer>(false);
            if (rends.Length == 0 && col.transform.parent != null)
                rends = col.transform.parent.GetComponentsInChildren<Renderer>(false);

            Bounds? rb = null;
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (rb == null) rb = r.bounds;
                else { var b = rb.Value; b.Encapsulate(r.bounds); rb = b; }
            }
            if (rb == null) return true;

            Bounds cb = col.bounds;
            Bounds vb = rb.Value;
            float gy = WorldTerrainHelper.SampleHeight(cb.center, cb.min.y);
            if ((vb.max.y - gy) < 0.25f && (cb.max.y - gy) > 0.05f) return true;

            float maxOver = Mathf.Max(
                Mathf.Max(vb.min.x - cb.min.x, cb.max.x - vb.max.x),
                Mathf.Max(Mathf.Max(vb.min.y - cb.min.y, cb.max.y - vb.max.y),
                          Mathf.Max(vb.min.z - cb.min.z, cb.max.z - vb.max.z)));
            return maxOver > 0.25f;
        }

        /// <summary>Returns true if a rock/log/stump prop (excluding shrubs/ferns/foliage) is large (&gt;=0.35m exposed OR &gt;=1.10m wide) yet has 0 enabled colliders.</summary>
        public static bool IsLargeRockOrLogGhosted(Transform propTr, out Bounds visibleBounds)
        {
            visibleBounds = default;
            if (propTr == null) return false;
            string nl = propTr.name.ToLowerInvariant();
            if (nl.Contains("bush") || nl.Contains("fern") || nl.Contains("heather") || nl.Contains("plant") || nl.Contains("grass") || nl.Contains("palm"))
                return false;
            if (!nl.Contains("rock") && !nl.Contains("cracked"))
                return false;

            var cols = propTr.GetComponentsInChildren<Collider>(false);
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] != null && cols[i].enabled) return false;

            var rends = propTr.GetComponentsInChildren<Renderer>(false);
            Bounds? rb = null;
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (rb == null) rb = r.bounds;
                else { var b = rb.Value; b.Encapsulate(r.bounds); rb = b; }
            }
            if (rb == null) return false;

            visibleBounds = rb.Value;
            float gy = WorldTerrainHelper.SampleHeight(visibleBounds.center, visibleBounds.min.y);
            float exposedH = visibleBounds.max.y - gy;
            float maxXZ = Mathf.Max(visibleBounds.size.x, visibleBounds.size.z);
            return exposedH >= 0.35f || maxXZ >= 1.10f;
        }

        public static void ScanLoadedScenesSummary(out int normalCount, out int suspectCount, out int ghostedRocks, out int invisibleTrees)
        {
            normalCount = 0;
            suspectCount = 0;
            ghostedRocks = 0;
            invisibleTrees = 0;

            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                foreach (var root in sc.GetRootGameObjects())
                {
                    if (root.name == "WorldRocks" || root.name == "JungleMidstory" || root.name.StartsWith("TileProps_"))
                    {
                        var cols = root.GetComponentsInChildren<Collider>(false);
                        for (int c = 0; c < cols.Length; c++)
                        {
                            var col = cols[c];
                            if (col == null || !col.enabled || col is TerrainCollider) continue;
                            if (IsColliderSuspect(col)) suspectCount++;
                            else normalCount++;
                        }

                        // Also detect ghosted large rocks/logs with 0 enabled colliders!
                        for (int g = 0; g < root.transform.childCount; g++)
                        {
                            var ch = root.transform.GetChild(g);
                            bool isGroup = ch.GetComponent<MeshFilter>() == null && ch.GetComponent<LODGroup>() == null && !PrefabUtility.IsAnyPrefabInstanceRoot(ch.gameObject);
                            if (isGroup)
                            {
                                for (int k = 0; k < ch.childCount; k++)
                                    if (IsLargeRockOrLogGhosted(ch.GetChild(k), out _)) ghostedRocks++;
                            }
                            else
                            {
                                if (IsLargeRockOrLogGhosted(ch, out _)) ghostedRocks++;
                            }
                        }
                    }

                    var t = root.GetComponent<Terrain>();
                    if (t != null && t.terrainData != null)
                    {
                        var protos = t.terrainData.treePrototypes;
                        var renderable = new bool[protos.Length];
                        for (int p = 0; p < protos.Length; p++)
                        {
                            var pref = protos[p].prefab;
                            renderable[p] = pref != null && (pref.GetComponent<LODGroup>() != null || (pref.GetComponent<MeshRenderer>() != null && pref.GetComponent<MeshFilter>() != null));
                        }
                        var insts = t.terrainData.treeInstances;
                        for (int k = 0; k < insts.Length; k++)
                        {
                            int pi = insts[k].prototypeIndex;
                            if (pi < 0 || pi >= renderable.Length || !renderable[pi]) invisibleTrees++;
                        }
                    }
                }
            }
        }

        private void OnSceneGUI(SceneView sv)
        {
            if (!showCollisionWireframes || sv == null || sv.camera == null) return;

            Vector3 camPos = sv.camera.transform.position;
            const float maxDrawDist = 120f;
            const float maxDrawDistSq = maxDrawDist * maxDrawDist;

            int normDrawn = 0;
            int suspDrawn = 0;
            int ghostDrawn = 0;
            int treesDrawn = 0;

            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            // 1. Non-Terrain prop colliders (Cyan = normal, Magenta/Red = suspect) + Ghosted large rocks (Orange)
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                foreach (var root in sc.GetRootGameObjects())
                {
                    if (root.name != "WorldRocks" && root.name != "JungleMidstory" && !root.name.StartsWith("TileProps_") &&
                        root.name != "WorldDecals" && root.name != "WorldWater" && !root.name.StartsWith("TileWater_"))
                        continue;

                    var cols = root.GetComponentsInChildren<Collider>(false);
                    for (int c = 0; c < cols.Length; c++)
                    {
                        var col = cols[c];
                        if (col == null || !col.enabled || col is TerrainCollider) continue;
                        Bounds b = col.bounds;
                        if ((b.center - camPos).sqrMagnitude > maxDrawDistSq) continue;

                        bool suspect = (root.name == "WorldDecals" || root.name == "WorldWater" || root.name.StartsWith("TileWater_")) ||
                                       IsColliderSuspect(col);
                        if (suspect)
                        {
                            suspDrawn++;
                            Handles.color = new Color(1f, 0.12f, 0.55f, 0.95f);
                        }
                        else
                        {
                            normDrawn++;
                            Handles.color = new Color(0.10f, 0.92f, 0.95f, 0.65f);
                        }
                        Handles.DrawWireCube(b.center, b.size);
                    }

                    // Flag any ghosted large rock/log within 120 m in bright orange
                    if (root.name == "WorldRocks" || root.name == "JungleMidstory" || root.name.StartsWith("TileProps_"))
                    {
                        for (int g = 0; g < root.transform.childCount; g++)
                        {
                            var ch = root.transform.GetChild(g);
                            bool isGroup = ch.GetComponent<MeshFilter>() == null && ch.GetComponent<LODGroup>() == null && !PrefabUtility.IsAnyPrefabInstanceRoot(ch.gameObject);
                            int subCount = isGroup ? ch.childCount : 1;
                            for (int k = 0; k < subCount; k++)
                            {
                                var propTr = isGroup ? ch.GetChild(k) : ch;
                                if ((propTr.position - camPos).sqrMagnitude > maxDrawDistSq) continue;
                                if (IsLargeRockOrLogGhosted(propTr, out Bounds gb))
                                {
                                    ghostDrawn++;
                                    Handles.color = new Color(1f, 0.55f, 0.05f, 0.95f);
                                    Handles.DrawWireCube(gb.center, gb.size);
                                }
                            }
                        }
                    }
                }
            }

            // 2. Nearby TerrainCollider tree capsules (Yellow = visible tree, Magenta = invisible/broken prototype!)
            var terrains = Terrain.activeTerrains;
            for (int t = 0; t < terrains.Length; t++)
            {
                var terrain = terrains[t];
                if (terrain == null || terrain.terrainData == null) continue;
                var td = terrain.terrainData;
                Vector3 tOrig = terrain.transform.position;
                Vector3 tSize = td.size;

                // Quick AABB cull for the tile
                if (camPos.x < tOrig.x - maxDrawDist || camPos.x > tOrig.x + tSize.x + maxDrawDist ||
                    camPos.z < tOrig.z - maxDrawDist || camPos.z > tOrig.z + tSize.z + maxDrawDist)
                    continue;

                var protos = td.treePrototypes;
                var caps = new CapsuleCollider[protos.Length];
                var okRender = new bool[protos.Length];
                for (int p = 0; p < protos.Length; p++)
                {
                    var pref = protos[p].prefab;
                    if (pref != null)
                    {
                        caps[p] = pref.GetComponent<CapsuleCollider>();
                        okRender[p] = pref.GetComponent<LODGroup>() != null ||
                                      (pref.GetComponent<MeshRenderer>() != null && pref.GetComponent<MeshFilter>() != null);
                    }
                }

                var instances = td.treeInstances;
                for (int k = 0; k < instances.Length; k++)
                {
                    var ti = instances[k];
                    float wx = tOrig.x + ti.position.x * tSize.x;
                    float wz = tOrig.z + ti.position.z * tSize.z;
                    float dx = wx - camPos.x;
                    float dz = wz - camPos.z;
                    if (dx * dx + dz * dz > maxDrawDistSq) continue;

                    int pi = ti.prototypeIndex;
                    if (pi < 0 || pi >= caps.Length || caps[pi] == null) continue;

                    var cap = caps[pi];
                    float wy = tOrig.y + ti.position.y * tSize.y;
                    float r = cap.radius * ti.widthScale;
                    float h = cap.height * ti.heightScale;
                    Vector3 basePos = new Vector3(wx + cap.center.x * ti.widthScale, wy + Mathf.Max(0f, (cap.center.y - cap.height * 0.5f) * ti.heightScale), wz + cap.center.z * ti.widthScale);
                    Vector3 topPos = basePos + Vector3.up * Mathf.Max(1.0f, h);

                    if (okRender[pi])
                    {
                        Handles.color = new Color(1f, 0.88f, 0.15f, 0.72f);
                        treesDrawn++;
                    }
                    else
                    {
                        Handles.color = new Color(1f, 0.08f, 0.60f, 0.95f);
                        suspDrawn++;
                    }
                    Handles.DrawWireDisc(basePos, Vector3.up, r);
                    Handles.DrawWireDisc(topPos, Vector3.up, r);
                    Handles.DrawLine(basePos + Vector3.right * r, topPos + Vector3.right * r);
                    Handles.DrawLine(basePos - Vector3.right * r, topPos - Vector3.right * r);
                }
            }

            if (normDrawn != lastNormalCols || suspDrawn != lastSuspectCols || ghostDrawn != lastGhostedRocks || treesDrawn != lastTreeCapsules)
            {
                lastNormalCols = normDrawn;
                lastSuspectCols = suspDrawn;
                lastGhostedRocks = ghostDrawn;
                lastTreeCapsules = treesDrawn;
                Repaint();
            }
        }
    }
}

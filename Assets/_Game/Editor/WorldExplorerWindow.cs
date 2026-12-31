using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using OpenWorldCar.World;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// Dockable Edit-Mode World Explorer for inspecting the full 4 km x 4 km (16-tile) OpenWorldCar map
    /// without entering Play Mode. Zero runtime overhead (Editor assembly only).
    /// </summary>
    public class WorldExplorerWindow : EditorWindow
    {
        private bool showCollisionWireframes;
        private Vector2 scrollPos;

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
            win.minSize = new Vector2(300f, 460f);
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
                if (GUILayout.Button(Spots[i].Label, GUILayout.Height(26f)))
                {
                    TeleportSceneView(i);
                }
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.LabelField("Collider & Prop Inspection", EditorStyles.boldLabel);

            bool nextWire = EditorGUILayout.ToggleLeft("Show Collision Wireframes (Debug)", showCollisionWireframes);
            if (nextWire != showCollisionWireframes)
            {
                showCollisionWireframes = nextWire;
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("Select Loaded WorldRocks / TileProps_*", GUILayout.Height(24f)))
            {
                SelectPropRoots();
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

        private static void SelectPropRoots()
        {
            var objs = new List<Object>();
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                foreach (var root in sc.GetRootGameObjects())
                {
                    if (root.name == "WorldRocks" || root.name == "JungleMidstory" || root.name.StartsWith("TileProps_"))
                        objs.Add(root);
                }
            }
            if (objs.Count > 0)
            {
                Selection.objects = objs.ToArray();
                EditorGUIUtility.PingObject(objs[0]);
            }
        }

        private void OnSceneGUI(SceneView sv)
        {
            if (!showCollisionWireframes || sv == null || sv.camera == null) return;

            Vector3 camPos = sv.camera.transform.position;
            const float maxDrawDistSq = 180f * 180f;

            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                foreach (var root in sc.GetRootGameObjects())
                {
                    if (root.name != "WorldRocks" && root.name != "JungleMidstory" && !root.name.StartsWith("TileProps_"))
                        continue;

                    var cols = root.GetComponentsInChildren<Collider>(false);
                    for (int c = 0; c < cols.Length; c++)
                    {
                        var col = cols[c];
                        if (col == null || !col.enabled) continue;
                        Bounds b = col.bounds;
                        if ((b.center - camPos).sqrMagnitude > maxDrawDistSq) continue;

                        Handles.color = col is MeshCollider
                            ? new Color(1f, 0.25f, 0.25f, 0.85f)
                            : new Color(0.15f, 0.95f, 0.85f, 0.65f);
                        Handles.DrawWireCube(b.center, b.size);
                    }
                }
            }
        }
    }
}

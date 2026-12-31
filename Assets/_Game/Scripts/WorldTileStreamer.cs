using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Distance-based additive Terrain tile streamer for the 4x4 (4 km x 4 km) OpenWorldCar map.
    /// - Always keeps Tile_1_1 (MainTerrain, world [-500..+500]) loaded.
    /// - Streams outer Tile_X_Z additive scenes smoothly with hysteresis (loadRadiusTiles vs unloadRadiusTiles)
    ///   to prevent border load/unload thrashing. Zero per-frame GC allocations.
    /// </summary>
    public class WorldTileStreamer : MonoBehaviour
    {
        [Header("Grid Configuration (4x4 = 4 km x 4 km)")]
        [SerializeField] private int gridCountX = 4;
        [SerializeField] private int gridCountZ = 4;
        [SerializeField] private float tileSize = 1000f;
        [SerializeField] private Vector2 gridOriginXZ = new Vector2(-1500f, -1500f);
        [SerializeField] private Vector2Int persistentTile = new Vector2Int(1, 1);

        [Header("Streaming Distances (in Tile Units)")]
        [Tooltip("PC default 1.85 keeps immediate neighbors + diagonals loaded (~4–9 active tiles). Recommend 1.45 on Mobile.")]
        [SerializeField] private float loadRadiusTiles = 1.85f;
        [Tooltip("Hysteresis radius (> loadRadiusTiles) prevents rapid border load/unload thrashing.")]
        [SerializeField] private float unloadRadiusTiles = 2.35f;
        [SerializeField] private float checkIntervalSeconds = 0.35f;

        [Header("Tracking Target & Diagnostics")]
        [SerializeField] private Transform trackedTarget;
        [SerializeField] private bool enableDebugLogs = false;

        private enum TileState { Unloaded, Loading, Loaded, Unloading }

        private TileState[,] states;
        private string[,] sceneNames;
        private float checkTimer;
        private Camera cachedCamera;

        public float LoadRadiusTiles
        {
            get => loadRadiusTiles;
            set => loadRadiusTiles = Mathf.Max(0.8f, value);
        }

        public float UnloadRadiusTiles
        {
            get => unloadRadiusTiles;
            set => unloadRadiusTiles = Mathf.Max(loadRadiusTiles + 0.25f, value);
        }

        private void Awake()
        {
            states = new TileState[gridCountX, gridCountZ];
            sceneNames = new string[gridCountX, gridCountZ];

            for (int x = 0; x < gridCountX; x++)
            {
                for (int z = 0; z < gridCountZ; z++)
                {
                    if (x == persistentTile.x && z == persistentTile.y)
                    {
                        sceneNames[x, z] = "MainTerrain";
                        states[x, z] = TileState.Loaded;
                    }
                    else
                    {
                        string sName = $"Tile_{x}_{z}";
                        sceneNames[x, z] = sName;
                        states[x, z] = IsSceneCurrentlyLoaded(sName) ? TileState.Loaded : TileState.Unloaded;
                    }
                }
            }
            if (enableDebugLogs)
                Debug.Log($"[WorldTileStreamer] Initialized with {GetLoadedTileCount()}/16 tiles already loaded.");
        }

        private void Start()
        {
            EvaluateStreaming();
        }

        private void Update()
        {
            checkTimer += Time.unscaledDeltaTime;
            if (checkTimer < checkIntervalSeconds) return;
            checkTimer = 0f;
            EvaluateStreaming();
        }

        /// <summary>Re-evaluates which outer tile scenes should be loaded or unloaded based on active viewer position.</summary>
        public void EvaluateStreaming()
        {
            Vector3 viewerPos = GetViewerPosition();
            float viewerTileX = (viewerPos.x - gridOriginXZ.x) / tileSize;
            float viewerTileZ = (viewerPos.z - gridOriginXZ.y) / tileSize;

            float loadSq = loadRadiusTiles * loadRadiusTiles;
            float unloadSq = unloadRadiusTiles * unloadRadiusTiles;

            for (int x = 0; x < gridCountX; x++)
            {
                for (int z = 0; z < gridCountZ; z++)
                {
                    if (x == persistentTile.x && z == persistentTile.y) continue;

                    // Distance from viewer to tile center in tile units
                    float dx = (x + 0.5f) - viewerTileX;
                    float dz = (z + 0.5f) - viewerTileZ;
                    float distSq = dx * dx + dz * dz;

                    TileState st = states[x, z];
                    if (st == TileState.Unloaded && distSq <= loadSq)
                    {
                        StartLoadTile(x, z);
                    }
                    else if (st == TileState.Loaded && distSq >= unloadSq)
                    {
                        StartUnloadTile(x, z);
                    }
                }
            }
        }

        /// <summary>Returns count of currently loaded tiles (including persistent MainTerrain).</summary>
        public int GetLoadedTileCount()
        {
            if (states == null) return 1;
            int count = 0;
            for (int x = 0; x < gridCountX; x++)
                for (int z = 0; z < gridCountZ; z++)
                    if (states[x, z] == TileState.Loaded) count++;
            return count;
        }

        /// <summary>Returns a compact status summary of loaded / loading tiles.</summary>
        public string GetStatusSummary()
        {
            if (states == null) return "Loaded: 1/16";
            int loaded = 0, loading = 0;
            for (int x = 0; x < gridCountX; x++)
                for (int z = 0; z < gridCountZ; z++)
                {
                    if (states[x, z] == TileState.Loaded) loaded++;
                    else if (states[x, z] == TileState.Loading) loading++;
                }
            return $"Loaded: {loaded}/{gridCountX * gridCountZ} (Loading: {loading})";
        }

        private static bool IsSceneCurrentlyLoaded(string sceneName)
        {
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (sc.isLoaded && sc.name == sceneName) return true;
            }
            return false;
        }

        private void StartLoadTile(int tx, int tz)
        {
            string sName = sceneNames[tx, tz];
            // Never duplicate-load a tile that was already open (e.g. from Edit Mode 16-tile preview)
            if (IsSceneCurrentlyLoaded(sName))
            {
                states[tx, tz] = TileState.Loaded;
                return;
            }
            if (!Application.CanStreamedLevelBeLoaded(sName)) return;

            states[tx, tz] = TileState.Loading;
            if (enableDebugLogs) Debug.Log($"[WorldTileStreamer] Loading {sName}...");
            var op = SceneManager.LoadSceneAsync(sName, LoadSceneMode.Additive);
            if (op == null)
            {
                states[tx, tz] = TileState.Unloaded;
                return;
            }

            int cx = tx, cz = tz;
            op.completed += _ =>
            {
                if (states != null)
                {
                    states[cx, cz] = TileState.Loaded;
                    if (enableDebugLogs) Debug.Log($"[WorldTileStreamer] Loaded {sceneNames[cx, cz]} ({GetStatusSummary()}).");
                }
            };
        }

        private void StartUnloadTile(int tx, int tz)
        {
            string sName = sceneNames[tx, tz];
            var sc = SceneManager.GetSceneByName(sName);
            if (!sc.IsValid() || !sc.isLoaded)
            {
                states[tx, tz] = TileState.Unloaded;
                return;
            }

            states[tx, tz] = TileState.Unloading;
            var op = SceneManager.UnloadSceneAsync(sc);
            if (op == null)
            {
                states[tx, tz] = TileState.Loaded;
                return;
            }

            int cx = tx, cz = tz;
            op.completed += _ =>
            {
                if (states != null)
                    states[cx, cz] = TileState.Unloaded;
            };
        }

        private Vector3 GetViewerPosition()
        {
            if (trackedTarget != null) return trackedTarget.position;
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            return cachedCamera != null ? cachedCamera.transform.position : Vector3.zero;
        }
    }
}

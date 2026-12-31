using UnityEngine;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Zero-GC multi-Terrain lookup helper for the 4x4 (4 km x 4 km) streamed world.
    /// Iterates Terrain.activeTerrains directly with zero LINQ or per-frame heap allocations,
    /// avoiding single-Terrain clamping bugs when driving onto outer Tile_X_Z tiles.
    /// </summary>
    public static class WorldTerrainHelper
    {
        /// <summary>
        /// Finds the active Terrain whose world XZ bounds contain worldPos and samples its exact world Y height.
        /// Returns false if no loaded Terrain currently covers worldPos.
        /// </summary>
        public static bool TrySampleHeight(Vector3 worldPos, out float height, out Terrain ownerTerrain)
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null || !t.isActiveAndEnabled) continue;
                    TerrainData td = t.terrainData;
                    if (td == null) continue;

                    Vector3 origin = t.transform.position;
                    Vector3 size = td.size;
                    if (worldPos.x >= origin.x && worldPos.x <= origin.x + size.x &&
                        worldPos.z >= origin.z && worldPos.z <= origin.z + size.z)
                    {
                        height = t.SampleHeight(worldPos) + origin.y;
                        ownerTerrain = t;
                        return true;
                    }
                }
            }

            height = 0f;
            ownerTerrain = null;
            return false;
        }

        /// <summary>Samples world terrain Y height across all active tiles, returning fallback if uncovered.</summary>
        public static float SampleHeight(Vector3 worldPos, float fallback = 0f)
        {
            return TrySampleHeight(worldPos, out float h, out _) ? h : fallback;
        }

        /// <summary>Samples the interpolated surface normal on the active Terrain covering worldPos.</summary>
        public static bool TrySampleNormal(Vector3 worldPos, out Vector3 normal, out Terrain ownerTerrain)
        {
            if (TryGetOwnerAndUV(worldPos, out ownerTerrain, out float u, out float v))
            {
                normal = ownerTerrain.terrainData.GetInterpolatedNormal(u, v);
                return true;
            }
            normal = Vector3.up;
            return false;
        }

        /// <summary>Samples surface slope in degrees (0..90) on the active Terrain covering worldPos.</summary>
        public static bool TrySampleSlopeDeg(Vector3 worldPos, out float slopeDeg, out Terrain ownerTerrain)
        {
            if (TryGetOwnerAndUV(worldPos, out ownerTerrain, out float u, out float v))
            {
                slopeDeg = ownerTerrain.terrainData.GetSteepness(u, v);
                return true;
            }
            slopeDeg = 0f;
            return false;
        }

        /// <summary>Samples a single TerrainLayer alphamap weight safely on the active Terrain covering worldPos.</summary>
        public static bool TryGetAlphamapWeight(Vector3 worldPos, int layerIndex, out float weight, out Terrain ownerTerrain)
        {
            if (TryGetOwnerAndUV(worldPos, out ownerTerrain, out float u, out float v))
            {
                TerrainData td = ownerTerrain.terrainData;
                if (layerIndex >= 0 && layerIndex < td.alphamapLayers)
                {
                    int ax = Mathf.Clamp(Mathf.FloorToInt(u * td.alphamapWidth), 0, td.alphamapWidth - 1);
                    int az = Mathf.Clamp(Mathf.FloorToInt(v * td.alphamapHeight), 0, td.alphamapHeight - 1);
                    float[,,] map = td.GetAlphamaps(ax, az, 1, 1);
                    weight = map[0, 0, layerIndex];
                    return true;
                }
            }
            weight = 0f;
            return false;
        }

        /// <summary>Returns true if worldPos falls inside the XZ bounds of any currently loaded active Terrain.</summary>
        public static bool HasTerrainAt(Vector3 worldPos)
        {
            return TryGetOwnerAndUV(worldPos, out _, out _, out _);
        }

        private static bool TryGetOwnerAndUV(Vector3 worldPos, out Terrain ownerTerrain, out float u, out float v)
        {
            Terrain[] terrains = Terrain.activeTerrains;
            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null || !t.isActiveAndEnabled) continue;
                    TerrainData td = t.terrainData;
                    if (td == null) continue;

                    Vector3 origin = t.transform.position;
                    Vector3 size = td.size;
                    if (worldPos.x >= origin.x && worldPos.x <= origin.x + size.x &&
                        worldPos.z >= origin.z && worldPos.z <= origin.z + size.z)
                    {
                        u = Mathf.Clamp01((worldPos.x - origin.x) / size.x);
                        v = Mathf.Clamp01((worldPos.z - origin.z) / size.z);
                        ownerTerrain = t;
                        return true;
                    }
                }
            }

            ownerTerrain = null;
            u = 0f;
            v = 0f;
            return false;
        }
    }
}

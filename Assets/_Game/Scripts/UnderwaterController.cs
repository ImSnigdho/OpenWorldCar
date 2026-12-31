using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Mobile-friendly underwater camera, fog, runtime post-processing Volume override,
    /// and lightweight drifting silt/bubble particle controller attached to WorldWater.
    /// Cooperates cleanly with BiomeFogController and TimeOfDayController without ever
    /// mutating MainVolumeProfile.asset on disk.
    /// </summary>
    [ExecuteAlways]
    public class UnderwaterController : MonoBehaviour
    {
        [System.Serializable]
        public struct WaterZone
        {
            public string name;
            public Vector2 centerXZ;
            public Vector2 halfSizeXZ;
            public float waterY;
            public bool enabled;

            public bool ContainsXZ(Vector3 worldPos)
            {
                return enabled &&
                       Mathf.Abs(worldPos.x - centerXZ.x) <= halfSizeXZ.x &&
                       Mathf.Abs(worldPos.z - centerXZ.y) <= halfSizeXZ.y;
            }
        }

        [Header("River, Lake & Ocean Surface Detection")]
        [SerializeField] private float waterY = 14.50f;
        [SerializeField] private float enterOffset = 0.05f;
        [SerializeField] private float exitOffset = 0.07f; // 0.12 m total hysteresis prevents surface flicker
        [SerializeField] private float channelMargin = 0.15f;
        [Tooltip("Active 4x4 water zones (MainTerrain River, North Headwaters, Pine Lake, South Delta/Coast).")]
        [SerializeField] private WaterZone[] waterZones = new WaterZone[]
        {
            new WaterZone { name = "MainTerrain River", centerXZ = new Vector2(0f, 0f),       halfSizeXZ = new Vector2(500f, 500f),  waterY = 14.50f, enabled = true },
            new WaterZone { name = "North Headwaters",  centerXZ = new Vector2(-100f, 840f),  halfSizeXZ = new Vector2(280f, 360f),  waterY = 15.20f, enabled = true },
            new WaterZone { name = "Pine Lake",         centerXZ = new Vector2(980f, 1020f),  halfSizeXZ = new Vector2(380f, 320f),  waterY = 18.50f, enabled = true },
            new WaterZone { name = "South Delta Coast", centerXZ = new Vector2(500f, -1000f), halfSizeXZ = new Vector2(2020f, 510f), waterY = 14.50f, enabled = true },
        };

        [Header("Underwater Fog (Scaled Darker at Evening/Night)")]
        [SerializeField] private Color daytimeUnderwaterFogColor = new Color(0.11f, 0.34f, 0.40f, 1f);
        [SerializeField] private float underwaterFogDensity = 0.075f;

        [Header("References")]
        [SerializeField] private Terrain targetTerrain;
        [SerializeField] private BiomeFogController biomeFogController;
        [SerializeField] private TimeOfDayController timeOfDayController;
        [SerializeField] private ParticleSystem underwaterSiltParticles;

        [Header("Editor Preview")]
        [SerializeField] private bool previewUnderwater = false;

        private Camera cachedCamera;
        private Volume underwaterVolume;
        private VolumeProfile runtimeUnderwaterProfile;
        private ColorAdjustments uwColorAdj;
        private Vignette uwVignette;

        private bool isUnderwater;
        private float currentLightScale = 1f;

        public float WaterY => waterY;
        public bool IsUnderwater => isUnderwater;

        private void Awake()
        {
            ResolveReferences();
            EnsureUnderwaterVolume();
        }

        private void OnEnable()
        {
            ResolveReferences();
            EnsureUnderwaterVolume();
            SyncTimeOfDayScale();

            if (!Application.isPlaying)
                SetUnderwaterState(previewUnderwater, force: true);
        }

        private void OnDisable()
        {
            if (isUnderwater)
                SetUnderwaterState(false, force: true);
        }

        private void OnDestroy()
        {
            if (runtimeUnderwaterProfile != null)
            {
                if (Application.isPlaying) Destroy(runtimeUnderwaterProfile);
                else DestroyImmediate(runtimeUnderwaterProfile);
                runtimeUnderwaterProfile = null;
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;

            var cam = GetActiveCamera();
            if (cam == null) return;

            bool nextState = previewUnderwater || EvaluateCameraSubmerged(cam.transform.position);
            if (nextState != isUnderwater)
                SetUnderwaterState(nextState, force: false);

            if (isUnderwater && underwaterSiltParticles != null)
                underwaterSiltParticles.transform.position = cam.transform.position + cam.transform.forward * 4.5f;
        }

        /// <summary>Called by TimeOfDayController whenever the preset changes.</summary>
        public void OnTimeOfDayChanged(TimeOfDayPreset preset)
        {
            currentLightScale = GetPresetLightScale(preset);
            if (isUnderwater)
                ApplyUnderwaterAtmosphere();
        }

        /// <summary>Immediately re-evaluates camera submersion (e.g. right after a car recovery teleport).</summary>
        public void RefreshImmediately()
        {
            var cam = GetActiveCamera();
            if (cam == null) return;
            bool submerged = previewUnderwater || EvaluateCameraSubmerged(cam.transform.position);
            SetUnderwaterState(submerged, force: true);
        }

        /// <summary>Editor/testing helper to preview underwater state cleanly without altering saved Volume assets.</summary>
        public void SetPreviewUnderwater(bool submerged, Vector3? particleFocusPos = null)
        {
            previewUnderwater = submerged;
            SyncTimeOfDayScale();
            SetUnderwaterState(submerged, force: true);
            if (submerged && underwaterSiltParticles != null && particleFocusPos.HasValue)
            {
                underwaterSiltParticles.transform.position = particleFocusPos.Value;
                underwaterSiltParticles.Simulate(6f, true, true);
            }
        }

        /// <summary>
        /// Zero-GC lookup: returns true and the local water surface Y if worldPos lies over an active water body
        /// (MainTerrain River, North Headwaters, Pine Lake, or South Delta/Coast) where terrain dips below the water surface.
        /// </summary>
        public bool TryGetWaterLevelAt(Vector3 worldPos, out float zoneWaterY)
        {
            if (waterZones != null && waterZones.Length > 0)
            {
                for (int i = 0; i < waterZones.Length; i++)
                {
                    if (!waterZones[i].ContainsXZ(worldPos)) continue;
                    if (WorldTerrainHelper.TrySampleHeight(worldPos, out float groundY, out _) &&
                        groundY < waterZones[i].waterY - channelMargin)
                    {
                        zoneWaterY = waterZones[i].waterY;
                        return true;
                    }
                }
                zoneWaterY = waterY;
                return false;
            }

            if (WorldTerrainHelper.TrySampleHeight(worldPos, out float gy, out _) && gy < waterY - channelMargin)
            {
                zoneWaterY = waterY;
                return true;
            }
            zoneWaterY = waterY;
            return false;
        }

        public bool IsPointInsideRiverChannel(Vector3 worldPos)
        {
            return TryGetWaterLevelAt(worldPos, out _);
        }

        private bool EvaluateCameraSubmerged(Vector3 camPos)
        {
            if (!TryGetWaterLevelAt(camPos, out float localWaterY)) return false;
            float threshold = isUnderwater ? (localWaterY + exitOffset) : (localWaterY - enterOffset);
            return camPos.y < threshold;
        }

        private void SetUnderwaterState(bool submerged, bool force)
        {
            if (!force && isUnderwater == submerged) return;
            isUnderwater = submerged;

            if (biomeFogController != null)
                biomeFogController.FogOverridden = submerged;

            if (submerged)
            {
                ApplyUnderwaterAtmosphere();
            }
            else if (biomeFogController == null)
            {
                RenderSettings.fogDensity = 0.00075f;
            }

            if (underwaterVolume != null)
                underwaterVolume.weight = submerged ? 1f : 0f;

            if (underwaterSiltParticles != null)
            {
                if (underwaterSiltParticles.gameObject.activeSelf != submerged)
                    underwaterSiltParticles.gameObject.SetActive(submerged);
            }
        }

        private void ApplyUnderwaterAtmosphere()
        {
            Color fogCol = daytimeUnderwaterFogColor * currentLightScale;
            fogCol.a = 1f;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogCol;
            RenderSettings.fogDensity = underwaterFogDensity;

            if (uwColorAdj != null)
            {
                uwColorAdj.colorFilter.value = Color.Lerp(new Color(0.55f, 0.78f, 0.86f, 1f), new Color(0.32f, 0.50f, 0.62f, 1f), 1f - currentLightScale);
                uwColorAdj.postExposure.value = Mathf.Lerp(-0.35f, -0.22f, currentLightScale);
            }
            if (uwVignette != null)
            {
                uwVignette.intensity.value = 0.26f;
            }
        }

        private void EnsureUnderwaterVolume()
        {
            if (underwaterVolume == null)
            {
                var existing = transform.Find("UnderwaterVolume_Runtime");
                if (existing != null)
                    underwaterVolume = existing.GetComponent<Volume>();
            }
            if (underwaterVolume == null)
            {
                var go = new GameObject("UnderwaterVolume_Runtime");
                go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(transform, false);
                underwaterVolume = go.AddComponent<Volume>();
                underwaterVolume.isGlobal = true;
                underwaterVolume.priority = 10f;
                underwaterVolume.weight = 0f;
            }

            if (runtimeUnderwaterProfile == null)
            {
                runtimeUnderwaterProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                runtimeUnderwaterProfile.hideFlags = HideFlags.DontSave;

                uwColorAdj = runtimeUnderwaterProfile.Add<ColorAdjustments>(true);
                uwColorAdj.colorFilter.overrideState = true;
                uwColorAdj.colorFilter.value = new Color(0.55f, 0.78f, 0.86f, 1f);
                uwColorAdj.postExposure.overrideState = true;
                uwColorAdj.postExposure.value = -0.22f;

                uwVignette = runtimeUnderwaterProfile.Add<Vignette>(true);
                uwVignette.intensity.overrideState = true;
                uwVignette.intensity.value = 0.26f;
                uwVignette.smoothness.overrideState = true;
                uwVignette.smoothness.value = 0.45f;

                underwaterVolume.sharedProfile = runtimeUnderwaterProfile;
            }
        }

        private void SyncTimeOfDayScale()
        {
            if (timeOfDayController != null)
                currentLightScale = GetPresetLightScale(timeOfDayController.ActivePreset);
            else
                currentLightScale = 1f;
        }

        private static float GetPresetLightScale(TimeOfDayPreset preset)
        {
            switch (preset)
            {
                case TimeOfDayPreset.Morning:    return 0.88f;
                case TimeOfDayPreset.Noon:       return 1.00f;
                case TimeOfDayPreset.GoldenHour: return 0.84f;
                case TimeOfDayPreset.Evening:    return 0.44f;
                case TimeOfDayPreset.Night:      return 0.22f;
                default:                         return 1.00f;
            }
        }

        private void ResolveReferences()
        {
            if (targetTerrain == null) targetTerrain = Terrain.activeTerrain;
            if (biomeFogController == null) biomeFogController = FindAnyObjectByType<BiomeFogController>();
            if (timeOfDayController == null) timeOfDayController = FindAnyObjectByType<TimeOfDayController>();
        }

        private Camera GetActiveCamera()
        {
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            return cachedCamera;
        }
    }
}

using UnityEngine;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Smoothly blends RenderSettings fog between the sunlit open-valley atmospheric haze
    /// and a thicker misty teal-green fog when the active camera enters the West & South-West Jungle Basin.
    /// Zero heavy volumetric shaders — pure mobile-friendly RenderSettings fog blending.
    /// </summary>
    [ExecuteAlways]
    public class BiomeFogController : MonoBehaviour
    {
        [Header("Valley / Default Atmospheric Haze")]
        [SerializeField] private Color valleyFogColor = new Color(0.76f, 0.84f, 0.93f, 1f);
        [SerializeField] private float valleyFogDensity = 0.00075f;

        [Header("West & South-West Jungle Mist")]
        [SerializeField] private Color jungleFogColor = new Color(0.68f, 0.77f, 0.85f, 1f);
        [SerializeField] private float jungleFogDensity = 0.0022f;

        [Header("Jungle Basin Bounds (World Space)")]
        [SerializeField] private float jungleMaxX = -55f;
        [SerializeField] private float jungleMaxZ = 150f;
        [SerializeField] private float jungleMaxY = 58f;
        [SerializeField] private float edgeTransitionMeters = 28f;

        [Header("Blending & Editor Preview")]
        [SerializeField] private float blendSpeed = 2.5f;
        [SerializeField] private bool previewJungleFog = false;

        private float currentBlend;
        private Camera cachedCamera;
        private bool fogOverridden;

        /// <summary>When true (e.g. camera submerged underwater), BiomeFogController yields RenderSettings fog cleanly.</summary>
        public bool FogOverridden
        {
            get => fogOverridden;
            set
            {
                if (fogOverridden == value) return;
                fogOverridden = value;
                if (!fogOverridden && isActiveAndEnabled)
                {
                    float blend = Application.isPlaying ? currentBlend : (previewJungleFog ? 1f : 0f);
                    ApplyFog(blend);
                }
            }
        }

        public bool PreviewJungleFog
        {
            get => previewJungleFog;
            set
            {
                previewJungleFog = value;
                ApplyImmediate(previewJungleFog ? 1f : 0f);
            }
        }

        private void OnEnable()
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            if (!Application.isPlaying)
                ApplyImmediate(previewJungleFog ? 1f : 0f);
        }

        private void OnValidate()
        {
            valleyFogDensity = Mathf.Max(0f, valleyFogDensity);
            jungleFogDensity = Mathf.Max(0f, jungleFogDensity);
            edgeTransitionMeters = Mathf.Max(1f, edgeTransitionMeters);
            blendSpeed = Mathf.Max(0.1f, blendSpeed);

            if (!Application.isPlaying && isActiveAndEnabled)
                ApplyImmediate(previewJungleFog ? 1f : 0f);
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            float targetBlend = previewJungleFog ? 1f : ComputeJungleFactor(GetActiveCameraPosition());
            currentBlend = Mathf.MoveTowards(currentBlend, targetBlend, blendSpeed * Time.deltaTime);
            if (!fogOverridden)
                ApplyFog(currentBlend);
        }

        /// <summary>Computes a smooth 0..1 weight for how deep a world position lies inside the West Jungle Basin.</summary>
        public float ComputeJungleFactor(Vector3 worldPos)
        {
            float pad = Mathf.Max(1f, edgeTransitionMeters);
            float fx = SmoothStep(jungleMaxX + pad, jungleMaxX - pad, worldPos.x);
            float fz = SmoothStep(jungleMaxZ + pad, jungleMaxZ - pad, worldPos.z);
            float fy = SmoothStep(jungleMaxY + 12f, jungleMaxY - 10f, worldPos.y);
            return fx * fz * fy;
        }

        /// <summary>Immediately applies a specific 0 (valley) to 1 (jungle) fog blend.</summary>
        public void ApplyImmediate(float blend01)
        {
            currentBlend = Mathf.Clamp01(blend01);
            ApplyFog(currentBlend);
        }

        /// <summary>Updates Valley and Jungle fog targets from TimeOfDayController without fighting biome blending.</summary>
        public void SetTimeOfDayFog(Color newValleyColor, float newValleyDensity, Color newJungleColor, float newJungleDensity)
        {
            valleyFogColor = newValleyColor;
            valleyFogDensity = Mathf.Max(0f, newValleyDensity);
            jungleFogColor = newJungleColor;
            jungleFogDensity = Mathf.Max(0f, newJungleDensity);

            float blend = Application.isPlaying ? currentBlend : (previewJungleFog ? 1f : 0f);
            ApplyFog(blend);
        }

        [ContextMenu("Preview Valley Fog")]
        private void ContextPreviewValley() => PreviewJungleFog = false;

        [ContextMenu("Preview Jungle Fog")]
        private void ContextPreviewJungle() => PreviewJungleFog = true;

        private void ApplyFog(float t)
        {
            if (fogOverridden) return;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Color.Lerp(valleyFogColor, jungleFogColor, t);
            RenderSettings.fogDensity = Mathf.Lerp(valleyFogDensity, jungleFogDensity, t);
        }

        private Vector3 GetActiveCameraPosition()
        {
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            return cachedCamera != null ? cachedCamera.transform.position : Vector3.zero;
        }

        private static float SmoothStep(float edge0, float edge1, float value)
        {
            float t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}

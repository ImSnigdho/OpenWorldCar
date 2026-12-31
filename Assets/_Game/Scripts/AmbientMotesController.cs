using UnityEngine;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Ultra-lightweight camera-following ambient air particle controller (maxParticles <= 36, 1 draw call).
    /// Morning/Noon/GoldenHour: subtle warm sunlit dust/pollen motes catching the light.
    /// Evening/Night: gentle pulsing golden-lime fireflies drifting low over the Flower Garden and Jungle.
    /// </summary>
    public class AmbientMotesController : MonoBehaviour
    {
        [SerializeField] private ParticleSystem motesSystem;
        [SerializeField] private Material motesMaterial;
        [SerializeField] private float followForwardOffset = 14f;
        [SerializeField] private float heightAboveTerrain = 2.6f;

        private Camera cachedCamera;
        private Terrain cachedTerrain;
        private Material runtimeMat;
        private int baseColorId;

        private void Awake()
        {
            if (motesSystem == null) motesSystem = GetComponent<ParticleSystem>();
            baseColorId = Shader.PropertyToID("_BaseColor");

            if (Application.isPlaying && motesMaterial != null)
            {
                var psr = GetComponent<ParticleSystemRenderer>();
                if (psr != null)
                {
                    runtimeMat = new Material(motesMaterial);
                    psr.sharedMaterial = runtimeMat;
                }
            }
        }

        private void OnDestroy()
        {
            if (runtimeMat != null)
            {
                if (Application.isPlaying) Destroy(runtimeMat);
                else DestroyImmediate(runtimeMat);
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            if (cachedCamera == null || !cachedCamera.isActiveAndEnabled)
                cachedCamera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            if (cachedCamera == null) return;

            Vector3 target = cachedCamera.transform.position + cachedCamera.transform.forward * followForwardOffset;
            if (cachedTerrain == null) cachedTerrain = Terrain.activeTerrain;
            if (cachedTerrain != null)
            {
                float gy = cachedTerrain.SampleHeight(target) + cachedTerrain.transform.position.y;
                target.y = Mathf.Max(gy + heightAboveTerrain, 16.5f);
            }
            transform.position = target;
        }

        /// <summary>Updates mote/firefly tint, size, and emission speed to match the active Time of Day preset.</summary>
        public void ApplyTimeOfDay(TimeOfDayPreset preset)
        {
            if (motesSystem == null) motesSystem = GetComponent<ParticleSystem>();
            if (motesSystem == null) return;

            bool isFireflyMode = (preset == TimeOfDayPreset.Evening || preset == TimeOfDayPreset.Night);
            Color tint;
            float minSize, maxSize;

            switch (preset)
            {
                case TimeOfDayPreset.Morning:
                    tint = new Color(1.00f, 0.94f, 0.80f, 0.30f);
                    minSize = 0.08f; maxSize = 0.17f;
                    break;
                case TimeOfDayPreset.Noon:
                    tint = new Color(1.00f, 0.97f, 0.86f, 0.28f);
                    minSize = 0.07f; maxSize = 0.16f;
                    break;
                case TimeOfDayPreset.GoldenHour:
                    tint = new Color(1.00f, 0.88f, 0.62f, 0.38f);
                    minSize = 0.09f; maxSize = 0.19f;
                    break;
                case TimeOfDayPreset.Evening:
                    tint = new Color(1.45f, 1.35f, 0.45f, 0.72f); // emerging warm fireflies
                    minSize = 0.12f; maxSize = 0.24f;
                    break;
                default: // Night
                    tint = new Color(1.75f, 1.85f, 0.52f, 0.92f); // soft glowing golden-lime fireflies
                    minSize = 0.14f; maxSize = 0.28f;
                    break;
            }

            var main = motesSystem.main;
            main.startColor = tint;
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.startSpeed = isFireflyMode
                ? new ParticleSystem.MinMaxCurve(0.25f, 0.65f)
                : new ParticleSystem.MinMaxCurve(0.15f, 0.45f);

            var activeMat = (Application.isPlaying && runtimeMat != null) ? runtimeMat : motesMaterial;
            if (activeMat != null)
            {
                if (baseColorId == 0) baseColorId = Shader.PropertyToID("_BaseColor");
                activeMat.SetColor(baseColorId, tint);
            }
        }
    }
}

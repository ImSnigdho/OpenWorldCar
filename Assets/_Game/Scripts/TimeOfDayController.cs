using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace OpenWorldCar.World
{
    public enum TimeOfDayPreset
    {
        Morning = 0,
        Noon = 1,
        GoldenHour = 2,
        Evening = 3,
        Night = 4
    }

    /// <summary>
    /// Mobile-friendly 5-preset Time of Day controller (Morning, Noon, Golden Hour, Evening, Night).
    /// Coordinates Directional Light, Skybox/Procedural, CloudDome, StarDome, Trilight Ambient,
    /// BiomeFogController, JungleGroundMist, RiverWater, Post-Processing (ACES/Bloom/Color/Vignette/SplitToning),
    /// and per-preset custom baked ReflectionProbe cubemaps.
    /// In Play Mode, clones VolumeProfile & materials at runtime so saved Noon asset defaults are never corrupted.
    /// </summary>
    [ExecuteAlways]
    public class TimeOfDayController : MonoBehaviour
    {
        [Serializable]
        public struct PresetData
        {
            public TimeOfDayPreset preset;

            [Header("Directional Light")]
            public Vector3 sunEuler;
            public Color sunColor;
            public float sunIntensity;
            [Range(0f, 1f)] public float shadowStrength;

            [Header("Procedural Sky (Sky_Cinematic)")]
            public float atmosphereThickness;
            public Color skyTint;
            public Color groundColor;
            public float sunSize;
            public float sunSizeConvergence;
            public float skyExposure;

            [Header("Clouds & Stars")]
            public Color cloudTint;
            [Range(0f, 1.5f)] public float starAlpha;

            [Header("Ambient (Trilight)")]
            public Color ambientSky;
            public Color ambientEquator;
            public Color ambientGround;

            [Header("Fog (Forwarded to BiomeFogController)")]
            public Color valleyFogColor;
            public float valleyFogDensity;
            public Color jungleFogColor;
            public float jungleFogDensity;

            [Header("Mist & River Water")]
            public Color mistTint;
            public Color riverShallowColor;
            public Color riverDeepColor;

            [Header("Post-Processing (ACES, HQ Bloom Off)")]
            public float bloomThreshold;
            public float bloomIntensity;
            public float bloomScatter;
            public float postExposure;
            public float contrast;
            public float saturation;
            public float vignetteIntensity;
            public bool enableSplitToning;
            public Color splitShadows;
            public Color splitHighlights;
            public float splitBalance;

            [Header("Per-Preset Reflection Cubemap")]
            public Texture reflectionCubemap;
        }

        [Header("Active Preset & Transitions")]
        [SerializeField] private TimeOfDayPreset activePreset = TimeOfDayPreset.Noon;
        [SerializeField] private float transitionDuration = 1.2f;
        [SerializeField] private bool enableDebugHotkeys = true;

        [Header("Scene & Asset References")]
        [SerializeField] private Light directionalLight;
        [SerializeField] private BiomeFogController biomeFogController;
        [SerializeField] private Volume globalVolume;
        [SerializeField] private ReflectionProbe valleyReflectionProbe;
        [SerializeField] private MeshRenderer cloudDomeRenderer;
        [SerializeField] private MeshRenderer starDomeRenderer;
        [SerializeField] private ParticleSystem jungleMistParticles;
        [SerializeField] private MeshRenderer riverRenderer;
        [SerializeField] private AmbientMotesController ambientMotes;
        [SerializeField] private UnderwaterController underwaterController;

        [Header("Source Materials (Cloned at Runtime in Play Mode)")]
        [SerializeField] private Material skyMaterial;
        [SerializeField] private Material cloudMaterial;
        [SerializeField] private Material starMaterial;
        [SerializeField] private Material mistMaterial;
        [SerializeField] private Material riverMaterial;
        [Tooltip("Additional outer-tile water materials (e.g. Mat_LakeWater, Mat_OceanWater) whose shallow/deep tints adapt with Time of Day.")]
        [SerializeField] private Material[] extraWaterMaterials;
        [SerializeField] private VolumeProfile sourceVolumeProfile;

        [Header("Presets (Morning / Noon / GoldenHour / Evening / Night)")]
        [SerializeField] private PresetData[] presets = Array.Empty<PresetData>();

        // Runtime-only clones so Play Mode never mutates saved assets on disk
        private VolumeProfile runtimeProfile;
        private Material runtimeSkyMat;
        private Material runtimeCloudMat;
        private Material runtimeStarMat;
        private Material runtimeMistMat;
        private Material runtimeRiverMat;
        private Color[] extraWaterBaseShallow;
        private Color[] extraWaterBaseDeep;
        private bool runtimeCloned;

        // Smooth transition state (Play Mode)
        private bool isTransitioning;
        private float transitionElapsed;
        private PresetData fromState;
        private PresetData targetState;
        private PresetData currentApplied;
        private bool hasAppliedOnce;

        public TimeOfDayPreset ActivePreset => activePreset;

        private void Awake()
        {
            if (Application.isPlaying)
                EnsureRuntimeClones();
        }

        private void OnEnable()
        {
            if (presets == null || presets.Length == 0) return;

            if (Application.isPlaying)
                EnsureRuntimeClones();

            if (TryGetPreset(activePreset, out var data))
                ApplyData(data, swapReflection: true);
        }

        private void OnDestroy()
        {
            if (Application.isPlaying && runtimeCloned)
            {
                if (globalVolume != null && sourceVolumeProfile != null)
                    globalVolume.sharedProfile = sourceVolumeProfile;
                if (skyMaterial != null) RenderSettings.skybox = skyMaterial;
                if (cloudDomeRenderer != null && cloudMaterial != null) cloudDomeRenderer.sharedMaterial = cloudMaterial;
                if (starDomeRenderer != null && starMaterial != null) starDomeRenderer.sharedMaterial = starMaterial;
                if (jungleMistParticles != null && mistMaterial != null)
                {
                    var psr = jungleMistParticles.GetComponent<ParticleSystemRenderer>();
                    if (psr != null) psr.sharedMaterial = mistMaterial;
                }
                if (riverRenderer != null && riverMaterial != null) riverRenderer.sharedMaterial = riverMaterial;

                // Restore saved Noon baseline tints on shared outer-tile water materials
                if (extraWaterMaterials != null && extraWaterBaseShallow != null && extraWaterBaseDeep != null)
                {
                    int n = Mathf.Min(extraWaterMaterials.Length, extraWaterBaseShallow.Length);
                    for (int i = 0; i < n; i++)
                    {
                        if (extraWaterMaterials[i] != null)
                        {
                            extraWaterMaterials[i].SetColor("_ShallowColor", extraWaterBaseShallow[i]);
                            extraWaterMaterials[i].SetColor("_DeepColor", extraWaterBaseDeep[i]);
                        }
                    }
                }

                if (runtimeProfile != null) Destroy(runtimeProfile);
                if (runtimeSkyMat != null) Destroy(runtimeSkyMat);
                if (runtimeCloudMat != null) Destroy(runtimeCloudMat);
                if (runtimeStarMat != null) Destroy(runtimeStarMat);
                if (runtimeMistMat != null) Destroy(runtimeMistMat);
                if (runtimeRiverMat != null) Destroy(runtimeRiverMat);
                runtimeCloned = false;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            if (enableDebugHotkeys)
                PollDebugHotkeys();

            if (isTransitioning)
            {
                transitionElapsed += Time.deltaTime;
                float dur = Mathf.Max(0.01f, transitionDuration);
                float t = Mathf.Clamp01(transitionElapsed / dur);
                float smooth = t * t * (3f - 2f * t);

                PresetData blended = LerpPreset(fromState, targetState, smooth);
                bool swapRefl = t >= 0.5f;
                ApplyData(blended, swapRefl);

                if (t >= 1f)
                {
                    isTransitioning = false;
                    ApplyData(targetState, swapReflection: true);
                }
            }
        }

        private void PollDebugHotkeys()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.digit1Key.wasPressedThisFrame) SetPreset(TimeOfDayPreset.Morning);
            else if (kb.digit2Key.wasPressedThisFrame) SetPreset(TimeOfDayPreset.Noon);
            else if (kb.digit3Key.wasPressedThisFrame) SetPreset(TimeOfDayPreset.GoldenHour);
            else if (kb.digit4Key.wasPressedThisFrame) SetPreset(TimeOfDayPreset.Evening);
            else if (kb.digit5Key.wasPressedThisFrame) SetPreset(TimeOfDayPreset.Night);
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Alpha1)) SetPreset(TimeOfDayPreset.Morning);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) SetPreset(TimeOfDayPreset.Noon);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) SetPreset(TimeOfDayPreset.GoldenHour);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) SetPreset(TimeOfDayPreset.Evening);
            else if (Input.GetKeyDown(KeyCode.Alpha5)) SetPreset(TimeOfDayPreset.Night);
#endif
        }

        /// <summary>Switches to the requested Time of Day preset. Instant in Edit Mode or when instant=true.</summary>
        public void SetPreset(TimeOfDayPreset preset, bool instant = false)
        {
            if (!TryGetPreset(preset, out var next)) return;

            activePreset = preset;
            if (!Application.isPlaying || instant || transitionDuration <= 0.01f || !hasAppliedOnce)
            {
                isTransitioning = false;
                ApplyData(next, swapReflection: true);
                return;
            }

            fromState = currentApplied;
            targetState = next;
            transitionElapsed = 0f;
            isTransitioning = true;
        }

        /// <summary>Cycles to the next Time of Day preset in order (Morning -> Noon -> GoldenHour -> Evening -> Night -> Morning).</summary>
        public void CycleNextPreset(bool instant = false)
        {
            int nextIdx = ((int)activePreset + 1) % 5;
            SetPreset((TimeOfDayPreset)nextIdx, instant);
        }

        public bool TryGetPreset(TimeOfDayPreset preset, out PresetData data)
        {
            if (presets != null)
            {
                for (int i = 0; i < presets.Length; i++)
                {
                    if (presets[i].preset == preset)
                    {
                        data = presets[i];
                        return true;
                    }
                }
            }
            data = default;
            return false;
        }

        public void SetReflectionCubemap(TimeOfDayPreset preset, Texture cubemap)
        {
            if (presets == null) return;
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i].preset == preset)
                {
                    var p = presets[i];
                    p.reflectionCubemap = cubemap;
                    presets[i] = p;
                    return;
                }
            }
        }

        [ContextMenu("Preset: Morning")]    private void CtxMorning()    => SetPreset(TimeOfDayPreset.Morning, true);
        [ContextMenu("Preset: Noon")]       private void CtxNoon()       => SetPreset(TimeOfDayPreset.Noon, true);
        [ContextMenu("Preset: GoldenHour")] private void CtxGoldenHour() => SetPreset(TimeOfDayPreset.GoldenHour, true);
        [ContextMenu("Preset: Evening")]    private void CtxEvening()    => SetPreset(TimeOfDayPreset.Evening, true);
        [ContextMenu("Preset: Night")]      private void CtxNight()      => SetPreset(TimeOfDayPreset.Night, true);

        private void EnsureRuntimeClones()
        {
            if (runtimeCloned) return;
            runtimeCloned = true;

            if (globalVolume != null && sourceVolumeProfile != null)
            {
                runtimeProfile = Instantiate(sourceVolumeProfile);
                runtimeProfile.name = sourceVolumeProfile.name + " (Runtime)";
                globalVolume.profile = runtimeProfile;
            }
            if (skyMaterial != null)
            {
                runtimeSkyMat = new Material(skyMaterial);
                RenderSettings.skybox = runtimeSkyMat;
            }
            if (cloudMaterial != null && cloudDomeRenderer != null)
            {
                runtimeCloudMat = new Material(cloudMaterial);
                cloudDomeRenderer.sharedMaterial = runtimeCloudMat;
            }
            if (starMaterial != null && starDomeRenderer != null)
            {
                runtimeStarMat = new Material(starMaterial);
                starDomeRenderer.sharedMaterial = runtimeStarMat;
            }
            if (mistMaterial != null && jungleMistParticles != null)
            {
                runtimeMistMat = new Material(mistMaterial);
                var psr = jungleMistParticles.GetComponent<ParticleSystemRenderer>();
                if (psr != null) psr.sharedMaterial = runtimeMistMat;
            }
            if (riverMaterial != null && riverRenderer != null)
            {
                runtimeRiverMat = new Material(riverMaterial);
                riverRenderer.sharedMaterial = runtimeRiverMat;
            }
            if (extraWaterMaterials != null && extraWaterMaterials.Length > 0)
            {
                extraWaterBaseShallow = new Color[extraWaterMaterials.Length];
                extraWaterBaseDeep = new Color[extraWaterMaterials.Length];
                for (int i = 0; i < extraWaterMaterials.Length; i++)
                {
                    if (extraWaterMaterials[i] != null)
                    {
                        extraWaterBaseShallow[i] = extraWaterMaterials[i].GetColor("_ShallowColor");
                        extraWaterBaseDeep[i] = extraWaterMaterials[i].GetColor("_DeepColor");
                    }
                }
            }
        }

        private void ApplyData(PresetData d, bool swapReflection)
        {
            currentApplied = d;
            hasAppliedOnce = true;

            // 1. Directional Light
            if (directionalLight != null)
            {
                directionalLight.transform.rotation = Quaternion.Euler(d.sunEuler);
                directionalLight.color = d.sunColor;
                directionalLight.intensity = d.sunIntensity;
                directionalLight.shadows = LightShadows.Soft;
                directionalLight.shadowStrength = d.shadowStrength;
                RenderSettings.sun = directionalLight;
            }

            // 2. Skybox/Procedural
            var activeSky = (Application.isPlaying && runtimeSkyMat != null) ? runtimeSkyMat : skyMaterial;
            if (activeSky != null)
            {
                activeSky.SetFloat("_AtmosphereThickness", d.atmosphereThickness);
                activeSky.SetColor("_SkyTint", d.skyTint);
                activeSky.SetColor("_GroundColor", d.groundColor);
                activeSky.SetFloat("_SunSize", d.sunSize);
                activeSky.SetFloat("_SunSizeConvergence", d.sunSizeConvergence);
                activeSky.SetFloat("_Exposure", d.skyExposure);
                RenderSettings.skybox = activeSky;
            }

            // 3. Clouds
            var activeClouds = (Application.isPlaying && runtimeCloudMat != null) ? runtimeCloudMat : cloudMaterial;
            if (activeClouds != null)
                activeClouds.SetColor("_BaseColor", d.cloudTint);

            // 4. Stars (inactive at 0 alpha during daytime -> 0 draw calls!)
            var activeStars = (Application.isPlaying && runtimeStarMat != null) ? runtimeStarMat : starMaterial;
            if (activeStars != null)
                activeStars.SetFloat("_StarAlpha", d.starAlpha);
            if (starDomeRenderer != null)
            {
                bool showStars = d.starAlpha > 0.001f;
                if (starDomeRenderer.gameObject.activeSelf != showStars)
                    starDomeRenderer.gameObject.SetActive(showStars);
            }

            // 5. Ambient Trilight
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = d.ambientSky;
            RenderSettings.ambientEquatorColor = d.ambientEquator;
            RenderSettings.ambientGroundColor = d.ambientGround;
            DynamicGI.UpdateEnvironment();

            // 6. Fog (forwarded to BiomeFogController)
            if (biomeFogController != null)
            {
                biomeFogController.SetTimeOfDayFog(d.valleyFogColor, d.valleyFogDensity, d.jungleFogColor, d.jungleFogDensity);
            }
            else
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = d.valleyFogColor;
                RenderSettings.fogDensity = d.valleyFogDensity;
            }

            // 7. Jungle Mist tint
            var activeMist = (Application.isPlaying && runtimeMistMat != null) ? runtimeMistMat : mistMaterial;
            if (activeMist != null)
                activeMist.SetColor("_BaseColor", d.mistTint);
            if (jungleMistParticles != null)
            {
                var main = jungleMistParticles.main;
                main.startColor = d.mistTint;
            }

            // 8. River, Lake & Ocean Water shallow/deep tint adaptation
            var activeRiver = (Application.isPlaying && runtimeRiverMat != null) ? runtimeRiverMat : riverMaterial;
            if (activeRiver != null)
            {
                activeRiver.SetColor("_ShallowColor", d.riverShallowColor);
                activeRiver.SetColor("_DeepColor", d.riverDeepColor);
            }
            if (extraWaterMaterials != null && extraWaterMaterials.Length > 0 && TryGetPreset(TimeOfDayPreset.Noon, out var noonData))
            {
                Color sRatio = new Color(
                    noonData.riverShallowColor.r > 0.001f ? d.riverShallowColor.r / noonData.riverShallowColor.r : 1f,
                    noonData.riverShallowColor.g > 0.001f ? d.riverShallowColor.g / noonData.riverShallowColor.g : 1f,
                    noonData.riverShallowColor.b > 0.001f ? d.riverShallowColor.b / noonData.riverShallowColor.b : 1f,
                    1f);
                Color dRatio = new Color(
                    noonData.riverDeepColor.r > 0.001f ? d.riverDeepColor.r / noonData.riverDeepColor.r : 1f,
                    noonData.riverDeepColor.g > 0.001f ? d.riverDeepColor.g / noonData.riverDeepColor.g : 1f,
                    noonData.riverDeepColor.b > 0.001f ? d.riverDeepColor.b / noonData.riverDeepColor.b : 1f,
                    1f);

                for (int i = 0; i < extraWaterMaterials.Length; i++)
                {
                    var wm = extraWaterMaterials[i];
                    if (wm == null) continue;
                    Color baseS = (extraWaterBaseShallow != null && i < extraWaterBaseShallow.Length) ? extraWaterBaseShallow[i] : wm.GetColor("_ShallowColor");
                    Color baseD = (extraWaterBaseDeep != null && i < extraWaterBaseDeep.Length) ? extraWaterBaseDeep[i] : wm.GetColor("_DeepColor");
                    wm.SetColor("_ShallowColor", new Color(baseS.r * sRatio.r, baseS.g * sRatio.g, baseS.b * sRatio.b, baseS.a));
                    wm.SetColor("_DeepColor", new Color(baseD.r * dRatio.r, baseD.g * dRatio.g, baseD.b * dRatio.b, baseD.a));
                }
            }

            // 9. Post-Processing Volume (ACES ON, Bloom HQ OFF)
            var activeVolProfile = (Application.isPlaying && runtimeProfile != null) ? runtimeProfile : sourceVolumeProfile;
            if (activeVolProfile != null)
            {
                if (activeVolProfile.TryGet(out Tonemapping tm))
                {
                    tm.active = true;
                    tm.mode.overrideState = true;
                    tm.mode.value = TonemappingMode.ACES;
                }
                if (activeVolProfile.TryGet(out Bloom bl))
                {
                    bl.active = true;
                    bl.threshold.overrideState = true; bl.threshold.value = d.bloomThreshold;
                    bl.intensity.overrideState = true; bl.intensity.value = d.bloomIntensity;
                    bl.scatter.overrideState = true;   bl.scatter.value = d.bloomScatter;
                    bl.highQualityFiltering.overrideState = true; bl.highQualityFiltering.value = false;
                }
                if (activeVolProfile.TryGet(out ColorAdjustments ca))
                {
                    ca.active = true;
                    ca.postExposure.overrideState = true; ca.postExposure.value = d.postExposure;
                    ca.contrast.overrideState = true;     ca.contrast.value = d.contrast;
                    ca.saturation.overrideState = true;   ca.saturation.value = d.saturation;
                }
                if (activeVolProfile.TryGet(out Vignette vg))
                {
                    vg.active = true;
                    vg.intensity.overrideState = true;  vg.intensity.value = d.vignetteIntensity;
                    vg.smoothness.overrideState = true; vg.smoothness.value = 0.45f;
                }
                if (activeVolProfile.TryGet(out SplitToning st))
                {
                    st.active = d.enableSplitToning;
                    st.shadows.overrideState = true;    st.shadows.value = d.splitShadows;
                    st.highlights.overrideState = true; st.highlights.value = d.splitHighlights;
                    st.balance.overrideState = true;    st.balance.value = d.splitBalance;
                }
            }

            // 10. Per-Preset Baked Reflection Cubemap
            if (swapReflection && valleyReflectionProbe != null && d.reflectionCubemap != null)
            {
                valleyReflectionProbe.mode = ReflectionProbeMode.Custom;
                valleyReflectionProbe.customBakedTexture = d.reflectionCubemap;
            }

            // 11. Ambient Motes / Fireflies & Underwater Fog Lighting Adaptation
            if (ambientMotes != null)
                ambientMotes.ApplyTimeOfDay(d.preset);
            if (underwaterController != null)
                underwaterController.OnTimeOfDayChanged(d.preset);
        }

        private static PresetData LerpPreset(PresetData a, PresetData b, float t)
        {
            Quaternion qa = Quaternion.Euler(a.sunEuler);
            Quaternion qb = Quaternion.Euler(b.sunEuler);
            Vector3 euler = Quaternion.Slerp(qa, qb, t).eulerAngles;

            return new PresetData
            {
                preset = t < 0.5f ? a.preset : b.preset,
                sunEuler = euler,
                sunColor = Color.Lerp(a.sunColor, b.sunColor, t),
                sunIntensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, t),
                shadowStrength = Mathf.Lerp(a.shadowStrength, b.shadowStrength, t),

                atmosphereThickness = Mathf.Lerp(a.atmosphereThickness, b.atmosphereThickness, t),
                skyTint = Color.Lerp(a.skyTint, b.skyTint, t),
                groundColor = Color.Lerp(a.groundColor, b.groundColor, t),
                sunSize = Mathf.Lerp(a.sunSize, b.sunSize, t),
                sunSizeConvergence = Mathf.Lerp(a.sunSizeConvergence, b.sunSizeConvergence, t),
                skyExposure = Mathf.Lerp(a.skyExposure, b.skyExposure, t),

                cloudTint = Color.Lerp(a.cloudTint, b.cloudTint, t),
                starAlpha = Mathf.Lerp(a.starAlpha, b.starAlpha, t),

                ambientSky = Color.Lerp(a.ambientSky, b.ambientSky, t),
                ambientEquator = Color.Lerp(a.ambientEquator, b.ambientEquator, t),
                ambientGround = Color.Lerp(a.ambientGround, b.ambientGround, t),

                valleyFogColor = Color.Lerp(a.valleyFogColor, b.valleyFogColor, t),
                valleyFogDensity = Mathf.Lerp(a.valleyFogDensity, b.valleyFogDensity, t),
                jungleFogColor = Color.Lerp(a.jungleFogColor, b.jungleFogColor, t),
                jungleFogDensity = Mathf.Lerp(a.jungleFogDensity, b.jungleFogDensity, t),

                mistTint = Color.Lerp(a.mistTint, b.mistTint, t),
                riverShallowColor = Color.Lerp(a.riverShallowColor, b.riverShallowColor, t),
                riverDeepColor = Color.Lerp(a.riverDeepColor, b.riverDeepColor, t),

                bloomThreshold = Mathf.Lerp(a.bloomThreshold, b.bloomThreshold, t),
                bloomIntensity = Mathf.Lerp(a.bloomIntensity, b.bloomIntensity, t),
                bloomScatter = Mathf.Lerp(a.bloomScatter, b.bloomScatter, t),
                postExposure = Mathf.Lerp(a.postExposure, b.postExposure, t),
                contrast = Mathf.Lerp(a.contrast, b.contrast, t),
                saturation = Mathf.Lerp(a.saturation, b.saturation, t),
                vignetteIntensity = Mathf.Lerp(a.vignetteIntensity, b.vignetteIntensity, t),
                enableSplitToning = t < 0.5f ? a.enableSplitToning : b.enableSplitToning,
                splitShadows = Color.Lerp(a.splitShadows, b.splitShadows, t),
                splitHighlights = Color.Lerp(a.splitHighlights, b.splitHighlights, t),
                splitBalance = Mathf.Lerp(a.splitBalance, b.splitBalance, t),

                reflectionCubemap = t < 0.5f ? a.reflectionCubemap : b.reflectionCubemap
            };
        }
    }
}

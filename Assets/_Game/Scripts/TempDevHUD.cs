using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenWorldCar.World
{
    /// <summary>
    /// Temporary, self-contained Play Mode Dev HUD (top-left compact dark bar).
    /// Controls Time of Day presets, Car/FreeCam toggle, Headlights, Reset Car, Hide/Show toggle,
    /// and displays live km/h speed + current Valley/Jungle biome.
    /// Uses InputSystemUIInputModule (zero legacy StandaloneInputModule).
    /// </summary>
    public class TempDevHUD : MonoBehaviour
    {
        [Header("Scene Controllers")]
        [SerializeField] private TimeOfDayController timeOfDay;
        [SerializeField] private BiomeFogController biomeFog;
        [SerializeField] private TempDevCarController carController;
        [SerializeField] private TempDevFollowCamera followCamera;

        [Header("UI Wiring")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private GameObject collapsedButtonRoot;
        [SerializeField] private Button showHudButton;
        [SerializeField] private Button hideHudButton;

        [SerializeField] private Button[] presetButtons; // Morning, Noon, Golden, Evening, Night
        [SerializeField] private Button modeToggleButton;
        [SerializeField] private Text modeToggleLabel;
        [SerializeField] private Button headlightsButton;
        [SerializeField] private Text headlightsLabel;
        [SerializeField] private Button resetCarButton;
        [SerializeField] private Button hubRespawnButton;
        [SerializeField] private Text telemetryText;
        [SerializeField] private GameObject submergedPromptRoot;

        private readonly Color normalBtnColor = new Color(0.18f, 0.22f, 0.29f, 0.92f);
        private readonly Color activeBtnColor = new Color(0.22f, 0.56f, 0.92f, 0.98f);
        private readonly Color amberBtnColor  = new Color(0.86f, 0.60f, 0.16f, 0.98f);

        private void Awake()
        {
            if (timeOfDay == null) timeOfDay = FindAnyObjectByType<TimeOfDayController>();
            if (biomeFog == null) biomeFog = FindAnyObjectByType<BiomeFogController>();
            if (carController == null) carController = FindAnyObjectByType<TempDevCarController>();
            if (followCamera == null) followCamera = FindAnyObjectByType<TempDevFollowCamera>();

            if (presetButtons != null)
            {
                for (int i = 0; i < presetButtons.Length; i++)
                {
                    int idx = i;
                    if (presetButtons[i] != null)
                    {
                        presetButtons[i].onClick.AddListener(() =>
                        {
                            if (timeOfDay != null) timeOfDay.SetPreset((TimeOfDayPreset)idx, false);
                            ClearSelection();
                        });
                    }
                }
            }

            if (modeToggleButton != null)
            {
                modeToggleButton.onClick.AddListener(() =>
                {
                    if (followCamera != null) followCamera.ToggleFreeCam();
                    ClearSelection();
                });
            }

            if (headlightsButton != null)
            {
                headlightsButton.onClick.AddListener(() =>
                {
                    if (carController != null) carController.ToggleHeadlights();
                    ClearSelection();
                });
            }

            if (resetCarButton != null)
            {
                resetCarButton.onClick.AddListener(() =>
                {
                    if (carController != null) carController.ResetCar();
                    ClearSelection();
                });
            }

            if (hubRespawnButton != null)
            {
                hubRespawnButton.onClick.AddListener(() =>
                {
                    if (carController != null) carController.RespawnAtHub();
                    ClearSelection();
                });
            }

            if (hideHudButton != null)
            {
                hideHudButton.onClick.AddListener(() =>
                {
                    SetCollapsed(true);
                    ClearSelection();
                });
            }

            if (showHudButton != null)
            {
                showHudButton.onClick.AddListener(() =>
                {
                    SetCollapsed(false);
                    ClearSelection();
                });
            }

            SetCollapsed(false);
        }

        private void Update()
        {
            RefreshVisualState();
        }

        private void SetCollapsed(bool collapsed)
        {
            if (panelRoot != null) panelRoot.SetActive(!collapsed);
            if (collapsedButtonRoot != null) collapsedButtonRoot.SetActive(collapsed);
        }

        private void RefreshVisualState()
        {
            // Highlight active Time of Day button
            if (timeOfDay != null && presetButtons != null)
            {
                int active = (int)timeOfDay.ActivePreset;
                for (int i = 0; i < presetButtons.Length; i++)
                {
                    if (presetButtons[i] != null && presetButtons[i].image != null)
                        presetButtons[i].image.color = (i == active) ? activeBtnColor : normalBtnColor;
                }
            }

            // Car / FreeCam button
            bool freeCam = followCamera != null && followCamera.IsFreeCam;
            if (modeToggleLabel != null) modeToggleLabel.text = freeCam ? "Mode: FreeCam" : "Mode: Car";
            if (modeToggleButton != null && modeToggleButton.image != null)
                modeToggleButton.image.color = freeCam ? activeBtnColor : normalBtnColor;

            // Headlights button
            bool lightsOn = carController != null && carController.HeadlightsOn;
            if (headlightsLabel != null) headlightsLabel.text = lightsOn ? "Lights: ON" : "Lights: OFF";
            if (headlightsButton != null && headlightsButton.image != null)
                headlightsButton.image.color = lightsOn ? amberBtnColor : normalBtnColor;

            // Non-blocking submersion recovery prompt
            if (submergedPromptRoot != null)
            {
                bool showSub = carController != null && carController.IsDeeplySubmerged;
                if (submergedPromptRoot.activeSelf != showSub)
                    submergedPromptRoot.SetActive(showSub);
            }

            // Speed & Biome telemetry (4 km x 4 km aware)
            if (telemetryText != null)
            {
                int kmh = carController != null ? Mathf.RoundToInt(carController.SpeedKmh) : 0;
                Vector3 refPos = followCamera != null ? followCamera.transform.position
                               : (carController != null ? carController.transform.position : Vector3.zero);
                string biome = ResolveBiomeLabel(refPos);
                telemetryText.text = $"{kmh,3} km/h   |   Biome: {biome}   |   WASD Drive · Shift Boost · Space Brake · L Lights · F FreeCam · R Recover · Shift+R Hub";
            }
        }

        private string ResolveBiomeLabel(Vector3 pos)
        {
            if (pos.z > 1450f) return "Alpine Peaks";
            if (pos.z < -500f) return "River Delta";
            if (pos.x > 1450f) return "Red-Rock Canyon";
            if (pos.x > 500f && pos.z > 500f) return "Pine Lake";
            if (pos.x > 500f) return "Race Meadows";
            if (pos.x < -500f) return "West Rainforest";
            if (biomeFog != null && biomeFog.ComputeJungleFactor(pos) > 0.35f) return "Jungle";
            return "Valley";
        }

        private static void ClearSelection()
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(null);
        }
    }
}

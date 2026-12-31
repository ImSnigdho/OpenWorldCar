using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace OpenWorldCar.World
{
    /// <summary>
    /// Temporary, self-contained off-road SUV / rally buggy controller using Unity Input System.
    /// Safe to delete/swap when final vehicle physics are integrated.
    /// Controls: W/S or Up/Down throttle/brake/reverse, A/D or Left/Right steer,
    /// Space handbrake, Left Shift boost, R reset upright on terrain, L toggle headlights.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class TempDevCarController : MonoBehaviour
    {
        [Header("Wheel Colliders & Visual Meshes")]
        [SerializeField] private WheelCollider wheelFL;
        [SerializeField] private WheelCollider wheelFR;
        [SerializeField] private WheelCollider wheelRL;
        [SerializeField] private WheelCollider wheelRR;
        [SerializeField] private Transform visualFL;
        [SerializeField] private Transform visualFR;
        [SerializeField] private Transform visualRL;
        [SerializeField] private Transform visualRR;

        [Header("Tuning (Off-Road Rally SUV)")]
        [SerializeField] private Vector3 centerOfMassOffset = new Vector3(0f, -0.45f, 0.12f);
        [SerializeField] private float motorTorque = 1650f;
        [SerializeField] private float boostTorqueMultiplier = 1.65f;
        [SerializeField] private float maxSpeedKmh = 115f;
        [SerializeField] private float boostMaxSpeedKmh = 155f;
        [SerializeField] private float brakeTorque = 2800f;
        [SerializeField] private float handbrakeTorque = 4200f;
        [SerializeField] private float maxSteerAngle = 34f;
        [SerializeField] private float minSteerAngleAtSpeed = 12f;
        [SerializeField] private float downforce = 35f;

        [Header("Lights & Time of Day Auto-Headlights")]
        [SerializeField] private Light[] headlightSpots;
        [SerializeField] private MeshRenderer[] headlightLensRenderers;
        [SerializeField] private MeshRenderer[] taillightRenderers;
        [SerializeField] private TimeOfDayController timeOfDayController;

        private Rigidbody rb;
        private MaterialPropertyBlock headPropBlock;
        private MaterialPropertyBlock tailPropBlock;
        private int emissionColorId;

        private bool headlightsOn;
        private bool manualHeadlightOverride;
        private TimeOfDayPreset lastObservedPreset = TimeOfDayPreset.Noon;
        private bool hasObservedPreset;

        private float throttleInput;
        private float steerInput;
        private bool handbrakeInput;
        private bool boostInput;
        private bool isBraking;

        public bool InputEnabled { get; set; } = true;
        public bool HeadlightsOn => headlightsOn;
        public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.centerOfMass = centerOfMassOffset;
            headPropBlock = new MaterialPropertyBlock();
            tailPropBlock = new MaterialPropertyBlock();
            emissionColorId = Shader.PropertyToID("_EmissionColor");

            if (timeOfDayController == null)
                timeOfDayController = FindAnyObjectByType<TimeOfDayController>();

            SyncAutoHeadlights(force: true);
            UpdateTaillights(false);
        }

        private void Update()
        {
            SyncAutoHeadlights(force: false);

            if (!InputEnabled)
            {
                throttleInput = 0f;
                steerInput = 0f;
                handbrakeInput = true;
                boostInput = false;
                return;
            }

            ReadInputs();
        }

        private void FixedUpdate()
        {
            if (rb == null || wheelFL == null || wheelFR == null || wheelRL == null || wheelRR == null) return;

            float speedKmh = rb.linearVelocity.magnitude * 3.6f;
            float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward);

            // Speed-sensitive steering clamp
            float speedT = Mathf.Clamp01(speedKmh / 95f);
            float steerAngle = steerInput * Mathf.Lerp(maxSteerAngle, minSteerAngleAtSpeed, speedT);
            wheelFL.steerAngle = steerAngle;
            wheelFR.steerAngle = steerAngle;

            // Determine braking vs throttle/reverse
            isBraking = handbrakeInput ||
                        (throttleInput < -0.1f && forwardSpeed > 1.2f) ||
                        (throttleInput > 0.1f && forwardSpeed < -1.2f);

            float capKmh = boostInput ? boostMaxSpeedKmh : maxSpeedKmh;
            float torque = 0f;
            if (!handbrakeInput && !isBraking && speedKmh < capKmh)
            {
                torque = throttleInput * motorTorque * (boostInput ? boostTorqueMultiplier : 1f);
            }

            // AWD 45/55 split so steep foothills and sandy banks feel effortless
            wheelFL.motorTorque = torque * 0.45f;
            wheelFR.motorTorque = torque * 0.45f;
            wheelRL.motorTorque = torque * 0.55f;
            wheelRR.motorTorque = torque * 0.55f;

            float appliedBrake = handbrakeInput ? handbrakeTorque : (isBraking ? brakeTorque : 0f);
            wheelFL.brakeTorque = handbrakeInput ? appliedBrake * 0.25f : appliedBrake;
            wheelFR.brakeTorque = handbrakeInput ? appliedBrake * 0.25f : appliedBrake;
            wheelRL.brakeTorque = appliedBrake;
            wheelRR.brakeTorque = appliedBrake;

            // Subtle speed downforce for planted off-road stability
            rb.AddForce(-transform.up * (downforce * rb.linearVelocity.magnitude));

            SyncWheelVisual(wheelFL, visualFL);
            SyncWheelVisual(wheelFR, visualFR);
            SyncWheelVisual(wheelRL, visualRL);
            SyncWheelVisual(wheelRR, visualRR);

            UpdateTaillights(isBraking);
        }

        private void ReadInputs()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;

            float fwd = (kb.wKey.isPressed || kb.upArrowKey.isPressed) ? 1f : 0f;
            float rev = (kb.sKey.isPressed || kb.downArrowKey.isPressed) ? 1f : 0f;
            throttleInput = fwd - rev;

            float right = (kb.dKey.isPressed || kb.rightArrowKey.isPressed) ? 1f : 0f;
            float left  = (kb.aKey.isPressed || kb.leftArrowKey.isPressed) ? 1f : 0f;
            steerInput = right - left;

            handbrakeInput = kb.spaceKey.isPressed;
            boostInput = kb.leftShiftKey.isPressed;

            if (kb.rKey.wasPressedThisFrame) ResetCar();
            if (kb.lKey.wasPressedThisFrame) ToggleHeadlights();
#endif
        }

        private void SyncAutoHeadlights(bool force)
        {
            if (timeOfDayController == null) return;
            var preset = timeOfDayController.ActivePreset;
            if (force || !hasObservedPreset || preset != lastObservedPreset)
            {
                lastObservedPreset = preset;
                hasObservedPreset = true;
                manualHeadlightOverride = false;
                bool shouldBeOn = (preset == TimeOfDayPreset.Evening || preset == TimeOfDayPreset.Night);
                ApplyHeadlights(shouldBeOn);
            }
            else if (!manualHeadlightOverride)
            {
                bool shouldBeOn = (preset == TimeOfDayPreset.Evening || preset == TimeOfDayPreset.Night);
                if (headlightsOn != shouldBeOn) ApplyHeadlights(shouldBeOn);
            }
        }

        public void ToggleHeadlights()
        {
            manualHeadlightOverride = true;
            ApplyHeadlights(!headlightsOn);
        }

        public void SetHeadlights(bool on)
        {
            manualHeadlightOverride = true;
            ApplyHeadlights(on);
        }

        /// <summary>Editor/Runtime helper to force headlight state cleanly.</summary>
        public void ApplyHeadlights(bool on)
        {
            headlightsOn = on;
            if (headlightSpots != null)
            {
                for (int i = 0; i < headlightSpots.Length; i++)
                    if (headlightSpots[i] != null) headlightSpots[i].enabled = on;
            }
            if (headlightLensRenderers != null)
            {
                if (headPropBlock == null) headPropBlock = new MaterialPropertyBlock();
                if (emissionColorId == 0) emissionColorId = Shader.PropertyToID("_EmissionColor");
                Color em = on ? new Color(3.2f, 3.0f, 2.5f, 1f) : new Color(0.08f, 0.08f, 0.08f, 1f);
                headPropBlock.SetColor(emissionColorId, em);
                for (int i = 0; i < headlightLensRenderers.Length; i++)
                    if (headlightLensRenderers[i] != null) headlightLensRenderers[i].SetPropertyBlock(headPropBlock);
            }
        }

        private void UpdateTaillights(bool braking)
        {
            if (taillightRenderers == null) return;
            if (tailPropBlock == null) tailPropBlock = new MaterialPropertyBlock();
            if (emissionColorId == 0) emissionColorId = Shader.PropertyToID("_EmissionColor");
            float mult = braking ? 3.5f : (headlightsOn ? 1.5f : 0.45f);
            tailPropBlock.SetColor(emissionColorId, new Color(1.0f * mult, 0.07f * mult, 0.05f * mult, 1f));
            for (int i = 0; i < taillightRenderers.Length; i++)
                if (taillightRenderers[i] != null) taillightRenderers[i].SetPropertyBlock(tailPropBlock);
        }

        public void ResetCar()
        {
            Vector3 pos = transform.position;
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                float gy = terrain.SampleHeight(pos) + terrain.transform.position.y;
                pos.y = gy + 0.9f;
            }
            else
            {
                pos.y += 1.2f;
            }

            float yaw = transform.eulerAngles.y;
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        private static void SyncWheelVisual(WheelCollider wc, Transform visual)
        {
            if (wc == null || visual == null) return;
            wc.GetWorldPose(out Vector3 pos, out Quaternion rot);
            visual.SetPositionAndRotation(pos, rot);
        }
    }
}

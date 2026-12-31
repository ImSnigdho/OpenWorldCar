using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace OpenWorldCar.World
{
    /// <summary>
    /// Attached directly to Main Camera (ensuring strictly 1 Camera & 1 AudioListener).
    /// Smoothly follows TempDev_VehicleRig with terrain ground-clearance + right-click mouse orbit,
    /// and toggles cleanly with F (or TempDev_HUD) into a fast WASD + Q/E + right-mouse-look FreeCam.
    /// </summary>
    public class TempDevFollowCamera : MonoBehaviour
    {
        [Header("Target")]
        [SerializeField] private TempDevCarController targetCar;

        [Header("Chase Camera Settings")]
        [SerializeField] private float followDistance = 7.2f;
        [SerializeField] private float followHeight = 2.6f;
        [SerializeField] private float lookAheadHeight = 1.25f;
        [SerializeField] private float positionDamping = 6.5f;
        [SerializeField] private float orbitSensitivity = 0.22f;
        [SerializeField] private float minGroundClearance = 1.0f;
        [SerializeField] private float maxGroundLiftAboveCar = 4.5f;

        [Header("FreeCam Fly Settings")]
        [SerializeField] private float flySpeed = 42f;
        [SerializeField] private float flyBoostMultiplier = 3.2f;
        [SerializeField] private float flyLookSensitivity = 0.20f;

        private bool isFreeCam;
        private float orbitYawOffset;
        private float orbitPitchOffset = 8f;
        private float flyYaw;
        private float flyPitch;

        public bool IsFreeCam => isFreeCam;

        private void Start()
        {
            if (targetCar == null)
                targetCar = FindAnyObjectByType<TempDevCarController>();

            Vector3 e = transform.eulerAngles;
            flyYaw = e.y;
            flyPitch = e.x > 180f ? e.x - 360f : e.x;

            if (targetCar != null)
                targetCar.InputEnabled = !isFreeCam;
        }

        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && kb.fKey.wasPressedThisFrame)
                ToggleFreeCam();
#endif
        }

        private void LateUpdate()
        {
            if (isFreeCam)
                UpdateFreeCam();
            else
                UpdateChaseCam();
        }

        public void ToggleFreeCam() => SetFreeCam(!isFreeCam);

        public void SetFreeCam(bool enabled)
        {
            isFreeCam = enabled;
            if (targetCar != null)
                targetCar.InputEnabled = !isFreeCam;

            Vector3 e = transform.eulerAngles;
            flyYaw = e.y;
            flyPitch = e.x > 180f ? e.x - 360f : e.x;
        }

        /// <summary>Instantly snaps the chase camera cleanly behind targetCar after a reset/respawn.</summary>
        public void SnapToTarget()
        {
            if (targetCar == null) targetCar = FindAnyObjectByType<TempDevCarController>();
            if (targetCar == null) return;

            orbitYawOffset = 0f;
            orbitPitchOffset = 8f;

            Transform t = targetCar.transform;
            Vector3 flatFwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            Vector3 desiredPos = t.position - flatFwd * followDistance + Vector3.up * followHeight;
            desiredPos = ApplySafeGroundClearance(desiredPos, t.position.y);

            transform.position = desiredPos;
            transform.LookAt(t.position + Vector3.up * lookAheadHeight);
        }

        private void UpdateChaseCam()
        {
            if (targetCar == null) return;
            Transform t = targetCar.transform;

#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            bool orbiting = mouse != null && mouse.rightButton.isPressed;
            if (orbiting)
            {
                Vector2 delta = mouse.delta.ReadValue();
                orbitYawOffset += delta.x * orbitSensitivity;
                orbitPitchOffset = Mathf.Clamp(orbitPitchOffset - delta.y * orbitSensitivity, -10f, 45f);
            }
            else if (targetCar.SpeedKmh > 4f)
            {
                // Gently recenter behind car while driving
                orbitYawOffset = Mathf.Lerp(orbitYawOffset, 0f, Time.deltaTime * 2.2f);
                orbitPitchOffset = Mathf.Lerp(orbitPitchOffset, 8f, Time.deltaTime * 2.2f);
            }
#endif

            Vector3 flatFwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            float carYaw = flatFwd.sqrMagnitude > 0.001f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : t.eulerAngles.y;

            Quaternion orbitRot = Quaternion.Euler(orbitPitchOffset, carYaw + orbitYawOffset, 0f);
            Vector3 desiredPos = t.position + Vector3.up * followHeight - (orbitRot * Vector3.forward) * followDistance;

            // Multi-terrain ground clearance (never clamps onto MainTerrain's distant edge height!)
            desiredPos = ApplySafeGroundClearance(desiredPos, t.position.y);

            float lerpT = 1f - Mathf.Exp(-positionDamping * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, desiredPos, lerpT);

            Vector3 lookTarget = t.position + Vector3.up * lookAheadHeight;
            transform.LookAt(lookTarget);
        }

        private Vector3 ApplySafeGroundClearance(Vector3 desiredPos, float carY)
        {
            if (WorldTerrainHelper.TrySampleHeight(desiredPos, out float gy, out _))
            {
                float minY = gy + minGroundClearance;
                if (desiredPos.y < minY)
                {
                    // Cap vertical lift above car so steep ledges hug smoothly instead of snapping to a 90° top-down view
                    float maxAllowedY = carY + followHeight + maxGroundLiftAboveCar;
                    desiredPos.y = Mathf.Min(minY, maxAllowedY);
                }
            }
            return desiredPos;
        }

        private void UpdateFreeCam()
        {
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            var kb = Keyboard.current;

            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                flyYaw += delta.x * flyLookSensitivity;
                flyPitch = Mathf.Clamp(flyPitch - delta.y * flyLookSensitivity, -88f, 88f);
            }

            transform.rotation = Quaternion.Euler(flyPitch, flyYaw, 0f);

            if (kb != null)
            {
                Vector3 move = Vector3.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed)    move += transform.forward;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed)  move -= transform.forward;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move += transform.right;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed)  move -= transform.right;
                if (kb.eKey.isPressed) move += Vector3.up;
                if (kb.qKey.isPressed) move -= Vector3.up;

                float spd = flySpeed * (kb.leftShiftKey.isPressed ? flyBoostMultiplier : 1f);
                if (move.sqrMagnitude > 0.001f)
                    transform.position += move.normalized * (spd * Time.deltaTime);
            }
#endif
        }
    }
}

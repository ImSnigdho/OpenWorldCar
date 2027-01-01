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
    /// Space handbrake, Left Shift boost, R smart reset/water recovery, Shift+R Hub respawn, L headlights.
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

        [Header("Lights, Camera & Water Integration")]
        [SerializeField] private Light[] headlightSpots;
        [SerializeField] private MeshRenderer[] headlightLensRenderers;
        [SerializeField] private MeshRenderer[] taillightRenderers;
        [SerializeField] private TimeOfDayController timeOfDayController;
        [SerializeField] private TempDevFollowCamera followCamera;
        [SerializeField] private UnderwaterController underwaterController;
        [SerializeField] private float waterLevelY = 14.50f;

        [Header("Safe Dry-Position Tracking & Diagnostics")]
        [SerializeField] private float safeRecordInterval = 0.5f;
        [SerializeField] private float safeDryHeightMargin = 1.8f; // >= 16.30 m
        [Tooltip("Logs non-Terrain impacts (> 2 m/s) with parent chain, collider type, and nearby Renderer check.")]
        [SerializeField] private bool logCollisions = true;
        private float lastCollisionLogTime = -10f;

        private Rigidbody rb;
        private MaterialPropertyBlock headPropBlock;
        private MaterialPropertyBlock tailPropBlock;
        private int emissionColorId;

        private float baseLinearDamping;
        private float baseAngularDamping;
        private bool isSubmerged;
        private bool isDeeplySubmerged;

        // Spawn & last known safe dry ground tracking
        private Vector3 initialSpawnPos;
        private Quaternion initialSpawnRot;
        private Vector3 lastSafeDryPos;
        private Quaternion lastSafeDryRot;
        private bool hasSafeDryPose;
        private float safeTrackTimer;
        private int resetSettleTicks;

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
        public bool IsSubmerged => isSubmerged;
        public bool IsDeeplySubmerged => isDeeplySubmerged;
        public Vector3 InitialSpawnPos => initialSpawnPos;
        public Quaternion InitialSpawnRot => initialSpawnRot;
        public Vector3 LastSafeDryPos => lastSafeDryPos;
        public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.centerOfMass = centerOfMassOffset;
            baseLinearDamping = rb.linearDamping;
            baseAngularDamping = rb.angularDamping;
            headPropBlock = new MaterialPropertyBlock();
            tailPropBlock = new MaterialPropertyBlock();
            emissionColorId = Shader.PropertyToID("_EmissionColor");

            // Store initial Hub spawn pose cleanly
            initialSpawnPos = transform.position;
            initialSpawnRot = FlattenHeading(transform.forward, transform.up);
            lastSafeDryPos = initialSpawnPos;
            lastSafeDryRot = initialSpawnRot;
            hasSafeDryPose = IsPoseDryAndSafe(initialSpawnPos);

            if (timeOfDayController == null) timeOfDayController = FindAnyObjectByType<TimeOfDayController>();
            if (followCamera == null) followCamera = FindAnyObjectByType<TempDevFollowCamera>();
            if (underwaterController == null) underwaterController = FindAnyObjectByType<UnderwaterController>();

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

            // Brief 1-tick settle right after a reset/teleport
            if (resetSettleTicks > 0)
            {
                resetSettleTicks--;
                ClearWheelTorques(0f);
                ApplyWaterDrag();
                SyncAllWheelVisuals();
                return;
            }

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

            // Progressive hydrodynamic drag when dipping into the river below waterLevelY
            ApplyWaterDrag();

            // Periodically record safe dry ground pose (~0.5s) while upright & grounded on dry terrain
            UpdateSafeDryPoseTracking();

            SyncAllWheelVisuals();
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

            if (kb.rKey.wasPressedThisFrame)
            {
                bool shiftHeld = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                if (shiftHeld) RespawnAtHub();
                else ResetCar();
            }
            if (kb.lKey.wasPressedThisFrame) ToggleHeadlights();
#endif
        }

        /// <summary>
        /// Context-aware recovery (R / Reset Car button):
        /// - Dry flip/stuck: uprights cleanly in place preserving horizontal forward heading (zero gimbal 90° snap).
        /// - Underwater / riverbed: teleports back to last safe dry ground (or radial dry-bank fallback -> Hub spawn).
        /// </summary>
        public void ResetCar()
        {
            Vector3 pos = transform.position;
            bool hasGround = WorldTerrainHelper.TrySampleHeight(pos, out float groundY, out _);
            if (!hasGround)
            {
                // Fell outside loaded world tiles -> safely recover to last safe dry pose or Hub
                if (hasSafeDryPose && IsPoseDryAndSafe(lastSafeDryPos))
                {
                    float safeGY = SampleGroundY(lastSafeDryPos);
                    ApplyTeleport(new Vector3(lastSafeDryPos.x, safeGY + 0.65f, lastSafeDryPos.z), lastSafeDryRot);
                    return;
                }
                RespawnAtHub();
                return;
            }

            bool inActiveWater = TryGetLocalWaterY(pos, out float localWaterY);
            bool inRiverOrLow = isSubmerged || isDeeplySubmerged || (inActiveWater && groundY < (localWaterY + 1.2f));

            if (!inRiverOrLow)
            {
                // Dry upright in place on the current tile preserving true horizontal forward heading
                Quaternion uprightRot = FlattenHeading(transform.forward, transform.up);
                Vector3 uprightPos = new Vector3(pos.x, groundY + 0.90f, pos.z);
                ApplyTeleport(uprightPos, uprightRot);
                return;
            }

            // Underwater / riverbed recovery -> prefer lastSafeDryPos if still valid & dry
            if (hasSafeDryPose && IsPoseDryAndSafe(lastSafeDryPos))
            {
                float safeGY = SampleGroundY(lastSafeDryPos);
                Vector3 targetPos = new Vector3(lastSafeDryPos.x, safeGY + 0.65f, lastSafeDryPos.z);
                ApplyTeleport(targetPos, lastSafeDryRot);
                return;
            }

            // Fallback 1: radial scan outward across any loaded tile for nearest dry, moderately flat terrain point
            if (TryFindNearestDryBank(pos, out Vector3 bankPos, out Quaternion bankRot))
            {
                ApplyTeleport(bankPos, bankRot);
                return;
            }

            // Final fallback: Hub spawn in Flower Garden clearing
            RespawnAtHub();
        }

        /// <summary>Instantly respawns the vehicle at the initial Flower Garden Hub pose (Shift+R / Hub button).</summary>
        public void RespawnAtHub()
        {
            float gy = SampleGroundY(initialSpawnPos);
            Vector3 hubPos = new Vector3(initialSpawnPos.x, gy + 0.55f, initialSpawnPos.z);
            ApplyTeleport(hubPos, initialSpawnRot);
        }

        /// <summary>Allows runtime tests or scripts to seed a known safe dry position cleanly.</summary>
        public void RecordSafeDryPose(Vector3 worldPos, Quaternion rot)
        {
            lastSafeDryPos = worldPos;
            lastSafeDryRot = FlattenHeading(rot * Vector3.forward, Vector3.up);
            hasSafeDryPose = true;
        }

        private void ApplyTeleport(Vector3 targetPos, Quaternion targetRot)
        {
            transform.SetPositionAndRotation(targetPos, targetRot);

            if (rb != null)
            {
                rb.position = targetPos;
                rb.rotation = targetRot;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.linearDamping = baseLinearDamping;
                rb.angularDamping = baseAngularDamping;
            }

            ClearWheelTorques(brakeTorque * 0.5f);
            resetSettleTicks = 1;

            isSubmerged = false;
            isDeeplySubmerged = false;

            Physics.SyncTransforms();
            SyncAllWheelVisuals();

            // Snap chase camera cleanly behind the recovered car so it never lingers underwater or drags through hills
            if (followCamera == null) followCamera = FindAnyObjectByType<TempDevFollowCamera>();
            if (followCamera != null && !followCamera.IsFreeCam)
                followCamera.SnapToTarget();

            // Immediately refresh UnderwaterController so underwater fog/volume/silt shut off on the same frame
            if (underwaterController == null) underwaterController = FindAnyObjectByType<UnderwaterController>();
            if (underwaterController != null)
                underwaterController.RefreshImmediately();
        }

        private void ClearWheelTorques(float brake)
        {
            if (wheelFL != null) { wheelFL.motorTorque = 0f; wheelFL.brakeTorque = brake; wheelFL.steerAngle = 0f; }
            if (wheelFR != null) { wheelFR.motorTorque = 0f; wheelFR.brakeTorque = brake; wheelFR.steerAngle = 0f; }
            if (wheelRL != null) { wheelRL.motorTorque = 0f; wheelRL.brakeTorque = brake; }
            if (wheelRR != null) { wheelRR.motorTorque = 0f; wheelRR.brakeTorque = brake; }
        }

        private void UpdateSafeDryPoseTracking()
        {
            safeTrackTimer += Time.fixedDeltaTime;
            if (safeTrackTimer < safeRecordInterval) return;
            safeTrackTimer = 0f;

            if (isSubmerged || isDeeplySubmerged) return;
            if (Vector3.Dot(transform.up, Vector3.up) <= 0.85f) return;

            int grounded = 0;
            if (wheelFL != null && wheelFL.isGrounded) grounded++;
            if (wheelFR != null && wheelFR.isGrounded) grounded++;
            if (wheelRL != null && wheelRL.isGrounded) grounded++;
            if (wheelRR != null && wheelRR.isGrounded) grounded++;
            if (grounded < 3) return;

            Vector3 pos = transform.position;
            if (!IsPoseDryAndSafe(pos)) return;

            lastSafeDryPos = pos;
            lastSafeDryRot = FlattenHeading(transform.forward, transform.up);
            hasSafeDryPose = true;
        }

        private bool IsPoseDryAndSafe(Vector3 pos)
        {
            if (!WorldTerrainHelper.TrySampleHeight(pos, out float groundY, out _)) return false;
            if (TryGetLocalWaterY(pos, out float localWaterY))
            {
                if (groundY < localWaterY + safeDryHeightMargin) return false;
                if (pos.y < localWaterY + safeDryHeightMargin - 0.3f) return false;
            }
            return SampleSlopeDeg(pos) < 25f;
        }

        private bool TryFindNearestDryBank(Vector3 fromPos, out Vector3 foundPos, out Quaternion foundRot)
        {
            foundPos = initialSpawnPos;
            foundRot = initialSpawnRot;
            const int angleSteps = 16;

            for (float radius = 12f; radius <= 160f; radius += 10f)
            {
                for (int a = 0; a < angleSteps; a++)
                {
                    float rad = (a / (float)angleSteps) * Mathf.PI * 2f;
                    Vector3 candidate = new Vector3(
                        fromPos.x + Mathf.Cos(rad) * radius,
                        0f,
                        fromPos.z + Mathf.Sin(rad) * radius);

                    if (!WorldTerrainHelper.TrySampleHeight(candidate, out float gy, out _)) continue;
                    float refWaterY = TryGetLocalWaterY(candidate, out float zw) ? zw : waterLevelY;
                    if (gy < refWaterY + 2.0f) continue;
                    if (SampleSlopeDeg(candidate) >= 25f) continue;

                    Vector3 outward = new Vector3(candidate.x - fromPos.x, 0f, candidate.z - fromPos.z);
                    foundPos = new Vector3(candidate.x, gy + 0.65f, candidate.z);
                    foundRot = outward.sqrMagnitude > 0.01f
                        ? Quaternion.LookRotation(outward.normalized, Vector3.up)
                        : initialSpawnRot;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Computes a clean upright Y-only rotation from true horizontal forward (prevents Euler gimbal 90° jumps).</summary>
        private static Quaternion FlattenHeading(Vector3 forward, Vector3 up)
        {
            Vector3 flatFwd = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.001f)
                flatFwd = Vector3.ProjectOnPlane(-up, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.001f)
                flatFwd = Vector3.forward;
            return Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
        }

        private bool TryGetLocalWaterY(Vector3 worldPos, out float localWaterY)
        {
            if (underwaterController != null)
                return underwaterController.TryGetWaterLevelAt(worldPos, out localWaterY);
            localWaterY = waterLevelY;
            return worldPos.x >= -500f && worldPos.x <= 500f && worldPos.z >= -500f && worldPos.z <= 500f;
        }

        private float SampleGroundY(Vector3 worldPos)
        {
            return WorldTerrainHelper.SampleHeight(worldPos, worldPos.y);
        }

        private float SampleSlopeDeg(Vector3 worldPos)
        {
            return WorldTerrainHelper.TrySampleSlopeDeg(worldPos, out float slope, out _) ? slope : 0f;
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

        /// <summary>Evaluates river/lake/ocean submersion & applies progressive hydrodynamic drag (uses owning WaterZone waterY).</summary>
        public void ApplyWaterDrag()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (rb == null) return;
            Vector3 pos = transform.position;
            bool inWater = TryGetLocalWaterY(pos, out float localWaterY) &&
                           WorldTerrainHelper.TrySampleHeight(pos, out float groundY, out _) &&
                           groundY < localWaterY - 0.10f;

            float submergeDepth = inWater ? Mathf.Max(0f, localWaterY - pos.y) : 0f;
            if (submergeDepth > 0.05f)
            {
                float factor = Mathf.Clamp01(submergeDepth / 1.8f);
                rb.linearDamping = baseLinearDamping + factor * 2.4f;
                rb.angularDamping = baseAngularDamping + factor * 1.6f;
                isSubmerged = true;
                isDeeplySubmerged = (pos.y + 1.45f) < (localWaterY - 0.15f);
            }
            else
            {
                rb.linearDamping = baseLinearDamping;
                rb.angularDamping = baseAngularDamping;
                isSubmerged = false;
                isDeeplySubmerged = false;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!logCollisions || collision == null || collision.collider == null) return;
            float impactSpeed = collision.relativeVelocity.magnitude;
            if (impactSpeed <= 1.5f) return;

            Collider col = collision.collider;
            Vector3 hitPt = collision.contactCount > 0 ? collision.GetContact(0).point : col.bounds.center;

            // Steep lateral/frontal TerrainCollider impact (NOT normal ground driving): identify nearest Terrain tree capsule!
            if (col is TerrainCollider)
            {
                Vector3 hitNormal = collision.contactCount > 0 ? collision.GetContact(0).normal : Vector3.up;
                if (hitNormal.y >= 0.65f) return; // normal terrain surface driving
                if (Time.unscaledTime - lastCollisionLogTime < 0.35f) return;
                lastCollisionLogTime = Time.unscaledTime;

                var terrain = col.GetComponent<Terrain>();
                string treeInfo = FindNearestTerrainTreeInfo(terrain, hitPt, 5.0f);
                Debug.Log($"[CarCollision] Steep TerrainCollider impact on '{col.name}' | speed={impactSpeed:F1} m/s | normal={hitNormal} | hitPt={hitPt} | {treeInfo}", col.gameObject);
                return;
            }

            if (Time.unscaledTime - lastCollisionLogTime < 0.35f) return;
            lastCollisionLogTime = Time.unscaledTime;

            Transform tr = col.transform;
            string chain = tr.name;
            Transform cur = tr.parent;
            int depth = 0;
            while (cur != null && depth < 6)
            {
                chain = cur.name + "/" + chain;
                cur = cur.parent;
                depth++;
            }

            // Check whether an enabled visible MeshRenderer exists on this object, children, or immediate parent prop
            Transform checkRoot = (tr.parent != null && tr.parent.parent != null) ? tr.parent : tr;
            bool hasVisibleRenderer = false;
            var rends = checkRoot.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] != null && rends[i].enabled && !(rends[i] is ParticleSystemRenderer))
                {
                    hasVisibleRenderer = true;
                    break;
                }
            }

            Debug.Log($"[CarCollision] Hit '{col.name}' | chain='{chain}' | type={col.GetType().Name} | speed={impactSpeed:F1} m/s | objPos={tr.position} | hitPt={hitPt} | visibleRendererNearby={hasVisibleRenderer}", col.gameObject);
        }

        private static string FindNearestTerrainTreeInfo(Terrain terrain, Vector3 hitPt, float maxRadius)
        {
            if (terrain == null || terrain.terrainData == null) return "nearestTree=NONE";
            var td = terrain.terrainData;
            var instances = td.treeInstances;
            var protos = td.treePrototypes;
            Vector3 tOrig = terrain.transform.position;
            Vector3 tSize = td.size;

            float bestSq = maxRadius * maxRadius;
            int bestIdx = -1;
            Vector3 bestWp = Vector3.zero;
            for (int i = 0; i < instances.Length; i++)
            {
                var ti = instances[i];
                float wx = tOrig.x + ti.position.x * tSize.x;
                float wz = tOrig.z + ti.position.z * tSize.z;
                float dx = wx - hitPt.x;
                float dz = wz - hitPt.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    bestIdx = i;
                    bestWp = new Vector3(wx, tOrig.y + ti.position.y * tSize.y, wz);
                }
            }

            if (bestIdx < 0) return $"nearestTree=NONE (within {maxRadius:F1}m)";
            var found = instances[bestIdx];
            var pref = (found.prototypeIndex >= 0 && found.prototypeIndex < protos.Length) ? protos[found.prototypeIndex].prefab : null;
            var cap = pref != null ? pref.GetComponent<CapsuleCollider>() : null;
            float capR = cap != null ? cap.radius * found.widthScale : -1f;
            float capH = cap != null ? cap.height * found.heightScale : -1f;
            bool renderable = pref != null && (pref.GetComponent<LODGroup>() != null || (pref.GetComponent<MeshRenderer>() != null && pref.GetComponent<MeshFilter>() != null));
            return $"nearestTree=#{bestIdx} proto[{found.prototypeIndex}]='{(pref != null ? pref.name : "NULL")}' wp={bestWp} dist={Mathf.Sqrt(bestSq):F2}m scale=({found.widthScale:F2},{found.heightScale:F2}) capR={capR:F2}m capH={capH:F2}m terrainRenderable={renderable}";
        }

        private void SyncAllWheelVisuals()
        {
            SyncWheelVisual(wheelFL, visualFL);
            SyncWheelVisual(wheelFR, visualFR);
            SyncWheelVisual(wheelRL, visualRL);
            SyncWheelVisual(wheelRR, visualRR);
        }

        private static void SyncWheelVisual(WheelCollider wc, Transform visual)
        {
            if (wc == null || visual == null) return;
            wc.GetWorldPose(out Vector3 pos, out Quaternion rot);
            visual.SetPositionAndRotation(pos, rot);
        }
    }
}

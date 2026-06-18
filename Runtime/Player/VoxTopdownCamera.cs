using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Orbit-style topdown camera. An empty <c>VoxTopdownCameraRig</c> GameObject is created
    /// in <see cref="Awake"/>, smoothly follows the target's position, and carries the camera
    /// as a child sitting at <c>(0, 0, -distance)</c> in rig space — so the camera's local
    /// rotation is identity and it always looks at the rig's origin.
    ///
    /// Two rotation axes:
    ///   • <see cref="yawDegrees"/> — rotation around the rig's <c>transform.up</c> (world Y at pitch 0).
    ///   • <see cref="pitchDegrees"/> — rotation around the rig's <c>transform.right</c>, clamped
    ///     between <see cref="minPitch"/> and <see cref="maxPitch"/> so the camera never flips.
    ///
    /// Zoom is smoothed via <see cref="Mathf.SmoothDamp"/> so big <see cref="zoomStep"/> values
    /// (up to 100) glide instead of teleporting.
    /// </summary>
    public sealed class VoxTopdownCamera : MonoBehaviour
    {
        public Transform target;
        [Tooltip("Auto-created in Awake if not assigned. The camera reparents itself under this rig.")]
        public Transform rig;

        [Header("Orbit")]
        public float yawDegrees   = 0f;
        public float pitchDegrees = 54.5f;
        [Range(5f, 89f)] public float minPitch = 15f;
        [Range(5f, 89f)] public float maxPitch = 85f;

        [Header("Distance / zoom")]
        [Tooltip("Current camera distance from rig center. Updated by Zoom().")]
        public float distance = 172f;
        public float minZoom = 30f;
        public float maxZoom = 600f;
        [Tooltip("Zoom multiplier per scroll notch. Smoothing makes large values usable.")]
        [Range(1f, 400f)] public float zoomStep = 1.4f;
        [Range(0f, 1.5f)] public float zoomSmoothTime = 0.18f;

        [Header("Rendering")]
        [Range(15f, 90f)] public float fov = 35f;

        [Header("Follow smoothing")]
        [Tooltip("SmoothDamp time constant for the rig position. Lower = snappier.")]
        [Range(0.02f, 0.6f)] public float smoothTime = 0.15f;
        [Min(1f)] public float maxFollowSpeed = 250f;
        [Tooltip("Legacy field — used only if smoothTime <= 0.")]
        [Min(0f)] public float followLerp = 12f;

        Camera   _cam;
        Vector3  _rigPosVel;
        Vector3  _smoothTargetPos;
        bool     _hasSmoothTarget;
        float    _targetDistance;
        float    _distanceVel;

        public Vector3 Forward => Quaternion.Euler(pitchDegrees, yawDegrees, 0f) * Vector3.forward;
        public Vector3 Right   => Quaternion.Euler(0f, yawDegrees, 0f) * Vector3.right;

        /// <summary>Apply a mouse-wheel zoom step. Positive=zoom-out (further), negative=in.</summary>
        public void Zoom(float scroll)
        {
            if (Mathf.Abs(scroll) < 1e-3f) return;
            float factor = Mathf.Pow(zoomStep, scroll);
            _targetDistance = Mathf.Clamp(_targetDistance * factor, minZoom, maxZoom);
        }

        /// <summary>Direct zoom-distance setter for sliders / external controls. Clamped to
        /// <see cref="minZoom"/>..<see cref="maxZoom"/>. Animates via the same SmoothDamp.</summary>
        public void SetTargetDistance(float d)
        {
            _targetDistance = Mathf.Clamp(d, minZoom, maxZoom);
        }

        /// <summary>Current smooth-damp target distance (for UI sync).</summary>
        public float TargetDistance => _targetDistance;

        /// <summary>
        /// Re-sync internal state to whatever the public fields currently hold. Call after
        /// programmatically setting <see cref="distance"/>, <see cref="pitchDegrees"/> or
        /// <see cref="yawDegrees"/> from the bootstrap so the smooth-damp targets and
        /// the actual rig pose start aligned (no animation back to defaults).
        /// </summary>
        public void Snap()
        {
            _hasSmoothTarget = target != null;
            if (target != null) _smoothTargetPos = target.position;
            _rigPosVel = Vector3.zero;
            _targetDistance = Mathf.Clamp(distance, minZoom, maxZoom);
            distance = _targetDistance;
            _distanceVel = 0f;
            if (rig != null)
            {
                pitchDegrees = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
                rig.position = (target != null ? target.position : Vector3.zero) + new Vector3(0f, 1f, 0f);
                rig.rotation = Quaternion.Euler(pitchDegrees, yawDegrees, 0f);
                transform.localPosition = new Vector3(0f, 0f, -distance);
                transform.localRotation = Quaternion.identity;
            }
        }

        void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam == null) _cam = gameObject.AddComponent<Camera>();
            _cam.fieldOfView = fov;
            _cam.nearClipPlane = 0.05f;
            _cam.farClipPlane = 1000f;
            _cam.allowMSAA = false;
            _cam.allowHDR = false;

            if (rig == null)
            {
                var rigGO = new GameObject("VoxTopdownCameraRig");
                // Park the rig where the camera was originally — keeps the bootstrap's parenting
                // intact (rig becomes a sibling of where the camera lived).
                rigGO.transform.SetParent(transform.parent, worldPositionStays: false);
                rig = rigGO.transform;
            }

            // Reparent the camera under the rig so the rig's rotation+position drives both.
            // Local pose is overwritten in LateUpdate.
            transform.SetParent(rig, worldPositionStays: false);
            transform.localPosition = new Vector3(0f, 0f, -distance);
            transform.localRotation = Quaternion.identity;

            _targetDistance = Mathf.Clamp(distance, minZoom, maxZoom);
            distance = _targetDistance;
        }

        void LateUpdate()
        {
            if (target == null || rig == null) return;
            if (_cam != null && !Mathf.Approximately(_cam.fieldOfView, fov)) _cam.fieldOfView = fov;

            // Smooth the target position so per-frame rendering doesn't expose the FixedUpdate
            // step rate as visible jitter.
            if (!_hasSmoothTarget) { _smoothTargetPos = target.position; _hasSmoothTarget = true; }
            float dt = Time.deltaTime;
            if (smoothTime > 0f)
            {
                _smoothTargetPos = Vector3.SmoothDamp(_smoothTargetPos, target.position,
                                                     ref _rigPosVel, smoothTime, maxFollowSpeed, dt);
            }
            else
            {
                float t = followLerp <= 0f ? 1f : 1f - Mathf.Exp(-followLerp * dt);
                _smoothTargetPos = Vector3.Lerp(_smoothTargetPos, target.position, t);
            }

            // Smoothly approach the desired zoom distance.
            distance = zoomSmoothTime > 0f
                ? Mathf.SmoothDamp(distance, _targetDistance, ref _distanceVel, zoomSmoothTime)
                : _targetDistance;

            // Apply rig pose: position at smoothed target (slightly above feet for chest framing),
            // rotation as Euler(pitch, yaw, 0) — yaw around world up, pitch around the post-yaw
            // local right axis. Pitch clamped so the camera can't flip past straight-down or
            // climb above the player's head.
            pitchDegrees = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
            rig.position = _smoothTargetPos + new Vector3(0f, 1f, 0f);
            rig.rotation = Quaternion.Euler(pitchDegrees, yawDegrees, 0f);

            // Camera at -Z * distance in rig space, looking at the rig origin (which is the
            // "above feet" point). Local rotation is identity because forward = +Z.
            transform.localPosition = new Vector3(0f, 0f, -distance);
            transform.localRotation = Quaternion.identity;
        }
    }
}

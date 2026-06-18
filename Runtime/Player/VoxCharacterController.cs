using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Voxel-AABB character controller. No PhysX — slides a capsule-shaped AABB through the
    /// block grid, resolving each axis independently (Minecraft-style). Cheap and gives the
    /// "snap to block walls" feel that PhysX MeshColliders mangle on staircases.
    ///
    /// The world reference must be assigned (via inspector or programmatic bootstrap) before
    /// the first FixedUpdate. We wait for <see cref="VoxWorld.IsReady"/> so movement can't
    /// fall through unloaded chunks.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class VoxCharacterController : MonoBehaviour
    {
        public VoxWorld world;

        [Header("Body")]
        [Tooltip("Half-extent on X/Z (meters). 0.3 ≈ Minecraft player.")]
        public float halfWidth = 0.3f;
        [Tooltip("Total height (meters).")]
        public float height = 1.8f;
        [Tooltip("Eye height from feet (meters).")]
        public float eyeHeight = 1.65f;

        [Header("Movement")]
        public float walkSpeed = 4.5f;
        public float sprintMultiplier = 1.6f;
        public float jumpVelocity = 8.5f;
        public float gravity = 22f;
        public float airControl = 0.5f;
        public float lookSensitivity = 0.18f;

        [Header("Auto-jump")]
        [Tooltip("Step up onto 1-block-tall obstacles automatically (Minecraft PE style).")]
        public bool autoJump = true;

        [Header("Fly")]
        public float flyHorizontalMultiplier = 1.8f;
        public float flyVerticalSpeed = 8f;

        [Header("Camera")]
        public Transform cameraTransform;

        public Vector3 Velocity => _velocity;
        public bool IsGrounded => _grounded;

        Vector3 _velocity;
        bool _grounded;
        float _yaw;
        float _pitch;

        // Inputs (set from external mobile UI / debug keyboard).
        public Vector2 MoveInput;
        public Vector2 LookInput;
        public bool   WantsJump;
        public bool   WantsSprint;
        public bool   IsFlying;
        public bool   WantsFlyUp;
        public bool   WantsFlyDown;

        void Start()
        {
            if (cameraTransform != null)
            {
                Vector3 e = cameraTransform.eulerAngles;
                _yaw = e.y;
                _pitch = e.x;
            }
        }

        void Update()
        {
            // Look input is already in delta units (degrees-equivalent from the touch pad).
            _yaw   += LookInput.x * lookSensitivity;
            _pitch -= LookInput.y * lookSensitivity;
            _pitch = Mathf.Clamp(_pitch, -85f, 85f);
            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            if (cameraTransform != null)
                cameraTransform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            // Reset the per-frame look delta — the UI re-sets it next FixedUpdate as the user drags.
            LookInput = Vector2.zero;
        }

        void FixedUpdate()
        {
            if (world == null || !world.IsReady) return;

            float dt = Time.fixedDeltaTime;

            // Horizontal velocity: rotate move input by yaw, scale by speed.
            Vector3 wishDir = transform.rotation * new Vector3(MoveInput.x, 0f, MoveInput.y);
            float speedMul = IsFlying ? flyHorizontalMultiplier : (WantsSprint ? sprintMultiplier : 1f);
            float speed = walkSpeed * speedMul;
            float control = (IsFlying || _grounded) ? 1f : airControl;
            _velocity.x = Mathf.Lerp(_velocity.x, wishDir.x * speed, control);
            _velocity.z = Mathf.Lerp(_velocity.z, wishDir.z * speed, control);

            if (IsFlying)
            {
                // No gravity; vertical motion is direct from FlyUp / FlyDown inputs.
                float vy = (WantsFlyUp ? 1f : 0f) - (WantsFlyDown ? 1f : 0f);
                _velocity.y = vy * flyVerticalSpeed;
                _grounded = false;
                WantsJump = false;
            }
            else if (_grounded && WantsJump)
            {
                _velocity.y = jumpVelocity;
                WantsJump = false;
                _grounded = false;
            }
            else
            {
                _velocity.y -= gravity * dt;
            }

            Vector3 step = _velocity * dt;
            MoveAxisAware(step);
        }

        void MoveAxisAware(Vector3 step)
        {
            // Resolve each axis independently so we slide along walls instead of sticking.
            Vector3 pos = transform.position;
            pos.x = ResolveAxis(pos, step.x, 0);
            pos.y = ResolveAxisY(pos, step.y);
            pos.z = ResolveAxis(pos, step.z, 2);
            transform.position = pos;
        }

        float ResolveAxis(Vector3 pos, float delta, int axis)
        {
            if (Mathf.Abs(delta) < 1e-6f) return axis == 0 ? pos.x : pos.z;
            float current = axis == 0 ? pos.x : pos.z;
            float next = current + delta;

            // AABB extents in world space at the target position.
            Vector3 testPos = pos;
            if (axis == 0) testPos.x = next; else testPos.z = next;

            if (CheckAabbHitsSolid(testPos))
            {
                // Autojump — if grounded and a 1-block lift clears the obstacle, step up
                // by mutating transform.position directly so the next axis pass uses the new Y.
                if (autoJump && !IsFlying && _grounded)
                {
                    Vector3 raised = testPos; raised.y += 1.0f;
                    if (!CheckAabbHitsSolid(raised))
                    {
                        Vector3 p = transform.position; p.y = raised.y; transform.position = p;
                        return next; // keep horizontal motion
                    }
                }
                int dirSign = delta > 0 ? 1 : -1;
                next = SnapToBlockEdge(current, next, halfWidth, dirSign);
                if (axis == 0) _velocity.x = 0f; else _velocity.z = 0f;
            }
            return next;
        }

        float ResolveAxisY(Vector3 pos, float delta)
        {
            if (Mathf.Abs(delta) < 1e-6f) return pos.y;
            float current = pos.y;
            float next = current + delta;

            Vector3 testPos = pos;
            testPos.y = next;
            if (CheckAabbHitsSolid(testPos))
            {
                int dirSign = delta > 0 ? 1 : -1;
                // Vertical body extends from feet (pos.y) up by `height`, not symmetric
                // around pos. Snap based on the direction of motion.
                if (dirSign > 0)
                {
                    // Hit ceiling — snap so head sits just below the next solid block.
                    int blockY = Mathf.FloorToInt(next + height);
                    next = blockY - height - 0.001f;
                }
                else
                {
                    // Hit floor — snap so feet rest on top of the floor block.
                    int blockY = Mathf.FloorToInt(next);
                    next = blockY + 1f;
                    _grounded = true;
                }
                _velocity.y = 0f;
                return next;
            }
            // Still in air — only flip grounded if velocity is downward and there's a block immediately under feet.
            _grounded = (delta <= 0f) && IsGroundedAt(testPos);
            return next;
        }

        static float SnapToBlockEdge(float current, float next, float halfExtent, int dirSign)
        {
            // Find the integer plane between `current` and `next` that the AABB's leading face
            // would have crossed; snap so the face sits flush against it.
            if (dirSign > 0)
            {
                int crossed = Mathf.FloorToInt(next + halfExtent);
                return crossed - halfExtent - 0.001f;
            }
            else
            {
                int crossed = Mathf.FloorToInt(next - halfExtent);
                return crossed + 1f + halfExtent + 0.001f;
            }
        }

        bool CheckAabbHitsSolid(Vector3 pos)
        {
            // Iterate every block cell the AABB intersects and check solidity.
            int minX = Mathf.FloorToInt(pos.x - halfWidth);
            int maxX = Mathf.FloorToInt(pos.x + halfWidth);
            int minY = Mathf.FloorToInt(pos.y);
            int maxY = Mathf.FloorToInt(pos.y + height - 0.001f);
            int minZ = Mathf.FloorToInt(pos.z - halfWidth);
            int maxZ = Mathf.FloorToInt(pos.z + halfWidth);
            for (int y = minY; y <= maxY; y++)
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (world.IsBlockSolidWorld(x, y, z)) return true;
            }
            return false;
        }

        bool IsGroundedAt(Vector3 pos)
        {
            int minX = Mathf.FloorToInt(pos.x - halfWidth);
            int maxX = Mathf.FloorToInt(pos.x + halfWidth);
            int minZ = Mathf.FloorToInt(pos.z - halfWidth);
            int maxZ = Mathf.FloorToInt(pos.z + halfWidth);
            int y = Mathf.FloorToInt(pos.y - 0.05f);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (world.IsBlockSolidWorld(x, y, z)) return true;
            }
            return false;
        }
    }
}

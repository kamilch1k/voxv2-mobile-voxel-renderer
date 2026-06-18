using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Topdown character controller. ~2-block tall AABB capsule using the same voxel-AABB
    /// collision math as <see cref="VoxCharacterController"/>, but the input is interpreted
    /// in world space (not yaw-rotated by the player). The camera rotates independently;
    /// the input driver projects move-input through the camera's yaw before assigning here.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class VoxTopdownController : MonoBehaviour
    {
        public VoxWorld world;

        [Header("Body")]
        public float halfWidth = 0.35f;
        [Tooltip("Total height (meters). 2 blocks ≈ 1.95.")]
        public float height = 1.95f;

        [Header("Movement")]
        public float walkSpeed = 5.0f;
        public float jumpVelocity = 7.5f;
        public float gravity = 22f;

        [Header("Auto-jump")]
        [Tooltip("When walking into a wall, automatically step up onto it (Minecraft PE / " +
                 "Bedrock style). Disable to require an explicit jump.")]
        public bool autoJump = true;
        [Tooltip("Max blocks the player auto-climbs in one step. 1 = vanilla, 2 = smooth on " +
                 "rough terrain (default), 3 = aggressive cliff-scrambler. Tries heights 1..N " +
                 "and takes the first that has headroom.")]
        [Range(1, 3)] public int stepUpHeight = 2;

        public Vector2 MoveInput;   // world-XZ; x = world X, y = world Z
        public bool   WantsJump;

        public Vector3 Velocity => _velocity;
        public bool IsGrounded => _grounded;

        Vector3 _velocity;
        bool _grounded;

        void FixedUpdate()
        {
            if (world == null || !world.IsReady) return;
            float dt = Time.fixedDeltaTime;

            _velocity.x = MoveInput.x * walkSpeed;
            _velocity.z = MoveInput.y * walkSpeed;
            if (_grounded && WantsJump) { _velocity.y = jumpVelocity; WantsJump = false; _grounded = false; }
            else _velocity.y -= gravity * dt;

            VoxAabbMove.Move(world, transform, ref _velocity, ref _grounded, halfWidth, height, dt, autoJump, stepUpHeight);
        }
    }

    /// <summary>
    /// Shared voxel-AABB sliding collision used by both the FPS and topdown controllers.
    /// Resolves each axis independently so the player slides along walls instead of sticking.
    /// </summary>
    public static class VoxAabbMove
    {
        // Default overload kept for any external caller that doesn't want autojump.
        public static void Move(VoxWorld world, Transform t, ref Vector3 velocity, ref bool grounded,
                                float halfWidth, float height, float dt)
            => Move(world, t, ref velocity, ref grounded, halfWidth, height, dt, autoJump: false, maxStepUp: 1);

        // Legacy single-step overload — older callers without the maxStepUp arg fall back to 1-block.
        public static void Move(VoxWorld world, Transform t, ref Vector3 velocity, ref bool grounded,
                                float halfWidth, float height, float dt, bool autoJump)
            => Move(world, t, ref velocity, ref grounded, halfWidth, height, dt, autoJump, maxStepUp: 1);

        // Speed (blocks/sec) at which the player slides UP a wall that's too tall to
        // step over. Triggered each frame while the player is grounded / ascending,
        // pressing into a wall, AND that wall continues above their head. Resetting
        // it every frame in the block-branch makes the climb sustain as long as the
        // player holds the input; releasing input lets gravity take over so they fall.
        // 4.5 = 2.5 × 1.8 — fast enough that climbing a 6-block wall takes ~1.3s.
        const float kWallClimbSpeed = 4.5f;

        public static void Move(VoxWorld world, Transform t, ref Vector3 velocity, ref bool grounded,
                                float halfWidth, float height, float dt, bool autoJump, int maxStepUp)
        {
            Vector3 step = velocity * dt;
            Vector3 pos = t.position;

            // X axis
            float nx = pos.x + step.x;
            if (Mathf.Abs(step.x) > 1e-6f)
            {
                Vector3 testPos = pos; testPos.x = nx;
                if (HitsSolid(world, testPos, halfWidth, height))
                {
                    // Wall climb: allow step-up not just when grounded but also while
                    // ASCENDING (velocity.y >= 0). That lets the player jump up + bump
                    // into a wall and chain step-ups during the ascent — effectively
                    // climbing tall sheer walls a block at a time. Falling players are
                    // excluded so you can still slide down a wall normally.
                    bool canStepUp = autoJump && (grounded || velocity.y >= -0.01f);
                    if (canStepUp && TryStepUp(world, ref pos, testPos, halfWidth, height, maxStepUp))
                    {
                        // pos.y was raised; keep horizontal motion.
                    }
                    else
                    {
                        // Step-up failed (wall too tall) — engage wall-climb if the
                        // player is still in the "could climb" state (grounded /
                        // ascending) and the wall above the player's head is solid.
                        // Boost velocity.y and recompute step.y so the Y axis below
                        // integrates the upward motion this same frame.
                        if (canStepUp && IsTallWallAhead(world, pos, halfWidth, height, step.x > 0 ? 1 : -1, 0))
                        {
                            velocity.y = Mathf.Max(velocity.y, kWallClimbSpeed);
                            step.y = velocity.y * dt;
                        }
                        int dir = step.x > 0 ? 1 : -1;
                        nx = SnapToBlockEdge(pos.x, nx, halfWidth, dir);
                        velocity.x = 0f;
                    }
                }
            }
            pos.x = nx;

            // Y axis
            float ny = pos.y + step.y;
            if (Mathf.Abs(step.y) > 1e-6f)
            {
                Vector3 testPos = pos; testPos.y = ny;
                if (HitsSolid(world, testPos, halfWidth, height))
                {
                    if (step.y > 0)
                    {
                        int blockY = Mathf.FloorToInt(ny + height);
                        ny = blockY - height - 0.001f;
                    }
                    else
                    {
                        int blockY = Mathf.FloorToInt(ny);
                        ny = blockY + 1f;
                        grounded = true;
                    }
                    velocity.y = 0f;
                }
                else
                {
                    grounded = (step.y <= 0f) && IsGroundedAt(world, testPos, halfWidth);
                }
            }
            pos.y = ny;

            // Z axis
            float nz = pos.z + step.z;
            if (Mathf.Abs(step.z) > 1e-6f)
            {
                Vector3 testPos = pos; testPos.z = nz;
                if (HitsSolid(world, testPos, halfWidth, height))
                {
                    bool canStepUp = autoJump && (grounded || velocity.y >= -0.01f);
                    if (canStepUp && TryStepUp(world, ref pos, testPos, halfWidth, height, maxStepUp))
                    {
                        // stepped up — keep Z motion through this frame.
                    }
                    else
                    {
                        if (canStepUp && IsTallWallAhead(world, pos, halfWidth, height, 0, step.z > 0 ? 1 : -1))
                        {
                            velocity.y = Mathf.Max(velocity.y, kWallClimbSpeed);
                            step.y = velocity.y * dt;
                        }
                        int dir = step.z > 0 ? 1 : -1;
                        nz = SnapToBlockEdge(pos.z, nz, halfWidth, dir);
                        velocity.z = 0f;
                    }
                }
            }
            pos.z = nz;

            t.position = pos;
        }

        // True if the column directly in front of the player (in the given X/Z direction)
        // has a solid block at head-level or above. That's the signal that the wall is
        // too tall to step over but DOES extend high enough to climb against.
        // dirX / dirZ are ±1 along the blocked axis (the other is 0).
        static bool IsTallWallAhead(VoxWorld world, Vector3 pos, float halfWidth, float height,
                                    int dirX, int dirZ)
        {
            // Probe just past the player's AABB edge in the direction of motion.
            float ax = pos.x + (halfWidth + 0.05f) * dirX;
            float az = pos.z + (halfWidth + 0.05f) * dirZ;
            int bx = Mathf.FloorToInt(ax);
            int bz = Mathf.FloorToInt(az);
            // Sample at the block just above the player's head. If solid there, the
            // wall continues past the climb-reach of TryStepUp.
            int by = Mathf.FloorToInt(pos.y + height);
            return world.IsBlockSolidWorld(bx, by, bz);
        }

        // Returns true if some step-up height 1..maxStepUp clears the obstacle. Updates
        // pos.y to the smallest height that works (so the player snaps to the nearest
        // ledge, not the highest reachable one). maxStepUp is clamped to [1, 3].
        // Refuses heights with no headroom for the player's AABB.
        static bool TryStepUp(VoxWorld world, ref Vector3 pos, Vector3 hitTestPos,
                              float halfWidth, float height, int maxStepUp)
        {
            int cap = Mathf.Clamp(maxStepUp, 1, 3);
            for (int h = 1; h <= cap; h++)
            {
                Vector3 raised = hitTestPos; raised.y = hitTestPos.y + h;
                if (HitsSolid(world, raised, halfWidth, height)) continue;
                pos.y = raised.y;
                return true;
            }
            return false;
        }

        static float SnapToBlockEdge(float current, float next, float halfExtent, int dirSign)
        {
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

        static bool HitsSolid(VoxWorld world, Vector3 pos, float halfWidth, float height)
        {
            int minX = Mathf.FloorToInt(pos.x - halfWidth);
            int maxX = Mathf.FloorToInt(pos.x + halfWidth);
            int minY = Mathf.FloorToInt(pos.y);
            int maxY = Mathf.FloorToInt(pos.y + height - 0.001f);
            int minZ = Mathf.FloorToInt(pos.z - halfWidth);
            int maxZ = Mathf.FloorToInt(pos.z + halfWidth);
            for (int y = minY; y <= maxY; y++)
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
                if (world.IsBlockSolidWorld(x, y, z)) return true;
            return false;
        }

        static bool IsGroundedAt(VoxWorld world, Vector3 pos, float halfWidth)
        {
            int minX = Mathf.FloorToInt(pos.x - halfWidth);
            int maxX = Mathf.FloorToInt(pos.x + halfWidth);
            int minZ = Mathf.FloorToInt(pos.z - halfWidth);
            int maxZ = Mathf.FloorToInt(pos.z + halfWidth);
            int y = Mathf.FloorToInt(pos.y - 0.05f);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
                if (world.IsBlockSolidWorld(x, y, z)) return true;
            return false;
        }
    }
}

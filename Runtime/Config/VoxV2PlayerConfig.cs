using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Player tuning. Mode (FPS / topdown), camera FOV, walk + jump speeds, body extents.
    /// Read by <see cref="VoxV2Bootstrap"/>; missing component falls back to defaults.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoxV2PlayerConfig : MonoBehaviour
    {
        public VoxPlayerMode mode = VoxPlayerMode.Topdown;

        [Header("Body")]
        public float halfWidth = 0.35f;
        public float height = 1.95f;

        [Header("Movement")]
        // 6.0 = 5.0 × 1.2 baseline bump for snappier traversal.
        public float walkSpeed = 6.0f;
        public float jumpVelocity = 7.5f;
        public float gravity = 22f;
        public float sprintMultiplier = 1.6f;
        [Tooltip("Maximum block height the player will auto-climb when walking into a wall. " +
                 "1 = vanilla 1-block step; 2 = smooth over chunky terrain; 3 = scrambles up cliffs. " +
                 "Default 2 makes rough terrain feel walkable without enabling 'just walk up any wall'.")]
        [Range(1, 3)] public int stepUpHeight = 2;

        [Header("Topdown camera")]
        [Range(15f, 75f)] public float fov = 35f;
        [Tooltip("Initial offset from the player. Used to derive the starting distance and pitch " +
                 "for the orbit-rig camera; runtime zoom changes the distance, not this field.")]
        public Vector3 offset = new Vector3(0f, 140f, -100f);
        [Range(0f, 30f)] public float followLerp = 12f;
        [Tooltip("Mouse wheel zoom factor (multiplies camera distance per scroll notch). " +
                 "Higher = larger jumps. With smoothing even 400 stays watchable.")]
        [Range(1f, 400f)] public float zoomStep = 1.4f;
        [Tooltip("SmoothDamp time constant for the camera-distance change. 0.15–0.25 feels natural.")]
        [Range(0.0f, 1.5f)] public float zoomSmoothTime = 0.18f;
        public float minZoom = 30f;
        public float maxZoom = 600f;

        [Header("Topdown camera rotation limits")]
        [Range(5f, 89f)] public float minPitch = 15f;
        [Range(5f, 89f)] public float maxPitch = 85f;

        [Header("FPS camera")]
        [Range(30f, 120f)] public float fpsFov = 70f;
        [Range(0.05f, 1.95f)] public float fpsEyeHeight = 1.65f;
    }
}

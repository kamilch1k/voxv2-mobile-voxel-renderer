using UnityEngine;

namespace VoxV2
{
    public enum VoxWorldType
    {
        /// <summary>Standard noise-driven world.</summary>
        Default,
        /// <summary>3-zone duel layout. Bottom-left, center, and top-right zones get a smooth
        /// pedestal lift above water + sand so they're guaranteed solid grass for spawn pads.
        /// Suppresses river carving and most corner-bias decorations inside those zones.</summary>
        DefaultDuel,
    }

    /// <summary>
    /// World-level config. Sits on the bootstrap GameObject; <see cref="VoxV2Bootstrap"/>
    /// reads it in Awake. If the component is missing, the bootstrap uses defaults baked
    /// into its own fields. Splitting this out from the bootstrap keeps the inspector
    /// tidy and makes per-field iteration / save-load straightforward.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoxV2WorldConfig : MonoBehaviour
    {
        [Header("Size")]
        [Tooltip("Half-width of the world in chunks (full size = 2 * radius + 1). " +
                 "10 chunks = 21×21 chunk world ≈ 336 blocks per side. Main game's generation_template " +
                 "ships 320 blocks per side (worldWidth=32 × 10).")]
        [Min(1)] public int radiusChunks = 10;
        // Matches generation_template.asset (seed: 42).
        public int seed = 42;

        [Header("Mode")]
        public VoxWorldType worldType = VoxWorldType.Default;

        [Header("Sea / sand")]
        // Matches main game's VoxelMapGenerator default (waterLevel=16) so terrain elevation
        // visually lines up with generation_template instead of sitting ~8 blocks higher.
        public int waterLevel = 16;
        [Range(0, 6)] public int sandBandWidth = 2;

        [Header("Spawn")]
        public Vector3 playerSpawn = new Vector3(2f, 50f, 2f);

        [Header("Imported world (optional)")]
        [Tooltip("If set, VoxWorld skips procedural generation and loads from this asset. " +
                 "Use ClashCraft → VoxV2 → Import Main Game World... to bake one. Leave null " +
                 "for the normal procedural pipeline.")]
        public VoxV2ImportedWorldData importedWorld;
    }
}

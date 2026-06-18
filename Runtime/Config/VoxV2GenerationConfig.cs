using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Generation tunables: noise scales, tree weights, decoration densities, mountain
    /// settings. Read by <see cref="VoxWorldGen"/>. All values mirror the main game's
    /// VoxelMapGenerator inspector defaults so generated terrain looks familiar.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoxV2GenerationConfig : MonoBehaviour
    {
        [Header("Terrain shape")]
        // Matches main game defaults: minTerrainHeight=8, maxTerrainHeight=32. Anything higher
        // and the world sits on top of itself relative to waterLevel=16.
        public int   minTerrainHeight = 8;
        public int   maxTerrainHeight = 32;
        public float continentNoiseScale = 0.005f;
        public float hillNoiseScale = 0.02f;
        public int   hillStrength = 8;
        public float detailNoiseScale = 0.08f;
        public int   detailNoiseStrength = 2;

        [Header("Rivers")]
        public float riverNoiseScale = 0.01f;
        [Range(0.01f, 0.15f)] public float riverWidth = 0.03f;
        public int   riverDepth = 3;

        [Header("Trees")]
        [Range(0f, 0.1f)]  public float treeDensity = 0.013f;
        public int   minTreeHeight = 3;
        public int   maxTreeHeight = 6;
        public int   leafRadius = 2;
        [Range(0f, 10f)] public float oakWeight = 4f;
        [Range(0f, 10f)] public float birchWeight = 3f;
        [Range(0f, 10f)] public float pineWeight = 3f;
        [Range(0f, 10f)] public float tallBlobTreeWeight = 1.5f;
        [Range(0f, 10f)] public float palmTreeWeight = 0.6f;
        [Range(0f, 1f)]  public float massivePineTreeWeight = 0.12f;
        [Range(0, 128)]  public int   massivePineTreeMaxCount = 30;
        [Range(1f, 3f)]  public float massivePineTreeHeightMultiplier = 1.7f;
        [Range(2, 8)]    public int   massivePineTreeBaseRadius = 4;

        [Header("Decorations")]
        [Range(0f, 0.05f)] public float bushDensity = 0.018f;
        [Range(0f, 0.05f)] public float surfaceRockDensity = 0.01f;
        [Range(0f, 0.02f)] public float rockPileDensity = 0.005f;
        [Range(0f, 0.02f)] public float largeRockBlobDensity = 0.0015f;
        [Range(0f, 0.01f)] public float fallenTrunkDensity = 0.0008f;
        [Range(0f, 0.01f)] public float stoneArchDensity = 0.0006f;
        [Range(0f, 0.01f)] public float redMushroomDensity = 0.0012f;
        [Range(0f, 0.01f)] public float mushroomRingDensity = 0.0005f;
        [Range(0f, 0.01f)] public float crystalClusterDensity = 0.0015f;
        [Range(0f, 0.005f)] public float sulfurPondDensity = 0.0008f;
        [Range(0f, 0.1f)]  public float flowerDensity = 0.03f;
        [Range(0, 80)]     public int sulfurPondMinDistanceFromCenter = 40;
        [Range(0, 80)]     public int crystalClusterMinDistanceFromCenter = 40;

        [Header("Corner mountains")]
        // The main game's VoxelMapGenerator uses radius=0.11 of the world width which is fine
        // when 1 block = 0.1 visual units (mountain ~3.5m visually). VoxV2 renders 1 block = 1
        // unit, so the same proportion produces a ~100-block-wide colossus that swallows half
        // the visible map. Defaults below are the *visual* equivalent: tighter footprint,
        // shorter, fewer overlapping peaks.
        public bool generateCornerMountains = true;
        [Range(2, 32)] public int cornerMountainHeight = 24;
        [Range(0, 16)] public int cornerMountainHeightVariation = 5;
        [Range(0.02f, 0.5f)] public float cornerMountainRadius = 0.23f;
        [Range(1f, 2f)]      public float cornerMountainFoundationScale = 1.05f;
        [Range(0f, 0.3f)]    public float cornerMountainOffset = 0.10f;
        [Range(0f, 0.1f)]    public float cornerMountainRandomOffset = 0.025f;
        [Range(0.35f, 1.5f)] public float cornerMountainPeakWidth = 0.7f;
        [Range(1, 6)] public int cornerMountainMinPeakCount = 1;
        [Range(1, 6)] public int cornerMountainMaxPeakCount = 3;
        [Range(0f, 1f)] public float cornerMountainHoleChance = 0.25f;
        [Range(1, 6)] public int cornerMountainHoleRadius = 2;
        [Range(2, 16)] public int cornerMountainSnowDepth = 2;
        [Range(0f, 1f)] public float cornerMountainGrassCoverage = 0.28f;

        [Header("Anti-diagonal corner bias (TL+BR landmark band)")]
        [Range(0f, 1f)] public float antiDiagonalCornerBiasStrength = 1f;
    }
}

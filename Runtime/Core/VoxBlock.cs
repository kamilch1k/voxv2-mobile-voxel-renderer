namespace VoxV2
{
    public enum VoxBlock : byte
    {
        Air = 0,
        Grass = 1,
        Dirt = 2,
        Sand = 3,
        Rock = 4,
        Snow = 5,
        Ice = 6,
        Water = 7,
        TreeTrunk = 8,
        BirchTrunk = 9,
        Leaves = 10,
        PineLeaves = 11,
        DarkPineLeaves = 12,
        PalmTrunk = 13,
        PalmLeaves = 14,
        Bush = 15,

        // ─── Decoration / structure blocks ──────────────────────────
        SurfaceRock = 16,
        MossStone = 17,
        CrackedStone = 18,
        RuneCrystal = 19,
        SulfurBlock = 20,
        MushroomStem = 21,
        MushroomCapRed = 22,
        MushroomCapSpotted = 23,
        FlowerRed = 24,
        FlowerYellow = 25,
        FlowerPurple = 26,

        // ─── Building blocks (used by blueprint placement) ───────────
        BuildingWall = 27,
        BuildingRoof = 28,
        BuildingDoor = 29,
        BuildingWindow = 30,

        Count = 31
    }

    public enum VoxBucket : byte
    {
        Opaque = 0,
        Cutout = 1,
        Water  = 2,
    }

    public static class VoxBlockInfo
    {
        public static VoxBucket Bucket(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.Water:           return VoxBucket.Water;
                case VoxBlock.Leaves:
                case VoxBlock.PineLeaves:
                case VoxBlock.DarkPineLeaves:
                case VoxBlock.PalmLeaves:
                case VoxBlock.Bush:
                case VoxBlock.RuneCrystal:
                case VoxBlock.MushroomStem:
                case VoxBlock.MushroomCapRed:
                case VoxBlock.MushroomCapSpotted:
                case VoxBlock.FlowerRed:
                case VoxBlock.FlowerYellow:
                case VoxBlock.FlowerPurple:    return VoxBucket.Cutout;
                default:                       return VoxBucket.Opaque;
            }
        }

        /// <summary>
        /// True iff the block blocks player movement and is treated as a "solid neighbor" by AO.
        /// Cutout decoration (leaves, bushes, flowers, mushrooms, crystals) is NOT solid: the
        /// player walks through them and AO doesn't darken faces touching them.
        /// </summary>
        public static bool IsSolid(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.Air:
                case VoxBlock.Water:
                case VoxBlock.Leaves:
                case VoxBlock.PineLeaves:
                case VoxBlock.DarkPineLeaves:
                case VoxBlock.PalmLeaves:
                case VoxBlock.Bush:
                case VoxBlock.RuneCrystal:
                case VoxBlock.MushroomStem:
                case VoxBlock.MushroomCapRed:
                case VoxBlock.MushroomCapSpotted:
                case VoxBlock.FlowerRed:
                case VoxBlock.FlowerYellow:
                case VoxBlock.FlowerPurple:
                    return false;
                default:
                    return true;
            }
        }

        public static bool IsTransparent(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.Air:
                case VoxBlock.Water:
                case VoxBlock.Ice:
                case VoxBlock.Leaves:
                case VoxBlock.PineLeaves:
                case VoxBlock.DarkPineLeaves:
                case VoxBlock.PalmLeaves:
                case VoxBlock.Bush:
                case VoxBlock.RuneCrystal:
                case VoxBlock.MushroomStem:
                case VoxBlock.MushroomCapRed:
                case VoxBlock.MushroomCapSpotted:
                case VoxBlock.FlowerRed:
                case VoxBlock.FlowerYellow:
                case VoxBlock.FlowerPurple:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>"Terrain" surface block — what trees and decorations spawn on top of.</summary>
        public static bool IsTerrain(VoxBlock b)
        {
            return b == VoxBlock.Grass || b == VoxBlock.Dirt || b == VoxBlock.Sand
                || b == VoxBlock.Snow  || b == VoxBlock.Rock;
        }

        public static int SliceIndex(VoxBlock b, int face) => ((int)b - 1) * 6 + face;
        public const int SlicesPerBlock = 6;
        public const int TotalSlices = ((int)VoxBlock.Count - 1) * 6;
    }
}

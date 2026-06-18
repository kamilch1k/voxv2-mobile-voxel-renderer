using System.Runtime.CompilerServices;

namespace VoxV2
{
    /// <summary>
    /// One chunk = 4 vertical sections of 16×16×16 blocks. Each section holds a flat byte[] of
    /// length 16*16*16 = 4096, or null if the section is fully Air. The mesher and world
    /// generator both write directly into the byte array; no allocations on the hot path.
    /// </summary>
    public sealed class VoxChunk
    {
        public readonly int chunkX;
        public readonly int chunkZ;
        public readonly byte[][] sections;
        public readonly bool[] sectionDirty;
        public readonly bool[] sectionEmpty;

        public VoxChunk(int chunkX, int chunkZ)
        {
            this.chunkX = chunkX;
            this.chunkZ = chunkZ;
            sections     = new byte[VoxConstants.SectionsPerChunk][];
            sectionDirty = new bool[VoxConstants.SectionsPerChunk];
            sectionEmpty = new bool[VoxConstants.SectionsPerChunk];
            for (int i = 0; i < sectionEmpty.Length; i++) sectionEmpty[i] = true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VoxBlock GetBlock(int x, int y, int z)
        {
            if ((uint)x >= VoxConstants.ChunkSize) return VoxBlock.Air;
            if ((uint)z >= VoxConstants.ChunkSize) return VoxBlock.Air;
            if ((uint)y >= VoxConstants.WorldHeight) return VoxBlock.Air;
            int s = y >> 4; // / SectionHeight (16)
            byte[] sec = sections[s];
            if (sec == null) return VoxBlock.Air;
            int ly = y & 15;
            return (VoxBlock)sec[VoxConstants.Index(x, ly, z)];
        }

        public bool SetBlock(int x, int y, int z, VoxBlock b)
        {
            if ((uint)x >= VoxConstants.ChunkSize) return false;
            if ((uint)z >= VoxConstants.ChunkSize) return false;
            if ((uint)y >= VoxConstants.WorldHeight) return false;

            int s = y >> 4;
            byte[] sec = sections[s];
            byte newVal = (byte)b;

            if (sec == null)
            {
                if (b == VoxBlock.Air) return false;
                sec = new byte[VoxConstants.SectionVolume];
                sections[s] = sec;
                sectionEmpty[s] = false;
            }
            int idx = VoxConstants.Index(x, y & 15, z);
            byte old = sec[idx];
            if (old == newVal) return false;
            sec[idx] = newVal;
            sectionDirty[s] = true;
            int ly = y & 15;
            if (ly == 0 && s > 0) sectionDirty[s - 1] = true;
            if (ly == 15 && s < VoxConstants.SectionsPerChunk - 1) sectionDirty[s + 1] = true;
            return true;
        }

        public byte[] GetOrAllocSection(int s)
        {
            byte[] sec = sections[s];
            if (sec == null)
            {
                sec = new byte[VoxConstants.SectionVolume];
                sections[s] = sec;
                sectionEmpty[s] = false;
            }
            return sec;
        }

        public void MarkAllDirty()
        {
            for (int i = 0; i < sectionDirty.Length; i++) sectionDirty[i] = true;
        }
    }
}

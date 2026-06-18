namespace VoxV2
{
    public static class VoxConstants
    {
        public const int ChunkSize = 16;       // X / Z extent of a chunk in blocks
        public const int SectionHeight = 16;   // Y extent of one mesh section
        public const int SectionsPerChunk = 4; // 16 * 4 = 64 block tall world
        public const int WorldHeight = SectionHeight * SectionsPerChunk;
        public const int SectionVolume = ChunkSize * SectionHeight * ChunkSize;
        public const float BlockSize = 1f;     // 1 metre. No scale tricks.

        // Section-local index. Y is innermost so the Y column for a given (x,z) is contiguous —
        // matches the order the greedy mesher walks in.
        public static int Index(int x, int y, int z) =>
            (x * ChunkSize + z) * SectionHeight + y;
    }
}

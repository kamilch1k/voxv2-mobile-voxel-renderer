using System.Collections.Generic;

namespace VoxV2
{
    /// <summary>One block placement inside a <see cref="VoxBlueprint"/>, in local coords.</summary>
    public struct VoxBlueprintBlock
    {
        public int x, y, z;
        public VoxBlock type;

        public VoxBlueprintBlock(int x, int y, int z, VoxBlock type)
        {
            this.x = x; this.y = y; this.z = z; this.type = type;
        }
    }

    /// <summary>
    /// Multi-block building template. Stamps directly into chunk bytes via
    /// <see cref="VoxWorld.SetBlockWorld"/>; structures become part of the world (re-meshed
    /// only the affected sections), not separate GameObjects. This is the key architectural
    /// difference from the main game's BuildingSystem (which spawned a VoxStructure GO).
    /// </summary>
    public sealed class VoxBlueprint
    {
        public string name;
        public int sizeX;
        public int sizeZ;
        public int height;
        public VoxBlueprintBlock[] blocks;
    }

    /// <summary>
    /// Hard-coded blueprint library, ported from the main game's BuildingDefinitions.cs.
    /// Same six structures: House, Barracks, Watchtower, Farm, Workshop, WallSegment.
    /// </summary>
    public static class VoxBlueprintLibrary
    {
        public static List<VoxBlueprint> GetAll() => new List<VoxBlueprint>
        {
            CreateHouse(),
            CreateBarracks(),
            CreateWatchtower(),
            CreateFarm(),
            CreateWorkshop(),
            CreateWallSegment(),
        };

        // ─── House (3x3 footprint, 4 high + peaked roof) ────────────────
        static VoxBlueprint CreateHouse()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 3, sz = 3, wallH = 4;
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
            for (int y = 0; y < wallH; y++)
            {
                bool isEdge = (x == 0 || x == sx - 1 || z == 0 || z == sz - 1);
                if (!isEdge && y > 0) continue;
                if (x == sx / 2 && z == 0 && y >= 1 && y <= 2)
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingDoor)); continue; }
                if (y == 2 && ((x == 0 && z == sz / 2) || (x == sx - 1 && z == sz / 2)))
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWindow)); continue; }
                blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWall));
            }
            for (int z = 0; z < sz; z++)
            {
                for (int x = 0; x < sx; x++)
                    blocks.Add(new VoxBlueprintBlock(x, wallH, z, VoxBlock.BuildingRoof));
                blocks.Add(new VoxBlueprintBlock(sx / 2, wallH + 1, z, VoxBlock.BuildingRoof));
            }
            return new VoxBlueprint { name = "House", sizeX = sx, sizeZ = sz, height = wallH + 2, blocks = blocks.ToArray() };
        }

        // ─── Barracks (5x5 footprint, 5 high, flat roof) ────────────────
        static VoxBlueprint CreateBarracks()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 5, sz = 5, wallH = 5;
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
            for (int y = 0; y < wallH; y++)
            {
                bool isEdge = (x == 0 || x == sx - 1 || z == 0 || z == sz - 1);
                if (!isEdge && y > 0) continue;
                if (z == 0 && (x == sx / 2 || x == sx / 2 - 1) && y >= 1 && y <= 2)
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingDoor)); continue; }
                if ((y == 2 || y == 3) && ((x == 0 || x == sx - 1) && z == sz / 2))
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWindow)); continue; }
                blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWall));
            }
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
                blocks.Add(new VoxBlueprintBlock(x, wallH, z, VoxBlock.BuildingRoof));
            return new VoxBlueprint { name = "Barracks", sizeX = sx, sizeZ = sz, height = wallH + 1, blocks = blocks.ToArray() };
        }

        // ─── Watchtower (3x3 footprint, 8 high, overhang) ──────────────
        static VoxBlueprint CreateWatchtower()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 3, sz = 3, wallH = 8;
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
            for (int y = 0; y < wallH; y++)
            {
                bool isEdge = (x == 0 || x == sx - 1 || z == 0 || z == sz - 1);
                if (!isEdge && y > 0) continue;
                if (x == sx / 2 && z == 0 && y >= 1 && y <= 2)
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingDoor)); continue; }
                if ((y == 4 || y == 6) && isEdge && !(x == sx / 2 && z == 0))
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWindow)); continue; }
                blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWall));
            }
            for (int x = -1; x <= sx; x++)
            for (int z = -1; z <= sz; z++)
                blocks.Add(new VoxBlueprintBlock(x, wallH, z, VoxBlock.BuildingRoof));
            int[] cx = { -1, sx, -1, sx };
            int[] cz = { -1, -1, sz, sz };
            for (int i = 0; i < 4; i++)
                blocks.Add(new VoxBlueprintBlock(cx[i], wallH + 1, cz[i], VoxBlock.BuildingWall));
            return new VoxBlueprint { name = "Watchtower", sizeX = sx, sizeZ = sz, height = wallH + 2, blocks = blocks.ToArray() };
        }

        // ─── Farm (5x4, open beams) ─────────────────────────────────────
        static VoxBlueprint CreateFarm()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 5, sz = 4;
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
                blocks.Add(new VoxBlueprintBlock(x, 0, z, VoxBlock.BuildingWall));
            int[][] posts = { new[] {0,0}, new[] {sx-1,0}, new[] {0,sz-1}, new[] {sx-1,sz-1} };
            foreach (var p in posts)
                for (int y = 1; y <= 3; y++)
                    blocks.Add(new VoxBlueprintBlock(p[0], y, p[1], VoxBlock.BuildingWall));
            for (int x = 0; x < sx; x++)
            {
                blocks.Add(new VoxBlueprintBlock(x, 3, 0, VoxBlock.BuildingRoof));
                blocks.Add(new VoxBlueprintBlock(x, 3, sz - 1, VoxBlock.BuildingRoof));
            }
            for (int z = 0; z < sz; z++)
            {
                blocks.Add(new VoxBlueprintBlock(0, 3, z, VoxBlock.BuildingRoof));
                blocks.Add(new VoxBlueprintBlock(sx - 1, 3, z, VoxBlock.BuildingRoof));
            }
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
                blocks.Add(new VoxBlueprintBlock(x, 4, z, VoxBlock.BuildingRoof));
            for (int x = 1; x < sx - 1; x++)
            {
                if (x != sx / 2)
                {
                    blocks.Add(new VoxBlueprintBlock(x, 1, 0, VoxBlock.BuildingWall));
                    blocks.Add(new VoxBlueprintBlock(x, 1, sz - 1, VoxBlock.BuildingWall));
                }
            }
            return new VoxBlueprint { name = "Farm", sizeX = sx, sizeZ = sz, height = 5, blocks = blocks.ToArray() };
        }

        // ─── Workshop (4x4, sloped roof) ────────────────────────────────
        static VoxBlueprint CreateWorkshop()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 4, sz = 4, wallH = 4;
            for (int x = 0; x < sx; x++)
            for (int z = 0; z < sz; z++)
            for (int y = 0; y < wallH; y++)
            {
                bool isEdge = (x == 0 || x == sx - 1 || z == 0 || z == sz - 1);
                if (!isEdge && y > 0) continue;
                if (z == 0 && (x == 1 || x == 2) && y >= 1 && y <= 2)
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingDoor)); continue; }
                if (z == sz - 1 && (x == 1 || x == 2) && y == 2)
                { blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWindow)); continue; }
                blocks.Add(new VoxBlueprintBlock(x, y, z, VoxBlock.BuildingWall));
            }
            for (int z = 0; z < sz; z++)
            {
                int roofY = wallH + (z >= sz / 2 ? 1 : 0);
                for (int x = 0; x < sx; x++)
                    blocks.Add(new VoxBlueprintBlock(x, roofY, z, VoxBlock.BuildingRoof));
            }
            return new VoxBlueprint { name = "Workshop", sizeX = sx, sizeZ = sz, height = wallH + 2, blocks = blocks.ToArray() };
        }

        // ─── Wall Segment (5x1, 3 high) ─────────────────────────────────
        static VoxBlueprint CreateWallSegment()
        {
            var blocks = new List<VoxBlueprintBlock>();
            int sx = 5, sz = 1, wallH = 3;
            for (int x = 0; x < sx; x++)
            for (int y = 0; y < wallH; y++)
                blocks.Add(new VoxBlueprintBlock(x, y, 0, VoxBlock.BuildingWall));
            // Crenellation: top row alternates wall / gap.
            for (int x = 0; x < sx; x += 2)
                blocks.Add(new VoxBlueprintBlock(x, wallH, 0, VoxBlock.BuildingWall));
            return new VoxBlueprint { name = "WallSegment", sizeX = sx, sizeZ = sz, height = wallH + 1, blocks = blocks.ToArray() };
        }
    }
}

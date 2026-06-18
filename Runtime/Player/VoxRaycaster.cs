using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// DDA voxel raycaster. Steps along integer cell boundaries one block at a time —
    /// no fixed-step approximation, so it's exact and fast.
    /// </summary>
    public static class VoxRaycaster
    {
        public struct Hit
        {
            public bool      hit;
            public Vector3Int block;        // the solid block we hit
            public Vector3Int adjacent;     // the air block on the near side (where placement goes)
            public Vector3   point;         // approximate world hit point
            public int       face;          // 0=+X 1=-X 2=+Y 3=-Y 4=+Z 5=-Z (the face of `block` we entered through)
        }

        public static Hit Raycast(VoxWorld world, Ray ray, float maxDistance)
        {
            // Convert ray origin to block-grid space (BlockSize == 1 → identity, but keep
            // the multiply for correctness if BlockSize ever changes).
            float bs = VoxConstants.BlockSize;
            Vector3 origin = ray.origin / bs;
            Vector3 dir = ray.direction.normalized;

            int x = Mathf.FloorToInt(origin.x);
            int y = Mathf.FloorToInt(origin.y);
            int z = Mathf.FloorToInt(origin.z);

            int stepX = dir.x > 0 ? 1 : -1;
            int stepY = dir.y > 0 ? 1 : -1;
            int stepZ = dir.z > 0 ? 1 : -1;

            // tDelta: distance along the ray (in cell-side units) to cross one full cell on each axis.
            float tDeltaX = Mathf.Abs(dir.x) > 1e-8f ? Mathf.Abs(1f / dir.x) : float.PositiveInfinity;
            float tDeltaY = Mathf.Abs(dir.y) > 1e-8f ? Mathf.Abs(1f / dir.y) : float.PositiveInfinity;
            float tDeltaZ = Mathf.Abs(dir.z) > 1e-8f ? Mathf.Abs(1f / dir.z) : float.PositiveInfinity;

            // tMax: distance to the next cell boundary on each axis.
            float tMaxX = NextBoundary(origin.x, dir.x, x);
            float tMaxY = NextBoundary(origin.y, dir.y, y);
            float tMaxZ = NextBoundary(origin.z, dir.z, z);

            float maxT = maxDistance / bs;
            int   prevX = x, prevY = y, prevZ = z;

            // First, check the starting cell (camera might already be inside a block — rare,
            // but we shouldn't return nothing in that case).
            if (IsHit(world, x, y, z))
            {
                return MakeHit(world, x, y, z, prevX, prevY, prevZ, ray, 0f);
            }

            int safety = 256;
            while (safety-- > 0)
            {
                prevX = x; prevY = y; prevZ = z;
                float t;
                if (tMaxX < tMaxY && tMaxX < tMaxZ) { x += stepX; t = tMaxX; tMaxX += tDeltaX; }
                else if (tMaxY < tMaxZ)             { y += stepY; t = tMaxY; tMaxY += tDeltaY; }
                else                                 { z += stepZ; t = tMaxZ; tMaxZ += tDeltaZ; }
                if (t > maxT) break;
                if (IsHit(world, x, y, z))
                {
                    return MakeHit(world, x, y, z, prevX, prevY, prevZ, ray, t * bs);
                }
            }
            return new Hit { hit = false };
        }

        static bool IsHit(VoxWorld world, int x, int y, int z)
        {
            VoxBlock b = world.GetBlockWorld(x, y, z);
            // Pick anything except air. Water / leaves / bush are also valid targets so the
            // player can break leaves to harvest them.
            return b != VoxBlock.Air;
        }

        static Hit MakeHit(VoxWorld world, int x, int y, int z, int px, int py, int pz, Ray ray, float distance)
        {
            // Face index based on which axis we crossed to enter the cell.
            int face = -1;
            if (x != px) face = (x > px) ? 1 : 0;        // entered from -X side → -X face (1) faces the camera, but we hit the +X-facing surface ... convention: face is the surface we hit.
            else if (y != py) face = (y > py) ? 3 : 2;   // entered from below → bottom face
            else if (z != pz) face = (z > pz) ? 5 : 4;
            // Note: face index here uses my mesher convention (+X=0, -X=1, +Y=2, -Y=3, +Z=4, -Z=5)
            // — it represents the face of the hit block that the ray enters through.
            return new Hit
            {
                hit = true,
                block = new Vector3Int(x, y, z),
                adjacent = new Vector3Int(px, py, pz),
                point = ray.GetPoint(distance),
                face = face,
            };
        }

        static float NextBoundary(float origin, float dir, int cell)
        {
            if (Mathf.Abs(dir) < 1e-8f) return float.PositiveInfinity;
            float boundary = dir > 0 ? (cell + 1) : cell;
            return (boundary - origin) / dir;
        }
    }
}

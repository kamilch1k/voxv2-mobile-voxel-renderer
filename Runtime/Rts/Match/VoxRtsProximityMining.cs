using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Automatic resource harvesting. Every <see cref="chopInterval"/> seconds the player
    /// scans a small box around their feet for "harvestable" blocks (tree trunks, rocks,
    /// crystals, etc) and breaks the closest one via
    /// <see cref="VoxBuildSystem.BreakBlock"/>. The break fires <c>OnBlockBroken</c>, which
    /// <see cref="VoxRtsResourceMining"/> already listens to — so wood/stone/etc auto-credit
    /// to the player's team inventory the moment a block disappears.
    ///
    /// Cost: ~5×3×5 = 75 cell lookups per tick. <c>VoxWorld.GetBlockWorld</c> is O(1)
    /// (direct chunk array indexing). At 0.5s cadence the per-second cost is ~150
    /// lookups — well under a microsecond on any hardware. Hot path is fine even with
    /// many active gatherers.
    /// </summary>
    public sealed class VoxRtsProximityMining : MonoBehaviour
    {
        public VoxTopdownController controller;
        public VoxBuildSystem       build;

        [Tooltip("Horizontal radius in blocks to scan for harvestable cells.")]
        public int chopRadius = 2;
        [Tooltip("Vertical scan extent: blocks scanned below to above the player's feet (inclusive).")]
        public int chopHeightDown = 1;
        public int chopHeightUp   = 2;

        [Tooltip("Seconds between chop attempts. 0.5 = 2 blocks/sec when there are blocks in range.")]
        public float chopInterval = 0.5f;

        float _timer;

        void Update()
        {
            if (controller == null || build == null || build.world == null) return;

            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = chopInterval;

            TryChopNearby();
        }

        void TryChopNearby()
        {
            Vector3 pos = controller.transform.position;
            int cx = Mathf.FloorToInt(pos.x);
            int cy = Mathf.FloorToInt(pos.y + 0.5f); // chest-ish reference
            int cz = Mathf.FloorToInt(pos.z);
            int rx = chopRadius;
            int rz = chopRadius;

            Vector3Int bestCell = default;
            bool found = false;
            float bestD2 = float.MaxValue;

            for (int dy = -chopHeightDown; dy <= chopHeightUp; dy++)
            for (int dz = -rz; dz <= rz; dz++)
            for (int dx = -rx; dx <= rx; dx++)
            {
                int wx = cx + dx, wy = cy + dy, wz = cz + dz;
                if ((uint)wy >= VoxConstants.WorldHeight) continue;
                var b = build.world.GetBlockWorld(wx, wy, wz);
                if (!IsHarvestable(b)) continue;

                float ddx = (wx + 0.5f) - pos.x;
                float ddz = (wz + 0.5f) - pos.z;
                float d2 = ddx * ddx + ddz * ddz;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    bestCell = new Vector3Int(wx, wy, wz);
                    found = true;
                }
            }

            if (!found) return;

            // Drives the same break + OnBlockBroken pipeline the explicit LMB-break uses,
            // so the resource-mining listener doesn't care whether the break was a tap
            // or proximity.
            build.BreakBlock(bestCell);
        }

        static bool IsHarvestable(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.TreeTrunk:
                case VoxBlock.BirchTrunk:
                case VoxBlock.PalmTrunk:
                case VoxBlock.Leaves:
                case VoxBlock.PineLeaves:
                case VoxBlock.DarkPineLeaves:
                case VoxBlock.PalmLeaves:
                case VoxBlock.Bush:
                case VoxBlock.Rock:
                case VoxBlock.SurfaceRock:
                case VoxBlock.MossStone:
                case VoxBlock.CrackedStone:
                case VoxBlock.RuneCrystal:
                case VoxBlock.SulfurBlock:
                    return true;
                default:
                    return false;
            }
        }
    }
}

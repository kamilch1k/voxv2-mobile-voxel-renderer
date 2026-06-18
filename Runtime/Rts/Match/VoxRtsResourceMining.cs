using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Hooks into <see cref="VoxBuildSystem.OnBlockBroken"/> on the local player so that
    /// breaking tree / rock / crystal / sulfur blocks deposits the matching resource into
    /// the player's team inventory. Cheap event subscription — no per-frame polling.
    ///
    /// Mapping (kept as a simple switch so tweaking yields is trivial):
    ///   TreeTrunk / BirchTrunk / PalmTrunk           -> Wood (3)
    ///   Leaves variants / Bush                       -> Wood (1)
    ///   Rock / SurfaceRock / MossStone / CrackedStone-> Stone (2)
    ///   RuneCrystal                                   -> Crystal (1)
    ///   SulfurBlock                                   -> Sulfur (1)
    /// Other blocks (dirt, grass, sand, snow, ice, building blocks) award nothing.
    /// </summary>
    public sealed class VoxRtsResourceMining : MonoBehaviour
    {
        public VoxBuildSystem build;
        public RtsTeam team = RtsTeam.Team1;

        void OnEnable()
        {
            if (build != null) build.OnBlockBroken += HandleBlockBroken;
        }

        void OnDisable()
        {
            if (build != null) build.OnBlockBroken -= HandleBlockBroken;
        }

        void HandleBlockBroken(VoxBlock block, Vector3Int cell)
        {
            var world = VoxRtsWorld.Instance;
            if (world == null) return;
            var inv = world.GetInventory(team);
            if (inv == null) return;

            switch (block)
            {
                case VoxBlock.TreeTrunk:
                case VoxBlock.BirchTrunk:
                case VoxBlock.PalmTrunk:
                    inv.Add(RtsResource.Wood, 3); break;

                case VoxBlock.Leaves:
                case VoxBlock.PineLeaves:
                case VoxBlock.DarkPineLeaves:
                case VoxBlock.PalmLeaves:
                case VoxBlock.Bush:
                    inv.Add(RtsResource.Wood, 1); break;

                case VoxBlock.Rock:
                case VoxBlock.SurfaceRock:
                case VoxBlock.MossStone:
                case VoxBlock.CrackedStone:
                    inv.Add(RtsResource.Stone, 2); break;

                case VoxBlock.RuneCrystal:
                    inv.Add(RtsResource.Crystal, 1); break;

                case VoxBlock.SulfurBlock:
                    inv.Add(RtsResource.Sulfur, 1); break;

                default:
                    // No resource for dirt, grass, sand, snow, ice, mushrooms, flowers,
                    // building blocks. Player still gets the *block* in VoxBuildSystem's
                    // inventory for placement, but no RTS resource.
                    break;
            }
        }
    }
}

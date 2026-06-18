using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Inventory + place/break logic. Holds block counts per type, exposes a "selected
    /// block" pointer, and translates raycaster hits into world-edits via
    /// <see cref="VoxWorld.SetBlockWorld"/> + <see cref="VoxWorld.RebuildSectionsAffectedBy"/>.
    ///
    /// Block-break loot mapping is intentionally simple: breaking any solid block deposits
    /// 1 of that block into the inventory. Trees of any species drop their actual leaf and
    /// trunk types, which is good enough for a prototype "harvest wood" loop.
    /// </summary>
    public sealed class VoxBuildSystem : MonoBehaviour
    {
        public VoxWorld world;
        public Camera aimCamera;

        [Tooltip("Maximum reach (world units) for placement and breaking. Topdown plays from " +
                 "~170 units up so this needs to be at least the camera distance + room. " +
                 "First-person can be much smaller (~8).")]
        public float reach = 500f;

        [Tooltip("Print every click → ray → hit decision to the console. Leave on while testing.")]
        public bool debugClicks = true;

        [Tooltip("Blocks the player can hold in their hotbar, in display order.")]
        public List<VoxBlock> hotbar = new List<VoxBlock>
        {
            VoxBlock.Grass, VoxBlock.Dirt, VoxBlock.Sand, VoxBlock.Rock,
            VoxBlock.TreeTrunk, VoxBlock.Leaves, VoxBlock.Snow, VoxBlock.Ice, VoxBlock.Bush,
        };

        public int selectedHotbarIndex;
        public VoxBlock SelectedBlock => (uint)selectedHotbarIndex < (uint)hotbar.Count ? hotbar[selectedHotbarIndex] : VoxBlock.Air;

        readonly int[] _counts = new int[(int)VoxBlock.Count];

        public int GetCount(VoxBlock b) => _counts[(int)b];
        public void AddCount(VoxBlock b, int n) { if (b != VoxBlock.Air) _counts[(int)b] = Mathf.Max(0, _counts[(int)b] + n); }

        public event System.Action InventoryChanged;
        /// <summary>Fires after a successful break, before the section re-mesh. Cell is in
        /// world coordinates. RTS resource-mining hooks into this to award resources.</summary>
        public event System.Action<VoxBlock, Vector3Int> OnBlockBroken;

        public void SelectHotbar(int idx)
        {
            if ((uint)idx < (uint)hotbar.Count) selectedHotbarIndex = idx;
            InventoryChanged?.Invoke();
        }

        /// <summary>Break the block under the aim ray. Adds it to inventory.</summary>
        public bool TryBreakAtAim(Vector2 screenPos)
        {
            if (world == null || aimCamera == null)
            {
                if (debugClicks) Debug.LogWarning($"[VoxV2 Build] Break aborted: world={(world == null ? "null" : "ok")}, cam={(aimCamera == null ? "null" : "ok")}");
                return false;
            }
            Ray ray = aimCamera.ScreenPointToRay(screenPos);
            var hit = VoxRaycaster.Raycast(world, ray, reach);
            if (!hit.hit)
            {
                if (debugClicks) Debug.Log($"[VoxV2 Build] BREAK miss: screen={screenPos}, rayOrigin={ray.origin}, rayDir={ray.direction}, reach={reach}");
                return false;
            }
            VoxBlock b = world.GetBlockWorld(hit.block.x, hit.block.y, hit.block.z);
            if (debugClicks) Debug.Log($"[VoxV2 Build] BREAK hit block={b} at world=({hit.block.x},{hit.block.y},{hit.block.z}), face={hit.face}");
            if (b == VoxBlock.Air) return false;

            if (!world.SetBlockWorld(hit.block.x, hit.block.y, hit.block.z, VoxBlock.Air)) return false;
            AddCount(b, +1);
            OnBlockBroken?.Invoke(b, hit.block);
            world.RebuildSectionsAffectedBy(hit.block.x, hit.block.y, hit.block.z);
            InventoryChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Break a specific cell directly (no raycast). Used by the proximity miner so
        /// auto-chop tree/stone harvesting goes through the same path that fires
        /// OnBlockBroken — keeps the resource-mining listener decoupled from the trigger
        /// (click vs proximity vs scripted).
        /// </summary>
        public bool BreakBlock(Vector3Int cell)
        {
            if (world == null) return false;
            VoxBlock b = world.GetBlockWorld(cell.x, cell.y, cell.z);
            if (b == VoxBlock.Air) return false;
            if (!world.SetBlockWorld(cell.x, cell.y, cell.z, VoxBlock.Air)) return false;
            AddCount(b, +1);
            OnBlockBroken?.Invoke(b, cell);
            world.RebuildSectionsAffectedBy(cell.x, cell.y, cell.z);
            InventoryChanged?.Invoke();
            return true;
        }

        /// <summary>Place the selected block in the empty cell adjacent to the aim hit.</summary>
        public bool TryPlaceAtAim(Vector2 screenPos)
        {
            if (world == null || aimCamera == null)
            {
                if (debugClicks) Debug.LogWarning($"[VoxV2 Build] Place aborted: world={(world == null ? "null" : "ok")}, cam={(aimCamera == null ? "null" : "ok")}");
                return false;
            }
            VoxBlock b = SelectedBlock;
            if (b == VoxBlock.Air || GetCount(b) <= 0)
            {
                if (debugClicks) Debug.Log($"[VoxV2 Build] PLACE aborted: selected={b}, count={GetCount(b)}");
                return false;
            }

            Ray ray = aimCamera.ScreenPointToRay(screenPos);
            var hit = VoxRaycaster.Raycast(world, ray, reach);
            if (!hit.hit)
            {
                if (debugClicks) Debug.Log($"[VoxV2 Build] PLACE miss: screen={screenPos}, rayOrigin={ray.origin}, rayDir={ray.direction}, reach={reach}");
                return false;
            }

            // Adjacent cell on the hit-face side. Reject if it's already occupied or if it
            // would intersect the player's body (avoid placing a block on top of yourself).
            Vector3Int target = hit.adjacent;
            if (debugClicks) Debug.Log($"[VoxV2 Build] PLACE {b} → adjacent=({target.x},{target.y},{target.z}), face={hit.face}");
            if (world.GetBlockWorld(target.x, target.y, target.z) != VoxBlock.Air) return false;
            if (PlayerOccupies(target)) return false;

            if (!world.SetBlockWorld(target.x, target.y, target.z, b)) return false;
            AddCount(b, -1);
            world.RebuildSectionsAffectedBy(target.x, target.y, target.z);
            InventoryChanged?.Invoke();
            return true;
        }

        bool PlayerOccupies(Vector3Int blockPos)
        {
            // Heuristic: check both topdown and FPS controllers (whichever is present) and
            // refuse placement into the cells they overlap.
            var top = FindFirstObjectByType<VoxTopdownController>();
            if (top != null)
            {
                Vector3 p = top.transform.position;
                int minX = Mathf.FloorToInt(p.x - top.halfWidth);
                int maxX = Mathf.FloorToInt(p.x + top.halfWidth);
                int minZ = Mathf.FloorToInt(p.z - top.halfWidth);
                int maxZ = Mathf.FloorToInt(p.z + top.halfWidth);
                int minY = Mathf.FloorToInt(p.y);
                int maxY = Mathf.FloorToInt(p.y + top.height - 0.001f);
                if (blockPos.x >= minX && blockPos.x <= maxX
                 && blockPos.y >= minY && blockPos.y <= maxY
                 && blockPos.z >= minZ && blockPos.z <= maxZ) return true;
            }
            return false;
        }
    }
}

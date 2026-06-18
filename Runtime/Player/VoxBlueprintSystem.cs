using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Manages the currently-selected blueprint and stamps it into the world.
    /// Active state lives next to <see cref="VoxBuildSystem"/> on the player; while a
    /// blueprint is selected the regular single-block place/break ignores RMB and
    /// LMB places the whole structure instead.
    ///
    /// Stamping writes through <see cref="VoxWorld.SetBlockWorld"/> and re-meshes every
    /// affected section once at the end (collected in a HashSet to avoid duplicate work).
    /// Structures become part of the world geometry — no separate VoxStructure GameObject.
    /// </summary>
    public sealed class VoxBlueprintSystem : MonoBehaviour
    {
        public VoxWorld world;
        public Camera   aimCamera;

        public List<VoxBlueprint> blueprints;
        public int selectedIndex = -1;

        public event System.Action SelectionChanged;

        public bool IsActive => selectedIndex >= 0 && selectedIndex < (blueprints?.Count ?? 0);
        public VoxBlueprint Selected => IsActive ? blueprints[selectedIndex] : null;

        void Awake()
        {
            blueprints = VoxBlueprintLibrary.GetAll();
        }

        public void Select(int idx)
        {
            selectedIndex = (idx >= 0 && idx < blueprints.Count) ? idx : -1;
            SelectionChanged?.Invoke();
        }

        public void Cancel() { selectedIndex = -1; SelectionChanged?.Invoke(); }

        /// <summary>
        /// Place the selected blueprint at the cell under the cursor (using the *adjacent*
        /// block returned by the raycast hit, so it sits on top of the surface). Returns
        /// false if no surface is under the cursor or the footprint would overlap solid blocks.
        /// </summary>
        public bool TryPlaceAtAim(Vector2 screenPos)
        {
            if (!IsActive || world == null || aimCamera == null) return false;
            var bp = Selected;
            Ray ray = aimCamera.ScreenPointToRay(screenPos);
            var hit = VoxRaycaster.Raycast(world, ray, 200f);
            if (!hit.hit) return false;

            // Origin = the empty cell on top of the hit surface, offset so the player visually
            // centers the structure on their cursor (sx/2, sz/2 → center of footprint).
            int ox = hit.adjacent.x - bp.sizeX / 2;
            int oy = hit.adjacent.y;
            int oz = hit.adjacent.z - bp.sizeZ / 2;

            // Validate footprint isn't overlapping anything solid (lets you stamp on flat ground
            // but blocks placement on hillsides where the structure would clip into terrain).
            // Note: blueprint blocks may have local y=0 as the ground row, so we test from oy.
            for (int i = 0; i < bp.blocks.Length; i++)
            {
                var b = bp.blocks[i];
                int wx = ox + b.x, wy = oy + b.y, wz = oz + b.z;
                if ((uint)wy >= VoxConstants.WorldHeight) return false;
                VoxBlock existing = world.GetBlockWorld(wx, wy, wz);
                if (existing != VoxBlock.Air && !VoxBlockInfo.IsTransparent(existing)) return false;
            }

            // Stamp + collect the unique chunk-sections that need re-meshing.
            var dirty = new HashSet<Vector3Int>();
            for (int i = 0; i < bp.blocks.Length; i++)
            {
                var b = bp.blocks[i];
                int wx = ox + b.x, wy = oy + b.y, wz = oz + b.z;
                if ((uint)wy >= VoxConstants.WorldHeight) continue;
                if (world.SetBlockWorld(wx, wy, wz, b.type))
                {
                    int cx = FloorDiv(wx, VoxConstants.ChunkSize);
                    int cz = FloorDiv(wz, VoxConstants.ChunkSize);
                    int s  = wy >> 4;
                    dirty.Add(new Vector3Int(cx, s, cz));
                }
            }
            foreach (var d in dirty) world.RebuildSection(d.x, d.z, d.y);

            return true;
        }

        static int FloorDiv(int a, int b) => (a >= 0) ? a / b : -((-a + b - 1) / b);
    }
}

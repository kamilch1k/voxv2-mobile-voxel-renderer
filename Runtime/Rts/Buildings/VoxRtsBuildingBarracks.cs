using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Barracks. Now built from real voxel blocks instead of Unity primitive cubes — the
    /// structure occupies cells in <see cref="VoxWorld"/> so the player can mine the
    /// walls, the world's existing mesher renders them, and player-built barracks share
    /// the exact same shape (see <see cref="VoxRtsBuildingMenuUI"/> which calls
    /// <see cref="StampStructureBlocks"/>).
    ///
    /// Footprint: 5x5 at the building's origin level (BuildingRoof floor) + walls 3 high
    /// of BuildingWall, with a single 1-wide / 2-high doorway on the -Z side.
    ///
    /// HP is tracked on the MonoBehaviour (not on the blocks); when HP hits 0 we erase
    /// every cell we placed and re-mesh the affected sections. Player mining one of the
    /// wall blocks doesn't damage HP for now — units / projectiles do.
    /// </summary>
    public sealed class VoxRtsBuildingBarracks : VoxRtsBuilding
    {
        [Header("Barracks")]
        public RtsUnitKind unitKind = RtsUnitKind.Soldier;
        public float spawnInterval = 3.0f;
        public int   populationCap = 30;
        [Tooltip("Distance from the barracks center where units appear (must be > footprint radius to avoid spawning inside walls).")]
        public float spawnRingRadius = 4.5f;

        // Footprint constants — exposed if needed but rarely tuned.
        const int kFootRadius = 2; // 5x5 floor (-2..+2)
        const int kWallHeight = 3;

        // World cells we placed; erased on destroy.
        readonly List<Vector3Int> _placedCells = new List<Vector3Int>(80);
        bool _structureStamped;

        float _spawnTimer;
        int _spawnRover;

        protected override void OnEnable()
        {
            base.OnEnable();
            // Footprint is bigger than the default 1.6 half-extents — match it to the
            // 5x5 cell layout so unit-vs-building broadphase queries land cleanly.
            halfXZ = new Vector2(kFootRadius + 0.5f, kFootRadius + 0.5f);
            height = kWallHeight + 1f;

            // Stamp blocks once. If we're a player-built barracks the menu's
            // SpawnBuilding already called StampStructureBlocks before AddComponent fired
            // OnEnable — in which case _structureStamped will have been set externally.
            // For the initial-spawn case (MatchBootstrap.SpawnBarracks), we still need to
            // stamp ourselves.
            if (!_structureStamped)
            {
                var world = VoxRtsWorld.Instance?.World;
                if (world != null && world.IsReady)
                {
                    Vector3Int origin = WorldCellOrigin();
                    StampStructureBlocks(world, origin, _placedCells);
                    _structureStamped = true;
                }
            }
        }

        Vector3Int WorldCellOrigin()
        {
            var p = transform.position;
            return new Vector3Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));
        }

        public override void Tick(float dt)
        {
            if (currentHp <= 0) return;
            _spawnTimer -= dt;
            if (_spawnTimer > 0f) return;
            _spawnTimer = spawnInterval;

            var world = VoxRtsWorld.Instance;
            if (world == null || world.Units == null) return;

            if (world.CountAliveUnitsOf(team) >= populationCap) return;

            _spawnRover++;
            float angle = _spawnRover * 47.3f * Mathf.Deg2Rad;
            Vector3 c = Center;
            Vector3 pos = new Vector3(
                c.x + Mathf.Cos(angle) * spawnRingRadius,
                c.y,
                c.z + Mathf.Sin(angle) * spawnRingRadius);

            if (world.World != null && world.World.IsReady)
                pos.y = world.SampleGroundY(pos.x, pos.z);

            float facing = Mathf.Atan2(pos.x - c.x, pos.z - c.z) * Mathf.Rad2Deg;
            int unitIdx = world.Units.Spawn(team, unitKind, pos, facing);
            // adb logcat -s Unity to see this on mobile — confirms barracks are
            // ticking and spawning at all (visibility / rendering bugs separate).
            Debug.Log($"[VoxV2 Barracks/{team}] Spawned unit #{unitIdx} at {pos:F1} (alive={world.CountAliveUnitsOf(team)})");
        }

        protected override void OnDestroyed()
        {
            // Erase placed blocks and batch the section rebuilds (same dedup trick as
            // StampStructureBlocks — otherwise destroying a barracks would lag too).
            var world = VoxRtsWorld.Instance?.World;
            if (world != null)
            {
                var dirty = new HashSet<Vector3Int>();
                for (int i = 0; i < _placedCells.Count; i++)
                {
                    var c = _placedCells[i];
                    if (world.SetBlockWorld(c.x, c.y, c.z, VoxBlock.Air))
                    {
                        int cx = FloorDiv(c.x, VoxConstants.ChunkSize);
                        int cz = FloorDiv(c.z, VoxConstants.ChunkSize);
                        int sy = c.y >> 4;
                        dirty.Add(new Vector3Int(cx, sy, cz));
                    }
                }
                foreach (var d in dirty) world.RebuildSection(d.x, d.z, d.y);
            }
            _placedCells.Clear();
            base.OnDestroyed();
        }

        /// <summary>
        /// Stamps the standard barracks structure into the voxel world. Public so the
        /// building menu (player-built barracks) can use the same shape. Fills
        /// <paramref name="placedOut"/> with the cells that actually changed.
        /// </summary>
        public static void StampStructureBlocks(VoxWorld world, Vector3Int origin, List<Vector3Int> placedOut)
        {
            if (world == null) return;
            int firstNewIdx = placedOut.Count;

            // Floor (y=0) — 5x5 BuildingRoof platform. NO rebuild per cell — batched
            // below.
            for (int x = -kFootRadius; x <= kFootRadius; x++)
            for (int z = -kFootRadius; z <= kFootRadius; z++)
            {
                int wx = origin.x + x, wy = origin.y, wz = origin.z + z;
                if ((uint)wy >= VoxConstants.WorldHeight) continue;
                if (world.SetBlockWorld(wx, wy, wz, VoxBlock.BuildingRoof))
                    placedOut.Add(new Vector3Int(wx, wy, wz));
            }

            // Walls (y=1..kWallHeight) — perimeter only, doorway at (0, _, -2) for y=1..2.
            for (int y = 1; y <= kWallHeight; y++)
            for (int x = -kFootRadius; x <= kFootRadius; x++)
            for (int z = -kFootRadius; z <= kFootRadius; z++)
            {
                bool isPerimeter = (x == -kFootRadius || x == kFootRadius ||
                                    z == -kFootRadius || z == kFootRadius);
                if (!isPerimeter) continue;
                bool isDoorwayCell = (x == 0 && z == -kFootRadius && y <= 2);
                if (isDoorwayCell) continue;

                int wx = origin.x + x, wy = origin.y + y, wz = origin.z + z;
                if ((uint)wy >= VoxConstants.WorldHeight) continue;
                if (world.SetBlockWorld(wx, wy, wz, VoxBlock.BuildingWall))
                    placedOut.Add(new Vector3Int(wx, wy, wz));
            }

            // ── Batched rebuild ──
            // Previously we called world.RebuildSectionsAffectedBy(...) once PER CELL —
            // ~68 calls all targeting the same chunk-section (a 5x5x4 building fits in
            // a single 16x16x16 section). Each call re-runs the Burst mesher on that
            // section. ~68× redundant work → multi-second lag spike on mobile when
            // placing a building. Now we dedupe by (chunkX, sectionY, chunkZ) and
            // call world.RebuildSection once per unique section. Matches the pattern
            // used by VoxBlueprintSystem.TryPlaceAtAim.
            var dirty = new HashSet<Vector3Int>();
            for (int i = firstNewIdx; i < placedOut.Count; i++)
            {
                var c = placedOut[i];
                int cx = FloorDiv(c.x, VoxConstants.ChunkSize);
                int cz = FloorDiv(c.z, VoxConstants.ChunkSize);
                int sy = c.y >> 4;
                dirty.Add(new Vector3Int(cx, sy, cz));
            }
            foreach (var d in dirty) world.RebuildSection(d.x, d.z, d.y);
        }

        static int FloorDiv(int a, int b) => (a >= 0) ? a / b : -((-a + b - 1) / b);

        /// <summary>Player-built variant: the menu stamps the structure first, then adds
        /// this component and reports the cells it placed. Prevents double-stamping in
        /// <see cref="OnEnable"/>.</summary>
        public void AdoptPlacedCells(List<Vector3Int> cells)
        {
            _placedCells.Clear();
            _placedCells.AddRange(cells);
            _structureStamped = true;
        }
    }
}

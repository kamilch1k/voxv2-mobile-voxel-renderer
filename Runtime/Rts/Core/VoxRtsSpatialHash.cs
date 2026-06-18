using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// 2D uniform-grid spatial hash for the broadphase. All entities (units, characters,
    /// buildings, projectiles) register themselves each tick; queries return everything
    /// in a small ring of neighbour cells around a position.
    ///
    /// Layout choices:
    /// - 2D only (we ignore Y — units stick to terrain). Simplifies storage and the
    ///   query loop runs across 9 cells instead of 27.
    /// - Cell size is large enough that most queries (~5 block radius) touch ≤9 cells.
    /// - Internal storage is <c>Dictionary&lt;long, List&lt;EntityRef&gt;&gt;</c>. The
    ///   lists are cached per cell so we DON'T allocate on rebuild — only the very
    ///   first time a cell is touched. After warm-up, rebuild is GC-free.
    /// - <see cref="Clear"/> empties every cached list but keeps them alive, ready to
    ///   refill in the next tick.
    ///
    /// Threading: not thread-safe. Use from the main thread (or wrap calls in a job
    /// completion). Conversion to Burst-friendly storage is a follow-up if profiling
    /// flags this as hot.
    /// </summary>
    public sealed class VoxRtsSpatialHash
    {
        public readonly float CellSize;
        public readonly float InvCellSize;

        readonly Dictionary<long, List<EntityRef>> _cells = new Dictionary<long, List<EntityRef>>(1024);
        // Free pool of List<EntityRef> so Clear()+Insert() never allocates after warmup.
        readonly Stack<List<EntityRef>> _listPool = new Stack<List<EntityRef>>(64);

        public VoxRtsSpatialHash(float cellSize = 8f)
        {
            if (cellSize <= 0.01f) cellSize = 8f;
            CellSize = cellSize;
            InvCellSize = 1f / cellSize;
        }

        public readonly struct EntityRef
        {
            public readonly EntityKind kind;
            public readonly int index;
            public readonly RtsTeam team;
            // Cached AABB-ish bounds for narrow-phase. Half-extents in XZ; Y center is
            // approximate (we're 2D for broadphase).
            public readonly Vector3 center;
            public readonly Vector2 halfXZ;

            public EntityRef(EntityKind kind, int index, RtsTeam team, Vector3 center, Vector2 halfXZ)
            {
                this.kind = kind;
                this.index = index;
                this.team = team;
                this.center = center;
                this.halfXZ = halfXZ;
            }
        }

        public enum EntityKind : byte
        {
            Unit       = 0,
            Building   = 1,
            Character  = 2,
            Projectile = 3,
        }

        // ── Cell key (long packs two 32-bit ints, plenty of range for any map) ────
        static long Key(int cx, int cz) => ((long)cx << 32) | (uint)cz;
        public  void CellOf(Vector3 worldPos, out int cx, out int cz)
        {
            cx = Mathf.FloorToInt(worldPos.x * InvCellSize);
            cz = Mathf.FloorToInt(worldPos.z * InvCellSize);
        }

        // ── Rebuild API ───────────────────────────────────────────────────────────
        public void Clear()
        {
            foreach (var kv in _cells)
            {
                kv.Value.Clear();
                _listPool.Push(kv.Value);
            }
            _cells.Clear();
        }

        public void Insert(in EntityRef e)
        {
            CellOf(e.center, out int cx, out int cz);
            long k = Key(cx, cz);
            if (!_cells.TryGetValue(k, out var list))
            {
                list = _listPool.Count > 0 ? _listPool.Pop() : new List<EntityRef>(4);
                _cells[k] = list;
            }
            list.Add(e);
        }

        // ── Queries ───────────────────────────────────────────────────────────────
        /// <summary>Fills <paramref name="results"/> with all entities whose cells overlap
        /// a (cx ± cellRadius, cz ± cellRadius) ring. Does NOT do a precise radius test —
        /// callers must narrow-phase. <paramref name="results"/> is cleared first.</summary>
        public void QueryNeighbours(Vector3 center, int cellRadius, List<EntityRef> results)
        {
            results.Clear();
            CellOf(center, out int cx, out int cz);
            for (int dx = -cellRadius; dx <= cellRadius; dx++)
            for (int dz = -cellRadius; dz <= cellRadius; dz++)
            {
                if (_cells.TryGetValue(Key(cx + dx, cz + dz), out var list))
                    results.AddRange(list);
            }
        }

        /// <summary>
        /// Picks the closest enemy entity within <paramref name="worldRadius"/> of
        /// <paramref name="center"/>. Returns true on hit and fills <paramref name="best"/>.
        /// Skips entities of team <paramref name="ownTeam"/>; also skips Neutral.
        /// Hot path — pre-allocate <paramref name="scratch"/> once and reuse.
        /// </summary>
        public bool FindNearestEnemy(Vector3 center, float worldRadius, RtsTeam ownTeam,
            List<EntityRef> scratch, out EntityRef best, EntityKind? kindFilter = null)
        {
            int cellRadius = Mathf.Max(1, Mathf.CeilToInt(worldRadius * InvCellSize));
            QueryNeighbours(center, cellRadius, scratch);
            float r2 = worldRadius * worldRadius;
            best = default;
            bool found = false;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < scratch.Count; i++)
            {
                var e = scratch[i];
                if (e.team == ownTeam || e.team == RtsTeam.Neutral) continue;
                if (kindFilter.HasValue && e.kind != kindFilter.Value) continue;
                float dx = e.center.x - center.x;
                float dz = e.center.z - center.z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= r2 && d2 < bestD2) { bestD2 = d2; best = e; found = true; }
            }
            return found;
        }
    }
}

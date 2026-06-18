using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Singleton facade for the RTS layer. Owns:
    /// - <see cref="VoxRtsSpatialHash"/> (broadphase)
    /// - <see cref="VoxRtsUnitManager"/> (units)
    /// - Building registry (insert into hash + tick on a slow cadence)
    /// - Per-team <see cref="ResourceInventory"/>
    /// - Reference to the voxel <see cref="VoxWorld"/>
    ///
    /// Created on demand by <see cref="VoxV2MatchBootstrap"/>. Access via
    /// <see cref="Instance"/>. Singleton is reset on scene unload (set to null in
    /// OnDestroy) so leaving a match cleanly wipes state.
    /// </summary>
    // Runs AFTER VoxRtsUnitManager (order 80) so the unit manager's hash rebuild has
    // already populated unit entries by the time we append buildings here.
    [DefaultExecutionOrder(120)]
    public sealed class VoxRtsWorld : MonoBehaviour
    {
        public static VoxRtsWorld Instance { get; private set; }

        [Header("Tunables")]
        [Tooltip("Spatial-hash cell size in world units. Match the typical query radius (sight range) for best perf.")]
        public float spatialHashCellSize = 8f;
        [Tooltip("Buildings tick at this rate (e.g. 4 Hz -> each building's Tick fires 4 times/sec).")]
        public float buildingTickHz = 4f;

        public VoxRtsSpatialHash Hash { get; private set; }
        public VoxRtsUnitManager Units { get; private set; }
        public VoxWorld World { get; private set; }

        readonly Dictionary<RtsTeam, ResourceInventory> _inventories = new Dictionary<RtsTeam, ResourceInventory>();
        // Buildings are stored at fixed indices for the lifetime of the match. Destroyed
        // buildings leave a null entry in the list — indices stay stable so any cached
        // target reference in a unit / projectile remains valid (it'll just resolve to a
        // dead building and the caller re-targets next tick).
        readonly List<VoxRtsBuilding> _buildings = new List<VoxRtsBuilding>(32);

        float _buildingTickAcc;

        // ── Lifecycle ───────────────────────────────────────────────────────────
        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Initialize(VoxWorld voxelWorld)
        {
            World = voxelWorld;
            Hash = new VoxRtsSpatialHash(spatialHashCellSize);

            // Ensure a unit manager exists on the same GO. Bind it to our hash + world.
            Units = GetComponent<VoxRtsUnitManager>();
            if (Units == null) Units = gameObject.AddComponent<VoxRtsUnitManager>();
            Units.Bind(Hash, World);
        }

        public ResourceInventory GetOrCreateInventory(RtsTeam team, Vector4 starting)
        {
            if (_inventories.TryGetValue(team, out var inv)) return inv;
            inv = new ResourceInventory(team, starting);
            _inventories[team] = inv;
            return inv;
        }

        public ResourceInventory GetInventory(RtsTeam team)
        {
            _inventories.TryGetValue(team, out var inv);
            return inv;
        }

        // ── Buildings ───────────────────────────────────────────────────────────
        public void RegisterBuilding(VoxRtsBuilding b)
        {
            if (b == null || b.Index >= 0) return;
            _buildings.Add(b);
            b.Index = _buildings.Count - 1;
        }

        public void UnregisterBuilding(VoxRtsBuilding b)
        {
            if (b == null || b.Index < 0) return;
            if (b.Index < _buildings.Count && _buildings[b.Index] == b)
            {
                _buildings[b.Index] = null;
            }
            b.Index = -1;
        }

        public VoxRtsBuilding GetBuildingByIndex(int idx)
        {
            if (idx < 0 || idx >= _buildings.Count) return null;
            return _buildings[idx];
        }

        public IReadOnlyList<VoxRtsBuilding> Buildings => _buildings;

        public int CountAliveBuildingsOf(RtsTeam team)
        {
            int n = 0;
            for (int i = 0; i < _buildings.Count; i++)
            {
                var b = _buildings[i];
                if (b != null && b.team == team && b.currentHp > 0) n++;
            }
            return n;
        }

        public int CountAliveUnitsOf(RtsTeam team)
        {
            if (Units == null) return 0;
            int n = 0;
            var list = Units.units;
            for (int i = 0; i < list.Count; i++)
                if (list[i].team == team && !list[i].IsDead) n++;
            return n;
        }

        // ── Tick: drive buildings, insert them + characters into the hash ────────
        void LateUpdate()
        {
            if (Hash == null) return;

            // Building ticks (slow cadence).
            _buildingTickAcc += Time.deltaTime * buildingTickHz;
            int buildingTicks = Mathf.FloorToInt(_buildingTickAcc);
            _buildingTickAcc -= buildingTicks;
            float buildingDt = 1f / Mathf.Max(0.01f, buildingTickHz);
            for (int t = 0; t < buildingTicks; t++)
            {
                for (int i = 0; i < _buildings.Count; i++)
                {
                    var b = _buildings[i];
                    if (b != null && b.currentHp > 0) b.Tick(buildingDt);
                }
            }

            // Buildings into spatial hash. Unit manager does its own insertion in LateUpdate.
            // Order between us and the unit manager is irrelevant — both ran after the
            // logic ticks; hash is rebuilt fresh inside the unit manager every frame.
            // BUT: the unit manager Clears() and refills with units only. We need to
            // also push our buildings into the same hash. So we insert AFTER the unit
            // manager's clear+insert, which means we depend on script execution order.
            //
            // The cleanest fix: do the insertions here AND make sure the unit manager
            // runs first via a [DefaultExecutionOrder]. Since unit-vs-unit lookups don't
            // care about buildings during their tick (units only look for enemies), but
            // unit-vs-target does care about buildings — and the target lookup runs at
            // 10 Hz, not every frame — we insert buildings here after the unit manager
            // and accept that some unit ticks happen before this frame's building
            // insertions. Worst case: 1-frame lag on target acquisition. Fine.
            for (int i = 0; i < _buildings.Count; i++)
            {
                var b = _buildings[i];
                if (b == null || b.currentHp <= 0) continue;
                Hash.Insert(new VoxRtsSpatialHash.EntityRef(
                    VoxRtsSpatialHash.EntityKind.Building, i, b.team, b.Center, b.halfXZ));
            }
        }

        // ── Convenience ─────────────────────────────────────────────────────────
        public float SampleGroundY(float wx, float wz)
        {
            if (World == null || !World.IsReady) return 0f;
            int ix = Mathf.FloorToInt(wx);
            int iz = Mathf.FloorToInt(wz);
            int top = VoxConstants.WorldHeight - 1;
            for (int y = top; y >= 0; y--)
                if (VoxBlockInfo.IsSolid(World.GetBlockWorld(ix, y, iz)))
                    return y + 1f;
            return 0f;
        }
    }
}

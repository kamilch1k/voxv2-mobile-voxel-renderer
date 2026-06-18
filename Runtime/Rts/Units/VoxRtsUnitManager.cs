using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Owns every unit's state in a single <c>List&lt;VoxRtsUnit&gt;</c>. Two responsibilities:
    ///
    /// 1) <b>Logic tick</b> — bucketed at <see cref="logicHz"/> (default 10 Hz). Every frame
    ///    we tick a fraction of the unit list so the per-tick budget is bounded regardless
    ///    of total count. Each unit:
    ///    - looks up the closest enemy via the spatial hash
    ///    - moves toward target / attacks / dies
    ///
    /// 2) <b>Render</b> — once per frame, render all units grouped by team via
    ///    <c>Graphics.RenderMeshInstanced</c>. ~1 draw call per team regardless of count.
    ///    Uses a shared cube mesh + a single material + per-team
    ///    <see cref="MaterialPropertyBlock"/> for team color. Pose-mesh swapping
    ///    (megabonk style) is a follow-up — for now every unit is one cube.
    ///
    /// Position is interpolated smoothly between logic ticks for visual smoothness.
    /// </summary>
    // Runs in LateUpdate BEFORE VoxRtsWorld (order 120). The order matters because the
    // hash is shared: unit manager clears + re-inserts units; world then appends
    // buildings + characters. After both LateUpdates the hash is complete, ready for the
    // next frame's TickUnit reads.
    [DefaultExecutionOrder(80)]
    public sealed class VoxRtsUnitManager : MonoBehaviour
    {
        [Header("Tuning")]
        [Tooltip("Logic ticks per second across the whole list. Per-unit effective rate = logicHz.")]
        public float logicHz = 10f;
        [Tooltip("How many buckets to split the list into. Each frame the next bucket ticks.")]
        public int bucketCount = 6;

        // ── Storage ─────────────────────────────────────────────────────────────
        // Public-by-design: callers iterate this directly for very rare full-scans
        // (match controller win check, etc). Hot path uses the spatial hash.
        public readonly List<VoxRtsUnit> units = new List<VoxRtsUnit>(256);

        VoxRtsSpatialHash _hash;
        VoxWorld _world;

        readonly List<VoxRtsSpatialHash.EntityRef> _scratch = new List<VoxRtsSpatialHash.EntityRef>(32);

        // ── Rendering: GameObject proxies (replaces Graphics.DrawMeshInstanced) ──
        // One blocky humanoid per unit (see VoxRtsUnitProxy). Pooled per team so
        // unit churn doesn't thrash GC. Switched away from instanced rendering
        // because on certain mobile builds URP/Lit either got stripped or didn't
        // accept the instancing path, leaving units invisible. Per-GO renderers
        // are slower in theory but reliable everywhere, and Unity's SRP Batcher
        // groups them by shared material — perf is fine for the unit counts here.
        readonly Dictionary<int, VoxRtsUnitProxy>             _liveProxies = new Dictionary<int, VoxRtsUnitProxy>();
        readonly Dictionary<RtsTeam, Stack<VoxRtsUnitProxy>>  _proxyPool   = new Dictionary<RtsTeam, Stack<VoxRtsUnitProxy>>();
        readonly Dictionary<RtsTeam, Material>                _teamMats    = new Dictionary<RtsTeam, Material>();
        readonly List<int>                                    _proxyRemoveScratch = new List<int>(32);

        float _tickAccumulator;
        int   _bucketRover;

        // ── Lifecycle ───────────────────────────────────────────────────────────
        public void Bind(VoxRtsSpatialHash hash, VoxWorld world)
        {
            _hash = hash;
            _world = world;
        }

        Material GetTeamMaterial(RtsTeam team)
        {
            if (_teamMats.TryGetValue(team, out var m)) return m;
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            string used = "URP/Lit";
            if (sh == null) { sh = Shader.Find("Unlit/Color"); used = "Unlit/Color"; }
            if (sh == null) Debug.LogError("[VoxV2 UnitMgr] No usable shader for team material.");
            var mat = new Material(sh) { name = $"VoxRtsTeam_{team}" };
            var col = RtsTeamPalette.ColorOf(team);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            mat.color = col;
            _teamMats[team] = mat;
            Debug.Log($"[VoxV2 UnitMgr] Built team material for {team} using {used}");
            return mat;
        }

        public int Spawn(RtsTeam team, RtsUnitKind kind, Vector3 pos, float facingYaw = 0f)
        {
            var stats = VoxRtsUnitStats.Get(kind);
            var u = new VoxRtsUnit
            {
                pos = pos,
                facingYaw = facingYaw,
                moveDir = Vector2.zero,
                team = team,
                kind = kind,
                state = RtsUnitState.Idle,
                hp = stats.maxHp,
                targetIndex = -1,
                targetKind = (byte)VoxRtsSpatialHash.EntityKind.Unit,
                attackCooldown = 0f,
                poseTimer = 0f,
            };
            units.Add(u);
            return units.Count - 1;
        }

        // ── Per-frame: tick a bucket + register all into the hash + render ───────
        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // 1) Tick enough units per frame to hit ~logicHz PER UNIT per second.
            //    Total ticks needed each second = logicHz * unitCount, so per frame
            //    we tick dt * logicHz * total. Previous code only multiplied by logicHz,
            //    which gave 10 ticks/sec TOTAL — at 60 units that's 0.16 Hz per unit
            //    (one tick every 6 seconds). Units never got to engage targets; they
            //    looked like they were just standing around the bases. The fix is the
            //    "* total" term below.
            int total = units.Count;
            if (total > 0)
            {
                _tickAccumulator += dt * logicHz * total;
                int unitsToTick = Mathf.FloorToInt(_tickAccumulator);
                _tickAccumulator -= unitsToTick;
                // Frame-budget safety: never spend more than ~33% of the list per frame
                // so a sudden FPS drop doesn't spiral into a longer freeze.
                int cap = Mathf.Max(1, total / 3);
                if (unitsToTick > cap) unitsToTick = cap;
                float logicDt = 1f / Mathf.Max(0.01f, logicHz);
                for (int i = 0; i < unitsToTick; i++)
                {
                    _bucketRover = (_bucketRover + 1) % total;
                    TickUnit(_bucketRover, logicDt);
                }
            }
            else
            {
                _tickAccumulator = 0f;
            }

            // 2) Hash rebuild. Cheap — Clear() recycles cell lists, Insert is O(1).
            if (_hash != null)
            {
                _hash.Clear();
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (u.IsDead) continue;
                    var stats = VoxRtsUnitStats.Get(u.kind);
                    _hash.Insert(new VoxRtsSpatialHash.EntityRef(
                        VoxRtsSpatialHash.EntityKind.Unit, i, u.team, u.pos,
                        new Vector2(stats.halfWidth, stats.halfWidth)));
                }
            }

            // 3) Smooth visual position. We advance position every frame using the
            //    cached moveDir from the last logic tick; logic only refreshes moveDir
            //    on its own cadence. Result: visual is 60 fps smooth, AI is 10 Hz.
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsDead) continue;
                if (u.state == RtsUnitState.Moving)
                {
                    var stats = VoxRtsUnitStats.Get(u.kind);
                    u.pos.x += u.moveDir.x * stats.moveSpeed * dt;
                    u.pos.z += u.moveDir.y * stats.moveSpeed * dt;
                    // Snap to terrain top so units never fall through / float.
                    if (_world != null && _world.IsReady)
                        u.pos.y = SampleGroundY(u.pos.x, u.pos.z);
                    // Face along velocity.
                    if (u.moveDir.sqrMagnitude > 0.01f)
                        u.facingYaw = Mathf.Atan2(u.moveDir.x, u.moveDir.y) * Mathf.Rad2Deg;
                    units[i] = u;
                }
            }

            // 3b) Decay per-unit animation timers each frame so the proxy knows how
            //     far into the damage-hop / attack-swing we are. Cheap — no allocation.
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsDead) continue;
                bool changed = false;
                if (u.damageHopTimer   > 0f) { u.damageHopTimer   = Mathf.Max(0f, u.damageHopTimer   - dt); changed = true; }
                if (u.attackSwingTimer > 0f) { u.attackSwingTimer = Mathf.Max(0f, u.attackSwingTimer - dt); changed = true; }
                if (changed) units[i] = u;
            }

            // 3c) Separation pass — push apart any pair of units (same OR opposite team)
            //     that are within kSeparation of each other. Stops the "every unit
            //     stacked on the same target" pile. Uses the spatial hash that was
            //     refilled in step 2, so it's O(units × ~hashCellEntities) — cheap.
            //     Pushing is half-strength applied to both units in a pair, so neither
            //     "wins" a fight by virtue of being processed second.
            ApplyUnitSeparation(dt);

            // 4) Sync proxy GameObjects to alive units, return proxies of dead units.
            SyncProxies();
        }

        // ── Logic per unit ─────────────────────────────────────────────────────
        void TickUnit(int idx, float dt)
        {
            if (idx < 0 || idx >= units.Count) return;
            var u = units[idx];
            if (u.IsDead) return;
            var stats = VoxRtsUnitStats.Get(u.kind);
            u.attackCooldown = Mathf.Max(0f, u.attackCooldown - dt);

            // Acquire / refresh target via the spatial hash.
            VoxRtsSpatialHash.EntityRef target = default;
            bool hasTarget = (_hash != null) &&
                _hash.FindNearestEnemy(u.pos, stats.sightRange, u.team, _scratch, out target);

            // No nearby target -> march toward the closest enemy BUILDING from anywhere on
            // the map. Without this fallback, units sit at the barracks doing nothing
            // because sightRange (~18) << map size (~128). Buildings are few so iterating
            // all of them is cheap.
            if (!hasTarget)
            {
                var enemyBuilding = FindClosestEnemyBuilding(u.pos, u.team);
                if (enemyBuilding == null)
                {
                    u.state = RtsUnitState.Idle;
                    u.moveDir = Vector2.zero;
                    units[idx] = u;
                    return;
                }
                Vector3 dir = enemyBuilding.Center - u.pos;
                dir.y = 0f;
                float len = dir.magnitude;
                if (len <= 0.001f)
                {
                    u.state = RtsUnitState.Idle;
                    u.moveDir = Vector2.zero;
                }
                else
                {
                    u.state = RtsUnitState.Moving;
                    u.moveDir = new Vector2(dir.x / len, dir.z / len);
                }
                units[idx] = u;
                return;
            }

            // In attack range? Attack. Else move toward.
            float dx = target.center.x - u.pos.x;
            float dz = target.center.z - u.pos.z;
            float d2 = dx * dx + dz * dz;
            float atk = stats.attackRange;
            if (d2 <= atk * atk)
            {
                u.state = RtsUnitState.Attacking;
                u.moveDir = Vector2.zero;
                if (u.attackCooldown <= 0f)
                {
                    ApplyDamage(target, stats.damage);
                    u.attackCooldown = stats.attackCooldown;
                    // Seed attack-swing animation. Damage hop on the target is
                    // seeded inside ApplyDamage so it triggers consistently for
                    // unit-vs-unit, building-side-effects, and player attacks.
                    u.attackSwingTimer = VoxRtsAnim.AttackSwingDuration;
                }
            }
            else
            {
                u.state = RtsUnitState.Moving;
                float len = Mathf.Sqrt(d2);
                if (len > 0.001f)
                {
                    u.moveDir = new Vector2(dx / len, dz / len);
                }
            }
            u.targetIndex = target.index;
            u.targetKind  = (byte)target.kind;
            units[idx] = u;
        }

        void ApplyDamage(VoxRtsSpatialHash.EntityRef target, int damage)
        {
            switch (target.kind)
            {
                case VoxRtsSpatialHash.EntityKind.Unit:
                    if (target.index >= 0 && target.index < units.Count)
                    {
                        var t = units[target.index];
                        t.hp -= damage;
                        if (t.hp <= 0) { t.hp = 0; t.state = RtsUnitState.Dying; }
                        // Damage hop — the unit jumps a little when hit. Reading
                        // any damage call hits this, so player melee attacks +
                        // unit-vs-unit attacks both animate consistently.
                        t.damageHopTimer = VoxRtsAnim.DamageHopDuration;
                        units[target.index] = t;
                    }
                    break;
                case VoxRtsSpatialHash.EntityKind.Building:
                    {
                        var b = VoxRtsWorld.Instance?.GetBuildingByIndex(target.index);
                        if (b != null) b.TakeDamage(damage);
                    }
                    break;
                case VoxRtsSpatialHash.EntityKind.Character:
                    // Player character damage not implemented in this slice.
                    break;
            }
        }

        // ── Separation pass ────────────────────────────────────────────────────
        // Push apart any two units within kSeparation. Stops the "stacked into a
        // single column" pile that emerges when many units chase one target.
        // Reuses the spatial hash (filled in step 2 of LateUpdate), so cost is
        // O(units × neighbours-per-cell) — typically a handful per query.
        const float kSeparation       = 0.75f;   // blocks — same-team min spacing
        const float kSeparationSq     = kSeparation * kSeparation;
        const float kSeparationStrength = 4.5f;  // blocks/sec at full overlap
        readonly List<VoxRtsSpatialHash.EntityRef> _sepScratch = new List<VoxRtsSpatialHash.EntityRef>(16);

        void ApplyUnitSeparation(float dt)
        {
            if (_hash == null) return;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsDead) continue;

                // Query a 1-cell ring around the unit (~spatialHashCellSize ≈ 2 blocks),
                // which catches every neighbour within kSeparation comfortably.
                _hash.QueryNeighbours(u.pos, 1, _sepScratch);

                float pushX = 0f, pushZ = 0f;
                for (int j = 0; j < _sepScratch.Count; j++)
                {
                    var n = _sepScratch[j];
                    if (n.kind != VoxRtsSpatialHash.EntityKind.Unit) continue;
                    if (n.index == i) continue; // skip self
                    if (n.index < 0 || n.index >= units.Count) continue;
                    var other = units[n.index];
                    if (other.IsDead) continue;

                    float dx = u.pos.x - other.pos.x;
                    float dz = u.pos.z - other.pos.z;
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= kSeparationSq || d2 < 1e-6f) continue;

                    // Linear falloff from full strength at touching to 0 at kSeparation.
                    float d = Mathf.Sqrt(d2);
                    float overlap = (kSeparation - d) / kSeparation; // 0..1
                    float inv = 1f / d;
                    pushX += dx * inv * overlap;
                    pushZ += dz * inv * overlap;
                }

                if (pushX != 0f || pushZ != 0f)
                {
                    u.pos.x += pushX * kSeparationStrength * dt;
                    u.pos.z += pushZ * kSeparationStrength * dt;
                    if (_world != null && _world.IsReady)
                        u.pos.y = SampleGroundY(u.pos.x, u.pos.z);
                    units[i] = u;
                }
            }
        }

        // Iterate VoxRtsWorld.Instance.Buildings (small, ~tens) and return the closest
        // alive enemy building. Called once per unit tick when no in-sight target exists.
        VoxRtsBuilding FindClosestEnemyBuilding(Vector3 fromPos, RtsTeam ownTeam)
        {
            var w = VoxRtsWorld.Instance;
            if (w == null) return null;
            VoxRtsBuilding best = null;
            float bestD2 = float.MaxValue;
            var list = w.Buildings;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b == null || b.currentHp <= 0 || b.team == ownTeam) continue;
                var c = b.Center;
                float dx = c.x - fromPos.x;
                float dz = c.z - fromPos.z;
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; best = b; }
            }
            return best;
        }

        // ── Proxy management (replaces RenderUnits) ────────────────────────────
        void SyncProxies()
        {
            // 1) Make sure every alive unit has a proxy and that the proxy is at the
            //    unit's current world position. We DON'T preallocate proxies for dead
            //    units — they stay in the units list with hp=0 but no visual.
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsDead) continue;

                if (!_liveProxies.TryGetValue(i, out var proxy))
                {
                    proxy = AcquireProxy(u.team);
                    _liveProxies[i] = proxy;
                }
                proxy.Place(u.pos, u.facingYaw);

                // Push animation values down to the proxy as 0..1 ratios. The proxy
                // turns each into a sin-curve visual offset (root hop / arm thrust).
                float hop01 = u.damageHopTimer > 0f
                    ? u.damageHopTimer / VoxRtsAnim.DamageHopDuration : 0f;
                float swing01 = u.attackSwingTimer > 0f
                    ? u.attackSwingTimer / VoxRtsAnim.AttackSwingDuration : 0f;
                proxy.Animate(hop01, swing01);
            }

            // 2) Free proxies of units that died this frame. Two-pass to avoid mutating
            //    the dictionary during iteration.
            _proxyRemoveScratch.Clear();
            foreach (var kv in _liveProxies)
            {
                if (kv.Key >= units.Count || units[kv.Key].IsDead)
                    _proxyRemoveScratch.Add(kv.Key);
            }
            for (int j = 0; j < _proxyRemoveScratch.Count; j++)
            {
                int idx = _proxyRemoveScratch[j];
                var proxy = _liveProxies[idx];
                _liveProxies.Remove(idx);
                ReleaseProxy(proxy, units[idx].team);
            }
        }

        VoxRtsUnitProxy AcquireProxy(RtsTeam team)
        {
            if (_proxyPool.TryGetValue(team, out var pool) && pool.Count > 0)
            {
                var p = pool.Pop();
                p.SetActiveProxy(true);
                return p;
            }
            return VoxRtsUnitProxy.Create(transform, GetTeamMaterial(team));
        }

        void ReleaseProxy(VoxRtsUnitProxy proxy, RtsTeam team)
        {
            if (proxy == null) return;
            proxy.SetActiveProxy(false);
            if (!_proxyPool.TryGetValue(team, out var pool))
            {
                pool = new Stack<VoxRtsUnitProxy>();
                _proxyPool[team] = pool;
            }
            pool.Push(proxy);
        }

        // ── Helpers ────────────────────────────────────────────────────────────
        float SampleGroundY(float wx, float wz)
        {
            // Walk down from a safe height until we hit a solid voxel; place feet on top.
            // Cheap (a handful of GetBlockWorld calls). Cached per-tick would be cheaper
            // but unnecessary at our unit counts.
            if (_world == null) return 0f;
            int ix = Mathf.FloorToInt(wx);
            int iz = Mathf.FloorToInt(wz);
            int top = VoxConstants.WorldHeight - 1;
            for (int y = top; y >= 0; y--)
            {
                if (VoxBlockInfo.IsSolid(_world.GetBlockWorld(ix, y, iz)))
                    return y + 1f;
            }
            return 0f;
        }

    }
}

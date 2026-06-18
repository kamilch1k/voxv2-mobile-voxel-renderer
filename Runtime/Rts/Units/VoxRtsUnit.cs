using UnityEngine;

namespace VoxV2
{
    public enum RtsUnitKind : byte
    {
        Soldier = 0,
    }

    public enum RtsUnitState : byte
    {
        Idle      = 0,
        Moving    = 1,
        Attacking = 2,
        Dying     = 3,
    }

    /// <summary>
    /// One unit's state. Plain struct, no MonoBehaviour, no Transform. Stored in a flat
    /// array on <see cref="VoxRtsUnitManager"/> for cache-friendly iteration and trivial
    /// network sync (~30 B uncompressed; ~9 B after the delta encoding in
    /// RTS_DESIGN §12).
    /// </summary>
    public struct VoxRtsUnit
    {
        public Vector3       pos;       // world position (XZ matters, Y snapped to terrain)
        public float         facingYaw; // degrees
        public Vector2       moveDir;   // unit-length XZ direction toward current target
        public RtsTeam       team;
        public RtsUnitKind   kind;
        public RtsUnitState  state;
        public byte          padding;   // align
        public int           hp;
        public int           targetIndex;   // -1 = none
        public byte          targetKind;    // matches VoxRtsSpatialHash.EntityKind
        public float         attackCooldown;
        public float         poseTimer;     // for walk-cycle alternation later

        // Animation timers — fields used by VoxRtsUnitProxy.Animate. Both count
        // DOWN to zero each frame; the proxy turns the ratio (timer / duration)
        // into a sin-curve visual offset so animations dampen naturally.
        public float damageHopTimer;   // > 0 while a damage-hop animation is playing
        public float attackSwingTimer; // > 0 while an attack-swing animation is playing

        public bool IsDead => hp <= 0 || state == RtsUnitState.Dying;
    }

    // Shared animation tuning — magnitudes + durations the proxy reads when applying
    // the visual offsets. Centralised so combat / damage code can read the same
    // duration values when seeding the per-unit timers.
    public static class VoxRtsAnim
    {
        public const float DamageHopDuration   = 0.18f; // seconds
        public const float DamageHopHeight     = 0.30f; // blocks
        public const float AttackSwingDuration = 0.28f; // seconds
        public const float AttackSwingThrust   = 0.45f; // blocks (forward on arm Z)
    }

    /// <summary>Static stats lookup per unit kind. Cheap to extend (add a row).</summary>
    public static class VoxRtsUnitStats
    {
        public struct Stats
        {
            public int   maxHp;
            public int   damage;
            public float attackRange;     // world units
            public float attackCooldown;  // seconds
            public float moveSpeed;       // units/sec
            public float sightRange;      // world units
            public float halfWidth;       // for spatial hash AABB
            public float height;
        }

        // Indexed by RtsUnitKind. Tune from a SO later — for now hardcoded.
        public static readonly Stats[] Table = new Stats[]
        {
            new Stats { // Soldier
                maxHp = 60,
                damage = 8,
                attackRange = 1.6f,
                attackCooldown = 0.9f,
                moveSpeed = 3.5f,
                sightRange = 18f,
                halfWidth = 0.35f,
                height = 1.6f,
            },
        };

        public static Stats Get(RtsUnitKind kind) => Table[(int)kind];
    }
}

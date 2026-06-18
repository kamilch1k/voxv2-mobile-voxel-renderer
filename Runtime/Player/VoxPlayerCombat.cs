using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Lets the player melee-attack enemy units that wander within range. Each
    /// <see cref="attackInterval"/> seconds the component scans the unit pool for
    /// the closest enemy (skipping own team + neutral) and, if one's within
    /// <see cref="attackRange"/>, damages it and triggers a pickaxe swing.
    ///
    /// Cost: scan only fires when the cooldown is 0, so during the 0.7s between
    /// attacks the component does nothing per frame. The scan itself is a linear
    /// walk over the units list (~60 entries max) — sub-microsecond.
    /// </summary>
    public sealed class VoxPlayerCombat : MonoBehaviour
    {
        [Tooltip("The team the local player belongs to. Units on this team are NOT attacked.")]
        public RtsTeam playerTeam = RtsTeam.Team1;

        [Tooltip("Max distance (blocks) at which an enemy unit will get hit by an attack.")]
        public float attackRange = 2.5f;
        [Tooltip("Damage per attack.")]
        public int attackDamage = 18;
        [Tooltip("Seconds between attack swings.")]
        public float attackInterval = 0.7f;

        float _cooldown;
        VoxPlayerPickaxe _pickaxe;

        void Start()
        {
            _pickaxe = GetComponent<VoxPlayerPickaxe>();
        }

        void Update()
        {
            // While cooldown is hot, do nothing — no scan, no transform reads.
            if (_cooldown > 0f)
            {
                _cooldown = Mathf.Max(0f, _cooldown - Time.deltaTime);
                return;
            }

            var world = VoxRtsWorld.Instance;
            if (world == null || world.Units == null) return;
            var units = world.Units.units;
            if (units.Count == 0) return;

            // Find the closest enemy unit within range. attackRange² avoids the sqrt
            // inside the inner loop.
            Vector3 pos = transform.position;
            float bestD2 = attackRange * attackRange;
            int bestIdx = -1;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.IsDead) continue;
                if (u.team == playerTeam || u.team == RtsTeam.Neutral) continue;
                float dx = u.pos.x - pos.x;
                float dz = u.pos.z - pos.z;
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }

            if (bestIdx < 0) return;

            // Damage the target. Same in-place hp-decrement pattern the unit manager
            // uses for unit-vs-unit attacks (ApplyDamage); also seed the damage-hop
            // animation timer so the unit visibly reacts to the hit.
            var t = units[bestIdx];
            t.hp -= attackDamage;
            if (t.hp <= 0) { t.hp = 0; t.state = RtsUnitState.Dying; }
            t.damageHopTimer = VoxRtsAnim.DamageHopDuration;
            units[bestIdx] = t;

            // Face the target so the swing visually points at the enemy.
            Vector3 toEnemy = t.pos - pos;
            toEnemy.y = 0f;
            if (toEnemy.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(toEnemy.normalized, Vector3.up);
            }

            if (_pickaxe != null) _pickaxe.TriggerSwing();
            _cooldown = attackInterval;
        }
    }
}

using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Per-team resource pool. One <c>Vector4</c> of (Wood, Stone, Crystal, Sulfur) so
    /// add / subtract / scale are single ops. Held on <see cref="VoxRtsWorld"/>.
    /// </summary>
    public sealed class ResourceInventory
    {
        Vector4 _stock;

        public RtsTeam Team { get; }

        public ResourceInventory(RtsTeam team, Vector4 starting)
        {
            Team = team;
            _stock = ClampNonNeg(starting);
        }

        public Vector4 Stock => _stock;

        public float Get(RtsResource r) => _stock[(int)r];

        public void Add(RtsResource r, float amount)
        {
            _stock[(int)r] = Mathf.Max(0f, _stock[(int)r] + amount);
        }

        public void AddAll(Vector4 amount) => _stock = ClampNonNeg(_stock + amount);

        public bool TrySpend(Vector4 cost)
        {
            if (_stock.x < cost.x || _stock.y < cost.y || _stock.z < cost.z || _stock.w < cost.w)
                return false;
            _stock -= cost;
            return true;
        }

        public bool TrySpend(RtsResource r, float amount)
        {
            if (_stock[(int)r] < amount) return false;
            _stock[(int)r] -= amount;
            return true;
        }

        static Vector4 ClampNonNeg(Vector4 v)
        {
            v.x = Mathf.Max(0f, v.x);
            v.y = Mathf.Max(0f, v.y);
            v.z = Mathf.Max(0f, v.z);
            v.w = Mathf.Max(0f, v.w);
            return v;
        }
    }
}

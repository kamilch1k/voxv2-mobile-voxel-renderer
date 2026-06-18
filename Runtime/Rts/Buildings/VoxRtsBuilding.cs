using UnityEngine;

namespace VoxV2
{
    public enum RtsBuildingKind : byte
    {
        Barracks = 0,
    }

    /// <summary>
    /// Base class for every building. Real GameObject with a cube visual — buildings are
    /// few (~tens to a few hundred per match) so GO overhead is acceptable here. Units
    /// and projectiles are the GO-less hot path.
    ///
    /// Buildings register themselves into <see cref="VoxRtsWorld"/> on enable so the
    /// match controller / spatial hash can see them. They tick at 4 Hz via the world
    /// singleton, not via Unity's Update — the world drives all buildings in one pass.
    /// </summary>
    public abstract class VoxRtsBuilding : MonoBehaviour
    {
        [Header("Identity")]
        public RtsTeam team = RtsTeam.Team1;
        public RtsBuildingKind kind = RtsBuildingKind.Barracks;

        [Header("Stats")]
        public int maxHp = 400;
        public int currentHp = 400;
        public Vector2 halfXZ = new Vector2(1.6f, 1.6f);
        public float height = 2.0f;

        // Index assigned by VoxRtsWorld when registered. -1 = not registered.
        public int Index { get; internal set; } = -1;

        protected virtual void OnEnable()
        {
            if (currentHp <= 0) currentHp = maxHp;
            VoxRtsWorld.Instance?.RegisterBuilding(this);
            ApplyTeamColor();
        }

        protected virtual void OnDisable()
        {
            VoxRtsWorld.Instance?.UnregisterBuilding(this);
        }

        /// <summary>Called by <see cref="VoxRtsWorld"/> at the building scheduler cadence.</summary>
        public virtual void Tick(float dt) { }

        public void TakeDamage(int amount)
        {
            if (currentHp <= 0) return;
            currentHp -= amount;
            if (currentHp <= 0)
            {
                currentHp = 0;
                OnDestroyed();
            }
        }

        protected virtual void OnDestroyed()
        {
            // Match controller will notice the team's building count dropping; we just
            // remove the visual GO.
            gameObject.SetActive(false);
        }

        public Vector3 Center
        {
            get
            {
                var p = transform.position;
                return new Vector3(p.x, p.y + height * 0.5f, p.z);
            }
        }

        void ApplyTeamColor()
        {
            var col = RtsTeamPalette.ColorOf(team);
            var renderers = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                if (r.sharedMaterial == null) continue;
                var mpb = new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb);
                mpb.SetColor("_BaseColor", col);
                mpb.SetColor("_Color", col);
                r.SetPropertyBlock(mpb);
            }
        }
    }
}

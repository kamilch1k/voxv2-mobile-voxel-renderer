using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Vampire-Survivors-style orbiting pickaxe. A primitive tool floats around the
    /// player at a fixed orbit radius. Continuously rotates at a baseline speed; on
    /// every break / attack trigger, an extra burst-spin accumulates for the swing
    /// duration so the orbit visibly accelerates during hits.
    ///
    /// Geometry: 2 unlit cubes (handle + head) parented to an "orbit pivot" at the
    /// player's waist. Pivot rotates around its own Y axis; pickaxe is offset along
    /// pivot-local +Z so it hangs out at arm's length. No collisions, no shadows.
    ///
    /// Cost: one Quaternion + one float every frame. SRP-batchable (shared Unlit mats).
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class VoxPlayerPickaxe : MonoBehaviour
    {
        // Continuous spin speed (deg/sec). At 180 it's one full lap every 2 seconds.
        const float kBaseSpinDegPerSec  = 180f;
        // Extra spin applied during the burst window (deg/sec). The pickaxe swooshes
        // around the player on each break / attack, then settles back to the baseline.
        const float kBurstSpinDegPerSec = 540f;
        // How long a burst lasts after a TriggerSwing() call.
        const float kBurstDuration      = 0.45f;
        // Orbit radius around the player (blocks). Just past arm's length so the
        // pickaxe is clearly outside the body silhouette.
        const float kOrbitRadius        = 0.95f;
        // Height of the orbit plane above the player's feet — roughly waist-high
        // so the tool reads as being held, not floating over the head.
        const float kOrbitHeight        = 1.05f;

        const float kHandleLength  = 0.55f;
        const float kHandleThick   = 0.07f;
        const float kHeadWidth     = 0.32f;
        const float kHeadHeight    = 0.12f;
        const float kHeadDepth     = 0.12f;

        [Tooltip("If set, subscribes to this build system's OnBlockBroken to trigger bursts.")]
        public VoxBuildSystem buildSystem;

        Transform _pivot;
        float _burstTimer;
        float _orbitAngleDeg;

        void Start()
        {
            BuildVisual();
            if (buildSystem == null) buildSystem = GetComponent<VoxBuildSystem>();
            if (buildSystem != null) buildSystem.OnBlockBroken += OnBreak;
        }

        void OnDestroy()
        {
            if (buildSystem != null) buildSystem.OnBlockBroken -= OnBreak;
        }

        void OnBreak(VoxBlock block, Vector3Int cell)
        {
            TriggerSwing();
        }

        /// <summary>External trigger — used by <see cref="VoxPlayerCombat"/> so the
        /// pickaxe bursts on attacks too, not just on block breaks. Each call refreshes
        /// the burst window from t=0 instead of stacking, so spamming attacks doesn't
        /// spin the pickaxe to absurd speed.</summary>
        public void TriggerSwing()
        {
            _burstTimer = kBurstDuration;
        }

        void Update()
        {
            if (_pivot == null) return;
            float dt = Time.deltaTime;

            float speed = kBaseSpinDegPerSec;
            if (_burstTimer > 0f)
            {
                // Burst falls off linearly so the swoosh decelerates smoothly into the
                // baseline orbit instead of snapping.
                float frac = _burstTimer / kBurstDuration; // 1 → 0
                speed += kBurstSpinDegPerSec * frac;
                _burstTimer = Mathf.Max(0f, _burstTimer - dt);
            }

            _orbitAngleDeg += speed * dt;
            if (_orbitAngleDeg >= 360f) _orbitAngleDeg -= 360f;
            _pivot.localRotation = Quaternion.Euler(0f, _orbitAngleDeg, 0f);
        }

        void BuildVisual()
        {
            // Pivot at the player's waist (centred horizontally). Y rotation orbits
            // the pickaxe; pickaxe itself is offset along pivot-local +Z so it sits
            // at kOrbitRadius from the player.
            var pivotGO = new GameObject("PickaxeOrbit");
            pivotGO.transform.SetParent(transform, false);
            pivotGO.transform.localPosition = new Vector3(0f, kOrbitHeight, 0f);
            pivotGO.transform.localRotation = Quaternion.identity;
            _pivot = pivotGO.transform;

            var wood = MakeMaterial(new Color(0.50f, 0.36f, 0.22f));
            var iron = MakeMaterial(new Color(0.62f, 0.62f, 0.65f));

            // Handle: thin cube extending outward from the pivot along its local +Z.
            // Centered at kOrbitRadius so the head sits a half-handle further out.
            AddCube("Handle", _pivot,
                new Vector3(0f, 0f, kOrbitRadius),
                new Vector3(kHandleThick, kHandleThick, kHandleLength),
                wood);

            // Head: the iron block, sitting at the far end of the handle (further from
            // pivot). Visible as a wider rectangle perpendicular to the handle.
            AddCube("Head", _pivot,
                new Vector3(0f, 0f, kOrbitRadius + kHandleLength * 0.5f),
                new Vector3(kHeadWidth, kHeadHeight, kHeadDepth),
                iron);
        }

        static void AddCube(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<BoxCollider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows    = false;
            mr.lightProbeUsage   = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        static Material MakeMaterial(Color c)
        {
            var sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
            return m;
        }
    }
}

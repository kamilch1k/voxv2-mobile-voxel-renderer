using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Minecraft-style blocky character. Builds a 6-piece cube hierarchy (head, torso,
    /// two arms, two legs), smoothly follows the player capsule, and runs simple sin-based
    /// limb animations for walk + jump. Replaces the bootstrap's default capsule visual.
    ///
    /// Lives on its OWN GameObject (not parented to the player) so it can SmoothDamp
    /// position without inheriting FixedUpdate jitter from the player transform.
    /// Rotation is driven by movement direction (or by the camera if no movement).
    ///
    /// All limbs use shared materials so the scene's draw-call count stays at 1 per
    /// shader/skin color rather than 6 per character. Materials are runtime-created via
    /// URP/Lit (or URP/Unlit as fallback).
    /// </summary>
    public sealed class VoxPlayerSkinController : MonoBehaviour
    {
        [Header("Targets (assigned by bootstrap)")]
        public VoxTopdownController controller;
        [Tooltip("Optional — used as a facing hint when the player is standing still.")]
        public Transform cameraTransform;
        [Tooltip("If assigned, this is hidden once the skin is built so we don't render both visuals.")]
        public GameObject hideOnBuild;

        [Header("Proportions (units — 1 block = 1 unit)")]
        public float headSize    = 0.55f;
        public Vector3 torsoSize = new Vector3(0.55f, 0.75f, 0.30f);
        public Vector3 armSize   = new Vector3(0.25f, 0.75f, 0.25f);
        public Vector3 legSize   = new Vector3(0.28f, 0.75f, 0.28f);

        [Header("Palette")]
        public Color skinColor  = new Color(0.95f, 0.78f, 0.62f);
        public Color shirtColor = new Color(0.28f, 0.55f, 0.85f);
        public Color pantsColor = new Color(0.22f, 0.28f, 0.55f);

        [Header("Smoothing")]
        [Tooltip("Position lag in seconds. Lower = snappier; higher = floatier.")]
        public float positionSmoothTime = 0.06f;
        [Tooltip("How fast the skin rotates toward the desired facing.")]
        public float rotationSpeedDegPerSec = 540f;

        [Header("Animation")]
        [Tooltip("Walk cycle frequency at full speed (in radians/sec).")]
        public float walkCycleSpeed = 11f;
        [Tooltip("Max swing amplitude (degrees) for arms & legs.")]
        public float swingAmpDeg = 38f;
        [Tooltip("Squash factor applied to the whole rig while airborne (1 = none).")]
        public float airborneStretch = 1.07f;

        // ── Built rig ─────────────────────────────────────────────────────────────
        Transform _root;           // pivot at feet (this transform itself)
        Transform _headT, _torsoT;
        Transform _leftArmPivot, _rightArmPivot, _leftLegPivot, _rightLegPivot;

        // ── State ─────────────────────────────────────────────────────────────────
        Vector3 _smoothVel;
        float _walkPhase;
        float _facingYaw;          // current rendered facing yaw (deg)
        bool _built;

        // Reusable materials so all six body parts share at most 2 draws (skin + cloth).
        Material _skinMat, _shirtMat, _pantsMat;

        void Awake()
        {
            BuildSkin();
        }

        void BuildSkin()
        {
            if (_built) return;
            _root = transform;

            _skinMat  = MakeMat(skinColor);
            _shirtMat = MakeMat(shirtColor);
            _pantsMat = MakeMat(pantsColor);

            // The rig is built so this.transform sits at the player's FEET. All limbs
            // are positioned in local space above the feet.
            float legHeight   = legSize.y;
            float torsoBottom = legHeight;                  // top of legs = bottom of torso
            float torsoTop    = torsoBottom + torsoSize.y;  // top of torso = bottom of neck
            float headBottom  = torsoTop;

            // Legs share a single pivot at the hip joint so they swing from the top.
            _leftLegPivot  = MakePivot("LeftLegPivot",
                new Vector3(-(torsoSize.x * 0.25f), legHeight, 0f));
            _rightLegPivot = MakePivot("RightLegPivot",
                new Vector3( (torsoSize.x * 0.25f), legHeight, 0f));
            MakeCube("LeftLeg",  _leftLegPivot,  legSize, new Vector3(0f, -legSize.y * 0.5f, 0f), _pantsMat);
            MakeCube("RightLeg", _rightLegPivot, legSize, new Vector3(0f, -legSize.y * 0.5f, 0f), _pantsMat);

            // Torso — fixed at base.
            _torsoT = MakeCube("Torso", _root, torsoSize,
                new Vector3(0f, torsoBottom + torsoSize.y * 0.5f, 0f), _shirtMat).transform;

            // Arms — pivot at the shoulder (top of torso).
            float shoulderY = torsoTop - armSize.y * 0.05f;
            float shoulderX = torsoSize.x * 0.5f + armSize.x * 0.5f;
            _leftArmPivot  = MakePivot("LeftArmPivot",  new Vector3(-shoulderX, shoulderY, 0f));
            _rightArmPivot = MakePivot("RightArmPivot", new Vector3( shoulderX, shoulderY, 0f));
            MakeCube("LeftArm",  _leftArmPivot,  armSize, new Vector3(0f, -armSize.y * 0.5f, 0f), _skinMat);
            MakeCube("RightArm", _rightArmPivot, armSize, new Vector3(0f, -armSize.y * 0.5f, 0f), _skinMat);

            // Head — sits on top.
            _headT = MakeCube("Head", _root, new Vector3(headSize, headSize, headSize),
                new Vector3(0f, headBottom + headSize * 0.5f, 0f), _skinMat).transform;

            _built = true;
            if (hideOnBuild != null) hideOnBuild.SetActive(false);
        }

        Transform MakePivot(string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        GameObject MakeCube(string name, Transform parent, Vector3 size, Vector3 localCenter, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            // Remove the BoxCollider — the player already has voxel-AABB collision; we
            // don't want skin parts adding physics queries / overlap.
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localScale = size;
            var rend = go.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                rend.receiveShadows = true;
            }
            return go;
        }

        static Material MakeMat(Color c)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            else m.color = c;
            return m;
        }

        // ── Update: follow + animate ───────────────────────────────────────────────
        void LateUpdate()
        {
            if (controller == null) return;

            // Smooth follow. We sit at the player's feet (controller.transform.position),
            // which is also where the rig root is at-rest.
            Vector3 target = controller.transform.position;
            transform.position = Vector3.SmoothDamp(transform.position, target, ref _smoothVel, positionSmoothTime);

            // Facing — from horizontal velocity if moving, otherwise drift toward camera
            // yaw so the character doesn't look sideways when you stop.
            Vector3 horizVel = controller.Velocity;
            horizVel.y = 0f;
            float desiredYaw;
            if (horizVel.sqrMagnitude > 0.04f)
            {
                desiredYaw = Mathf.Atan2(horizVel.x, horizVel.z) * Mathf.Rad2Deg;
            }
            else if (cameraTransform != null)
            {
                // Use camera yaw as a hint when idle.
                Vector3 camFwd = cameraTransform.forward;
                camFwd.y = 0f;
                if (camFwd.sqrMagnitude > 0.01f)
                    desiredYaw = Mathf.Atan2(camFwd.x, camFwd.z) * Mathf.Rad2Deg;
                else
                    desiredYaw = _facingYaw;
            }
            else
            {
                desiredYaw = _facingYaw;
            }
            _facingYaw = Mathf.MoveTowardsAngle(_facingYaw, desiredYaw, rotationSpeedDegPerSec * Time.deltaTime);
            transform.rotation = Quaternion.Euler(0f, _facingYaw, 0f);

            // Walk + jump animation.
            float speed01 = Mathf.Clamp01(new Vector2(horizVel.x, horizVel.z).magnitude / Mathf.Max(0.01f, controller.walkSpeed));
            if (controller.IsGrounded)
            {
                _walkPhase += walkCycleSpeed * speed01 * Time.deltaTime;
                float swing = Mathf.Sin(_walkPhase) * swingAmpDeg * speed01;
                if (_leftLegPivot)  _leftLegPivot.localRotation  = Quaternion.Euler( swing, 0f, 0f);
                if (_rightLegPivot) _rightLegPivot.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                if (_leftArmPivot)  _leftArmPivot.localRotation  = Quaternion.Euler(-swing * 0.75f, 0f, 0f);
                if (_rightArmPivot) _rightArmPivot.localRotation = Quaternion.Euler( swing * 0.75f, 0f, 0f);
                transform.localScale = Vector3.one;
            }
            else
            {
                // Airborne pose: legs forward+back, arms slightly raised, body stretches.
                if (_leftLegPivot)  _leftLegPivot.localRotation  = Quaternion.Euler(-22f, 0f, 0f);
                if (_rightLegPivot) _rightLegPivot.localRotation = Quaternion.Euler( 12f, 0f, 0f);
                if (_leftArmPivot)  _leftArmPivot.localRotation  = Quaternion.Euler(-28f, 0f, 0f);
                if (_rightArmPivot) _rightArmPivot.localRotation = Quaternion.Euler(-28f, 0f, 0f);
                transform.localScale = new Vector3(1f, airborneStretch, 1f);
            }

            // Head bob with the walk phase, very subtle.
            if (_headT)
                _headT.localRotation = Quaternion.Euler(Mathf.Sin(_walkPhase * 2f) * 1.5f * speed01, 0f, 0f);
        }
    }
}

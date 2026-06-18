using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Visual proxy for a single unit. Built as a real GameObject hierarchy (1 root + 6
    /// cube children for head / torso / two arms / two legs) so it renders through
    /// Unity's normal scene path — no Graphics.DrawMeshInstanced gambling on mobile
    /// shader-strip / instancing-support edge cases. The geometry is identical in spirit
    /// to <see cref="VoxPlayerSkinController"/> but at roughly half the height, matching
    /// "make units look like the player, just shorter".
    ///
    /// Proxies are pooled by <see cref="VoxRtsUnitManager"/>: dying units don't destroy
    /// the GO, they SetActive(false) and return the proxy to a per-team stack, where it
    /// gets recycled by the next spawn.
    ///
    /// Per-team color is applied once at <see cref="Configure"/> via a shared
    /// per-team Material — that way Unity's SRP Batcher batches every unit of a given
    /// team. 60 units across 9 teams ≈ 9 batched material groups, fine on mobile.
    /// </summary>
    public sealed class VoxRtsUnitProxy : MonoBehaviour
    {
        // Shared mesh — same hand-built 1x1x1 cube that VoxRtsUnitManager used. We
        // generate it once and every proxy reuses it as sharedMesh.
        static Mesh s_cubeMesh;

        // Cached transforms for animation. Captured at Build(), reused per frame
        // so Animate() doesn't pay for GetComponent / Find lookups.
        Transform _root;
        Transform _rightArm;
        Vector3   _rootRestPos;     // root local position at rest (feet)
        Vector3   _rightArmRestPos; // rightArm local position at rest

        public static VoxRtsUnitProxy Create(Transform parent, Material teamMat)
        {
            var go = new GameObject("UnitProxy");
            go.transform.SetParent(parent, false);
            var proxy = go.AddComponent<VoxRtsUnitProxy>();
            proxy.Build(teamMat);
            return proxy;
        }

        void Build(Material teamMat)
        {
            if (s_cubeMesh == null) s_cubeMesh = MakeCube();

            _root = transform;
            _rootRestPos = _root.localPosition;

            // Chubby / clunky proportions, ~1.5x the previous height. Goal: read clearly
            // at RTS camera distance. Total height ~1.5 units (still ~75% of the
            // 1.95-unit player), but with stockier widths so they look like a 4-block
            // golem rather than a slim figure.
            AddCube("Head",     new Vector3( 0.00f, 1.275f, 0f), new Vector3(0.45f, 0.45f, 0.45f), teamMat);
            AddCube("Torso",    new Vector3( 0.00f, 0.75f,  0f), new Vector3(0.60f, 0.60f, 0.40f), teamMat);
            AddCube("LeftArm",  new Vector3(-0.42f, 0.75f,  0f), new Vector3(0.24f, 0.60f, 0.30f), teamMat);
            // Right arm: cached for the attack-swing animation. We bump it forward
            // on local Z by sin(t·π) × thrust so it reads as a hand-swing punch.
            var rightArm = AddCube("RightArm", new Vector3(0.42f, 0.75f, 0f), new Vector3(0.24f, 0.60f, 0.30f), teamMat);
            _rightArm = rightArm.transform;
            _rightArmRestPos = _rightArm.localPosition;
            AddCube("LeftLeg",  new Vector3(-0.16f, 0.225f, 0f), new Vector3(0.26f, 0.45f, 0.30f), teamMat);
            AddCube("RightLeg", new Vector3( 0.16f, 0.225f, 0f), new Vector3(0.26f, 0.45f, 0.30f), teamMat);
        }

        GameObject AddCube(string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = s_cubeMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go;
        }

        /// <summary>Reposition + reface. Called every frame from the unit manager.</summary>
        public void Place(Vector3 feetWorldPos, float facingYawDeg)
        {
            transform.position = feetWorldPos;
            transform.rotation = Quaternion.Euler(0f, facingYawDeg, 0f);
        }

        /// <summary>
        /// Apply per-frame animation offsets. Both inputs are 1 at trigger, 0 at the
        /// end of their respective duration. The proxy turns each into a sin curve
        /// so the offset goes 0 → peak → 0 over the duration.
        ///   damageHop01 — pushes the WHOLE proxy upward (root.y += sin·height).
        ///   attackSwing01 — pushes the RIGHT ARM forward (rightArm.z += sin·thrust).
        /// Idempotent at 0/0: rests both at their stored neutral positions.
        /// </summary>
        public void Animate(float damageHop01, float attackSwing01)
        {
            // Damage hop: whole-body upward bump. Applied as a Y offset to the
            // proxy's WORLD position — Place() set transform.position this frame,
            // so we just add on top. Works because the unit manager calls Animate
            // immediately after Place inside the same SyncProxies iteration.
            if (damageHop01 > 0f)
            {
                float hop = Mathf.Sin(damageHop01 * Mathf.PI) * VoxRtsAnim.DamageHopHeight;
                var p = transform.position;
                p.y += hop;
                transform.position = p;
            }

            // Attack swing: right arm thrusts forward on its local +Z axis.
            if (_rightArm != null)
            {
                if (attackSwing01 > 0f)
                {
                    float thrust = Mathf.Sin(attackSwing01 * Mathf.PI) * VoxRtsAnim.AttackSwingThrust;
                    var lp = _rightArmRestPos;
                    lp.z += thrust;
                    _rightArm.localPosition = lp;
                }
                else
                {
                    // Rest pose — explicitly restore in case a previous swing was
                    // interrupted mid-animation (pool reuse / SetActive cycles).
                    _rightArm.localPosition = _rightArmRestPos;
                }
            }
        }

        public void SetActiveProxy(bool on)
        {
            if (gameObject.activeSelf != on) gameObject.SetActive(on);
        }

        // ── Cube mesh ──────────────────────────────────────────────────────────────
        static Mesh MakeCube()
        {
            var m = new Mesh { name = "VoxRtsUnitProxyCube" };
            Vector3[] verts = new Vector3[24];
            Vector3[] norms = new Vector3[24];
            int[]     tris  = new int[36];
            int v = 0, t = 0;
            // +X
            verts[v++] = new Vector3( 0.5f,-0.5f,-0.5f); verts[v++] = new Vector3( 0.5f, 0.5f,-0.5f);
            verts[v++] = new Vector3( 0.5f, 0.5f, 0.5f); verts[v++] = new Vector3( 0.5f,-0.5f, 0.5f);
            // -X
            verts[v++] = new Vector3(-0.5f,-0.5f, 0.5f); verts[v++] = new Vector3(-0.5f, 0.5f, 0.5f);
            verts[v++] = new Vector3(-0.5f, 0.5f,-0.5f); verts[v++] = new Vector3(-0.5f,-0.5f,-0.5f);
            // +Y
            verts[v++] = new Vector3(-0.5f, 0.5f,-0.5f); verts[v++] = new Vector3(-0.5f, 0.5f, 0.5f);
            verts[v++] = new Vector3( 0.5f, 0.5f, 0.5f); verts[v++] = new Vector3( 0.5f, 0.5f,-0.5f);
            // -Y
            verts[v++] = new Vector3(-0.5f,-0.5f, 0.5f); verts[v++] = new Vector3(-0.5f,-0.5f,-0.5f);
            verts[v++] = new Vector3( 0.5f,-0.5f,-0.5f); verts[v++] = new Vector3( 0.5f,-0.5f, 0.5f);
            // +Z
            verts[v++] = new Vector3( 0.5f,-0.5f, 0.5f); verts[v++] = new Vector3( 0.5f, 0.5f, 0.5f);
            verts[v++] = new Vector3(-0.5f, 0.5f, 0.5f); verts[v++] = new Vector3(-0.5f,-0.5f, 0.5f);
            // -Z
            verts[v++] = new Vector3(-0.5f,-0.5f,-0.5f); verts[v++] = new Vector3(-0.5f, 0.5f,-0.5f);
            verts[v++] = new Vector3( 0.5f, 0.5f,-0.5f); verts[v++] = new Vector3( 0.5f,-0.5f,-0.5f);
            for (int f = 0; f < 6; f++)
            {
                Vector3 n = f == 0 ? Vector3.right : f == 1 ? Vector3.left
                          : f == 2 ? Vector3.up    : f == 3 ? Vector3.down
                          : f == 4 ? Vector3.forward : Vector3.back;
                int b = f * 4;
                norms[b + 0] = norms[b + 1] = norms[b + 2] = norms[b + 3] = n;
                tris[t++] = b + 0; tris[t++] = b + 1; tris[t++] = b + 2;
                tris[t++] = b + 0; tris[t++] = b + 2; tris[t++] = b + 3;
            }
            m.vertices  = verts;
            m.normals   = norms;
            m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, Vector3.one);
            return m;
        }
    }
}

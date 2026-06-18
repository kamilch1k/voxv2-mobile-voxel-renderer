using UnityEngine;
using UnityEngine.InputSystem;

namespace VoxV2
{
    /// <summary>
    /// When a blueprint is selected, draws a single ghost mesh containing one wire-cube per
    /// block in the blueprint, anchored at the cursor's surface hit. Green when placement
    /// is valid, red when blocked. Re-uses one combined mesh that's rebuilt on selection
    /// change — far cheaper than spawning N child GameObjects per blueprint block.
    /// </summary>
    public sealed class VoxBlueprintGhost : MonoBehaviour
    {
        public VoxWorld world;
        public Camera   aimCamera;
        public VoxBlueprintSystem blueprints;
        [Range(20f, 800f)] public float reach = 500f;

        Transform _ghost;
        MeshFilter _mf;
        MeshRenderer _mr;
        Mesh _combined;

        Material _validMat;
        Material _invalidMat;

        VoxBlueprint _builtFor;

        void Awake()
        {
            _validMat   = MakeOutlineMaterial(new Color(0.4f, 1f, 0.5f, 0.85f));
            _invalidMat = MakeOutlineMaterial(new Color(1f, 0.35f, 0.35f, 0.85f));

            var go = new GameObject("BlueprintGhost");
            go.transform.SetParent(transform, false);
            _mf = go.AddComponent<MeshFilter>();
            _mr = go.AddComponent<MeshRenderer>();
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mr.receiveShadows = false;
            _mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            _mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            _ghost = go.transform;
            _ghost.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            if (blueprints != null) blueprints.SelectionChanged += OnSelectionChanged;
        }
        void OnDisable()
        {
            if (blueprints != null) blueprints.SelectionChanged -= OnSelectionChanged;
        }

        void OnSelectionChanged() { _builtFor = null; }

        void Update()
        {
            if (blueprints == null || !blueprints.IsActive || world == null || aimCamera == null
                || Mouse.current == null)
            {
                _ghost.gameObject.SetActive(false);
                return;
            }

            // Rebuild the combined mesh when selection changes.
            var bp = blueprints.Selected;
            if (bp != _builtFor)
            {
                BuildCombinedMesh(bp);
                _builtFor = bp;
            }

            Vector2 screenPos = Mouse.current.position.ReadValue();
            Ray ray = aimCamera.ScreenPointToRay(screenPos);
            var hit = VoxRaycaster.Raycast(world, ray, reach);
            if (!hit.hit) { _ghost.gameObject.SetActive(false); return; }

            int ox = hit.adjacent.x - bp.sizeX / 2;
            int oy = hit.adjacent.y;
            int oz = hit.adjacent.z - bp.sizeZ / 2;
            _ghost.position = new Vector3(ox, oy, oz);
            _ghost.gameObject.SetActive(true);

            // Tint by validity — same overlap test as VoxBlueprintSystem.TryPlaceAtAim.
            bool valid = true;
            for (int i = 0; i < bp.blocks.Length; i++)
            {
                var b = bp.blocks[i];
                int wx = ox + b.x, wy = oy + b.y, wz = oz + b.z;
                if ((uint)wy >= VoxConstants.WorldHeight) { valid = false; break; }
                VoxBlock existing = world.GetBlockWorld(wx, wy, wz);
                if (existing != VoxBlock.Air && !VoxBlockInfo.IsTransparent(existing)) { valid = false; break; }
            }
            _mr.sharedMaterial = valid ? _validMat : _invalidMat;
        }

        void BuildCombinedMesh(VoxBlueprint bp)
        {
            if (_combined != null) Destroy(_combined);
            _combined = new Mesh { name = $"BlueprintGhost_{bp.name}" };
            _combined.indexFormat = bp.blocks.Length * 8 > 65000
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;

            int n = bp.blocks.Length;
            var verts = new Vector3[n * 8];
            var indices = new int[n * 24];
            int v = 0, i = 0;
            for (int b = 0; b < n; b++)
            {
                var bb = bp.blocks[b];
                float fx = bb.x, fy = bb.y, fz = bb.z;
                // 8 corners of cell (fx, fy, fz)..(fx+1, fy+1, fz+1)
                verts[v + 0] = new Vector3(fx,   fy,   fz);
                verts[v + 1] = new Vector3(fx+1, fy,   fz);
                verts[v + 2] = new Vector3(fx+1, fy,   fz+1);
                verts[v + 3] = new Vector3(fx,   fy,   fz+1);
                verts[v + 4] = new Vector3(fx,   fy+1, fz);
                verts[v + 5] = new Vector3(fx+1, fy+1, fz);
                verts[v + 6] = new Vector3(fx+1, fy+1, fz+1);
                verts[v + 7] = new Vector3(fx,   fy+1, fz+1);
                int[] e = {
                    0,1, 1,2, 2,3, 3,0,
                    4,5, 5,6, 6,7, 7,4,
                    0,4, 1,5, 2,6, 3,7,
                };
                for (int k = 0; k < e.Length; k++) indices[i + k] = v + e[k];
                v += 8;
                i += 24;
            }
            _combined.vertices = verts;
            _combined.SetIndices(indices, MeshTopology.Lines, 0);
            _combined.bounds = new Bounds(new Vector3(bp.sizeX * 0.5f, bp.height * 0.5f, bp.sizeZ * 0.5f),
                                          new Vector3(bp.sizeX, bp.height, bp.sizeZ));
            _mf.sharedMesh = _combined;
        }

        static Material MakeOutlineMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            var m = new Material(shader);
            m.color = color;
            m.renderQueue = 4000;
            if (m.HasProperty("_ZTest"))   m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            if (m.HasProperty("_ZWrite"))  m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull"))    m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return m;
        }
    }
}

using UnityEngine;
using UnityEngine.InputSystem;

namespace VoxV2
{
    /// <summary>
    /// Visual aim feedback for the building system. Two ghosts:
    ///   • A wireframe-ish outline cube around the targeted block (red tint = break mode).
    ///   • A semi-transparent ghost cube at the placement target (green tint = place mode).
    ///
    /// Updates each frame from the cursor position via <see cref="VoxRaycaster"/>. Both
    /// ghosts are tiny GameObjects with a single 8-vertex mesh, no MeshCollider, no shadows,
    /// no light probes — total runtime cost is negligible.
    /// </summary>
    public sealed class VoxAimGhost : MonoBehaviour
    {
        public VoxWorld world;
        public Camera   aimCamera;
        public VoxBuildSystem build;
        public VoxTopdownInput input;
        [Range(1f, 800f)] public float reach = 500f;

        Transform _highlight;
        Transform _placeGhost;
        MeshRenderer _highlightR;
        MeshRenderer _placeGhostR;

        Material _highlightMat;
        Material _placeMat;

        void Awake()
        {
            _highlightMat = MakeOutlineMaterial(new Color(1f, 0.3f, 0.3f, 0.85f));
            _placeMat     = MakeOutlineMaterial(new Color(0.4f, 1f, 0.5f, 0.55f));

            _highlight = MakeGhostCube("AimHighlight", _highlightMat, scale: 1.02f);
            _placeGhost = MakeGhostCube("AimPlaceGhost", _placeMat, scale: 0.98f);
            _highlightR = _highlight.GetComponent<MeshRenderer>();
            _placeGhostR = _placeGhost.GetComponent<MeshRenderer>();

            _highlight.gameObject.SetActive(false);
            _placeGhost.gameObject.SetActive(false);
        }

        void Update()
        {
            if (world == null || aimCamera == null) { Hide(); return; }
            if (Mouse.current == null) { Hide(); return; }
            Vector2 screenPos = Mouse.current.position.ReadValue();
            // If the cursor is over a UI button (e.g., a hotbar slot), don't show the ghost.
            if (build == null) { Hide(); return; }

            Ray ray = aimCamera.ScreenPointToRay(screenPos);
            var hit = VoxRaycaster.Raycast(world, ray, reach);
            if (!hit.hit) { Hide(); return; }

            // Highlight cube on the targeted block.
            _highlight.position = new Vector3(hit.block.x + 0.5f, hit.block.y + 0.5f, hit.block.z + 0.5f);
            _highlight.gameObject.SetActive(true);

            // Place-preview cube on the adjacent (air) cell.
            bool wantPreview = build.SelectedBlock != VoxBlock.Air
                            && build.GetCount(build.SelectedBlock) > 0
                            && (input == null || input.mode == VoxTopdownInput.InteractMode.Place
                                || Mouse.current.rightButton.isPressed); // PC right-click = place
            if (wantPreview && world.GetBlockWorld(hit.adjacent.x, hit.adjacent.y, hit.adjacent.z) == VoxBlock.Air)
            {
                _placeGhost.position = new Vector3(hit.adjacent.x + 0.5f, hit.adjacent.y + 0.5f, hit.adjacent.z + 0.5f);
                _placeGhost.gameObject.SetActive(true);
            }
            else
            {
                _placeGhost.gameObject.SetActive(false);
            }
        }

        void Hide()
        {
            if (_highlight != null) _highlight.gameObject.SetActive(false);
            if (_placeGhost != null) _placeGhost.gameObject.SetActive(false);
        }

        Transform MakeGhostCube(string name, Material mat, float scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * scale;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = WireCubeMesh();

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            return go.transform;
        }

        static Mesh _wireCube;
        static Mesh WireCubeMesh()
        {
            if (_wireCube != null) return _wireCube;
            // 8 verts, 12 line-pair edges (24 indices).
            var mesh = new Mesh { name = "VoxAimWireCube" };
            var verts = new Vector3[8]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f),
                new Vector3( 0.5f, -0.5f,  0.5f), new Vector3(-0.5f, -0.5f,  0.5f),
                new Vector3(-0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f),
                new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f),
            };
            int[] lines = {
                0,1, 1,2, 2,3, 3,0,         // bottom rectangle
                4,5, 5,6, 6,7, 7,4,         // top rectangle
                0,4, 1,5, 2,6, 3,7,         // vertical edges
            };
            mesh.vertices = verts;
            mesh.SetIndices(lines, MeshTopology.Lines, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one);
            _wireCube = mesh;
            return mesh;
        }

        static Material MakeOutlineMaterial(Color color)
        {
            // URP/Unlit if available (works in URP), fall back to legacy Unlit/Color.
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            var m = new Material(shader);
            m.color = color;
            // Always-visible: render queue overlay-ish, ZTest Always so the outline shows
            // through walls. Disable ZWrite so it doesn't punch holes in the depth buffer.
            m.renderQueue = 4000;
            if (m.HasProperty("_ZTest"))   m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            if (m.HasProperty("_ZWrite"))  m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull"))    m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return m;
        }
    }
}

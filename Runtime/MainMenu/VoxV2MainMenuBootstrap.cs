using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem.UI;

namespace VoxV2
{
    /// <summary>
    /// Bootstrap for the main menu scene. Builds the UI at runtime (no prefabs) and wires
    /// the five primary buttons: Quickplay / Campaign / Multiplayer / Settings / Quit.
    ///
    /// Each button shows / hides a sub-screen panel (Campaign, Quickplay, Multiplayer).
    /// Settings reuses VoxV2SettingsPanelUI by creating a minimal bootstrap host that
    /// owns the perf + look components. Quit just calls Application.Quit().
    ///
    /// Drop this script on an empty GameObject in VoxV2_MainMenu.unity. Optionally
    /// assign a <see cref="campaignMap"/> asset; if null the campaign button is hidden.
    /// </summary>
    public sealed class VoxV2MainMenuBootstrap : MonoBehaviour
    {
        [Header("Content")]
        public VoxV2CampaignMap campaignMap;
        public string matchSceneName = "VoxV2_Match";

        Canvas _canvas;
        GameObject _rootPanel;
        GameObject _campaignPanel;
        GameObject _quickplayPanel;
        GameObject _multiplayerPanel;
        VoxV2CampaignScreen _campaignScreen;
        VoxV2QuickplayScreen _quickplayScreen;
        VoxV2MultiplayerScreen _multiplayerScreen;

        void Awake()
        {
            BuildBackdropScene();   // violet sky + voxel mountain behind the UI
            BuildCanvas();
            EnsureEventSystem();
            BuildRootPanel();
            BuildSubScreens();
            ShowRoot();
        }

        // ── Backdrop: violet sky camera + voxel mountain ──────────────────────────
        // Replaces the old flat dark panel background. A dedicated 3D camera clears
        // to violet and looks at a small voxel mountain at the origin; the UI canvas
        // sits on top with a transparent root panel so the backdrop is visible.
        // No URP volumes / heavy shaders — just primitives.
        void BuildBackdropScene()
        {
            // Camera with the real VoxV2/Sky shader (procedural gradient + sun + clouds,
            // same one match scenes use). Per-camera Skybox component so we don't touch
            // RenderSettings (which would leak into other scenes).
            var camGO = new GameObject("VoxV2_MainMenuCamera", typeof(Camera), typeof(Skybox));
            camGO.transform.SetParent(transform, false);
            camGO.transform.position    = new Vector3(0f, 6f, -14f);
            camGO.transform.rotation    = Quaternion.Euler(8f, 0f, 0f);
            var cam = camGO.GetComponent<Camera>();
            cam.clearFlags     = CameraClearFlags.Skybox;
            cam.fieldOfView    = 50f;
            cam.tag            = "MainCamera";
            camGO.GetComponent<Skybox>().material = MakeVioletSkyboxMaterial();

            // A simple directional light so cubes aren't flat-shaded black.
            var lightGO = new GameObject("VoxV2_MainMenuLight", typeof(Light));
            lightGO.transform.SetParent(transform, false);
            lightGO.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var li = lightGO.GetComponent<Light>();
            li.type      = LightType.Directional;
            li.intensity = 1.0f;
            li.color     = new Color(1.0f, 0.95f, 0.85f);

            // Multi-peak voxel mountain — same algorithm shape VoxWorldGen.PlaceCornerMountain
            // uses (3 peaks, radial foundation falloff, max-of-peak-contributions
            // for the heightmap), but baked into a single Mesh via Mesh.CombineMeshes
            // so the whole mountain ships as ONE MeshFilter / ONE draw call. No
            // 100+ GameObjects, no per-cube overhead. Built once at Awake.
            var rockMat = MakeUnlitMaterial(new Color(0.50f, 0.48f, 0.46f));
            BuildCombinedMountain(transform, rockMat);
        }

        static void BuildCombinedMountain(Transform parent, Material rockMat)
        {
            const int W = 22;           // mountain footprint width in cells
            const float kPeakHeight = 11f;
            int half = W / 2;

            // Three peak centres around the origin: one central + two off-center.
            // Matches the cornerMountainMin/MaxPeakCount range from VoxWorldGen.
            Vector2[] peakCenters = {
                new Vector2( 0f,  0f),
                new Vector2(-3.5f,  2.5f),
                new Vector2( 3.2f, -2.0f),
            };
            float[] peakHeights = { kPeakHeight, kPeakHeight * 0.72f, kPeakHeight * 0.65f };
            float peakReach = 6.5f;

            var cubeMesh = MakeHandBuiltCube();
            var combine = new System.Collections.Generic.List<CombineInstance>(W * W);

            for (int x = -half; x <= half; x++)
            for (int z = -half; z <= half; z++)
            {
                // Foundation falloff (radial, smoothed): contribution caps the height
                // by how far we are from centre.
                float fr = Mathf.Sqrt(x * x + z * z) / half;
                if (fr >= 1f) continue;
                float foundation = 1f - fr * fr;

                // Max contribution across peaks (so peaks merge but don't stack).
                float h = 0f;
                for (int i = 0; i < peakCenters.Length; i++)
                {
                    float px = (x - peakCenters[i].x) / peakReach;
                    float pz = (z - peakCenters[i].y) / peakReach;
                    float d = Mathf.Sqrt(px * px + pz * pz);
                    float contrib = Mathf.Max(0f, 1f - d);
                    float pk = contrib * peakHeights[i];
                    if (pk > h) h = pk;
                }
                int height = Mathf.RoundToInt(h * foundation);
                if (height < 1) continue;

                // One stretched cuboid per column: 1×height×1 cube centred at
                // (x, height/2, z). Bottom rests on y=0.
                combine.Add(new CombineInstance
                {
                    mesh = cubeMesh,
                    transform = Matrix4x4.TRS(
                        new Vector3(x, height * 0.5f, z),
                        Quaternion.identity,
                        new Vector3(1f, height, 1f)),
                });
            }

            var mountainMesh = new Mesh { name = "VoxV2_MainMenuMountainMesh" };
            mountainMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mountainMesh.CombineMeshes(combine.ToArray(), mergeSubMeshes: true, useMatrices: true);
            mountainMesh.RecalculateBounds();
            mountainMesh.RecalculateNormals();

            var go = new GameObject("VoxV2_MainMenuMountain", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mountainMesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = rockMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows    = false;
        }

        // Hand-built 24-vertex cube — same approach VoxRtsUnitProxy uses to avoid
        // the GameObject.CreatePrimitive lifecycle quirks that have bitten us on
        // some platforms (the runtime instantiate-then-destroy ordering).
        static Mesh MakeHandBuiltCube()
        {
            var m = new Mesh { name = "VoxV2_MainMenuCube" };
            var verts = new Vector3[24];
            var norms = new Vector3[24];
            var tris  = new int[36];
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

        static Material MakeUnlitMaterial(Color c)
        {
            // Unlit/Color is bulletproof — present on every platform without URP variant
            // stripping concerns. The menu doesn't need PBR.
            var sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
            return m;
        }

        // Build a runtime VoxV2/Sky material with the bright-pink palette we
        // confirmed looked good earlier (the c1287f1-era VoxV2_Sky_Pink.mat values).
        // Same shader the match scene uses — Bottom → Mid → Top gradient + warm sun
        // + voxel clouds. Falls back to built-in procedural skybox if the VoxV2/Sky
        // shader isn't compiled yet so the menu still renders on a fresh project.
        static Material MakeVioletSkyboxMaterial()
        {
            var sh = Shader.Find("VoxV2/Sky");
            if (sh == null) sh = Shader.Find("Skybox/Procedural");
            if (sh == null) return null;
            var m = new Material(sh) { name = "VoxV2_MainMenuSky_Pink" };

            // Bright-pink gradient: vivid pink at horizon, soft pink-white at top.
            // Matches the colors the user previously approved in VoxV2_Sky_Pink.mat.
            if (m.HasProperty("_BottomColor")) m.SetColor("_BottomColor", new Color(1.00f, 0.55f, 0.85f, 1f));
            if (m.HasProperty("_MidColor"))    m.SetColor("_MidColor",    new Color(1.00f, 0.70f, 0.95f, 1f));
            if (m.HasProperty("_TopColor"))    m.SetColor("_TopColor",    new Color(1.00f, 0.85f, 0.95f, 1f));
            if (m.HasProperty("_GradientPower")) m.SetFloat("_GradientPower", 1.2f);

            // Warm-cream sun pops against the pink without clashing.
            if (m.HasProperty("_SunDirection"))  m.SetVector("_SunDirection",  new Vector4(0.30f, 0.65f, 0.40f, 0f));
            if (m.HasProperty("_SunColor"))      m.SetColor("_SunColor",      new Color(1.00f, 0.95f, 0.80f, 1f));
            if (m.HasProperty("_SunHaloColor"))  m.SetColor("_SunHaloColor",  new Color(1.00f, 0.80f, 0.75f, 1f));

            // Soft pure-white clouds drifting overhead.
            if (m.HasProperty("_CloudsEnable")) m.SetFloat("_CloudsEnable", 1f);
            m.EnableKeyword("_CLOUDS_ON");
            if (m.HasProperty("_CloudColor"))   m.SetColor("_CloudColor", new Color(1.00f, 1.00f, 1.00f, 1f));
            if (m.HasProperty("_CloudDensity")) m.SetFloat("_CloudDensity", 0.62f);
            if (m.HasProperty("_CloudScale"))   m.SetFloat("_CloudScale", 14f);
            if (m.HasProperty("_CloudSpeed"))   m.SetFloat("_CloudSpeed", 0.22f);

            return m;
        }

        void BuildCanvas()
        {
            var canvasGO = new GameObject("VoxV2_MainMenuCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            _canvas = canvasGO.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
        }

        void EnsureEventSystem()
        {
            if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;
            var es = new GameObject("EventSystem",
                typeof(UnityEngine.EventSystems.EventSystem),
                typeof(InputSystemUIInputModule));
            es.transform.SetParent(transform, false);
        }

        void BuildRootPanel()
        {
            // Root is fully transparent — the violet-sky + voxel-mountain backdrop
            // built in BuildBackdropScene shows through. No opaque RootPanel image.
            _rootPanel = MakePanel("RootPanel", _canvas.transform, new Color(0f, 0f, 0f, 0f));
            // Don't catch taps over the empty background; only the actual buttons do.
            _rootPanel.GetComponent<Image>().raycastTarget = false;

            // Title sits at top with a touch of shadow so it's readable over the
            // violet sky regardless of mountain silhouette.
            AddTitle(_rootPanel.transform, "VoxV2", 120, new Vector2(0f, -160f));
            AddTitle(_rootPanel.transform, "the voxel sandbox RTS", 36, new Vector2(0f, -310f));

            // Vertical button column anchored to the BOTTOM half of the screen
            // instead of absolute top-offsets. Stretches to a safe width on narrow
            // displays so buttons never clip off-screen. Spacing keeps everything
            // inside the canvas at the 1080×1920 reference; at portrait mobile
            // (e.g. 720×1280) the ScaleWithScreenSize scaler shrinks them uniformly.
            float btnH = 100f;
            float spacing = 22f;
            // Compute total stack height so we can center vertically in the bottom
            // half. Button count varies (Campaign hidden if no map).
            int count = 4 + (campaignMap != null ? 1 : 0);
            float totalH = count * btnH + (count - 1) * spacing;
            // y0 = top of the stack, anchored from screen center. Place the stack
            // centered around y = -200 (slightly below mid-screen).
            float topY = -200f + totalH * 0.5f;

            int i = 0;
            MakeSafeMenuButton(_rootPanel.transform, "Quickplay",   ButtonY(topY, btnH, spacing, i++), btnH, StartQuickplayDuel);
            if (campaignMap != null)
                MakeSafeMenuButton(_rootPanel.transform, "Campaign", ButtonY(topY, btnH, spacing, i++), btnH, () => Show(_campaignPanel));
            MakeSafeMenuButton(_rootPanel.transform, "Multiplayer", ButtonY(topY, btnH, spacing, i++), btnH, () => Show(_multiplayerPanel));
            MakeSafeMenuButton(_rootPanel.transform, "Settings",    ButtonY(topY, btnH, spacing, i++), btnH, OpenSettings);
            MakeSafeMenuButton(_rootPanel.transform, "Quit",        ButtonY(topY, btnH, spacing, i++), btnH, Quit);
        }

        static float ButtonY(float topY, float btnH, float spacing, int idx)
            => topY - btnH * 0.5f - idx * (btnH + spacing);

        // Like MakeMenuButton but stretches horizontally with a fixed inset so it
        // always fits the screen width — no more "button off-screen on narrow phone".
        // Anchored to vertical center of canvas so positioning is symmetric.
        public static Button MakeSafeMenuButton(Transform parent, string label, float anchoredY,
                                                float height, System.Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            // Stretch horizontally (anchor edges left + right at y=0.5), fixed vertically.
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot     = new Vector2(0.5f, 0.5f);
            // PREVIOUS BUG: setting offsetMin/Max with a HARD-CODED y range
            // (-height/2 .. +height/2) clamped every button to the same screen y.
            // Now we encode anchoredY into the y component of the offset corners so
            // each button gets its own vertical slot.
            //   left/right offsets:   120 / -120  → 120px inset on each side of canvas
            //   top/bottom offsets:   anchoredY ± height/2 → distinct y per button
            rt.offsetMin = new Vector2(120f, anchoredY - height * 0.5f);
            rt.offsetMax = new Vector2(-120f, anchoredY + height * 0.5f);

            var img = go.GetComponent<Image>();
            img.color = new Color(0.20f, 0.55f, 0.85f, 0.95f);

            var labelGO = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(go.transform, false);
            var lrt = (RectTransform)labelGO.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            var t = labelGO.GetComponent<Text>();
            t.text = label;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 48;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.raycastTarget = false;
            // Auto-shrink long labels so they always fit at narrow widths instead of
            // overflowing the button rect.
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow   = VerticalWrapMode.Truncate;

            var btn = go.GetComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        void BuildSubScreens()
        {
            // Quickplay
            _quickplayPanel = MakePanel("QuickplayPanel", _canvas.transform, new Color(0.06f, 0.07f, 0.10f, 1f));
            _quickplayScreen = _quickplayPanel.AddComponent<VoxV2QuickplayScreen>();
            _quickplayScreen.Build(_quickplayPanel.transform, matchSceneName, () => Show(_rootPanel));
            _quickplayPanel.SetActive(false);

            // Campaign
            if (campaignMap != null)
            {
                _campaignPanel = MakePanel("CampaignPanel", _canvas.transform, new Color(0.06f, 0.07f, 0.10f, 1f));
                _campaignScreen = _campaignPanel.AddComponent<VoxV2CampaignScreen>();
                _campaignScreen.Build(_campaignPanel.transform, campaignMap, matchSceneName, () => Show(_rootPanel));
                _campaignPanel.SetActive(false);
            }

            // Multiplayer
            _multiplayerPanel = MakePanel("MultiplayerPanel", _canvas.transform, new Color(0.06f, 0.07f, 0.10f, 1f));
            _multiplayerScreen = _multiplayerPanel.AddComponent<VoxV2MultiplayerScreen>();
            _multiplayerScreen.Build(_multiplayerPanel.transform, matchSceneName, () => Show(_rootPanel));
            _multiplayerPanel.SetActive(false);
        }

        void Show(GameObject panel)
        {
            if (_rootPanel       != null) _rootPanel.SetActive(panel == _rootPanel);
            if (_quickplayPanel  != null) _quickplayPanel.SetActive(panel == _quickplayPanel);
            if (_campaignPanel   != null) _campaignPanel.SetActive(panel == _campaignPanel);
            if (_multiplayerPanel!= null) _multiplayerPanel.SetActive(panel == _multiplayerPanel);
        }

        void ShowRoot() => Show(_rootPanel);

        void OpenSettings()
        {
            // Settings reuses VoxV2SettingsPanelUI. Building a tiny host on demand: it
            // needs a VoxV2PerformanceSettings + VoxV2LookSettings on the SAME GO. We
            // also need to mark this GO as the "look + perf" owner.
            var settingsHostGO = GameObject.Find("VoxV2_MenuSettingsHost");
            if (settingsHostGO == null)
            {
                settingsHostGO = new GameObject("VoxV2_MenuSettingsHost");
                settingsHostGO.transform.SetParent(transform, false);
                var perf = settingsHostGO.AddComponent<VoxV2PerformanceSettings>();
                var look = settingsHostGO.AddComponent<VoxV2LookSettings>();
                var game = settingsHostGO.AddComponent<VoxV2GameSettings>();
                var ui = settingsHostGO.AddComponent<VoxV2SettingsPanelUI>();
                ui.Build(_canvas.transform, perf, look, buildGearButton: true, gameSettings: game);
                ui.Toggle(); // open
            }
            else
            {
                var ui = settingsHostGO.GetComponent<VoxV2SettingsPanelUI>();
                if (ui != null) ui.Toggle();
            }
        }

        void StartQuickplayDuel()
        {
            // Try to load Mode_duel.asset from Resources/Modes. If it doesn't exist
            // (user hasn't run "Create default modes" yet), pass null — VoxV2MatchBootstrap
            // falls back to a runtime-built duel in that case.
            var modes = Resources.LoadAll<VoxRtsMode>("Modes");
            VoxRtsMode duel = null;
            for (int i = 0; i < modes.Length; i++)
                if (modes[i] != null && modes[i].id == "duel") { duel = modes[i]; break; }
            VoxV2MatchLauncher.StartQuickplay(duel, matchSceneName);
        }

        void Quit()
        {
            #if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
            #else
                Application.Quit();
            #endif
        }

        // ── UI helpers ─────────────────────────────────────────────────────────────

        static GameObject MakePanel(string name, Transform parent, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var img = go.GetComponent<Image>();
            img.color = bg;
            img.raycastTarget = true;
            return go;
        }

        static void AddTitle(Transform parent, string text, int size, Vector2 anchoredPos)
        {
            var go = new GameObject("Title_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(900f, size * 1.4f);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.raycastTarget = false;
        }

        public static Button MakeMenuButton(Transform parent, string label, Vector2 anchoredPos,
                                            float height, System.Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(600f, height);
            var img = go.GetComponent<Image>();
            img.color = new Color(0.20f, 0.55f, 0.85f, 0.95f);

            var labelGO = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(go.transform, false);
            var lrt = (RectTransform)labelGO.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            var t = labelGO.GetComponent<Text>();
            t.text = label;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 52;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.raycastTarget = false;

            var btn = go.GetComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }
    }
}

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace VoxV2
{
    public enum VoxInputMode
    {
        Auto,
        Touch,
        Desktop,
    }

    public enum VoxPlayerMode
    {
        Topdown,
        FirstPerson,
    }

    /// <summary>
    /// Scene bootstrap. Drop on an empty GameObject. Reads sibling config components
    /// (<see cref="VoxV2WorldConfig"/>, <see cref="VoxV2GenerationConfig"/>,
    /// <see cref="VoxV2PlayerConfig"/>, <see cref="VoxV2InputConfig"/>) — adds them
    /// automatically with default values if missing — then builds the world, player,
    /// camera, sky, FPS counter and (depending on input mode) the mobile UI.
    /// </summary>
    public sealed class VoxV2Bootstrap : MonoBehaviour
    {
        [Header("Config (auto-populated; right-click → Setup Configs Now to add at edit time)")]
        [Tooltip("World size, seed, water level, world type. Edit on the sibling component.")]
        public VoxV2WorldConfig      worldConfig;
        [Tooltip("Noise scales, tree weights, decoration densities, mountain settings.")]
        public VoxV2GenerationConfig generationConfig;
        [Tooltip("Player mode (Topdown/FPS), camera FOV, walk + jump speeds, zoom range.")]
        public VoxV2PlayerConfig     playerConfig;
        [Tooltip("Input mode (Auto / Touch / Desktop).")]
        public VoxV2InputConfig      inputConfig;

        [Header("In-game settings panel")]
        [Tooltip("Add VoxV2PerformanceSettings + VoxV2LookSettings components, the gear button and the overlay. " +
                 "Turn OFF for a no-overhead bootstrap that matches the original (pre-settings) behaviour: native " +
                 "resolution, uncapped FPS, no shader effect uniforms, no settings panel canvas, original " +
                 "MeshRenderer shadow flags. Use this as an A/B switch if perf regresses.")]
        public bool enableSettingsPanel = true;

        [Header("RTS match layer")]
        [Tooltip("Auto-add VoxV2MatchBootstrap as a sibling so any scene that has VoxV2Bootstrap " +
                 "also gets the RTS layer (teams, barracks, units, mining, building menu, win " +
                 "condition). Turn OFF for pure voxel-sandbox scenes (e.g. VoxV2_Test) where you " +
                 "don't want bases / units spawning.")]
        public bool enableRtsMatch = true;

        VoxV2WorldConfig         _worldCfg;
        VoxV2GenerationConfig    _genCfg;
        VoxV2PlayerConfig        _playerCfg;
        VoxV2InputConfig         _inputCfg;
        VoxV2PerformanceSettings _perfSettings;
        VoxV2LookSettings        _lookSettings;
        VoxV2GameSettings        _gameSettings;
        VoxV2SettingsPanelUI     _settingsPanel;

        /// <summary>Right-click the Bootstrap component → "Setup Configs Now" to add all four
        /// config sub-components in the inspector before play. Otherwise they auto-add in Awake.</summary>
        [ContextMenu("Setup Configs Now")]
        void SetupConfigsNow()
        {
            worldConfig       = GetOrAddConfigEditor<VoxV2WorldConfig>();
            generationConfig  = GetOrAddConfigEditor<VoxV2GenerationConfig>();
            playerConfig      = GetOrAddConfigEditor<VoxV2PlayerConfig>();
            inputConfig       = GetOrAddConfigEditor<VoxV2InputConfig>();
        }

        /// <summary>Right-click → "Clear All Configs" to destroy every sibling config
        /// component so the GameObject is bare except for this script. Useful before
        /// re-running Setup Configs Now to reset all four configs to defaults.</summary>
        [ContextMenu("Clear All Configs")]
        void ClearAllConfigsNow()
        {
            DestroyImmediateSafe(GetComponent<VoxV2WorldConfig>());
            DestroyImmediateSafe(GetComponent<VoxV2GenerationConfig>());
            DestroyImmediateSafe(GetComponent<VoxV2PlayerConfig>());
            DestroyImmediateSafe(GetComponent<VoxV2InputConfig>());
            worldConfig = null;
            generationConfig = null;
            playerConfig = null;
            inputConfig = null;
        }

        static void DestroyImmediateSafe(Component c)
        {
            if (c != null) DestroyImmediate(c);
        }

        T GetOrAddConfigEditor<T>() where T : Component
        {
            var c = GetComponent<T>();
            if (c == null) c = gameObject.AddComponent<T>();
            return c;
        }

        VoxWorld _world;
        VoxCharacterController _fpsController;
        VoxTopdownController   _topController;
        VoxTopdownCamera       _topCam;
        VoxBuildSystem         _build;
        VoxBlueprintSystem     _blueprints;
        Canvas _uiCanvas;
        Camera _fallbackCamera;
        Text   _diagText;
        readonly System.Text.StringBuilder _diag = new System.Text.StringBuilder();

        bool ResolvedIsTouch
        {
            get
            {
                switch (_inputCfg.mode)
                {
                    case VoxInputMode.Touch:   return true;
                    case VoxInputMode.Desktop: return false;
                    default: return Application.isMobilePlatform || Touchscreen.current != null;
                }
            }
        }

        void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 1000;

            // ── Phase 0: configs (no failure path — we always at least add defaults) ──
            _worldCfg     = worldConfig      != null ? worldConfig      : GetOrAddConfig<VoxV2WorldConfig>();
            _genCfg       = generationConfig != null ? generationConfig : GetOrAddConfig<VoxV2GenerationConfig>();
            _playerCfg    = playerConfig     != null ? playerConfig     : GetOrAddConfig<VoxV2PlayerConfig>();
            _inputCfg     = inputConfig      != null ? inputConfig      : GetOrAddConfig<VoxV2InputConfig>();
            if (enableSettingsPanel)
            {
                _perfSettings = GetOrAddConfig<VoxV2PerformanceSettings>();
                _lookSettings = GetOrAddConfig<VoxV2LookSettings>();
                _gameSettings = GetOrAddConfig<VoxV2GameSettings>();
            }
            else
            {
                // Disable any pre-existing settings components so they don't keep applying
                // their saved state when the user A/B-tests with the toggle off.
                var existingPerf = GetComponent<VoxV2PerformanceSettings>();
                if (existingPerf != null) existingPerf.enabled = false;
                var existingLook = GetComponent<VoxV2LookSettings>();
                if (existingLook != null) existingLook.enabled = false;
            }

            // Always added but defaults to OFF — sits dormant until the user drags the
            // main game's VolumeProfile into the inspector and ticks copyMainGameProfile.
            GetOrAddConfig<VoxV2PostProcessProfileCopier>();

            // RTS match layer: auto-add the match bootstrap so any scene that has
            // VoxV2Bootstrap also gets teams / barracks / units / mining / win
            // condition. The match bootstrap waits until Start() (after our Awake builds
            // the world) before doing anything, and is robust to a missing mode SO
            // (creates a runtime default).
            if (enableRtsMatch)
            {
                if (GetComponent<VoxV2MatchBootstrap>() == null)
                    gameObject.AddComponent<VoxV2MatchBootstrap>();
            }

            worldConfig = _worldCfg; generationConfig = _genCfg;
            playerConfig = _playerCfg; inputConfig = _inputCfg;

            // ── Phase 1: ALWAYS bring up a camera + on-screen diagnostic before anything
            // that can fail. If a later phase throws, the user sees a useful error string
            // instead of an opaque gray screen. ──
            BuildFallbackCamera();
            BuildDiagnosticOverlay();
            DiagLog($"VoxV2 boot: {Application.platform}, GfxAPI={SystemInfo.graphicsDeviceType}, GLES={SystemInfo.graphicsDeviceVersion}");

            // ── Phase 2: texture array. Prefer the ASTC-compressed mobile variant when
            // we're on a mobile platform AND that asset exists (run "VoxV2 → Build Block
            // Texture Array (ASTC 6x6 Mobile)" once to produce it). Otherwise use the
            // RGBA32 variant. If both are missing, a runtime-generated solid-color array
            // takes over so the world still renders. ──
            Texture2DArray texArray = null;
            if (Application.isMobilePlatform)
            {
                texArray = Resources.Load<Texture2DArray>("VoxV2BlockArray_ASTC");
                if (texArray != null)
                    DiagLog($"Texture array (ASTC mobile) loaded: {texArray.width}x{texArray.height}, {texArray.depth} slices.");
            }
            if (texArray == null)
            {
                texArray = Resources.Load<Texture2DArray>("VoxV2BlockArray");
                if (texArray != null)
                    DiagLog($"Texture array loaded: {texArray.width}x{texArray.height}, {texArray.depth} slices.");
            }
            if (texArray == null)
            {
                DiagLog("Resources/VoxV2BlockArray(_ASTC) missing — using runtime fallback colors.");
                texArray = BuildFallbackTextureArray();
            }

            // ── Phase 3: each construction step, isolated. ──
            TryStep("BuildSky",      () => BuildSky());
            TryStep("BuildWorld",    () => BuildWorld(texArray));
            TryStep("BuildLighting", () => BuildLighting());
            TryStep("BuildPlayer",   () =>
            {
                if (_playerCfg.mode == VoxPlayerMode.Topdown) BuildTopdownPlayer();
                else                                          BuildFpsPlayer();
            });
            TryStep("BuildUI",       () => BuildUI());
            TryStep("BuildHud",      () => BuildHud());
            if (enableSettingsPanel)
                TryStep("BuildSettingsPanel", () => BuildSettingsPanel());
            TryStep("ApplyInputMode",() => ApplyInputMode());
            TryStep("WorldInit",     () => { if (_world != null) _world.Initialize(); });

            // If a real camera came up at all, kill the fallback. Search by tag to avoid
            // depending on Camera.main (which can return null mid-Awake).
            var allCams = FindObjectsByType<Camera>(FindObjectsSortMode.None);
            bool hasRealCam = false;
            for (int i = 0; i < allCams.Length; i++)
            {
                if (allCams[i] != null && allCams[i] != _fallbackCamera) { hasRealCam = true; break; }
            }
            if (hasRealCam && _fallbackCamera != null)
            {
                _fallbackCamera.enabled = false;
                Destroy(_fallbackCamera.gameObject);
                _fallbackCamera = null;
            }

            // Diagnostic: log where things actually ended up so the user can see if the
            // player spawned underground or off-map.
            if (_topController != null)
                DiagLog($"Player @ {_topController.transform.position}");
            else if (_fpsController != null)
                DiagLog($"FPS Player @ {_fpsController.transform.position}");
            else
                DiagLog("⚠ No player controller created.");
            DiagLog($"Cameras in scene: {FindObjectsByType<Camera>(FindObjectsSortMode.None).Length}");
        }

        void TryStep(string name, System.Action body)
        {
            try { body(); }
            catch (System.Exception ex)
            {
                Debug.LogError($"[VoxV2] {name} failed: {ex}");
                DiagLog($"❌ {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        void DiagLog(string line)
        {
            _diag.AppendLine(line);
            if (_diagText != null) _diagText.text = _diag.ToString();
            Debug.Log("[VoxV2] " + line);
        }

        void BuildFallbackCamera()
        {
            var go = new GameObject("VoxV2_FallbackCamera");
            go.transform.SetParent(transform, false);
            // High up, looking down at world origin — so even if it stays visible due to a
            // failed player-camera spawn, you see the world from a sane vantage instead of
            // from underground. Deliberately NOT tagged "MainCamera" so the real player
            // camera (which IS tagged) wins Camera.main lookup.
            go.transform.position = new Vector3(0f, 200f, -150f);
            go.transform.LookAt(new Vector3(0f, 30f, 0f), Vector3.up);
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.22f, 0.28f);
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 1000f;
            cam.depth = -100; // lowest priority — player camera (depth 0) draws on top.
            _fallbackCamera = cam;
        }

        void BuildDiagnosticOverlay()
        {
            var canvasGO = new GameObject("VoxV2_DiagCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGO.GetComponent<GraphicRaycaster>().enabled = false;

            var labelGO = new GameObject("DiagLabel", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(canvasGO.transform, false);
            var rt = (RectTransform)labelGO.transform;
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(20f, -160f);
            rt.sizeDelta = new Vector2(900f, 1200f);
            var t = labelGO.GetComponent<Text>();
            t.alignment = TextAnchor.UpperLeft;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 28;
            t.color = new Color(1f, 1f, 1f, 0.9f);
            t.raycastTarget = false;
            var outline = labelGO.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.85f);
            outline.effectDistance = new Vector2(2, -2);
            _diagText = t;
        }

        /// <summary>
        /// Generate a 4x4 Texture2DArray with one solid color per block type. Used when
        /// Resources/VoxV2BlockArray.asset isn't shipped (e.g. user built before running
        /// the bake step). The world still renders — just with flat per-block colors.
        /// </summary>
        Texture2DArray BuildFallbackTextureArray()
        {
            int slices = ((int)VoxBlock.Count - 1) * 6;
            var arr = new Texture2DArray(4, 4, slices, TextureFormat.RGBA32, mipChain: true, linear: false);
            arr.filterMode = FilterMode.Point;
            arr.wrapMode = TextureWrapMode.Repeat;
            for (int b = 1; b < (int)VoxBlock.Count; b++)
            {
                Color32 c = FallbackColor((VoxBlock)b);
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = c;
                for (int f = 0; f < 6; f++)
                    arr.SetPixels32(px, (b - 1) * 6 + f, 0);
            }
            arr.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return arr;
        }

        static Color32 FallbackColor(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.Grass:          return new Color32( 90, 170,  60, 255);
                case VoxBlock.Dirt:           return new Color32(140, 100,  60, 255);
                case VoxBlock.Sand:           return new Color32(230, 215, 150, 255);
                case VoxBlock.Rock:           return new Color32(140, 140, 145, 255);
                case VoxBlock.Snow:           return new Color32(240, 245, 250, 255);
                case VoxBlock.Ice:            return new Color32(180, 215, 235, 255);
                case VoxBlock.Water:          return new Color32(110, 150, 220, 200);
                case VoxBlock.TreeTrunk:      return new Color32(100,  70,  40, 255);
                case VoxBlock.BirchTrunk:     return new Color32(220, 215, 200, 255);
                case VoxBlock.Leaves:         return new Color32( 60, 130,  60, 220);
                case VoxBlock.PineLeaves:     return new Color32( 50, 110,  60, 220);
                case VoxBlock.DarkPineLeaves: return new Color32( 30,  75,  40, 220);
                case VoxBlock.PalmTrunk:      return new Color32(125,  90,  55, 255);
                case VoxBlock.PalmLeaves:     return new Color32( 90, 170,  75, 220);
                case VoxBlock.Bush:           return new Color32( 75, 130,  55, 220);
                case VoxBlock.SurfaceRock:    return new Color32(170, 165, 160, 255);
                case VoxBlock.MossStone:      return new Color32(110, 130,  90, 255);
                case VoxBlock.CrackedStone:   return new Color32(160, 155, 150, 255);
                case VoxBlock.RuneCrystal:    return new Color32(200, 100, 220, 200);
                case VoxBlock.SulfurBlock:    return new Color32(230, 215,  90, 255);
                case VoxBlock.MushroomStem:   return new Color32(220, 215, 195, 255);
                case VoxBlock.MushroomCapRed: return new Color32(190,  60,  60, 255);
                case VoxBlock.MushroomCapSpotted: return new Color32(220, 220, 220, 255);
                case VoxBlock.FlowerRed:      return new Color32(220,  90,  90, 220);
                case VoxBlock.FlowerYellow:   return new Color32(240, 215, 100, 220);
                case VoxBlock.FlowerPurple:   return new Color32(180,  90, 200, 220);
                case VoxBlock.BuildingWall:   return new Color32(180, 165, 140, 255);
                case VoxBlock.BuildingRoof:   return new Color32(120,  80,  60, 255);
                case VoxBlock.BuildingDoor:   return new Color32( 90,  60,  40, 255);
                case VoxBlock.BuildingWindow: return new Color32(150, 200, 230, 255);
                default:                      return new Color32(255,   0, 255, 255);
            }
        }

        T GetOrAddConfig<T>() where T : Component
        {
            var c = GetComponent<T>();
            if (c == null) c = gameObject.AddComponent<T>();
            return c;
        }

        // ─── Sky ────────────────────────────────────────────────────────────────────

        void BuildSky()
        {
            // Try the asset-baked VoxV2/Sky material first (survives shader stripping).
            Material skyMat = Resources.Load<Material>("VoxV2_Sky");
            if (skyMat == null)
            {
                // Asset missing — try runtime-creating from the shader.
                var skyShader = Shader.Find("VoxV2/Sky");
                if (skyShader != null) skyMat = new Material(skyShader) { name = "VoxV2_Sky" };
            }
            if (skyMat == null)
            {
                // VoxV2/Sky was stripped from the build. Fall back to Unity's built-in
                // Skybox/Procedural shader, which always ships and gives a passable horizon
                // gradient + sun. Better than no skybox (= camera background color showing).
                var fallbackShader = Shader.Find("Skybox/Procedural");
                if (fallbackShader != null)
                {
                    skyMat = new Material(fallbackShader) { name = "VoxV2_FallbackSky" };
                    skyMat.SetColor("_SkyTint", new Color(0.7f, 0.8f, 0.95f));
                    skyMat.SetColor("_GroundColor", new Color(0.30f, 0.25f, 0.20f));
                    skyMat.SetFloat("_AtmosphereThickness", 1.0f);
                    skyMat.SetFloat("_Exposure", 1.2f);
                    DiagLog("Using fallback Skybox/Procedural (VoxV2/Sky was stripped).");
                }
                else
                {
                    DiagLog("⚠ No skybox shader found — sky will be camera background color.");
                }
            }
            if (skyMat != null) RenderSettings.skybox = skyMat;

            // Original three-light ambient — VoxV2LookSettings.ApplySunTintedAmbient()
            // overrides this later if the user enables the sun-tinted-ambient toggle.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor     = new Color(0.85f, 0.82f, 0.72f);
            RenderSettings.ambientEquatorColor = new Color(0.78f, 0.66f, 0.50f);
            RenderSettings.ambientGroundColor  = new Color(0.32f, 0.27f, 0.22f);

            // Fog OFF by default — heavy fog was hiding the world. Enable via VoxV2LookSettings.
            RenderSettings.fog = false;

            DynamicGI.UpdateEnvironment();
        }

        // ─── World ─────────────────────────────────────────────────────────────────

        void BuildWorld(Texture2DArray texArray)
        {
            var worldGO = new GameObject("VoxWorld");
            worldGO.transform.SetParent(transform, false);
            _world = worldGO.AddComponent<VoxWorld>();
            _world.worldConfig = _worldCfg;
            _world.generationConfig = _genCfg;

            _world.opaqueMaterial = LoadOrCreateMaterial("VoxV2_Opaque", "VoxV2/BlockArray", texArray, false);
            _world.cutoutMaterial = LoadOrCreateMaterial("VoxV2_Cutout", "VoxV2/BlockArray", texArray, true);
            _world.waterMaterial  = LoadOrCreateMaterial("VoxV2_Water",  "VoxV2/Water",      texArray, false);
        }

        Material LoadOrCreateMaterial(string resourceName, string shaderName, Texture2DArray tex, bool cutout)
        {
            var asset = Resources.Load<Material>(resourceName);
            if (asset != null)
            {
                if (asset.GetTexture("_BaseMap") != tex) asset.SetTexture("_BaseMap", tex);
                return asset;
            }
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogError($"[VoxV2] Shader '{shaderName}' not found and no Resources/{resourceName} fallback.");
                return null;
            }
            var m = new Material(shader) { name = resourceName };
            m.SetTexture("_BaseMap", tex);
            if (cutout)
            {
                m.EnableKeyword("_ALPHACUTOUT_ON");
                m.SetFloat("_AlphaCutout", 1f);
                m.renderQueue = 2450;
            }
            return m;
        }

        void BuildLighting()
        {
            var lightGO = new GameObject("DirectionalLight");
            lightGO.transform.rotation = Quaternion.Euler(50f, 30f, 0f);
            var light = lightGO.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.00f, 0.92f, 0.78f);
            light.intensity = 0.35f;
            light.shadows = LightShadows.None;
        }

        // ─── First-Person Player (legacy) ──────────────────────────────────────────

        void BuildFpsPlayer()
        {
            var playerGO = new GameObject("Player");
            playerGO.transform.position = _worldCfg.playerSpawn;
            _fpsController = playerGO.AddComponent<VoxCharacterController>();
            _fpsController.world = _world;
            _fpsController.halfWidth = _playerCfg.halfWidth;
            _fpsController.height = _playerCfg.height;
            _fpsController.eyeHeight = _playerCfg.fpsEyeHeight;
            _fpsController.walkSpeed = _playerCfg.walkSpeed;
            _fpsController.jumpVelocity = _playerCfg.jumpVelocity;
            _fpsController.gravity = _playerCfg.gravity;
            _fpsController.sprintMultiplier = _playerCfg.sprintMultiplier;

            var cameraGO = new GameObject("PlayerCamera");
            cameraGO.transform.SetParent(playerGO.transform, false);
            cameraGO.transform.localPosition = new Vector3(0f, _fpsController.eyeHeight, 0f);
            var cam = cameraGO.AddComponent<Camera>();
            cam.fieldOfView = _playerCfg.fpsFov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 250f;
            cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.78f, 0.95f);
            cam.allowMSAA = false;
            cam.allowHDR = false;
            cameraGO.tag = "MainCamera";
            _fpsController.cameraTransform = cameraGO.transform;
        }

        // ─── Topdown Player ────────────────────────────────────────────────────────

        void BuildTopdownPlayer()
        {
            var playerGO = new GameObject("Player");
            playerGO.transform.position = _worldCfg.playerSpawn;
            _topController = playerGO.AddComponent<VoxTopdownController>();
            _topController.world = _world;
            _topController.halfWidth = _playerCfg.halfWidth;
            _topController.height = _playerCfg.height;
            _topController.walkSpeed = _playerCfg.walkSpeed;
            _topController.jumpVelocity = _playerCfg.jumpVelocity;
            _topController.gravity = _playerCfg.gravity;
            _topController.stepUpHeight = _playerCfg.stepUpHeight;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(visual.GetComponent<Collider>());
            visual.transform.SetParent(playerGO.transform, false);
            visual.transform.localPosition = new Vector3(0f, _topController.height * 0.5f, 0f);
            visual.transform.localScale = new Vector3(_topController.halfWidth * 2f, _topController.height * 0.5f, _topController.halfWidth * 2f);
            visual.name = "PlayerVisual";
            var rend = visual.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                // Try multiple known shaders in order. URP/Lit always ships in URP builds.
                // If all fail, leave the default material assigned by CreatePrimitive — better
                // a pink magenta capsule than an invisible one.
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Unlit/Color");
                if (sh != null)
                {
                    var mat = new Material(sh);
                    mat.color = new Color(0.30f, 0.55f, 0.95f);
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.30f, 0.55f, 0.95f));
                    rend.sharedMaterial = mat;
                }
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            var cameraGO = new GameObject("PlayerCamera");
            cameraGO.transform.SetParent(transform, false);
            var cam = cameraGO.AddComponent<Camera>();
            cam.fieldOfView = _playerCfg.fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 300f;
            cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.78f, 0.95f);
            cam.allowMSAA = false;
            cam.allowHDR = false;
            cameraGO.tag = "MainCamera";

            _topCam = cameraGO.AddComponent<VoxTopdownCamera>();
            _topCam.target = playerGO.transform;
            // Derive distance + pitch from the legacy "offset" so existing config values still
            // produce the same starting camera. offset.y = height above target, -offset.z = behind.
            Vector3 cfgOffset = _playerCfg.offset;
            float behind = Mathf.Abs(cfgOffset.z);
            _topCam.distance     = Mathf.Max(1f, new Vector2(behind, cfgOffset.y).magnitude);
            _topCam.pitchDegrees = Mathf.Atan2(Mathf.Max(0f, cfgOffset.y), Mathf.Max(0.001f, behind)) * Mathf.Rad2Deg;
            _topCam.fov          = _playerCfg.fov;
            _topCam.followLerp   = _playerCfg.followLerp;
            _topCam.zoomStep     = _playerCfg.zoomStep;
            _topCam.zoomSmoothTime = _playerCfg.zoomSmoothTime;
            _topCam.minZoom      = _playerCfg.minZoom;
            _topCam.maxZoom      = _playerCfg.maxZoom;
            _topCam.minPitch     = _playerCfg.minPitch;
            _topCam.maxPitch     = _playerCfg.maxPitch;
            // Sync internal smooth-damp targets to the values we just set so the camera doesn't
            // animate back to its Awake-time defaults.
            _topCam.Snap();

            // Minecraft-style blocky skin lives on its OWN GameObject (not parented to
            // the player) so it can SmoothDamp position without inheriting FixedUpdate
            // jitter. The original capsule is hidden by the skin once it's built.
            var skinGO = new GameObject("PlayerSkin");
            skinGO.transform.position = playerGO.transform.position;
            var skin = skinGO.AddComponent<VoxPlayerSkinController>();
            skin.controller = _topController;
            skin.cameraTransform = cameraGO.transform;
            skin.hideOnBuild = visual;

            _build = playerGO.AddComponent<VoxBuildSystem>();
            _build.world = _world;
            _build.aimCamera = cam;
            // Pickaxe visual + swing animation hooked into OnBlockBroken — show in
            // every scene (sandbox, match). Primitive cubes; ~zero perf cost.
            var pickaxe = playerGO.AddComponent<VoxPlayerPickaxe>();
            pickaxe.buildSystem = _build;

            // Combat: the player swings at enemy units that come within range. In
            // sandbox there are no enemy units so the component idles cheaply.
            playerGO.AddComponent<VoxPlayerCombat>();
            // Seed the entire default hotbar so RMB single-block placement works on the
            // selected slot from the very first click (otherwise SelectedBlock=Grass with
            // count=0 silently fails on RMB and the destruction/build test feels broken).
            foreach (var hb in _build.hotbar) _build.AddCount(hb, 64);
            // Seed the building-block inventory so the palette has something to stamp.
            _build.AddCount(VoxBlock.BuildingWall, 256);
            _build.AddCount(VoxBlock.BuildingRoof, 128);
            _build.AddCount(VoxBlock.BuildingDoor, 16);
            _build.AddCount(VoxBlock.BuildingWindow, 16);

            // Blueprint system — multi-block building stamper. Active when a palette slot
            // is selected; redirects LMB/tap from the single-block builder to whole-structure
            // placement.
            _blueprints = playerGO.AddComponent<VoxBlueprintSystem>();
            _blueprints.world = _world;
            _blueprints.aimCamera = cam;

            var inputDriver = playerGO.AddComponent<VoxTopdownInput>();
            inputDriver.controller = _topController;
            inputDriver.camera = _topCam;
            inputDriver.build = _build;
            inputDriver.blueprints = _blueprints;

            // Single-block aim ghost: highlight + place-preview cube.
            var ghostGO = new GameObject("AimGhost");
            ghostGO.transform.SetParent(playerGO.transform, false);
            var ghost = ghostGO.AddComponent<VoxAimGhost>();
            ghost.world = _world;
            ghost.aimCamera = cam;
            ghost.build = _build;
            ghost.input = inputDriver;

            // Blueprint footprint ghost: shows the whole multi-block structure outline in
            // green/red while a blueprint is selected.
            var bpGhostGO = new GameObject("BlueprintGhost");
            bpGhostGO.transform.SetParent(playerGO.transform, false);
            var bpGhost = bpGhostGO.AddComponent<VoxBlueprintGhost>();
            bpGhost.world = _world;
            bpGhost.aimCamera = cam;
            bpGhost.blueprints = _blueprints;
        }

        // ─── UI ────────────────────────────────────────────────────────────────────

        void BuildUI()
        {
            var canvasGO = new GameObject("VoxV2_UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            _uiCanvas = canvasGO.GetComponent<Canvas>();
            _uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _uiCanvas.sortingOrder = 100;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;

            if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var es = new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }

            if (_playerCfg.mode == VoxPlayerMode.Topdown) BuildTopdownUI(canvasGO.transform);
            else                                          BuildFpsUI(canvasGO.transform);
        }

        void BuildTopdownUI(Transform canvasRoot)
        {
            var joyBase = MakeCircleImage(canvasRoot, "JoystickBase", 220f, new Color(1f, 1f, 1f, 0.18f));
            joyBase.gameObject.SetActive(false);
            joyBase.GetComponent<Image>().raycastTarget = false;
            var joyKnob = MakeCircleImage(joyBase.transform, "JoystickKnob", 90f, new Color(1f, 1f, 1f, 0.55f));
            joyKnob.GetComponent<Image>().raycastTarget = false;

            var jumpHB = MakeHoldButton(canvasRoot, "JumpButton", 180f, "JUMP", new Vector2(-50f, 50f));
            // BREAK button: kept on desktop / editor for sandbox testing, hidden on
            // mobile entirely. In mobile match the player chops via proximity mining;
            // in mobile sandbox they default to break-mode (no toggle needed).
            var modeHB = MakeHoldButton(canvasRoot, "ModeButton", 140f, "BREAK", new Vector2(-50f, 260f));
            if (Application.isMobilePlatform
                || UnityEngine.InputSystem.Touchscreen.current != null)
            {
                modeHB.gameObject.SetActive(false);
            }
            var zoomSlider = BuildZoomSlider(canvasRoot);

            var hotbarGO = new GameObject("HotbarRoot", typeof(RectTransform));
            hotbarGO.transform.SetParent(canvasRoot, false);
            var hotbarRT = (RectTransform)hotbarGO.transform;
            hotbarRT.anchorMin = hotbarRT.anchorMax = new Vector2(0.5f, 0f);
            hotbarRT.pivot = new Vector2(0.5f, 0f);
            hotbarRT.anchoredPosition = Vector2.zero;
            hotbarRT.sizeDelta = Vector2.zero;
            var hotbar = hotbarGO.AddComponent<VoxHotbarUI>();
            hotbar.build = _build;
            hotbar.parent = hotbarRT;

            // Building palette across the top of the screen — tap a slot to select that
            // blueprint, tap the same slot or RMB / Esc to cancel. While selected, LMB / tap
            // stamps the whole structure into the world.
            var paletteGO = new GameObject("BlueprintPaletteRoot", typeof(RectTransform));
            paletteGO.transform.SetParent(canvasRoot, false);
            var paletteRT = (RectTransform)paletteGO.transform;
            paletteRT.anchorMin = paletteRT.anchorMax = new Vector2(0.5f, 1f);
            paletteRT.pivot = new Vector2(0.5f, 1f);
            paletteRT.anchoredPosition = Vector2.zero;
            paletteRT.sizeDelta = Vector2.zero;
            var palette = paletteGO.AddComponent<VoxBlueprintPaletteUI>();
            palette.blueprints = _blueprints;
            palette.parent = paletteRT;

            var driver = _topController.GetComponent<VoxTopdownInput>();
            if (driver != null)
            {
                driver.joystickBase = joyBase;
                driver.joystickKnob = joyKnob;
                driver.jumpButton = jumpHB;
                driver.modeToggleButton = modeHB;
                driver.zoomSliderRect = zoomSlider;
            }
        }

        // Vertical zoom slider down the right edge. Drag the handle up = camera farther, down = closer.
        // Created on every touch session; PC mode just hides the canvas via ApplyInputMode.
        RectTransform BuildZoomSlider(Transform canvasRoot)
        {
            var sliderGO = new GameObject("ZoomSlider", typeof(RectTransform), typeof(Image), typeof(Slider));
            sliderGO.transform.SetParent(canvasRoot, false);
            var sliderRT = (RectTransform)sliderGO.transform;
            sliderRT.anchorMin = new Vector2(1f, 0.5f);
            sliderRT.anchorMax = new Vector2(1f, 0.5f);
            sliderRT.pivot     = new Vector2(1f, 0.5f);
            sliderRT.anchoredPosition = new Vector2(-40f, 100f);
            sliderRT.sizeDelta = new Vector2(70f, 900f);

            var bgImg = sliderGO.GetComponent<Image>();
            bgImg.color = new Color(0f, 0f, 0f, 0.45f);
            bgImg.raycastTarget = true;

            var handleAreaGO = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleAreaGO.transform.SetParent(sliderGO.transform, false);
            var handleAreaRT = (RectTransform)handleAreaGO.transform;
            handleAreaRT.anchorMin = new Vector2(0f, 0f);
            handleAreaRT.anchorMax = new Vector2(1f, 1f);
            handleAreaRT.offsetMin = new Vector2(0f, 35f);
            handleAreaRT.offsetMax = new Vector2(0f, -35f);

            var handleGO = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGO.transform.SetParent(handleAreaGO.transform, false);
            var handleRT = (RectTransform)handleGO.transform;
            handleRT.anchorMin = new Vector2(0f, 0.5f);
            handleRT.anchorMax = new Vector2(1f, 0.5f);
            handleRT.sizeDelta = new Vector2(0f, 80f);
            var handleImg = handleGO.GetComponent<Image>();
            handleImg.color = new Color(1f, 1f, 1f, 0.9f);
            handleImg.sprite = MakeCircleSprite();
            handleImg.raycastTarget = true;

            // Tiny "+" / "-" labels at the ends so it's obvious which way is far/close.
            AddCornerGlyph(sliderRT, "+",  new Vector2(0.5f, 1f), new Vector2(0f, -28f));
            AddCornerGlyph(sliderRT, "-",  new Vector2(0.5f, 0f), new Vector2(0f,  28f));

            var slider = sliderGO.GetComponent<Slider>();
            slider.direction = Slider.Direction.BottomToTop;
            slider.targetGraphic = handleImg;
            slider.handleRect = handleRT;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value    = 0.5f;

            var bridge = sliderGO.AddComponent<VoxZoomSlider>();
            bridge.slider = slider;
            bridge.cam    = _topCam;

            return sliderRT;
        }

        static void AddCornerGlyph(RectTransform parent, string text, Vector2 anchor, Vector2 offset)
        {
            var go = new GameObject("Glyph_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = offset;
            rt.sizeDelta = new Vector2(60f, 50f);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 44;
            t.fontStyle = FontStyle.Bold;
            t.color = new Color(1f, 1f, 1f, 0.9f);
            t.raycastTarget = false;
        }

        void BuildFpsUI(Transform canvasRoot)
        {
            var joyBase = MakeCircleImage(canvasRoot, "JoystickBase", 220f, new Color(1f, 1f, 1f, 0.18f));
            joyBase.gameObject.SetActive(false);
            joyBase.GetComponent<Image>().raycastTarget = false;
            var joyKnob = MakeCircleImage(joyBase.transform, "JoystickKnob", 90f, new Color(1f, 1f, 1f, 0.55f));
            joyKnob.GetComponent<Image>().raycastTarget = false;

            var jumpHB    = MakeHoldButton(canvasRoot, "JumpButton",    180f, "JUMP",   new Vector2(-50f,  50f));
            var flyHB     = MakeHoldButton(canvasRoot, "FlyButton",     140f, "FLY",    new Vector2(-50f,  260f));
            var sprintHB  = MakeHoldButton(canvasRoot, "SprintButton",  140f, "RUN",    new Vector2(-260f, 80f));
            var flyDownHB = MakeHoldButton(canvasRoot, "FlyDownButton", 140f, "FLY ↓", new Vector2(-260f, 260f));
            var flyUpHB   = MakeHoldButton(canvasRoot, "FlyUpButton",   140f, "FLY ↑", new Vector2(-260f, 440f));

            var input = canvasRoot.gameObject.AddComponent<VoxMobileInput>();
            input.controller    = _fpsController;
            input.joystickBase  = joyBase;
            input.joystickKnob  = joyKnob;
            input.jumpButton    = jumpHB;
            input.sprintButton  = sprintHB;
            input.flyButton     = flyHB;
            input.flyUpButton   = flyUpHB;
            input.flyDownButton = flyDownHB;
        }

        VoxHoldButton MakeHoldButton(Transform parent, string name, float diameter, string label, Vector2 anchoredPos)
        {
            var rt = MakeCircleImage(parent, name, diameter, new Color(1f, 1f, 1f, 0.55f));
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = anchoredPos;
            AddLabel(rt, label);
            return rt.gameObject.AddComponent<VoxHoldButton>();
        }

        // ─── HUD (always visible) ──────────────────────────────────────────────────

        void BuildHud()
        {
            var hudGO = new GameObject("VoxV2_HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            hudGO.transform.SetParent(transform, false);
            var canvas = hudGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            var scaler = hudGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            hudGO.GetComponent<GraphicRaycaster>().enabled = false;

            var labelGO = new GameObject("FpsLabel", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(hudGO.transform, false);
            var rt = (RectTransform)labelGO.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-30f, -30f);
            rt.sizeDelta = new Vector2(420f, 130f);

            var t = labelGO.GetComponent<Text>();
            t.text = "— FPS";
            t.alignment = TextAnchor.MiddleRight;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 84;
            t.fontStyle = FontStyle.Bold;
            t.color = new Color(0.55f, 1f, 0.55f);
            t.raycastTarget = false;
            var outline = labelGO.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(3f, -3f);

            var counter = hudGO.AddComponent<VoxFpsCounter>();
            counter.label = t;
        }

        // ─── In-game settings panel ────────────────────────────────────────────────

        void BuildSettingsPanel()
        {
            // Dedicated canvas (sortingOrder 250) so the gear button + overlay sit above
            // the gameplay UI (100) and HUD (200) but below the diag overlay (1000). Has its
            // own GraphicRaycaster so clicks work regardless of whether the gameplay UI
            // canvas is active (mobile) or hidden (desktop).
            var canvasGO = new GameObject("VoxV2_SettingsCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 250;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;

            // Ensure an EventSystem exists; BuildUI creates one in touch mode but not in
            // desktop mode — without it, no button on any canvas receives clicks.
            if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var es = new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }

            var panelHost = new GameObject("VoxV2_SettingsHost").AddComponent<VoxV2SettingsPanelUI>();
            panelHost.transform.SetParent(canvasGO.transform, false);
            // No auto-gear button: the pause menu provides the top-left ≡ entry point
            // and forwards to the settings panel via its Settings button.
            panelHost.Build(canvasGO.transform, _perfSettings, _lookSettings, buildGearButton: false, gameSettings: _gameSettings);
            CollectPlayerInputBehaviours(panelHost);
            _settingsPanel = panelHost;

            // Pause menu: owns the ≡ button + the Resume/Settings/Exit overlay. Reads
            // input mode from the input config — Multiplayer mode (when we ship it) won't
            // freeze Time.timeScale.
            var pauseHost = new GameObject("VoxV2_PauseHost").AddComponent<VoxV2PauseMenuUI>();
            pauseHost.transform.SetParent(canvasGO.transform, false);
            // Single-player by default. When multiplayer lands, set bool below from the
            // active VoxRtsMode / VoxV2MatchLauncher.Source.
            bool isMultiplayer = VoxV2MatchLauncher.Source == VoxV2MatchLauncher.MatchSource.Multiplayer;
            pauseHost.Build(canvasGO.transform, panelHost, isMultiplayer);
            CollectPauseAndSettingsBehaviours(panelHost, pauseHost);
        }

        void CollectPlayerInputBehaviours(VoxV2SettingsPanelUI panel)
        {
            if (_topController != null)
            {
                var input = _topController.GetComponent<VoxTopdownInput>();
                if (input != null) panel.playerInputBehaviours.Add(input);
                if (_build != null) panel.playerInputBehaviours.Add(_build);
                if (_blueprints != null) panel.playerInputBehaviours.Add(_blueprints);
            }
            if (_fpsController != null)
            {
                panel.playerInputBehaviours.Add(_fpsController);
                var fpsInput = _fpsController.GetComponent<VoxMobileInput>();
                if (fpsInput != null) panel.playerInputBehaviours.Add(fpsInput);
            }
        }

        void CollectPauseAndSettingsBehaviours(VoxV2SettingsPanelUI panel, VoxV2PauseMenuUI pause)
        {
            // Pause menu doesn't need a list of behaviours — Time.timeScale=0 handles
            // the SP freeze. But the settings panel still needs the input list so that
            // dragging sliders inside settings doesn't move the player. Already wired
            // above; this method exists for clarity / future expansion.
            _ = pause;
            _ = panel;
        }

        void ApplyInputMode()
        {
            bool isTouch = ResolvedIsTouch;
            if (_uiCanvas != null) _uiCanvas.enabled = isTouch;

            if (isTouch) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            else
            {
                if (_playerCfg.mode == VoxPlayerMode.Topdown)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                else
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
            }
        }

        void Update()
        {
            if (!ResolvedIsTouch && _playerCfg.mode == VoxPlayerMode.FirstPerson
                && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        // ─── UI helpers ────────────────────────────────────────────────────────────

        static RectTransform MakeCircleImage(Transform parent, string name, float diameter, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(diameter, diameter);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.sprite = MakeCircleSprite();
            img.raycastTarget = true;
            return rt;
        }

        static Sprite _cachedCircle;
        static Sprite MakeCircleSprite()
        {
            if (_cachedCircle != null) return _cachedCircle;
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            var px = new Color32[N * N];
            float r = N * 0.5f - 0.5f;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = x - r, dy = y - r;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * (1f - Mathf.Clamp01(d - r + 1f))), 0, 255);
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply();
            _cachedCircle = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
            return _cachedCircle;
        }

        static void AddLabel(RectTransform parent, string text)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = new Color(0.05f, 0.05f, 0.08f, 0.95f);
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 36;
            t.raycastTarget = false;
        }
    }
}

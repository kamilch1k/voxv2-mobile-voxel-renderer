using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace VoxV2
{
    /// <summary>
    /// Runtime toggles for every "make it look nicer" knob. Owns a runtime
    /// <see cref="Volume"/> + <see cref="VolumeProfile"/> for post-FX (bloom, tonemap,
    /// color adjustments). Hands material-property toggles to the chunk + water shaders.
    ///
    /// Defaults: most things OFF. Only the subtle effects (grass tint, water animation,
    /// sun-tinted ambient) are ON at low strength so the world doesn't look identical to
    /// before — but never aggressive enough to be "too much" the way the previous
    /// always-on fog was.
    /// </summary>
    public sealed class VoxV2LookSettings : MonoBehaviour
    {
        [Header("Fog")]
        public bool fog = false;
        [Range(0f, 0.05f)] public float fogDensity = 0.005f;
        public Color fogColor = new Color(0.62f, 0.74f, 0.88f);

        [Header("Ambient lighting")]
        [Tooltip("Mix the ambient sky/equator colors based on the sun's altitude — warm at low sun, cool at high.")]
        public bool sunTintedAmbient = true;

        [Header("Chunk shader effects")]
        [Tooltip("Per-vertex world-XZ noise tint on grass blocks only. Breaks the grid pattern.")]
        public bool grassTint = true;
        [Range(0f, 0.5f)] public float grassTintStrength = 0.12f;

        [Tooltip("Foliage (leaves / bushes / flowers) sways gently in the wind.")]
        public bool windSway = false;
        [Range(0f, 0.2f)] public float windAmplitude = 0.04f;
        [Range(0f, 4f)]   public float windSpeed     = 1.5f;

        [Header("Lighting on chunks")]
        [Tooltip("Brightness multiplier on the baked per-face light. >1 = washed out and lifted, <1 = darker.")]
        [Range(0.3f, 2.5f)] public float mainLightStrength = 1.0f;

        [Tooltip("How dark shadowed pixels go (1 = no darkening, 0.45 = ~half brightness in shadow).")]
        [Range(0.1f, 1f)] public float shadowFloor = 0.45f;

        [Tooltip("Directional sun light intensity (the Light component).")]
        [Range(0f, 3f)] public float sunIntensity = 0.35f;
        public Color sunColor = new Color(1.00f, 0.92f, 0.78f);

        [Header("Sun halo / cheap god rays")]
        [Tooltip("Per-fragment sun-direction halo. Adds a warm glow where you look toward the sun. Cheap fragment math, not true volumetric.")]
        public bool godRays = false;
        [Range(0f, 1f)] public float godRaysStrength = 0.35f;
        [Range(1f, 32f)] public float godRaysSharpness = 8f;
        public Color godRaysColor = new Color(1.0f, 0.85f, 0.55f);

        [Header("Water")]
        public bool waterAnim = true;
        // Wave amplitude default is 0. Vertex Y wave on greedy-merged water quads of
        // different sizes produces visible seams along their shared edges (corners
        // align but linear interpolation across each quad's surface diverges). UV
        // scroll happens regardless of amplitude, so water still animates visually
        // with amplitude=0. Player can re-enable wave from the settings panel —
        // looks fine on small, uniform pools but seams up on big water bodies.
        [Range(0f, 0.2f)] public float waterWaveAmplitude = 0f;
        [Range(0f, 4f)]   public float waterWaveSpeed     = 1.2f;

        [Header("Post-processing (URP Volume)")]
        public bool bloom = false;
        [Range(0f, 2f)] public float bloomIntensity = 0.4f;
        [Range(0f, 1.5f)] public float bloomThreshold = 0.9f;

        public bool tonemapping = false;
        public bool colorGrade = false;
        [Range(-100f, 100f)] public float warmth = 0f;
        [Range(-100f, 100f)] public float saturation = 0f;
        [Range(-2f, 2f)] public float exposure = 0f;

        // (SSAO removed — required a URP renderer-feature edit that can't be toggled at
        // runtime without unsafe internal access. God rays is now a real per-fragment
        // effect in the chunk shader, see godRays/godRaysStrength above.)

        [Header("Shadows from sun")]
        [Tooltip("Enable soft shadows from the sun. Requires the chunk shader's ShadowCaster pass (already present) and the directional light to have shadows=Soft (handled here).")]
        public bool sunShadows = false;
        [Range(0f, 1f)] public float shadowStrength = 0.75f;

        // Runtime volume & overrides we own.
        Volume _volume;
        VolumeProfile _profile;
        Bloom _bloom;
        Tonemapping _tonemap;
        ColorAdjustments _color;
        WhiteBalance _whiteBalance;

        // Cached materials so we can flip uniforms without scene traversal.
        Material _opaqueMat, _cutoutMat, _waterMat;

        const string kPrefKey = "VoxV2.LookSettings";

        void Awake()
        {
            Load();
        }

        void Start()
        {
            // Volume creation is deferred to the first PostFX toggle (see EnsureVolume).
            CacheMaterials();
            ApplyAll();
        }

        public void Load()
        {
            string s = PlayerPrefs.GetString(kPrefKey, "");
            if (!string.IsNullOrEmpty(s))
            {
                try { JsonUtility.FromJsonOverwrite(s, this); }
                catch { /* corrupted prefs — fall back to defaults */ }
            }
        }

        public void Save()
        {
            PlayerPrefs.SetString(kPrefKey, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public void ResetToDefaults()
        {
            PlayerPrefs.DeleteKey(kPrefKey);
            // Mirror the field declarations.
            fog = false;
            fogDensity = 0.005f;
            fogColor = new Color(0.62f, 0.74f, 0.88f);
            sunTintedAmbient = true;
            grassTint = true;
            grassTintStrength = 0.12f;
            windSway = false;
            windAmplitude = 0.04f;
            windSpeed = 1.5f;
            mainLightStrength = 1.0f;
            shadowFloor = 0.45f;
            sunIntensity = 0.35f;
            sunColor = new Color(1.00f, 0.92f, 0.78f);
            godRays = false;
            godRaysStrength = 0.35f;
            godRaysSharpness = 8f;
            godRaysColor = new Color(1.0f, 0.85f, 0.55f);
            waterAnim = true;
            waterWaveAmplitude = 0f;
            waterWaveSpeed = 1.2f;
            bloom = false;
            bloomIntensity = 0.4f;
            bloomThreshold = 0.9f;
            tonemapping = false;
            colorGrade = false;
            warmth = 0f;
            saturation = 0f;
            exposure = 0f;
            sunShadows = false;
            shadowStrength = 0.75f;
            ApplyAll();
        }

        void OnDestroy()
        {
            if (_volume != null) Destroy(_volume.gameObject);
        }

        public void ApplyAll()
        {
            ApplyFog();
            ApplyAmbient();
            ApplyShaderToggles();
            ApplyWater();
            ApplyPostFX();
            ApplySun();
        }

        // ── Fog ────────────────────────────────────────────────────────────────────
        public void ApplyFog()
        {
            RenderSettings.fog = fog;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = Mathf.Clamp(fogDensity, 0f, 0.05f);
            Save();
        }

        // ── Ambient ─────────────────────────────────────────────────────────────────
        static readonly Color kAmbientNoonSky   = new Color(0.72f, 0.78f, 0.92f);
        static readonly Color kAmbientNoonEq    = new Color(0.60f, 0.62f, 0.65f);
        static readonly Color kAmbientSunsetSky = new Color(1.00f, 0.78f, 0.55f);
        static readonly Color kAmbientSunsetEq  = new Color(0.82f, 0.56f, 0.42f);
        static readonly Color kAmbientGround    = new Color(0.30f, 0.26f, 0.22f);
        // Original three-light ambient from VoxV2Bootstrap.BuildSky — used when sunTintedAmbient is OFF.
        static readonly Color kNeutralSky       = new Color(0.85f, 0.82f, 0.72f);
        static readonly Color kNeutralEq        = new Color(0.78f, 0.66f, 0.50f);
        static readonly Color kNeutralGround    = new Color(0.32f, 0.27f, 0.22f);

        public void ApplyAmbient()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            if (!sunTintedAmbient)
            {
                RenderSettings.ambientSkyColor     = kNeutralSky;
                RenderSettings.ambientEquatorColor = kNeutralEq;
                RenderSettings.ambientGroundColor  = kNeutralGround;
                DynamicGI.UpdateEnvironment();
                Save();
                return;
            }

            float sunUp = 0.7f;
            var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    Vector3 sunDir = -lights[i].transform.forward;
                    sunUp = Mathf.Clamp01(sunDir.y);
                    break;
                }
            }
            float t = Mathf.SmoothStep(0f, 1f, sunUp);
            RenderSettings.ambientSkyColor     = Color.Lerp(kAmbientSunsetSky, kAmbientNoonSky, t);
            RenderSettings.ambientEquatorColor = Color.Lerp(kAmbientSunsetEq,  kAmbientNoonEq,  t);
            RenderSettings.ambientGroundColor  = kAmbientGround;
            DynamicGI.UpdateEnvironment();
            Save();
        }

        // ── Material uniforms (grass tint, wind sway) ─────────────────────────────
        public void ApplyShaderToggles()
        {
            if (_opaqueMat != null) SetChunkUniforms(_opaqueMat);
            if (_cutoutMat != null) SetChunkUniforms(_cutoutMat);
            Save();
        }

        void SetChunkUniforms(Material m)
        {
            // Effect keywords — flipping these compiles the matching feature in/out of
            // the shader on the fly, so the fragment shader truly costs nothing for
            // disabled effects (vs. just multiplying by 0).
            SetKeyword(m, "_GRASSTINT_ON",       grassTint);
            SetKeyword(m, "_WINDSWAY_ON",        windSway);
            SetKeyword(m, "_GODRAYS_ON",         godRays);
            SetKeyword(m, "_RECEIVE_SHADOWS_ON", sunShadows);

            m.SetFloat("_GrassTintStrength", grassTintStrength);
            m.SetFloat("_WindAmplitude",     windAmplitude);
            m.SetFloat("_WindSpeed",         windSpeed);
            m.SetFloat("_MainLightStrength", mainLightStrength);
            m.SetFloat("_ShadowStrength",    shadowStrength);
            m.SetFloat("_ShadowFloor",       shadowFloor);
            m.SetFloat("_GodRaysStrength",   godRaysStrength);
            m.SetFloat("_GodRaysSharpness",  godRaysSharpness);
            m.SetColor("_GodRaysColor",      godRaysColor);
        }

        static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword);
            else    m.DisableKeyword(keyword);
        }

        // ── Water ──────────────────────────────────────────────────────────────────
        public void ApplyWater()
        {
            if (_waterMat == null) return;
            _waterMat.SetFloat("_WaveAmplitude", waterAnim ? waterWaveAmplitude : 0f);
            _waterMat.SetFloat("_WaveSpeed",     waterWaveSpeed);
            Save();
        }

        // ── Post-FX (URP Volume) ───────────────────────────────────────────────────
        // The Volume + Profile are created lazily on the first PostFX toggle ON, NOT in
        // Start. Why: just enabling renderPostProcessing on the camera adds a fullscreen
        // blit pass (~0.5-1.5 ms on mobile GPUs) even when no override is active. Keeping
        // the Volume absent + renderPostProcessing OFF until the user actually wants bloom
        // / tonemap / color grading preserves the original perf budget.

        void EnsureVolume()
        {
            if (_volume != null) return;
            var volGO = new GameObject("VoxV2_PostFX_Volume");
            volGO.transform.SetParent(transform, false);
            _volume = volGO.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 10f;

            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _volume.sharedProfile = _profile;

            _bloom = _profile.Add<Bloom>(false);
            _bloom.intensity.overrideState = true;
            _bloom.threshold.overrideState = true;
            _bloom.active = false;

            _tonemap = _profile.Add<Tonemapping>(false);
            _tonemap.mode.overrideState = true;
            _tonemap.mode.value = TonemappingMode.Neutral;
            _tonemap.active = false;

            _color = _profile.Add<ColorAdjustments>(false);
            _color.saturation.overrideState = true;
            _color.postExposure.overrideState = true;
            _color.active = false;

            _whiteBalance = _profile.Add<WhiteBalance>(false);
            _whiteBalance.temperature.overrideState = true;
            _whiteBalance.active = false;
        }

        bool AnyPostFxActive => bloom || tonemapping || colorGrade;

        void SetCameraPostFX(bool on)
        {
            var cams = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
            for (int i = 0; i < cams.Length; i++)
            {
                var cam = cams[i];
                if (cam == null) continue;
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null) data.renderPostProcessing = on;
            }
        }

        public void ApplyPostFX()
        {
            bool active = AnyPostFxActive;

            // Lazy: only build the Volume if we actually need post-FX. If user never
            // touches bloom/tonemap/colorGrade, the Volume + post-FX blit pass never run.
            if (active && _volume == null) EnsureVolume();

            if (_bloom != null)
            {
                _bloom.intensity.value = bloomIntensity;
                _bloom.threshold.value = bloomThreshold;
                _bloom.active = bloom;
            }
            if (_tonemap != null)
            {
                _tonemap.active = tonemapping;
            }
            if (_color != null)
            {
                _color.saturation.value  = saturation;
                _color.postExposure.value = exposure;
                _color.active = colorGrade;
            }
            if (_whiteBalance != null)
            {
                _whiteBalance.temperature.value = warmth;
                _whiteBalance.active = colorGrade;
            }

            // Toggle the camera's post-FX pass to match. When all overrides are off the
            // pass is skipped entirely (saves the URP post-process blit on mobile).
            SetCameraPostFX(active);
            Save();
        }

        // ── Directional sun light: intensity, color, shadows ───────────────────────
        public void ApplySun()
        {
            var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i];
                if (l == null || l.type != LightType.Directional) continue;
                l.intensity = sunIntensity;
                l.color = sunColor;
                l.shadows = sunShadows ? LightShadows.Soft : LightShadows.None;
            }

            // URP shadow distance must be > 0 for real-time shadows to render at all.
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null && sunShadows && urp.shadowDistance < 1f)
            {
                urp.shadowDistance = 60f;
                var perf = GetComponent<VoxV2PerformanceSettings>();
                if (perf != null) perf.shadowDistance = 60f;
            }

            // Flip every chunk section MeshRenderer between cast+receive and Off/false.
            // When shadows are off these stay at Off/false so URP skips the ShadowCaster
            // pass entirely on chunks — same perf profile as the original pre-settings
            // bootstrap.
            ApplyChunkShadowFlags();

            // The shader's _ShadowStrength uniform also gates shadow visibility — re-apply.
            ApplyShaderToggles();
        }

        void ApplyChunkShadowFlags()
        {
            // VoxWorld names its section GameObjects "Section_x_y_z". Walking by name
            // would be fragile; instead we find every MeshRenderer under VoxWorld and
            // toggle in bulk. This runs only on user toggle, not per frame — cheap.
            var world = FindFirstObjectByType<VoxWorld>();
            if (world == null) return;
            var renderers = world.GetComponentsInChildren<MeshRenderer>(true);
            var castMode = sunShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                r.shadowCastingMode = castMode;
                r.receiveShadows    = sunShadows;
            }
        }

        // ── Materials ──────────────────────────────────────────────────────────────
        void CacheMaterials()
        {
            _opaqueMat = Resources.Load<Material>("VoxV2_Opaque");
            _cutoutMat = Resources.Load<Material>("VoxV2_Cutout");
            _waterMat  = Resources.Load<Material>("VoxV2_Water");
        }
    }
}

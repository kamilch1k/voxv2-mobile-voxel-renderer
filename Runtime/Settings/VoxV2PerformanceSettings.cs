using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace VoxV2
{
    /// <summary>
    /// Runtime toggles for everything that affects FPS / GPU / CPU budget. Sibling of
    /// <see cref="VoxV2Bootstrap"/>; auto-added with defaults if missing. The settings
    /// panel UI flips fields here and then calls <see cref="Apply"/>.
    ///
    /// Defaults are conservative — native resolution, unlimited FPS, no MSAA, no soft
    /// shadows — so a fresh project looks identical to before the settings system existed.
    /// Users opt into wins from the in-game panel.
    /// </summary>
    public sealed class VoxV2PerformanceSettings : MonoBehaviour
    {
        [Header("Render scale")]
        [Tooltip("URP render scale. 1.0 = native, 0.75 = ~56% as many fragments (big GPU win on mobile, invisible visually).")]
        [Range(0.4f, 1.0f)] public float renderScale = 1.0f;

        [Header("Frame pacing")]
        [Tooltip("Target framerate. 0 = unlimited (the engine is allowed to render as fast as the device permits).")]
        public int targetFps = 0;
        [Tooltip("VSync. Forces target FPS to the display refresh rate.")]
        public bool vsync = false;

        // What \"unlimited\" means in Application.targetFrameRate units. On Android,
        // setting it to -1 falls back to the *platform* default, which is 30 fps on most
        // devices — exactly the opposite of what an \"Unlimited\" option should do. A
        // large explicit value is the canonical way to actually uncap the renderer.
        const int kUnlimitedFps = 1000;

        [Header("MSAA")]
        [Tooltip("URP MSAA sample count. 1 = off (default, cheap). 2/4/8 = on, expensive on mobile.")]
        [Range(1, 8)] public int msaa = 1;

        [Header("Shadows")]
        [Tooltip("Sun shadow distance in world units. 0 = shadows off.")]
        [Range(0f, 200f)] public float shadowDistance = 0f;

        [Header("Texture array")]
        [Tooltip("Prefer ASTC-compressed texture array on mobile if VoxV2BlockArray_ASTC.asset exists. Bootstrap already does this; toggle is informational.")]
        public bool useAstcOnMobile = true;

        UniversalRenderPipelineAsset _urp;

        // PlayerPrefs key — mirrors the ClashCraft main-menu pattern of namespaced keys
        // (see Assets/Scripts/MainMenu/MainMenuSettingsProfile.cs).
        const string kPrefKey = "VoxV2.PerformanceSettings";

        void Awake()
        {
            _urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Load();
        }

        void Start()
        {
            // Apply once after bootstrap finishes (Awake order is unreliable when this
            // component is added at runtime by the bootstrap itself).
            Apply();
        }

        public void Load()
        {
            string s = PlayerPrefs.GetString(kPrefKey, "");
            if (!string.IsNullOrEmpty(s))
            {
                try { JsonUtility.FromJsonOverwrite(s, this); }
                catch { /* corrupted prefs — silently fall back to defaults */ }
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
            // Re-instantiate field defaults by copying from a fresh CreateInstance.
            // MonoBehaviour can't be re-newed in place, so we hard-code the defaults that
            // mirror the field declarations above.
            renderScale = 1.0f;
            targetFps = 0;
            vsync = false;
            msaa = 1;
            shadowDistance = 0f;
            useAstcOnMobile = true;
            Apply();
        }

        /// <summary>Apply every setting to the live engine state. Idempotent; cheap.</summary>
        public void Apply()
        {
            if (_urp == null) _urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (_urp != null)
            {
                _urp.renderScale = Mathf.Clamp(renderScale, 0.4f, 1.0f);
                _urp.msaaSampleCount = ClampMsaa(msaa);
                _urp.shadowDistance = Mathf.Max(0f, shadowDistance);
            }

            // Shadow on/off lives in VoxV2LookSettings.sunShadows (which also drives the
            // chunk shader's _ShadowStrength uniform). This slider just sets the max
            // distance — empty world budget if you have no shadow toggle on.
            QualitySettings.vSyncCount = vsync ? 1 : 0;
            // On Android, target=-1 caps at the platform default (30 fps on many devices).
            // Use a large explicit value for \"unlimited\" so Android also runs uncapped.
            Application.targetFrameRate = (targetFps <= 0) ? kUnlimitedFps : targetFps;

            Save();
        }

        static int ClampMsaa(int n)
        {
            // URP only accepts 1, 2, 4, 8.
            if (n <= 1) return 1;
            if (n <= 2) return 2;
            if (n <= 4) return 4;
            return 8;
        }
    }
}

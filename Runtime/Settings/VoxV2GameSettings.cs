using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Gameplay-side settings — distinct from <see cref="VoxV2PerformanceSettings"/>
    /// (FPS / MSAA / shadow distance) and <see cref="VoxV2LookSettings"/> (post-FX /
    /// shader effects). Lives on the bootstrap GameObject and saves to PlayerPrefs
    /// using the same JSON-on-MonoBehaviour pattern as the others.
    ///
    /// First addition: camera rotation sensitivity. Multiplies the topdown input
    /// driver's yaw + pitch drag sensitivities so a single slider tunes "how much the
    /// camera spins per pixel of drag".
    /// </summary>
    public sealed class VoxV2GameSettings : MonoBehaviour
    {
        [Header("Camera")]
        [Tooltip("Multiplier on the topdown camera's drag yaw + pitch sensitivities. 1.0 = engine default.")]
        [Range(0.1f, 3f)] public float cameraSensitivity = 1.0f;

        const string kPrefKey = "VoxV2.GameSettings";

        // Cached baselines so the multiplier always relates to a fixed reference, not
        // whatever the controller currently has (drifts otherwise after multiple Applies).
        const float kBaseYawSensitivity   = 0.30f;
        const float kBasePitchSensitivity = 0.25f;

        void Awake()
        {
            Load();
        }

        void Start()
        {
            Apply();
        }

        public void Load()
        {
            string s = PlayerPrefs.GetString(kPrefKey, "");
            if (!string.IsNullOrEmpty(s))
            {
                try { JsonUtility.FromJsonOverwrite(s, this); }
                catch { /* corrupted prefs -> fall back to defaults */ }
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
            cameraSensitivity = 1f;
            Apply();
        }

        public void Apply()
        {
            // Find the topdown input driver and multiply its baseline sensitivities.
            // FindFirstObjectByType is fine here — this only fires on apply, not per
            // frame.
            var input = FindFirstObjectByType<VoxTopdownInput>();
            if (input != null)
            {
                input.dragYawSensitivity   = kBaseYawSensitivity   * cameraSensitivity;
                input.dragPitchSensitivity = kBasePitchSensitivity * cameraSensitivity;
            }
            Save();
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace VoxV2
{
    /// <summary>
    /// Optional: import the main ClashCraft game's post-process look into VoxV2. When
    /// enabled, this creates a global Volume at boot with the main game's profile
    /// assigned, and enables post-processing on every camera so the overrides actually
    /// take effect. The result: VoxV2 inherits the main game's bloom / color grading /
    /// tonemapping / exposure profile without copying values by hand.
    ///
    /// DEFAULT IS OFF. The asset path
    /// (<c>Assets/Scenes/DuelTest/MainGameProfile.asset</c>) is outside Resources, so
    /// drag the profile into the inspector slot OR move the asset into
    /// <c>Assets/VoxV2/Resources/</c> and let the script load it by name.
    ///
    /// Sits at higher priority than VoxV2LookSettings's runtime profile, so when both
    /// are present the main game profile wins. Toggle off to fall back to the VoxV2
    /// look settings volume.
    /// </summary>
    public sealed class VoxV2PostProcessProfileCopier : MonoBehaviour
    {
        [Header("Master toggle")]
        [Tooltip("Default OFF. Tick to copy the main game's post-process look into VoxV2.")]
        public bool copyMainGameProfile = false;

        [Header("Profile source")]
        [Tooltip("Drag Assets/Scenes/DuelTest/MainGameProfile.asset (or any VolumeProfile) here.")]
        public VolumeProfile mainGameProfile;

        [Tooltip("Fallback: if the asset reference above is null, the script will try to " +
                 "Resources.Load this name from Assets/VoxV2/Resources/. Useful if you copy " +
                 "the profile into VoxV2/Resources/ so the script works without inspector wiring.")]
        public string resourceFallbackName = "MainGameProfile";

        [Header("Tuning")]
        [Tooltip("Volume priority. Higher beats VoxV2LookSettings (priority=10).")]
        public float volumePriority = 20f;

        Volume _volume;

        void Start()
        {
            if (!copyMainGameProfile) return;
            VolumeProfile profile = mainGameProfile;
            if (profile == null && !string.IsNullOrEmpty(resourceFallbackName))
                profile = Resources.Load<VolumeProfile>(resourceFallbackName);

            if (profile == null)
            {
                Debug.LogWarning("[VoxV2 PostProcessProfileCopier] copyMainGameProfile is ON " +
                                 "but no profile asset is wired up and no Resources fallback " +
                                 $"named '{resourceFallbackName}' was found. Doing nothing.");
                return;
            }

            BuildVolume(profile);
            EnableCameraPostFX(true);
        }

        void OnDestroy()
        {
            if (_volume != null) Destroy(_volume.gameObject);
        }

        void BuildVolume(VolumeProfile profile)
        {
            var go = new GameObject("VoxV2_MainGameProfile_Volume");
            go.transform.SetParent(transform, false);
            _volume = go.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = volumePriority;
            // sharedProfile = directly reuse the asset (no allocation). Edits applied to
            // the asset at runtime would persist back, but we treat it as read-only.
            _volume.sharedProfile = profile;
        }

        static void EnableCameraPostFX(bool on)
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
    }
}

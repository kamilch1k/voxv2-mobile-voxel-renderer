using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Drives <see cref="VoxTopdownCamera"/>'s target distance from a Unity UI Slider.
    /// Uses a logarithmic mapping (slider 0..1 ↔ minZoom..maxZoom geometrically) so the close-in
    /// half of the bar isn't squashed against minZoom — moving from 30 to 60 covers half the
    /// slider, same as moving from 200 to 400.
    /// </summary>
    public sealed class VoxZoomSlider : MonoBehaviour
    {
        public Slider slider;
        public VoxTopdownCamera cam;

        bool _wired;

        void Start()
        {
            if (slider == null || cam == null) return;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.SetValueWithoutNotify(ValueFromDistance(cam.distance));
            slider.onValueChanged.AddListener(OnChanged);
            _wired = true;
        }

        void OnDestroy()
        {
            if (_wired && slider != null) slider.onValueChanged.RemoveListener(OnChanged);
        }

        void OnChanged(float v)
        {
            if (cam != null) cam.SetTargetDistance(DistanceFromValue(v));
        }

        float DistanceFromValue(float v)
        {
            float a = Mathf.Max(1f, cam.minZoom);
            float b = Mathf.Max(a + 0.1f, cam.maxZoom);
            return a * Mathf.Pow(b / a, Mathf.Clamp01(v));
        }

        float ValueFromDistance(float d)
        {
            float a = Mathf.Max(1f, cam.minZoom);
            float b = Mathf.Max(a + 0.1f, cam.maxZoom);
            return Mathf.Log(Mathf.Max(a, d) / a) / Mathf.Log(b / a);
        }
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Lightweight FPS counter that updates an existing <see cref="Text"/> label. Smooths the
    /// instantaneous value over a short window (so the number isn't jittery) and refreshes the
    /// label only ~10× per second so we don't churn the UI canvas every frame.
    /// </summary>
    public sealed class VoxFpsCounter : MonoBehaviour
    {
        public Text label;
        [Tooltip("Seconds over which to smooth the FPS readout.")]
        public float smoothingSeconds = 0.5f;
        [Tooltip("Display refresh rate (seconds). 0.1 = 10 Hz.")]
        public float refreshSeconds = 0.1f;

        float _smoothedFps = 60f;
        float _refreshAccum;

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float instantFps = dt > 1e-6f ? 1f / dt : 0f;
            float k = smoothingSeconds <= 0f ? 1f : Mathf.Clamp01(dt / smoothingSeconds);
            _smoothedFps = Mathf.Lerp(_smoothedFps, instantFps, k);

            _refreshAccum += dt;
            if (_refreshAccum < refreshSeconds || label == null) return;
            _refreshAccum = 0f;

            int fps = Mathf.RoundToInt(_smoothedFps);
            label.text = $"{fps} FPS";
            // Green ≥60, yellow ≥30, red below — at-a-glance perf indicator.
            label.color = fps >= 60 ? new Color(0.55f, 1f, 0.55f)
                       : (fps >= 30 ? new Color(1f,    0.95f, 0.4f)
                                    : new Color(1f,    0.5f,  0.5f));
        }
    }
}

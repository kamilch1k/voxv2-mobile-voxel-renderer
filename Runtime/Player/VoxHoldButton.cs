using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Replacement for <see cref="Button"/> that exposes a continuous <see cref="IsHeld"/>
    /// flag plus a one-frame <see cref="WasClicked"/> pulse on release. The default UGUI
    /// Button only raises onClick — we need held-state for fly ascend/descend.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class VoxHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public bool IsHeld { get; private set; }

        bool _clickPulse;

        /// <summary>Reads true exactly once per release. Self-clears on read.</summary>
        public bool ConsumeClick()
        {
            if (!_clickPulse) return false;
            _clickPulse = false;
            return true;
        }

        public void OnPointerDown(PointerEventData _) { IsHeld = true; }

        public void OnPointerUp(PointerEventData _)
        {
            if (IsHeld) _clickPulse = true;
            IsHeld = false;
        }

        public void OnPointerExit(PointerEventData _) { IsHeld = false; }

        // Released touches aren't redelivered by UGUI when the app pauses or the device
        // rotates, so a held button could otherwise stay stuck in IsHeld=true. Clear here too.
        void OnDisable() { IsHeld = false; _clickPulse = false; }
        void OnApplicationFocus(bool focused) { if (!focused) { IsHeld = false; _clickPulse = false; } }
        void OnApplicationPause(bool paused)  { if (paused)   { IsHeld = false; _clickPulse = false; } }
    }
}

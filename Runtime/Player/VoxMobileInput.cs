using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Mobile + desktop input driver. Uses the new Input System exclusively because the
    /// project has Active Input Handling = Input System Package only.
    ///
    /// Controls:
    /// • Touch: virtual joystick on left half, drag on right half = look. Buttons:
    ///   JUMP (tap), RUN (toggle sprint), FLY (toggle), FLY UP / FLY DOWN (held while flying).
    /// • Desktop: WASD = move, mouse = look (cursor locked by bootstrap), Space = jump,
    ///   Left-Shift = sprint, F = toggle fly, U = fly up (held), J = fly down (held).
    /// </summary>
    public sealed class VoxMobileInput : MonoBehaviour
    {
        public VoxCharacterController controller;
        public RectTransform joystickBase;
        public RectTransform joystickKnob;
        public VoxHoldButton jumpButton;
        public VoxHoldButton sprintButton;
        public VoxHoldButton flyButton;
        public VoxHoldButton flyUpButton;
        public VoxHoldButton flyDownButton;

        [Header("Tuning")]
        public float joystickRadiusPx = 110f;
        public float touchLookSensitivity = 0.18f;
        public float mouseLookSensitivity = 0.12f;

        int _moveFingerId = -1;
        int _lookFingerId = -1;
        Vector2 _moveOriginPx;
        Vector2 _lookLastPx;

        bool _sprintToggle;
        bool _isFlying;

        void Update()
        {
            if (controller == null) return;

            Vector2 move = Vector2.zero;
            Vector2 look = Vector2.zero;
            controller.WantsFlyUp = false;
            controller.WantsFlyDown = false;

            ReadDesktopFallback(ref move, ref look);
            ReadTouches(ref move, ref look);
            ReadButtons();

            controller.MoveInput  = move;
            controller.LookInput += look;
        }

        void ReadDesktopFallback(ref Vector2 move, ref Vector2 look)
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                float kx = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
                float ky = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
                if (kx != 0f || ky != 0f)
                {
                    Vector2 v = new Vector2(kx, ky);
                    if (v.sqrMagnitude > 1f) v.Normalize();
                    move = v;
                }
                if (kb.spaceKey.wasPressedThisFrame && !_isFlying) controller.WantsJump = true;
                if (kb.fKey.wasPressedThisFrame) ToggleFly();
                controller.WantsSprint = !_isFlying && kb.leftShiftKey.isPressed;

                if (_isFlying)
                {
                    if (kb.uKey.isPressed) controller.WantsFlyUp   = true;
                    if (kb.jKey.isPressed) controller.WantsFlyDown = true;
                }
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                // When the cursor is locked (desktop mode), read every-frame mouse delta.
                // When unlocked, only read while right-button is held (so editor inspector
                // navigation isn't hijacked).
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                if (locked || mouse.rightButton.isPressed)
                    look = mouse.delta.ReadValue() * mouseLookSensitivity;
            }
        }

        void ReadTouches(ref Vector2 move, ref Vector2 look)
        {
            var ts = Touchscreen.current;
            if (ts == null) return;

            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl t = touches[i];
                if (!t.press.isPressed && !t.press.wasReleasedThisFrame) continue;

                int fid = t.touchId.ReadValue();
                Vector2 pos = t.position.ReadValue();
                // Use EventSystem-wide raycast instead of the hand-maintained
                // IsOverAnyButton whitelist — catches every UI Image across every Canvas
                // (settings panel, pause menu, palette, etc).
                bool overUI = VoxTopdownInput.IsPointerOverUI(pos);

                if (t.press.wasPressedThisFrame)
                {
                    if (overUI) continue;
                    bool leftHalf = pos.x < Screen.width * 0.5f;
                    if (leftHalf && _moveFingerId == -1)
                    {
                        _moveFingerId = fid;
                        _moveOriginPx = pos;
                        if (joystickBase != null)
                        {
                            joystickBase.position = pos;
                            joystickBase.gameObject.SetActive(true);
                        }
                        if (joystickKnob != null) joystickKnob.position = pos;
                    }
                    else if (!leftHalf && _lookFingerId == -1)
                    {
                        _lookFingerId = fid;
                        _lookLastPx = pos;
                    }
                }
                else if (t.press.isPressed)
                {
                    if (fid == _moveFingerId)
                    {
                        Vector2 delta = pos - _moveOriginPx;
                        float r = Mathf.Min(delta.magnitude, joystickRadiusPx);
                        Vector2 dir = delta.sqrMagnitude > 1f ? delta.normalized : Vector2.zero;
                        move = dir * (r / joystickRadiusPx);
                        if (joystickKnob != null) joystickKnob.position = _moveOriginPx + dir * r;
                    }
                    else if (fid == _lookFingerId)
                    {
                        Vector2 delta = pos - _lookLastPx;
                        _lookLastPx = pos;
                        look += delta * touchLookSensitivity;
                    }
                }
                else if (t.press.wasReleasedThisFrame)
                {
                    if (fid == _moveFingerId)
                    {
                        _moveFingerId = -1;
                        if (joystickBase != null) joystickBase.gameObject.SetActive(false);
                    }
                    if (fid == _lookFingerId) _lookFingerId = -1;
                }
            }
        }

        void ReadButtons()
        {
            // Fly toggle: tap.
            if (flyButton != null && flyButton.ConsumeClick()) ToggleFly();

            // Drain stale jump pulse if we were grounded → jumping → fly.
            if (_isFlying && jumpButton != null) jumpButton.ConsumeClick();

            // Jump button: edge-triggered single jump. Suppressed when flying.
            if (!_isFlying && jumpButton != null && jumpButton.ConsumeClick())
                controller.WantsJump = true;

            // Sprint button: tap to toggle (suppressed in fly mode).
            if (sprintButton != null && sprintButton.ConsumeClick())
            {
                if (!_isFlying)
                {
                    _sprintToggle = !_sprintToggle;
                    controller.WantsSprint = _sprintToggle;
                    UpdateButtonTint(sprintButton, _sprintToggle);
                }
            }

            // Fly up / down: held only relevant while flying. OR with anything keyboard set.
            if (_isFlying)
            {
                if (flyUpButton   != null && flyUpButton.IsHeld)   controller.WantsFlyUp   = true;
                if (flyDownButton != null && flyDownButton.IsHeld) controller.WantsFlyDown = true;
                controller.WantsSprint = false;
            }
        }

        void ToggleFly()
        {
            _isFlying = !_isFlying;
            controller.IsFlying = _isFlying;
            UpdateButtonTint(flyButton, _isFlying);
            if (_isFlying)
            {
                _sprintToggle = false;
                UpdateButtonTint(sprintButton, false);
            }
        }

        static void UpdateButtonTint(VoxHoldButton btn, bool active)
        {
            if (btn == null) return;
            var img = btn.GetComponent<Image>();
            if (img == null) return;
            img.color = active ? new Color(1f, 0.85f, 0.3f, 0.9f) : new Color(1f, 1f, 1f, 0.55f);
        }

        bool IsOverAnyButton(Vector2 screenPos)
        {
            return IsOver(screenPos, jumpButton)
                || IsOver(screenPos, sprintButton)
                || IsOver(screenPos, flyButton)
                || IsOver(screenPos, flyUpButton)
                || IsOver(screenPos, flyDownButton);
        }

        static bool IsOver(Vector2 screenPos, VoxHoldButton btn)
        {
            if (btn == null) return false;
            var rt = btn.transform as RectTransform;
            return rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);
        }
    }
}

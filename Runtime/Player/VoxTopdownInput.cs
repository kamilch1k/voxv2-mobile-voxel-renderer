using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Topdown input driver. PC uses WASD + mouse; mobile uses a left-side virtual joystick
    /// + tap-on-block. Movement input is camera-relative (rotated through the camera's yaw)
    /// so "W" always means "away from camera" no matter how the camera is rotated.
    ///
    /// Interaction model:
    ///   • PC      — left-click = break under cursor, right-click = place. Number keys 1–9
    ///               select hotbar. Q/E rotate the camera yaw. Space jumps.
    ///   • Touch   — left half of screen = movement joystick. Single tap on a block (right
    ///               half) = break. Two-finger tap or "place mode" toggle = place. Hotbar
    ///               buttons select the current block.
    /// </summary>
    public sealed class VoxTopdownInput : MonoBehaviour
    {
        public VoxTopdownController controller;
        public VoxTopdownCamera     camera;
        public VoxBuildSystem       build;
        public VoxBlueprintSystem   blueprints;

        [Header("Touch UI (assigned by bootstrap)")]
        public RectTransform joystickBase;
        public RectTransform joystickKnob;
        public VoxHoldButton jumpButton;
        public VoxHoldButton modeToggleButton;     // tap to toggle Place vs Break
        [Tooltip("Assign the zoom slider's RectTransform so dragging it doesn't also rotate the camera.")]
        public RectTransform zoomSliderRect;

        [Header("Tuning")]
        public float joystickRadiusPx = 110f;
        public float yawSpeedDegPerSec = 90f;
        [Tooltip("How many degrees the camera yaws per pixel of right-side drag (touch + RMB drag).")]
        public float dragYawSensitivity = 0.3f;
        [Tooltip("How many degrees the camera pitches per pixel of vertical drag. Positive deltaY " +
                 "(drag up) tilts the camera *down* toward the ground — Minecraft-style invert.")]
        public float dragPitchSensitivity = 0.25f;
        [Tooltip("Pixels of drag distance below which a release counts as a tap (interact). Above = pure rotation.")]
        public float tapThresholdPx = 18f;

        public enum InteractMode { Break, Place }
        public InteractMode mode = InteractMode.Break;

        Text _modeButtonLabel;

        void Start()
        {
            UpdateModeButtonAppearance();
            _lastOrientation = Screen.orientation;
            _lastScreenW = Screen.width;
            _lastScreenH = Screen.height;
        }

        // Orientation change, app pause and focus loss all invalidate cached pixel coords
        // (finger origins, last drag positions, joystick anchor) and may leave the joystick
        // image stuck on screen with no active touch. Reset everything so the next interaction
        // starts from a clean state.
        void OnApplicationFocus(bool focused)
        {
            if (!focused) ResetTouchState();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) ResetTouchState();
        }

        void OnDisable()
        {
            ResetTouchState();
        }

        // The settings / pause panels disable this component while open and re-enable
        // it on close. Without OnEnable resetting state, any finger ids tracked before
        // the menu opened (e.g. mid-drag) stay live across the gap and bug out the
        // first interaction after the menu closes (joystick stuck, camera keeps
        // rotating from a phantom touch).
        void OnEnable()
        {
            ResetTouchState();
        }

        void ResetTouchState()
        {
            _moveFingerId = -1;
            _lookFingerId = -1;
            _moveOriginPx = Vector2.zero;
            _lookLastPx = Vector2.zero;
            _lookStartPx = Vector2.zero;
            _lookDragDistance = 0f;
            if (joystickBase != null) joystickBase.gameObject.SetActive(false);
            if (controller != null) controller.MoveInput = Vector2.zero;
        }

        int _moveFingerId = -1;
        Vector2 _moveOriginPx;
        int _lookFingerId = -1;
        Vector2 _lookLastPx;
        Vector2 _lookStartPx;
        float   _lookDragDistance;
        ScreenOrientation _lastOrientation;
        int _lastScreenW;
        int _lastScreenH;

        void Update()
        {
            if (controller == null) return;

            // Catch device-orientation flip or any window resize (split screen, foldable, editor
            // play-window resize) — all of these invalidate the pixel positions we cached.
            if (Screen.orientation != _lastOrientation
                || Screen.width  != _lastScreenW
                || Screen.height != _lastScreenH)
            {
                _lastOrientation = Screen.orientation;
                _lastScreenW = Screen.width;
                _lastScreenH = Screen.height;
                ResetTouchState();
            }

            Vector2 move = Vector2.zero;
            ReadKeyboard(ref move);
            ReadTouches(ref move);
            ReadButtons();

            // Project move-input through the camera yaw so W always = "away from camera".
            float yawRad = camera != null ? camera.yawDegrees * Mathf.Deg2Rad : 0f;
            float cy = Mathf.Cos(yawRad), sy = Mathf.Sin(yawRad);
            Vector2 worldMove = new Vector2(
                 move.x * cy + move.y * sy,
                -move.x * sy + move.y * cy);
            controller.MoveInput = worldMove;

            ReadInteractions();
            ReadCameraYaw();
        }

        void ReadKeyboard(ref Vector2 move)
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            float kx = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            float ky = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            if (kx != 0f || ky != 0f)
            {
                Vector2 v = new Vector2(kx, ky);
                if (v.sqrMagnitude > 1f) v.Normalize();
                move = v;
            }
            if (kb.spaceKey.wasPressedThisFrame) controller.WantsJump = true;

            // Hotbar select
            if (build != null)
            {
                if (kb.digit1Key.wasPressedThisFrame) build.SelectHotbar(0);
                if (kb.digit2Key.wasPressedThisFrame) build.SelectHotbar(1);
                if (kb.digit3Key.wasPressedThisFrame) build.SelectHotbar(2);
                if (kb.digit4Key.wasPressedThisFrame) build.SelectHotbar(3);
                if (kb.digit5Key.wasPressedThisFrame) build.SelectHotbar(4);
                if (kb.digit6Key.wasPressedThisFrame) build.SelectHotbar(5);
                if (kb.digit7Key.wasPressedThisFrame) build.SelectHotbar(6);
                if (kb.digit8Key.wasPressedThisFrame) build.SelectHotbar(7);
                if (kb.digit9Key.wasPressedThisFrame) build.SelectHotbar(8);
            }
        }

        void ReadCameraYaw()
        {
            if (camera == null) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            float yaw = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
            camera.yawDegrees += yaw * yawSpeedDegPerSec * Time.deltaTime;
        }

        void ReadTouches(ref Vector2 move)
        {
            var ts = Touchscreen.current;
            if (ts == null) return;
            var touches = ts.touches;

            // Sanity / watchdog: if a press-release event was dropped (happens
            // occasionally on Android under focus changes, system gestures, app pause)
            // the cached _moveFingerId/_lookFingerId keeps the joystick "stuck" with
            // no actual finger on the screen — the joystick can't be re-acquired.
            // Walk the active touches each frame and reset any tracked id that has no
            // matching live press.
            if (_moveFingerId != -1 && !IsFingerStillPressed(touches, _moveFingerId))
            {
                _moveFingerId = -1;
                if (joystickBase != null) joystickBase.gameObject.SetActive(false);
                move = Vector2.zero;
                if (controller != null) controller.MoveInput = Vector2.zero;
            }
            if (_lookFingerId != -1 && !IsFingerStillPressed(touches, _lookFingerId))
            {
                _lookFingerId = -1;
            }

            // Additional safety: if a tracked finger drifted INTO a UI element (a popup
            // opened during a drag, or the user slid a touch onto a button), release
            // the tracker. Otherwise the joystick stays stuck or the camera keeps
            // rotating from touches that should now be UI-consumed.
            if (_moveFingerId != -1 && IsTrackedFingerOverUI(touches, _moveFingerId))
            {
                _moveFingerId = -1;
                if (joystickBase != null) joystickBase.gameObject.SetActive(false);
                move = Vector2.zero;
                if (controller != null) controller.MoveInput = Vector2.zero;
            }
            if (_lookFingerId != -1 && IsTrackedFingerOverUI(touches, _lookFingerId))
            {
                _lookFingerId = -1;
            }

            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl t = touches[i];
                if (!t.press.isPressed && !t.press.wasReleasedThisFrame) continue;

                int fid = t.touchId.ReadValue();
                Vector2 pos = t.position.ReadValue();
                // IsOverAnyButton was a hand-maintained whitelist (jump/mode/zoom) and
                // missed every other UI element (hotbar, palette, settings, pause, gear).
                // EventSystem.RaycastAll catches every Image with raycastTarget=true across
                // every Canvas — the proper general check.
                bool overUI = IsPointerOverUI(pos);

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
                        // Right-half drag: starts as a potential tap-to-interact, becomes a
                        // camera-rotate drag once the finger moves past tapThresholdPx.
                        _lookFingerId = fid;
                        _lookStartPx = pos;
                        _lookLastPx = pos;
                        _lookDragDistance = 0f;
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
                    else if (fid == _lookFingerId && camera != null)
                    {
                        Vector2 frameDelta = pos - _lookLastPx;
                        _lookLastPx = pos;
                        _lookDragDistance += frameDelta.magnitude;
                        // Only rotate once we've exceeded the tap threshold so an unintentional
                        // wiggle on a tap doesn't yaw the camera.
                        if (_lookDragDistance > tapThresholdPx)
                        {
                            camera.yawDegrees   += frameDelta.x * dragYawSensitivity;
                            camera.pitchDegrees -= frameDelta.y * dragPitchSensitivity;
                        }
                    }
                }
                else if (t.press.wasReleasedThisFrame)
                {
                    if (fid == _moveFingerId)
                    {
                        _moveFingerId = -1;
                        if (joystickBase != null) joystickBase.gameObject.SetActive(false);
                    }
                    if (fid == _lookFingerId)
                    {
                        // Tap (under threshold) → interact at the press position. Drag → no interact.
                        if (_lookDragDistance <= tapThresholdPx) DoInteract(_lookStartPx);
                        _lookFingerId = -1;
                    }
                }
            }
        }

        void ReadButtons()
        {
            if (jumpButton != null && jumpButton.ConsumeClick()) controller.WantsJump = true;
            if (modeToggleButton != null && modeToggleButton.ConsumeClick())
            {
                mode = mode == InteractMode.Break ? InteractMode.Place : InteractMode.Break;
                UpdateModeButtonAppearance();
            }
        }

        void ReadInteractions()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            // Left click: when a blueprint is selected, stamp it. Otherwise break-at-aim.
            if (mouse.leftButton.wasPressedThisFrame)
            {
                Vector2 lp = mouse.position.ReadValue();
                if (IsPointerOverUI(lp))
                {
                    // Click landed on a UI button (palette / hotbar / pause / etc) — let the
                    // button consume it; do not also break / place a block in the world.
                }
                else
                {
                    Debug.Log($"[VoxV2 Input] LMB @ screen={lp}");
                    if (blueprints != null && blueprints.IsActive) blueprints.TryPlaceAtAim(lp);
                    else if (build != null)                        build.TryBreakAtAim(lp);
                }
            }

            // Right mouse: tap to single-block-place (no drag) — drag to rotate camera.
            // When a blueprint is active, RMB also cancels it (matches main game UX).
            if (mouse.rightButton.wasPressedThisFrame)
            {
                _lookStartPx = mouse.position.ReadValue();
                _lookLastPx = _lookStartPx;
                _lookDragDistance = 0f;
            }
            else if (mouse.rightButton.isPressed)
            {
                Vector2 pos = mouse.position.ReadValue();
                Vector2 frameDelta = pos - _lookLastPx;
                _lookLastPx = pos;
                _lookDragDistance += frameDelta.magnitude;
                if (_lookDragDistance > tapThresholdPx && camera != null)
                {
                    camera.yawDegrees   += frameDelta.x * dragYawSensitivity;
                    camera.pitchDegrees -= frameDelta.y * dragPitchSensitivity;
                }
            }
            else if (mouse.rightButton.wasReleasedThisFrame)
            {
                if (_lookDragDistance <= tapThresholdPx)
                {
                    if (IsPointerOverUI(_lookStartPx))
                    {
                        // RMB tap on UI — don't place a block in the world. Blueprint
                        // cancel via RMB still works because the cancel branch only
                        // fires when not over UI (matches what touch does).
                    }
                    else
                    {
                        Debug.Log($"[VoxV2 Input] RMB tap @ screen={_lookStartPx}");
                        if (blueprints != null && blueprints.IsActive) blueprints.Cancel();
                        else if (build != null) build.TryPlaceAtAim(_lookStartPx);
                    }
                }
            }

            // Tab cycles blueprints, Esc cancels.
            var kb = Keyboard.current;
            if (kb != null && blueprints != null)
            {
                if (kb.tabKey.wasPressedThisFrame && blueprints.blueprints != null && blueprints.blueprints.Count > 0)
                {
                    int next = (blueprints.selectedIndex + 1) % blueprints.blueprints.Count;
                    blueprints.Select(next);
                }
                if (kb.escapeKey.wasPressedThisFrame && blueprints.IsActive) blueprints.Cancel();
            }

            // Mouse wheel — pull camera further out / push it in.
            // Mouse.scroll.y is in pixel-equivalent units (120 per notch standard).
            // Wheel-up zooms IN, matching RTS / Diablo conventions.
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 1e-3f && camera != null)
            {
                float steps = scroll / 120f;
                camera.Zoom(-steps);
            }
        }

        void DoInteract(Vector2 screenPos)
        {
            // Double-check at the moment of the action in case the finger drifted from
            // a world tap to over a UI element (or vice-versa) during the press window.
            if (IsPointerOverUI(screenPos)) return;
            // Blueprint takes precedence on touch — when one is active, tap stamps it.
            if (blueprints != null && blueprints.IsActive) { blueprints.TryPlaceAtAim(screenPos); return; }
            if (build == null) return;
            if (mode == InteractMode.Place) build.TryPlaceAtAim(screenPos);
            else                            build.TryBreakAtAim(screenPos);
        }

        // Reused per-call so we don't allocate every input frame. Cleared at the start
        // of every IsPointerOverUI() call.
        static readonly List<RaycastResult> s_uiRaycastResults = new List<RaycastResult>(8);
        static PointerEventData s_uiPointerEventData;

        static bool IsFingerStillPressed(UnityEngine.InputSystem.Utilities.ReadOnlyArray<TouchControl> touches, int fid)
        {
            for (int i = 0; i < touches.Count; i++)
            {
                if (touches[i].press.isPressed && touches[i].touchId.ReadValue() == fid)
                    return true;
            }
            return false;
        }

        // True if the tracked finger (by id) is currently positioned over a UI element.
        // Used so a drag that drifts onto a UI button or into a freshly-opened popup
        // releases the world-input tracker instead of continuing to rotate the camera
        // through the menu.
        static bool IsTrackedFingerOverUI(UnityEngine.InputSystem.Utilities.ReadOnlyArray<TouchControl> touches, int fid)
        {
            for (int i = 0; i < touches.Count; i++)
            {
                var t = touches[i];
                if (t.touchId.ReadValue() != fid) continue;
                if (!t.press.isPressed) return false;
                return IsPointerOverUI(t.position.ReadValue());
            }
            return false;
        }

        /// <summary>
        /// True if any UI element with raycastTarget=true sits at <paramref name="screenPos"/>
        /// on any Canvas in the scene. Works for both mouse and touch (the older
        /// IsOverAnyButton helper only checked a hand-maintained list of rects).
        /// </summary>
        public static bool IsPointerOverUI(Vector2 screenPos)
        {
            var es = EventSystem.current;
            if (es == null) return false;
            if (s_uiPointerEventData == null) s_uiPointerEventData = new PointerEventData(es);
            s_uiPointerEventData.position = screenPos;
            s_uiRaycastResults.Clear();
            es.RaycastAll(s_uiPointerEventData, s_uiRaycastResults);
            return s_uiRaycastResults.Count > 0;
        }

        bool IsOverAnyButton(Vector2 screenPos)
        {
            return IsOver(screenPos, jumpButton)
                || IsOver(screenPos, modeToggleButton)
                || IsOverRect(screenPos, zoomSliderRect);
        }

        static bool IsOver(Vector2 screenPos, VoxHoldButton btn)
        {
            if (btn == null) return false;
            var rt = btn.transform as RectTransform;
            return rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);
        }

        static bool IsOverRect(Vector2 screenPos, RectTransform rt)
        {
            return rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);
        }

        void UpdateModeButtonAppearance()
        {
            if (modeToggleButton == null) return;
            var img = modeToggleButton.GetComponent<Image>();
            if (img != null)
            {
                img.color = mode == InteractMode.Place
                    ? new Color(0.55f, 1f, 0.55f, 0.9f)
                    : new Color(1f, 0.55f, 0.55f, 0.9f);
            }
            if (_modeButtonLabel == null)
                _modeButtonLabel = modeToggleButton.GetComponentInChildren<Text>(includeInactive: true);
            if (_modeButtonLabel != null)
                _modeButtonLabel.text = mode == InteractMode.Place ? "PLACE" : "BREAK";
        }
    }
}

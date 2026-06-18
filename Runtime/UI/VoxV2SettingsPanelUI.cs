using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// In-game settings overlay. Bootstrap creates one of these and hands it references to
    /// <see cref="VoxV2PerformanceSettings"/>, <see cref="VoxV2LookSettings"/>, and the
    /// list of MonoBehaviours that drive player input (so we can disable them while the
    /// panel is open).
    ///
    /// Layout strategy: the panel anchors stretch-to-screen with a 5% margin, so the close
    /// button stays inside the visible area on every aspect ratio. Rows are positioned
    /// manually (no VerticalLayoutGroup) — the previous attempt relied on layout-group +
    /// ContentSizeFitter, which never sized Content correctly and left the ScrollRect with
    /// nothing to scroll. Manual positioning is verbose but bulletproof.
    /// </summary>
    public sealed class VoxV2SettingsPanelUI : MonoBehaviour
    {
        public VoxV2PerformanceSettings perf;
        public VoxV2LookSettings look;
        public VoxV2GameSettings game;

        // Components on the player that handle game input. Disabled while the settings
        // panel is open so dragging through the panel doesn't move the player or place
        // blocks. Set via Build().
        public List<Behaviour> playerInputBehaviours = new List<Behaviour>();

        GameObject _panelGO;
        GameObject _backdropGO;
        GameObject _gearGO;
        RectTransform _content;
        bool _open;
        float _cursorY;             // next row will be placed at this Y on Content (negative)
        const float kRowHeight = 78f;
        const float kRowSpacing = 8f;
        const float kHeaderHeight = 64f;
        const float kHeaderSpacing = 20f;
        const float kSidePad = 24f;

        readonly List<Action> _refreshers = new List<Action>();

        /// <summary>
        /// Builds the settings overlay. By default ALSO builds the top-left "≡" button
        /// that toggles the panel — set <paramref name="buildGearButton"/>=false when
        /// another UI (e.g. the in-game pause menu, or the main menu's Settings button)
        /// is responsible for opening this panel.
        /// </summary>
        public void Build(Transform parentCanvas, VoxV2PerformanceSettings perfSettings,
                          VoxV2LookSettings lookSettings, bool buildGearButton = true,
                          VoxV2GameSettings gameSettings = null)
        {
            perf = perfSettings;
            look = lookSettings;
            game = gameSettings;

            if (buildGearButton)
            {
                var gearRT = MakeButton(parentCanvas, "VoxV2_GearButton", new Vector2(30f, -30f),
                    new Vector2(0f, 1f), new Vector2(120f, 120f), "≡", 84);
                gearRT.GetComponent<Button>().onClick.AddListener(Toggle);
                _gearGO = gearRT.gameObject;
            }

            BuildBackdropAndPanel(parentCanvas);
            BuildRows();
        }

        /// <summary>True while the panel is open (visible).</summary>
        public bool IsOpen => _open;

        /// <summary>Fired AFTER the panel transitions from open to closed. Used by the
        /// pause menu to re-show itself in the pause -> settings -> pause flow.</summary>
        public event System.Action OnClosed;

        /// <summary>Force-open the panel. Used by external openers (pause menu).</summary>
        public void Open()  { if (!_open) Toggle(); }
        /// <summary>Force-close the panel.</summary>
        public void Close() { if (_open)  Toggle(); }

        public void Toggle()
        {
            _open = !_open;
            if (_backdropGO != null) _backdropGO.SetActive(_open);
            if (_panelGO != null)    _panelGO.SetActive(_open);
            if (_gearGO != null)     _gearGO.SetActive(!_open);

            // Freeze game input while the panel is up.
            for (int i = 0; i < playerInputBehaviours.Count; i++)
            {
                var b = playerInputBehaviours[i];
                if (b == null) continue;
                b.enabled = !_open;
            }

            if (_open) RefreshAll();
            else       OnClosed?.Invoke();
        }

        void RefreshAll()
        {
            for (int i = 0; i < _refreshers.Count; i++) _refreshers[i]?.Invoke();
        }

        // ── Backdrop + panel container ─────────────────────────────────────────────
        void BuildBackdropAndPanel(Transform parent)
        {
            // Fullscreen backdrop that eats taps so they don't fall through to the game.
            _backdropGO = new GameObject("VoxV2_SettingsBackdrop", typeof(RectTransform), typeof(Image));
            _backdropGO.transform.SetParent(parent, false);
            var backRT = (RectTransform)_backdropGO.transform;
            backRT.anchorMin = Vector2.zero; backRT.anchorMax = Vector2.one;
            backRT.offsetMin = Vector2.zero; backRT.offsetMax = Vector2.zero;
            var backImg = _backdropGO.GetComponent<Image>();
            backImg.color = new Color(0f, 0f, 0f, 0.55f);
            backImg.raycastTarget = true;
            _backdropGO.SetActive(false);

            // Panel — stretched at 5% margin from each edge so the close button is always
            // visible regardless of aspect ratio.
            _panelGO = new GameObject("VoxV2_SettingsPanel", typeof(RectTransform), typeof(Image));
            _panelGO.transform.SetParent(parent, false);
            var rt = (RectTransform)_panelGO.transform;
            rt.anchorMin = new Vector2(0.05f, 0.05f);
            rt.anchorMax = new Vector2(0.95f, 0.95f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var bg = _panelGO.GetComponent<Image>();
            bg.color = new Color(0.08f, 0.08f, 0.10f, 0.96f);
            bg.raycastTarget = true;
            _panelGO.SetActive(false);

            // Title.
            AddLabel(rt, "VoxV2 — Settings",
                new Vector2(0.5f, 1f), new Vector2(0f, -50f),
                new Vector2(700f, 80f), 52, FontStyle.Bold);

            // Close (X) — anchored to the panel's top-right corner with a comfortable
            // offset so the button stays inside the panel rectangle.
            var closeRT = MakeButton(rt, "Close",
                new Vector2(-20f, -20f), new Vector2(1f, 1f),
                new Vector2(100f, 100f), "X", 56);
            closeRT.pivot = new Vector2(1f, 1f);
            closeRT.GetComponent<Button>().onClick.AddListener(Toggle);

            // ScrollRect that fills the rest of the panel below the title bar.
            var scrollGO = new GameObject("Scroll",
                typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollGO.transform.SetParent(rt, false);
            var srt = (RectTransform)scrollGO.transform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.offsetMin = new Vector2(20f, 20f);
            srt.offsetMax = new Vector2(-20f, -130f);
            scrollGO.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.04f);

            var scroll = scrollGO.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;

            var viewportGO = new GameObject("Viewport",
                typeof(RectTransform), typeof(Image), typeof(Mask));
            viewportGO.transform.SetParent(scrollGO.transform, false);
            var vrt = (RectTransform)viewportGO.transform;
            vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
            vrt.offsetMin = Vector2.zero; vrt.offsetMax = Vector2.zero;
            var vpImg = viewportGO.GetComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0.01f);  // near-invisible but raycastable
            vpImg.raycastTarget = true;
            viewportGO.GetComponent<Mask>().showMaskGraphic = false;
            scroll.viewport = vrt;

            // Content — sizeDelta set manually after rows are placed.
            var contentGO = new GameObject("Content", typeof(RectTransform));
            contentGO.transform.SetParent(viewportGO.transform, false);
            _content = (RectTransform)contentGO.transform;
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;
            _content.sizeDelta = new Vector2(0f, 0f);
            scroll.content = _content;
        }

        // ── Rows ───────────────────────────────────────────────────────────────────
        void BuildRows()
        {
            _cursorY = -kSidePad;

            if (game != null)
            {
                AddHeader("GAME");
                AddSlider("Camera Sensitivity", 0.1f, 3f,
                    () => game.cameraSensitivity,
                    v => { game.cameraSensitivity = v; game.Apply(); },
                    v => v.ToString("0.00"));
            }

            AddHeader("PERFORMANCE");

            AddSlider("Render Scale", 0.4f, 1.0f,
                () => perf.renderScale,
                v => { perf.renderScale = v; perf.Apply(); },
                v => v.ToString("0.00"));

            AddToggleRow("VSync",
                () => perf.vsync,
                v => { perf.vsync = v; perf.Apply(); });

            AddChoiceRow("Target FPS",
                new[] { 30, 60, 120, 0 }, new[] { "30", "60", "120", "Unl." },
                () => perf.targetFps,
                v => { perf.targetFps = v; perf.Apply(); });

            AddChoiceRow("MSAA",
                new[] { 1, 2, 4, 8 }, new[] { "Off", "2×", "4×", "8×" },
                () => perf.msaa,
                v => { perf.msaa = v; perf.Apply(); });

            AddSlider("Shadow Distance", 0f, 150f,
                () => perf.shadowDistance,
                v => { perf.shadowDistance = v; perf.Apply(); },
                v => v < 1f ? "Off" : v.ToString("0"));

            AddHeader("LOOK");

            AddToggleRow("Fog",
                () => look.fog,
                v => { look.fog = v; look.ApplyFog(); });
            AddSlider("  Fog Density", 0f, 0.03f,
                () => look.fogDensity,
                v => { look.fogDensity = v; look.ApplyFog(); },
                v => v.ToString("0.000"));

            AddToggleRow("Sun-tinted Ambient",
                () => look.sunTintedAmbient,
                v => { look.sunTintedAmbient = v; look.ApplyAmbient(); });

            AddToggleRow("Grass Tint",
                () => look.grassTint,
                v => { look.grassTint = v; look.ApplyShaderToggles(); });
            AddSlider("  Grass Strength", 0f, 0.5f,
                () => look.grassTintStrength,
                v => { look.grassTintStrength = v; look.ApplyShaderToggles(); },
                v => v.ToString("0.00"));

            AddToggleRow("Wind Sway (foliage)",
                () => look.windSway,
                v => { look.windSway = v; look.ApplyShaderToggles(); });

            AddToggleRow("Water Animation",
                () => look.waterAnim,
                v => { look.waterAnim = v; look.ApplyWater(); });

            AddToggleRow("Bloom",
                () => look.bloom,
                v => { look.bloom = v; look.ApplyPostFX(); });
            AddSlider("  Bloom Intensity", 0f, 2f,
                () => look.bloomIntensity,
                v => { look.bloomIntensity = v; look.ApplyPostFX(); },
                v => v.ToString("0.00"));

            AddToggleRow("Tonemapping",
                () => look.tonemapping,
                v => { look.tonemapping = v; look.ApplyPostFX(); });

            AddToggleRow("Color Grading",
                () => look.colorGrade,
                v => { look.colorGrade = v; look.ApplyPostFX(); });
            AddSlider("  Warmth", -100f, 100f,
                () => look.warmth,
                v => { look.warmth = v; look.ApplyPostFX(); },
                v => v.ToString("0"));
            AddSlider("  Saturation", -100f, 100f,
                () => look.saturation,
                v => { look.saturation = v; look.ApplyPostFX(); },
                v => v.ToString("0"));
            AddSlider("  Exposure", -2f, 2f,
                () => look.exposure,
                v => { look.exposure = v; look.ApplyPostFX(); },
                v => v.ToString("0.00"));

            AddHeader("SUN & SHADOWS");

            AddSlider("Sun Intensity", 0f, 3f,
                () => look.sunIntensity,
                v => { look.sunIntensity = v; look.ApplySun(); },
                v => v.ToString("0.00"));

            AddSlider("World Brightness", 0.3f, 2.5f,
                () => look.mainLightStrength,
                v => { look.mainLightStrength = v; look.ApplyShaderToggles(); },
                v => v.ToString("0.00"));

            AddToggleRow("Soft Sun Shadows",
                () => look.sunShadows,
                v => { look.sunShadows = v; look.ApplySun(); });
            AddSlider("  Shadow Strength", 0f, 1f,
                () => look.shadowStrength,
                v => { look.shadowStrength = v; look.ApplyShaderToggles(); },
                v => v.ToString("0.00"));
            AddSlider("  Shadow Floor", 0.1f, 1f,
                () => look.shadowFloor,
                v => { look.shadowFloor = v; look.ApplyShaderToggles(); },
                v => v.ToString("0.00"));

            AddToggleRow("Sun Halo / God Rays",
                () => look.godRays,
                v => { look.godRays = v; look.ApplyShaderToggles(); });
            AddSlider("  Halo Strength", 0f, 1f,
                () => look.godRaysStrength,
                v => { look.godRaysStrength = v; look.ApplyShaderToggles(); },
                v => v.ToString("0.00"));
            AddSlider("  Halo Sharpness", 1f, 32f,
                () => look.godRaysSharpness,
                v => { look.godRaysSharpness = v; look.ApplyShaderToggles(); },
                v => v.ToString("0"));

            // Spacer + reset row.
            _cursorY -= 20f;
            AddResetRow();

            // Finalize content height.
            _cursorY -= kSidePad;
            _content.sizeDelta = new Vector2(0f, Mathf.Abs(_cursorY));
        }

        void AddResetRow()
        {
            var row = NewRow("ResetRow");

            var btnRT = MakeButton(row.transform, "ResetAll",
                new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(400f, 64f), "Reset All to Defaults", 30);
            btnRT.pivot = new Vector2(0.5f, 0.5f);
            btnRT.GetComponent<Image>().color = new Color(0.55f, 0.20f, 0.20f, 0.95f);
            btnRT.GetComponent<Button>().onClick.AddListener(() =>
            {
                if (game != null) game.ResetToDefaults();
                if (perf != null) perf.ResetToDefaults();
                if (look != null) look.ResetToDefaults();
                RefreshAll();
            });
        }

        // ── Row builders ───────────────────────────────────────────────────────────

        void AddHeader(string text)
        {
            var go = new GameObject("H_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(_content, false);
            var rt = (RectTransform)go.transform;
            PlaceRow(rt, kHeaderHeight);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleLeft;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 40;
            t.fontStyle = FontStyle.Bold;
            t.color = new Color(1f, 0.85f, 0.4f, 1f);
            t.raycastTarget = false;
            _cursorY -= kHeaderSpacing;
        }

        void AddToggleRow(string label, Func<bool> getter, Action<bool> setter)
        {
            var row = NewRow("Toggle_" + label);
            AddRowLabel(row, label);

            var btnRT = MakeButton(row.transform, "btn", new Vector2(-10f, 0f),
                new Vector2(1f, 0.5f), new Vector2(220f, 64f),
                getter() ? "ON" : "OFF", 32);
            btnRT.pivot = new Vector2(1f, 0.5f);
            var btnImg = btnRT.GetComponent<Image>();
            var btnText = btnRT.GetComponentInChildren<Text>();
            UpdateToggleVisual(btnImg, btnText, getter());

            btnRT.GetComponent<Button>().onClick.AddListener(() =>
            {
                bool v = !getter();
                setter(v);
                UpdateToggleVisual(btnImg, btnText, v);
            });
            _refreshers.Add(() => UpdateToggleVisual(btnImg, btnText, getter()));
        }

        static void UpdateToggleVisual(Image bg, Text text, bool on)
        {
            bg.color = on ? new Color(0.20f, 0.65f, 0.30f, 0.95f) : new Color(0.55f, 0.20f, 0.20f, 0.95f);
            text.text = on ? "ON" : "OFF";
        }

        void AddSlider(string label, float min, float max,
                       Func<float> getter, Action<float> setter, Func<float, string> fmt)
        {
            var row = NewRow("Slider_" + label);
            AddRowLabel(row, label);

            // Value text on the far right.
            var valueGO = new GameObject("Value", typeof(RectTransform), typeof(Text));
            valueGO.transform.SetParent(row.transform, false);
            var vtRT = (RectTransform)valueGO.transform;
            vtRT.anchorMin = new Vector2(1f, 0.5f); vtRT.anchorMax = new Vector2(1f, 0.5f);
            vtRT.pivot = new Vector2(1f, 0.5f);
            vtRT.anchoredPosition = new Vector2(-10f, 0f);
            vtRT.sizeDelta = new Vector2(140f, 48f);
            var vt = valueGO.GetComponent<Text>();
            vt.alignment = TextAnchor.MiddleRight;
            vt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            vt.fontSize = 28;
            vt.color = new Color(1f, 1f, 0.7f, 0.95f);
            vt.raycastTarget = false;
            vt.text = fmt(getter());

            // Slider track between label and value.
            var sliderGO = new GameObject("Slider",
                typeof(RectTransform), typeof(Image), typeof(Slider));
            sliderGO.transform.SetParent(row.transform, false);
            var srt = (RectTransform)sliderGO.transform;
            srt.anchorMin = new Vector2(0f, 0.5f); srt.anchorMax = new Vector2(1f, 0.5f);
            srt.pivot = new Vector2(0.5f, 0.5f);
            srt.offsetMin = new Vector2(370f, -16f);
            srt.offsetMax = new Vector2(-170f, 16f);
            sliderGO.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.18f);

            var area = new GameObject("Area", typeof(RectTransform));
            area.transform.SetParent(sliderGO.transform, false);
            var art = (RectTransform)area.transform;
            art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one;
            art.offsetMin = Vector2.zero; art.offsetMax = Vector2.zero;

            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(area.transform, false);
            var hrt = (RectTransform)handle.transform;
            hrt.sizeDelta = new Vector2(38f, 54f);
            handle.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.95f);

            var slider = sliderGO.GetComponent<Slider>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = getter();
            slider.handleRect = hrt;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.onValueChanged.AddListener(v =>
            {
                setter(v);
                vt.text = fmt(v);
            });
            _refreshers.Add(() =>
            {
                slider.SetValueWithoutNotify(getter());
                vt.text = fmt(getter());
            });
        }

        void AddChoiceRow(string label, int[] values, string[] labels,
                          Func<int> getter, Action<int> setter)
        {
            var row = NewRow("Choice_" + label);
            AddRowLabel(row, label);

            int n = values.Length;
            float btnWidth = 110f;
            float spacing = 6f;
            var images = new Image[n];
            for (int i = 0; i < n; i++)
            {
                int captured = i;
                float x = -10f - (n - 1 - i) * (btnWidth + spacing);
                var btnRT = MakeButton(row.transform, $"opt_{values[i]}",
                    new Vector2(x, 0f), new Vector2(1f, 0.5f),
                    new Vector2(btnWidth, 60f), labels[i], 28);
                btnRT.pivot = new Vector2(1f, 0.5f);
                images[i] = btnRT.GetComponent<Image>();
                btnRT.GetComponent<Button>().onClick.AddListener(() =>
                {
                    setter(values[captured]);
                    RefreshChoice(values, getter, images);
                });
            }
            RefreshChoice(values, getter, images);
            _refreshers.Add(() => RefreshChoice(values, getter, images));
        }

        static void RefreshChoice(int[] values, Func<int> getter, Image[] images)
        {
            int sel = getter();
            for (int i = 0; i < values.Length; i++)
            {
                bool isSel = values[i] == sel;
                images[i].color = isSel
                    ? new Color(0.20f, 0.55f, 0.85f, 0.95f)
                    : new Color(0.30f, 0.30f, 0.32f, 0.85f);
            }
        }

        // ── Row plumbing ───────────────────────────────────────────────────────────

        GameObject NewRow(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_content, false);
            PlaceRow((RectTransform)go.transform, kRowHeight);
            return go;
        }

        void PlaceRow(RectTransform rt, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(kSidePad, 0f);
            rt.offsetMax = new Vector2(-kSidePad, 0f);
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, h);
            rt.anchoredPosition = new Vector2(0f, _cursorY);
            _cursorY -= (h + kRowSpacing);
        }

        static void AddRowLabel(GameObject row, string text)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(row.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(10f, 0f);
            rt.sizeDelta = new Vector2(360f, 0f);
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleLeft;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 28;
            t.color = new Color(1f, 1f, 1f, 0.92f);
            t.raycastTarget = false;
        }

        static RectTransform MakeButton(Transform parent, string name, Vector2 anchoredPos,
                                        Vector2 anchor, Vector2 size, string label, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = new Color(0.30f, 0.30f, 0.32f, 0.85f);
            img.raycastTarget = true;

            var labelGO = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(go.transform, false);
            var lrt = (RectTransform)labelGO.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            var t = labelGO.GetComponent<Text>();
            t.text = label;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = fontSize;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.raycastTarget = false;

            return rt;
        }

        static void AddLabel(RectTransform parent, string text, Vector2 anchor,
                             Vector2 anchoredPos, Vector2 size, int fontSize, FontStyle style)
        {
            var go = new GameObject("L_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = Color.white;
            t.raycastTarget = false;
        }
    }
}

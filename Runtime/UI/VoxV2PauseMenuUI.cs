using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// In-match pause menu. Built by VoxV2Bootstrap on the settings canvas. Owns:
    /// - The top-left "≡" button (replaces the old gear button on the settings panel).
    /// - A modal overlay with three buttons: Resume / Settings / Exit to Main Menu.
    /// - Time.timeScale gating in single-player.
    ///
    /// The Settings button forwards to the existing <see cref="VoxV2SettingsPanelUI"/>
    /// (which the bootstrap has already built without its own gear button).
    /// </summary>
    public sealed class VoxV2PauseMenuUI : MonoBehaviour
    {
        public VoxV2SettingsPanelUI settingsPanel;
        public string mainMenuSceneName = "VoxV2_MainMenu";
        [Tooltip("If true, pausing freezes Time.timeScale. If false (multiplayer), pause is local-only — the game keeps running for everyone.")]
        public bool pauseTimeScale = true;

        GameObject _hamburgerGO;
        GameObject _panelGO;
        GameObject _backdropGO;
        bool _open;
        float _savedTimeScale = 1f;

        public void Build(Transform parentCanvas, VoxV2SettingsPanelUI panel, bool multiplayer = false)
        {
            settingsPanel = panel;
            pauseTimeScale = !multiplayer;

            // Top-left ≡ button. Same look as the previous gear button.
            var hamburgerRT = MakeButton(parentCanvas, "VoxV2_PauseButton",
                new Vector2(30f, -30f), new Vector2(0f, 1f),
                new Vector2(120f, 120f), "≡", 84);
            hamburgerRT.GetComponent<Button>().onClick.AddListener(Open);
            _hamburgerGO = hamburgerRT.gameObject;

            BuildOverlay(parentCanvas);
        }

        void BuildOverlay(Transform parent)
        {
            _backdropGO = new GameObject("VoxV2_PauseBackdrop", typeof(RectTransform), typeof(Image));
            _backdropGO.transform.SetParent(parent, false);
            var brt = (RectTransform)_backdropGO.transform;
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero; brt.offsetMax = Vector2.zero;
            var backImg = _backdropGO.GetComponent<Image>();
            backImg.color = new Color(0f, 0f, 0f, 0.65f);
            backImg.raycastTarget = true;
            _backdropGO.SetActive(false);

            _panelGO = new GameObject("VoxV2_PausePanel", typeof(RectTransform), typeof(Image));
            _panelGO.transform.SetParent(parent, false);
            var rt = (RectTransform)_panelGO.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(700f, 900f);
            rt.anchoredPosition = Vector2.zero;
            _panelGO.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.10f, 0.97f);
            _panelGO.SetActive(false);

            AddText(rt, "Paused", new Vector2(0f, -80f), new Vector2(600f, 120f),
                72, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);

            // Three primary buttons, stacked.
            float btnH = 130f;
            float spacing = 36f;
            float y0 = -260f;
            int i = 0;

            MakePrimaryButton(rt, "Resume", new Vector2(0f, y0 - (btnH + spacing) * i++), btnH,
                Resume, new Color(0.25f, 0.65f, 0.30f, 0.95f));

            MakePrimaryButton(rt, "Settings", new Vector2(0f, y0 - (btnH + spacing) * i++), btnH,
                OpenSettings, new Color(0.30f, 0.55f, 0.85f, 0.95f));

            MakePrimaryButton(rt, "Exit to Main Menu", new Vector2(0f, y0 - (btnH + spacing) * i++), btnH,
                ExitToMenu, new Color(0.65f, 0.25f, 0.25f, 0.95f));
        }

        public void Open()
        {
            if (_open) return;
            _open = true;
            if (pauseTimeScale)
            {
                _savedTimeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            if (_hamburgerGO != null) _hamburgerGO.SetActive(false);
            if (_backdropGO  != null) _backdropGO.SetActive(true);
            if (_panelGO     != null) _panelGO.SetActive(true);
        }

        public void Resume()
        {
            if (!_open) return;
            _open = false;
            if (pauseTimeScale) Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            if (_hamburgerGO != null) _hamburgerGO.SetActive(true);
            if (_backdropGO  != null) _backdropGO.SetActive(false);
            if (_panelGO     != null) _panelGO.SetActive(false);
        }

        void OpenSettings()
        {
            if (settingsPanel == null) return;

            // Hide the pause panel + its backdrop while settings is showing — the
            // settings panel has its own backdrop, so two on top of each other would
            // double-dim the screen. Time.timeScale stays at 0 (single-player) so the
            // game is still paused. When settings closes we get OnClosed and restore
            // the pause UI to where the user left it.
            if (_panelGO != null)    _panelGO.SetActive(false);
            if (_backdropGO != null) _backdropGO.SetActive(false);

            settingsPanel.OnClosed += OnSettingsClosed;
            settingsPanel.Open();
        }

        void OnSettingsClosed()
        {
            if (settingsPanel != null) settingsPanel.OnClosed -= OnSettingsClosed;

            // If the user exited via "Exit to Main Menu" (or some other path that left
            // the pause menu in a not-open state), don't resurrect a pause UI on top of
            // whatever's there now. _open tracks the user's pause-menu intent.
            if (!_open) return;

            if (_backdropGO != null) _backdropGO.SetActive(true);
            if (_panelGO != null)    _panelGO.SetActive(true);
        }

        void ExitToMenu()
        {
            // Restore timescale before changing scenes — otherwise the menu opens
            // with timeScale=0 and its UI would be frozen.
            Time.timeScale = 1f;
            VoxV2MatchLauncher.ReturnToMenu(mainMenuSceneName);
        }

        // ── UI helpers ─────────────────────────────────────────────────────────────
        static RectTransform MakeButton(Transform parent, string name, Vector2 anchoredPos,
                                        Vector2 anchor, Vector2 size, string label, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = new Color(0.30f, 0.30f, 0.32f, 0.85f);
            AddText(go.transform, label, Vector2.zero, size, fontSize, FontStyle.Bold,
                TextAnchor.MiddleCenter, Color.white);
            return rt;
        }

        static void MakePrimaryButton(Transform parent, string label, Vector2 anchoredPos,
                                      float height, System.Action onClick, Color color)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(560f, height);
            go.GetComponent<Image>().color = color;
            AddText(go.transform, label, Vector2.zero, new Vector2(560f, height),
                44, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            go.GetComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
        }

        static void AddText(Transform parent, string text, Vector2 anchoredPos, Vector2 size,
                            int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("T_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            // For root-level overlay text we anchor to top-center; for button labels the
            // parent is the button rect and stretching keeps the label centered.
            if (size.x > 0 && size.y > 0 && anchoredPos == Vector2.zero)
            {
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            }
            else
            {
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = anchoredPos;
                rt.sizeDelta = size;
            }
            var t = go.GetComponent<Text>();
            t.text = text;
            t.alignment = align;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.raycastTarget = false;
        }
    }
}

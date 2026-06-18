using System;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Quickplay sub-screen. Loads every <see cref="VoxRtsMode"/> from
    /// <c>Resources/Modes/</c> and renders one card per mode. Tap a card to start a
    /// match with that mode. Faction selection comes later — for now the chosen mode
    /// just hands off to <see cref="VoxV2MatchLauncher"/>.
    /// </summary>
    public sealed class VoxV2QuickplayScreen : MonoBehaviour
    {
        string _matchSceneName;

        public void Build(Transform root, string matchSceneName, Action onBack)
        {
            _matchSceneName = matchSceneName;

            // Title
            AddText(root, "Quickplay", 0.5f, 1f, new Vector2(0f, -40f),
                new Vector2(600f, 100f), 64, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);

            // Back button
            var backRT = MakeButton(root, "Back", new Vector2(30f, -30f),
                new Vector2(0f, 1f), new Vector2(200f, 100f), "← Back", 36);
            backRT.GetComponent<Button>().onClick.AddListener(() => onBack?.Invoke());

            // Mode cards. For now restrict Quickplay to 1v1 Duel only — Conquest /
            // Invasion exist as SOs but their gameplay isn't complete enough to play
            // (multi-team AI, asymmetric setups). Show them again once they're real.
            var allModes = Resources.LoadAll<VoxRtsMode>("Modes");
            var modes = System.Array.FindAll(allModes ?? new VoxRtsMode[0],
                m => m != null && m.id == "duel");
            if (modes == null || modes.Length == 0)
            {
                AddText(root, "(No VoxRtsMode assets found in Resources/Modes/. Use the\n" +
                              "VoxV2 → Setup window to create some.)",
                    0.5f, 0.5f, Vector2.zero, new Vector2(900f, 200f),
                    32, FontStyle.Normal, TextAnchor.MiddleCenter,
                    new Color(1f, 0.7f, 0.5f, 1f));
                return;
            }

            float cardW = 600f;
            float cardH = 200f;
            float spacing = 30f;
            float y0 = -200f;
            for (int i = 0; i < modes.Length; i++)
            {
                var mode = modes[i];
                BuildModeCard(root, mode, new Vector2(0f, y0 - (cardH + spacing) * i), new Vector2(cardW, cardH));
            }
        }

        void BuildModeCard(Transform parent, VoxRtsMode mode, Vector2 anchoredPos, Vector2 size)
        {
            var go = new GameObject("Card_" + mode.id, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = new Color(0.20f, 0.55f, 0.85f, 0.95f);

            // Title
            AddText(go.transform, mode.displayName, 0f, 1f, new Vector2(28f, -20f),
                new Vector2(size.x - 56f, 60f), 40, FontStyle.Bold, TextAnchor.UpperLeft, Color.white);
            // Description
            AddText(go.transform, mode.description, 0f, 1f, new Vector2(28f, -80f),
                new Vector2(size.x - 56f, size.y - 100f), 26, FontStyle.Normal, TextAnchor.UpperLeft,
                new Color(1f, 1f, 1f, 0.85f));

            go.GetComponent<Button>().onClick.AddListener(() =>
            {
                VoxV2MatchLauncher.StartQuickplay(mode, _matchSceneName);
            });
        }

        static RectTransform MakeButton(Transform parent, string name, Vector2 anchoredPos,
                                        Vector2 anchor, Vector2 size, string label, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = new Color(0.30f, 0.30f, 0.32f, 0.95f);
            AddText(go.transform, label, 0.5f, 0.5f, Vector2.zero, size,
                fontSize, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            return rt;
        }

        static void AddText(Transform parent, string text, float ax, float ay, Vector2 anchoredPos,
                            Vector2 size, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("T", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(ax, ay); rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(ax, ay);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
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

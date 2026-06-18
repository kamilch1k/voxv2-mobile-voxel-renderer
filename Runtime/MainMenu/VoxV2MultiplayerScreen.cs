using System;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Multiplayer sub-screen — skeleton only. Buttons are wired but the actual NGO /
    /// transport code is deferred until single-player gameplay works (per the design
    /// doc §10.4). For now the buttons log + show a "Coming soon" toast.
    /// </summary>
    public sealed class VoxV2MultiplayerScreen : MonoBehaviour
    {
        Text _statusText;

        public void Build(Transform root, string matchSceneName, Action onBack)
        {
            AddText(root, "Multiplayer", 0.5f, 1f, new Vector2(0f, -40f),
                new Vector2(600f, 100f), 64, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);

            var backRT = MakeButton(root, "Back", new Vector2(30f, -30f),
                new Vector2(0f, 1f), new Vector2(200f, 100f), "← Back", 36);
            backRT.GetComponent<Button>().onClick.AddListener(() => onBack?.Invoke());

            // Host / Join buttons.
            VoxV2MainMenuBootstrap.MakeMenuButton(root, "Host Local Game", new Vector2(0f, -260f), 110f,
                () => SetStatus("Hosting — coming soon. Single-player gameplay lands first."));
            VoxV2MainMenuBootstrap.MakeMenuButton(root, "Join Local Game", new Vector2(0f, -400f), 110f,
                () => SetStatus("Join LAN — coming soon."));

            // Status line at the bottom.
            var statusGO = new GameObject("Status", typeof(RectTransform), typeof(Text));
            statusGO.transform.SetParent(root, false);
            var rt = (RectTransform)statusGO.transform;
            rt.anchorMin = new Vector2(0.5f, 0f); rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 80f);
            rt.sizeDelta = new Vector2(900f, 100f);
            _statusText = statusGO.GetComponent<Text>();
            _statusText.alignment = TextAnchor.MiddleCenter;
            _statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _statusText.fontSize = 28;
            _statusText.color = new Color(1f, 0.8f, 0.5f, 0.9f);
            _statusText.raycastTarget = false;
        }

        void SetStatus(string s)
        {
            if (_statusText != null) _statusText.text = s;
            Debug.Log("[VoxV2 Multiplayer] " + s);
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

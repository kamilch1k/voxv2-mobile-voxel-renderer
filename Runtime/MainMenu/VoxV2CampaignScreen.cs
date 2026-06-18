using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// 9 Kings-style campaign map screen. Renders the map background and places one
    /// button per <see cref="CampaignNode"/> at its normalised position. Locked nodes
    /// are dim + non-interactable; completed nodes carry a small badge.
    ///
    /// Tap a node → <see cref="VoxV2MatchLauncher.StartCampaignLevel"/> loads the match
    /// scene with that level's mode + seed.
    /// </summary>
    public sealed class VoxV2CampaignScreen : MonoBehaviour
    {
        VoxV2CampaignMap _map;
        string _matchSceneName;
        RectTransform _mapRT;
        readonly List<NodeView> _nodes = new List<NodeView>();

        class NodeView
        {
            public CampaignNode node;
            public Button button;
            public Image image;
            public Text label;
            public Text badge;
        }

        public void Build(Transform root, VoxV2CampaignMap map, string matchSceneName, Action onBack)
        {
            _map = map;
            _matchSceneName = matchSceneName;

            // Title
            AddText(root, "Campaign", 0.5f, 1f, new Vector2(0f, -40f), new Vector2(600f, 100f),
                64, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);

            // Back button — top-left
            var backRT = MakeButton(root, "Back", new Vector2(30f, -30f),
                new Vector2(0f, 1f), new Vector2(200f, 100f), "← Back", 36);
            backRT.GetComponent<Button>().onClick.AddListener(() => onBack?.Invoke());

            // Reset progress button — top-right
            var resetRT = MakeButton(root, "ResetProgress", new Vector2(-30f, -30f),
                new Vector2(1f, 1f), new Vector2(280f, 100f), "Reset Progress", 30);
            resetRT.pivot = new Vector2(1f, 1f);
            resetRT.GetComponent<Image>().color = new Color(0.55f, 0.20f, 0.20f, 0.95f);
            resetRT.GetComponent<Button>().onClick.AddListener(() =>
            {
                VoxV2CampaignProgress.ResetAll(_map);
                RefreshNodes();
            });

            // Map area — stretched, sits between the title bar and the bottom edge.
            var mapGO = new GameObject("Map", typeof(RectTransform), typeof(Image));
            mapGO.transform.SetParent(root, false);
            _mapRT = (RectTransform)mapGO.transform;
            _mapRT.anchorMin = new Vector2(0f, 0f);
            _mapRT.anchorMax = new Vector2(1f, 1f);
            _mapRT.offsetMin = new Vector2(40f, 40f);
            _mapRT.offsetMax = new Vector2(-40f, -160f);
            var mapImg = mapGO.GetComponent<Image>();
            if (_map.mapBackground != null)
            {
                mapImg.sprite = _map.mapBackground;
                mapImg.preserveAspect = true;
            }
            else
            {
                mapImg.color = new Color(0.15f, 0.18f, 0.25f, 1f);
            }
            mapImg.raycastTarget = false;

            // Build nodes.
            for (int i = 0; i < _map.nodes.Count; i++)
                BuildNode(_map.nodes[i]);

            RefreshNodes();
        }

        void OnEnable()
        {
            RefreshNodes();
        }

        void BuildNode(CampaignNode n)
        {
            if (n == null) return;
            var go = new GameObject("Node_" + n.id, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(_mapRT, false);
            var rt = (RectTransform)go.transform;
            // Anchor to the normalised position on the map background.
            rt.anchorMin = n.position;
            rt.anchorMax = n.position;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(120f, 120f);

            var img = go.GetComponent<Image>();
            img.color = new Color(0.85f, 0.85f, 0.85f, 1f);
            img.raycastTarget = true;

            var labelGO = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(go.transform, false);
            var lrt = (RectTransform)labelGO.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            var label = labelGO.GetComponent<Text>();
            label.text = (n.level != null) ? n.level.displayName : n.id;
            label.alignment = TextAnchor.MiddleCenter;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 24;
            label.fontStyle = FontStyle.Bold;
            label.color = new Color(0.06f, 0.06f, 0.08f, 1f);
            label.raycastTarget = false;

            // Star badge in top-right corner (empty until completed).
            var badgeGO = new GameObject("Badge", typeof(RectTransform), typeof(Text));
            badgeGO.transform.SetParent(go.transform, false);
            var brt = (RectTransform)badgeGO.transform;
            brt.anchorMin = new Vector2(1f, 1f); brt.anchorMax = new Vector2(1f, 1f);
            brt.pivot = new Vector2(1f, 1f);
            brt.anchoredPosition = new Vector2(-4f, -4f);
            brt.sizeDelta = new Vector2(40f, 30f);
            var badge = badgeGO.GetComponent<Text>();
            badge.alignment = TextAnchor.MiddleRight;
            badge.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            badge.fontSize = 22;
            badge.fontStyle = FontStyle.Bold;
            badge.color = new Color(1f, 0.85f, 0.2f, 1f);
            badge.raycastTarget = false;

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                if (n.level == null) return;
                VoxV2MatchLauncher.StartCampaignLevel(n.level, _matchSceneName);
            });

            _nodes.Add(new NodeView { node = n, button = btn, image = img, label = label, badge = badge });
        }

        void RefreshNodes()
        {
            for (int i = 0; i < _nodes.Count; i++)
            {
                var v = _nodes[i];
                bool completed = VoxV2CampaignProgress.IsCompleted(v.node.id);
                bool unlocked  = VoxV2CampaignProgress.IsUnlocked(_map, v.node);

                v.button.interactable = unlocked;
                v.label.color = unlocked
                    ? new Color(0.06f, 0.06f, 0.08f, 1f)
                    : new Color(0.30f, 0.30f, 0.35f, 1f);
                v.image.color = !unlocked
                    ? new Color(0.45f, 0.45f, 0.50f, 0.85f)
                    : completed
                        ? new Color(0.55f, 0.85f, 0.55f, 1f)
                        : new Color(0.95f, 0.95f, 0.95f, 1f);

                int stars = VoxV2CampaignProgress.GetStars(v.node.id);
                v.badge.text = stars > 0 ? new string('★', Mathf.Clamp(stars, 0, 3)) : "";
            }
        }

        // ── helpers (kept local — main menu has the same kind of MakeButton) ──────
        static RectTransform MakeButton(Transform parent, string name, Vector2 anchoredPos,
                                        Vector2 anchor, Vector2 size, string label, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = new Color(0.30f, 0.30f, 0.32f, 0.95f);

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

        static void AddText(Transform parent, string text, float ax, float ay, Vector2 anchoredPos,
                            Vector2 size, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("T_" + text, typeof(RectTransform), typeof(Text));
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

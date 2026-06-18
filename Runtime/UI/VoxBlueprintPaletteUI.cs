using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Top-of-screen horizontal palette of blueprint slots. Tap/click a slot to select it
    /// (becomes the active blueprint for placement). Tapping the selected slot again
    /// cancels selection. Mirrors the main game's BuildingMenuUI shape but writes to
    /// <see cref="VoxBlueprintSystem"/> instead of BuildingSystem.
    /// </summary>
    public sealed class VoxBlueprintPaletteUI : MonoBehaviour
    {
        public VoxBlueprintSystem blueprints;
        public RectTransform parent;

        const float SlotW = 180f;
        const float SlotH = 90f;
        const float SlotPad = 12f;

        Text[] _slotLabels;
        Image[] _slotBgs;

        void Start()
        {
            if (blueprints == null || parent == null) return;
            BuildSlots();
            blueprints.SelectionChanged += Refresh;
            Refresh();
        }

        void OnDestroy()
        {
            if (blueprints != null) blueprints.SelectionChanged -= Refresh;
        }

        void BuildSlots()
        {
            int n = blueprints.blueprints.Count;
            float totalW = n * SlotW + (n - 1) * SlotPad;
            float startX = -totalW * 0.5f + SlotW * 0.5f;

            _slotLabels = new Text[n];
            _slotBgs = new Image[n];
            for (int i = 0; i < n; i++)
            {
                var go = new GameObject($"Bp_{i}", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(startX + i * (SlotW + SlotPad), -20f);
                rt.sizeDelta = new Vector2(SlotW, SlotH);

                var bg = go.GetComponent<Image>();
                bg.color = SlotColor(false);
                bg.raycastTarget = true;
                _slotBgs[i] = bg;

                var btn = go.AddComponent<Button>();
                int captured = i;
                btn.onClick.AddListener(() =>
                {
                    if (blueprints.selectedIndex == captured) blueprints.Cancel();
                    else blueprints.Select(captured);
                });

                var labelGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
                labelGO.transform.SetParent(go.transform, false);
                var lrt = (RectTransform)labelGO.transform;
                lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
                lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
                var lt = labelGO.GetComponent<Text>();
                lt.text = blueprints.blueprints[i].name;
                lt.alignment = TextAnchor.MiddleCenter;
                lt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                lt.fontSize = 30;
                lt.fontStyle = FontStyle.Bold;
                lt.color = new Color(0.07f, 0.07f, 0.07f, 0.95f);
                lt.raycastTarget = false;
                _slotLabels[i] = lt;
            }
        }

        void Refresh()
        {
            if (_slotBgs == null) return;
            for (int i = 0; i < _slotBgs.Length; i++)
                _slotBgs[i].color = SlotColor(i == blueprints.selectedIndex);
        }

        static Color SlotColor(bool selected) => selected
            ? new Color(1f, 0.85f, 0.4f, 0.95f)
            : new Color(0.92f, 0.92f, 0.95f, 0.65f);
    }
}

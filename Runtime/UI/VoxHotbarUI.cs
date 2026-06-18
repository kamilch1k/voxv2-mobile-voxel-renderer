using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Bottom-center horizontal hotbar showing the current build-system slots, their block
    /// type abbreviation, and counts. Tap a slot to select; selected slot has a yellow tint.
    /// Refreshes on InventoryChanged events from <see cref="VoxBuildSystem"/>.
    /// </summary>
    public sealed class VoxHotbarUI : MonoBehaviour
    {
        public VoxBuildSystem build;
        public RectTransform parent;

        readonly List<RectTransform> _slots = new List<RectTransform>();
        readonly List<Text> _slotNames = new List<Text>();
        readonly List<Text> _slotCounts = new List<Text>();
        readonly List<Image> _slotBgs = new List<Image>();

        const float SlotSize = 110f;
        const float SlotPad  = 12f;

        void Start()
        {
            if (build == null || parent == null) return;
            BuildSlots();
            build.InventoryChanged += Refresh;
            Refresh();
        }

        void OnDestroy()
        {
            if (build != null) build.InventoryChanged -= Refresh;
        }

        void BuildSlots()
        {
            int n = build.hotbar.Count;
            float totalW = n * SlotSize + (n - 1) * SlotPad;
            float startX = -totalW * 0.5f + SlotSize * 0.5f;

            for (int i = 0; i < n; i++)
            {
                var slotGO = new GameObject($"Slot_{i}", typeof(RectTransform), typeof(Image));
                slotGO.transform.SetParent(parent, false);
                var rt = (RectTransform)slotGO.transform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = new Vector2(startX + i * (SlotSize + SlotPad), 30f);
                rt.sizeDelta = new Vector2(SlotSize, SlotSize);

                var bg = slotGO.GetComponent<Image>();
                bg.color = SlotColor(build.hotbar[i], false);
                bg.raycastTarget = true;

                var btn = slotGO.AddComponent<Button>();
                int captured = i;
                btn.onClick.AddListener(() => build.SelectHotbar(captured));

                var nameGO = new GameObject("Name", typeof(RectTransform), typeof(Text));
                nameGO.transform.SetParent(slotGO.transform, false);
                var nameRT = (RectTransform)nameGO.transform;
                nameRT.anchorMin = new Vector2(0, 0.5f); nameRT.anchorMax = new Vector2(1, 1);
                nameRT.offsetMin = Vector2.zero; nameRT.offsetMax = Vector2.zero;
                var nameTxt = nameGO.GetComponent<Text>();
                nameTxt.text = AbbreviateBlock(build.hotbar[i]);
                nameTxt.alignment = TextAnchor.MiddleCenter;
                nameTxt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                nameTxt.fontSize = 26;
                nameTxt.fontStyle = FontStyle.Bold;
                nameTxt.color = new Color(0.05f, 0.05f, 0.05f, 0.95f);
                nameTxt.raycastTarget = false;

                var countGO = new GameObject("Count", typeof(RectTransform), typeof(Text));
                countGO.transform.SetParent(slotGO.transform, false);
                var countRT = (RectTransform)countGO.transform;
                countRT.anchorMin = Vector2.zero; countRT.anchorMax = new Vector2(1, 0.5f);
                countRT.offsetMin = Vector2.zero; countRT.offsetMax = Vector2.zero;
                var countTxt = countGO.GetComponent<Text>();
                countTxt.text = "0";
                countTxt.alignment = TextAnchor.MiddleCenter;
                countTxt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                countTxt.fontSize = 38;
                countTxt.fontStyle = FontStyle.Bold;
                countTxt.color = new Color(1f, 1f, 1f, 0.95f);
                var outline = countGO.AddComponent<Outline>();
                outline.effectColor = new Color(0, 0, 0, 0.85f);
                outline.effectDistance = new Vector2(2, -2);
                countTxt.raycastTarget = false;

                _slots.Add(rt);
                _slotNames.Add(nameTxt);
                _slotCounts.Add(countTxt);
                _slotBgs.Add(bg);
            }
        }

        void Refresh()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                VoxBlock b = build.hotbar[i];
                _slotCounts[i].text = build.GetCount(b).ToString();
                bool selected = i == build.selectedHotbarIndex;
                _slotBgs[i].color = SlotColor(b, selected);
            }
        }

        // Representative block colors so the hotbar is visually parseable without per-block icons.
        static Color SlotColor(VoxBlock b, bool selected)
        {
            Color c;
            switch (b)
            {
                case VoxBlock.Grass:          c = new Color(0.42f, 0.72f, 0.30f); break;
                case VoxBlock.Dirt:           c = new Color(0.55f, 0.40f, 0.26f); break;
                case VoxBlock.Sand:           c = new Color(0.92f, 0.86f, 0.60f); break;
                case VoxBlock.Rock:           c = new Color(0.55f, 0.55f, 0.58f); break;
                case VoxBlock.Snow:           c = new Color(0.95f, 0.96f, 0.98f); break;
                case VoxBlock.Ice:            c = new Color(0.70f, 0.85f, 0.95f); break;
                case VoxBlock.Water:          c = new Color(0.40f, 0.60f, 0.95f); break;
                case VoxBlock.TreeTrunk:      c = new Color(0.42f, 0.30f, 0.18f); break;
                case VoxBlock.BirchTrunk:     c = new Color(0.85f, 0.82f, 0.74f); break;
                case VoxBlock.Leaves:         c = new Color(0.30f, 0.55f, 0.25f); break;
                case VoxBlock.PineLeaves:     c = new Color(0.20f, 0.45f, 0.25f); break;
                case VoxBlock.DarkPineLeaves: c = new Color(0.12f, 0.30f, 0.18f); break;
                case VoxBlock.PalmTrunk:      c = new Color(0.50f, 0.36f, 0.22f); break;
                case VoxBlock.PalmLeaves:     c = new Color(0.36f, 0.65f, 0.30f); break;
                case VoxBlock.Bush:           c = new Color(0.30f, 0.50f, 0.22f); break;
                default:                       c = new Color(0.5f, 0.5f, 0.5f);   break;
            }
            // Selected: brighter + warmer outline; unselected: ~70% alpha of base.
            if (selected) return Color.Lerp(c, new Color(1f, 0.95f, 0.55f), 0.35f);
            return new Color(c.r, c.g, c.b, 0.75f);
        }

        static string AbbreviateBlock(VoxBlock b)
        {
            switch (b)
            {
                case VoxBlock.Grass:          return "GRS";
                case VoxBlock.Dirt:           return "DRT";
                case VoxBlock.Sand:           return "SND";
                case VoxBlock.Rock:           return "RCK";
                case VoxBlock.Snow:           return "SNW";
                case VoxBlock.Ice:            return "ICE";
                case VoxBlock.Water:          return "WTR";
                case VoxBlock.TreeTrunk:      return "OAK";
                case VoxBlock.BirchTrunk:     return "BRC";
                case VoxBlock.Leaves:         return "LVS";
                case VoxBlock.PineLeaves:     return "PIN";
                case VoxBlock.DarkPineLeaves: return "DPN";
                case VoxBlock.PalmTrunk:      return "PLM";
                case VoxBlock.PalmLeaves:     return "PLV";
                case VoxBlock.Bush:           return "BSH";
                default:                       return "?";
            }
        }
    }
}

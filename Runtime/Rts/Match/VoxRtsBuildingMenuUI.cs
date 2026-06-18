using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Bottom-of-screen building menu. Replaces the voxel sandbox's block-selection
    /// hotbar in match scenes. One card per available building; tap a card to spawn the
    /// building a few units in front of the player camera (if you can afford it).
    ///
    /// For v1, placement is "click-card-and-it-spawns" rather than ghost-place. We can
    /// add a ghost preview later — the design doc's construction queue (block-by-block
    /// over 0.1s ticks) hooks in here too.
    /// </summary>
    public sealed class VoxRtsBuildingMenuUI : MonoBehaviour
    {
        [System.Serializable]
        public struct BuildingCard
        {
            public string displayName;
            public RtsBuildingKind kind;
            public Vector4 cost;              // (wood, stone, crystal, sulfur)
            public Color buttonColor;
        }

        public Transform playerTransform;
        public Transform cameraTransform;
        public RtsTeam team = RtsTeam.Team1;
        [Tooltip("Distance in front of the player to spawn the building.")]
        public float placementForwardDistance = 5f;

        // Default catalog. All currently spawn the same Barracks logic but appear as
        // separate cards so the player has visible choices; gameplay differentiation
        // (different unit kinds / shapes) is layered on later without changing the UI.
        public List<BuildingCard> catalog = new List<BuildingCard>
        {
            new BuildingCard
            {
                displayName = "Barracks",
                kind = RtsBuildingKind.Barracks,
                cost = new Vector4(60, 25, 0, 0),
                buttonColor = new Color(0.30f, 0.55f, 0.85f, 0.95f),
            },
            new BuildingCard
            {
                displayName = "Watchtower",
                kind = RtsBuildingKind.Barracks,
                cost = new Vector4(40, 60, 0, 0),
                buttonColor = new Color(0.55f, 0.50f, 0.45f, 0.95f),
            },
            new BuildingCard
            {
                displayName = "Stable",
                kind = RtsBuildingKind.Barracks,
                cost = new Vector4(80, 20, 0, 0),
                buttonColor = new Color(0.55f, 0.40f, 0.25f, 0.95f),
            },
            new BuildingCard
            {
                displayName = "Stronghold",
                kind = RtsBuildingKind.Barracks,
                cost = new Vector4(50, 80, 0, 0),
                buttonColor = new Color(0.40f, 0.40f, 0.45f, 0.95f),
            },
        };

        readonly List<(BuildingCard card, Text costLabel)> _cards = new List<(BuildingCard, Text)>();

        public void Build(Transform canvas, Transform player, Transform camTransform, RtsTeam owningTeam)
        {
            playerTransform = player;
            cameraTransform = camTransform;
            team = owningTeam;

            // Compact palette-style row at bottom-center: small square-ish cards with
            // just the building name + cost. Matches the visual rhythm of the top
            // VoxBlueprintPaletteUI (horizontal cards) rather than the older oversized
            // single-card design.
            var barGO = new GameObject("VoxRtsBuildingMenu", typeof(RectTransform), typeof(Image));
            barGO.transform.SetParent(canvas, false);
            var rt = (RectTransform)barGO.transform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot     = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 24f);
            const float kCardW = 150f;
            const float kCardH = 110f;
            const float kPad = 10f;
            const float kSpacing = 8f;
            float barW = kCardW * catalog.Count + kSpacing * (catalog.Count - 1) + kPad * 2f;
            rt.sizeDelta = new Vector2(barW, kCardH + kPad * 2f);
            barGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);

            for (int i = 0; i < catalog.Count; i++)
            {
                var card = catalog[i];
                float x = kPad + i * (kCardW + kSpacing);
                var btnGO = MakeCard(rt, card, new Vector2(x, kPad), new Vector2(kCardW, kCardH));
                int captured = i;
                btnGO.GetComponent<Button>().onClick.AddListener(() => OnCardClicked(captured));
            }
        }

        GameObject MakeCard(RectTransform parent, BuildingCard card, Vector2 anchoredPos, Vector2 size)
        {
            var go = new GameObject("Card_" + card.displayName,
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = card.buttonColor;

            // Name (smaller font for the compact card).
            AddText(go.transform, card.displayName, new Vector2(0f, 1f), new Vector2(0f, -6f),
                new Vector2(size.x, 36f), 22, FontStyle.Bold, TextAnchor.UpperCenter, Color.white);

            // Cost row at the bottom.
            string costStr = FormatCost(card.cost);
            var costLbl = new GameObject("Cost", typeof(RectTransform), typeof(Text));
            costLbl.transform.SetParent(go.transform, false);
            var crt = (RectTransform)costLbl.transform;
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(0.5f, 0f);
            crt.anchoredPosition = new Vector2(0f, 6f);
            crt.sizeDelta = new Vector2(0f, 28f);
            var ct = costLbl.GetComponent<Text>();
            ct.text = costStr;
            ct.alignment = TextAnchor.MiddleCenter;
            ct.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ct.fontSize = 18;
            ct.color = new Color(1f, 1f, 0.7f, 0.95f);
            ct.raycastTarget = false;

            _cards.Add((card, ct));
            return go;
        }

        static string FormatCost(Vector4 c)
        {
            var s = new System.Text.StringBuilder();
            if (c.x > 0) { s.Append((int)c.x); s.Append("W"); }
            if (c.y > 0) { if (s.Length > 0) s.Append(' '); s.Append((int)c.y); s.Append("S"); }
            if (c.z > 0) { if (s.Length > 0) s.Append(' '); s.Append((int)c.z); s.Append("C"); }
            if (c.w > 0) { if (s.Length > 0) s.Append(' '); s.Append((int)c.w); s.Append("X"); }
            return s.ToString();
        }

        void OnCardClicked(int index)
        {
            if (index < 0 || index >= catalog.Count) return;
            var world = VoxRtsWorld.Instance;
            if (world == null || playerTransform == null) return;
            var inv = world.GetInventory(team);
            if (inv == null) return;

            var card = catalog[index];
            if (!inv.TrySpend(card.cost))
            {
                Debug.Log($"[VoxV2 Build] Can't afford {card.displayName} (need {FormatCost(card.cost)}).");
                return;
            }

            Vector3 spawn = ComputePlacementPos();
            SpawnBuilding(card.kind, spawn);
        }

        Vector3 ComputePlacementPos()
        {
            // "In front of the player" using the camera's horizontal forward. If no camera
            // ref, fall back to +Z. Ground-snap so the building lands on terrain.
            Vector3 forward = Vector3.forward;
            if (cameraTransform != null)
            {
                forward = cameraTransform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
                else forward.Normalize();
            }
            Vector3 spawn = playerTransform.position + forward * placementForwardDistance;
            var world = VoxRtsWorld.Instance;
            if (world != null && world.World != null && world.World.IsReady)
                spawn.y = world.SampleGroundY(spawn.x, spawn.z);
            return spawn;
        }

        void SpawnBuilding(RtsBuildingKind kind, Vector3 pos)
        {
            // Stamp the voxel structure FIRST, then create the logic GameObject and tell
            // it which cells it owns. This way OnEnable doesn't double-stamp.
            var world = VoxRtsWorld.Instance?.World;
            if (world == null || !world.IsReady)
            {
                Debug.LogWarning("[VoxV2 Build] World not ready yet — cannot place building.");
                return;
            }
            var origin = new Vector3Int(Mathf.FloorToInt(pos.x), Mathf.FloorToInt(pos.y), Mathf.FloorToInt(pos.z));
            var cells = new System.Collections.Generic.List<Vector3Int>(80);
            VoxRtsBuildingBarracks.StampStructureBlocks(world, origin, cells);

            var go = new GameObject($"Barracks_{team}_built");
            go.transform.position = pos;
            var b = go.AddComponent<VoxRtsBuildingBarracks>();
            b.team = team;
            b.kind = kind;
            b.maxHp = 400;
            b.currentHp = 400;
            b.spawnInterval = 3f;
            b.populationCap = 30;
            b.AdoptPlacedCells(cells);
        }

        static void AddText(Transform parent, string text, Vector2 anchor, Vector2 anchoredPos,
                            Vector2 size, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("T_" + text, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = anchor;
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

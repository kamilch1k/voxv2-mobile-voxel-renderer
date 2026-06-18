using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace VoxV2
{
    /// <summary>
    /// Drives the win condition (currently only "destroy all enemy buildings") and shows
    /// a minimal match-over panel with a button back to the main menu.
    ///
    /// Runs at 2 Hz (the check is cheap but doesn't need every frame). Stays alive past
    /// match end so the result UI is interactable.
    /// </summary>
    public sealed class VoxV2MatchController : MonoBehaviour
    {
        public RtsTeam localPlayerTeam = RtsTeam.Team1;
        public VoxRtsMode mode;
        public VoxRtsWorld world;
        public string mainMenuSceneName = "VoxV2_MainMenu";

        float _checkAccumulator;
        const float kCheckInterval = 0.5f;

        bool _matchOver;
        Canvas _overlayCanvas;
        Text   _resourceText;

        void Start()
        {
            BuildOverlay();
        }

        void Update()
        {
            if (_matchOver) return;
            _checkAccumulator += Time.deltaTime;
            if (_checkAccumulator < kCheckInterval) return;
            _checkAccumulator = 0f;

            EvaluateWinCondition();
            UpdateResourceHud();
        }

        void EvaluateWinCondition()
        {
            if (world == null || mode == null) return;

            // Count teams still alive (i.e. with at least one building).
            int aliveTeams = 0;
            RtsTeam lastAlive = RtsTeam.Neutral;
            for (int i = 0; i < mode.teamCount; i++)
            {
                var team = (RtsTeam)(i + 1);
                if (world.CountAliveBuildingsOf(team) > 0)
                {
                    aliveTeams++;
                    lastAlive = team;
                }
            }
            if (aliveTeams <= 1)
            {
                EndMatch(lastAlive);
            }
        }

        void EndMatch(RtsTeam winner)
        {
            if (_matchOver) return;
            _matchOver = true;

            bool playerWon = winner == localPlayerTeam;

            // Mark progress if we came from the campaign.
            if (VoxV2MatchLauncher.Source == VoxV2MatchLauncher.MatchSource.Campaign &&
                VoxV2MatchLauncher.PendingLevel != null && playerWon)
            {
                VoxV2CampaignProgress.MarkCompleted(VoxV2MatchLauncher.PendingLevel.id,
                    VoxV2MatchLauncher.PendingLevel.starsForCompletion);
            }

            ShowResultPanel(playerWon, winner);
        }

        // ── UI ─────────────────────────────────────────────────────────────────
        void BuildOverlay()
        {
            var canvasGO = new GameObject("VoxV2_MatchHud",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            _overlayCanvas = canvasGO.GetComponent<Canvas>();
            _overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _overlayCanvas.sortingOrder = 220;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGO.GetComponent<GraphicRaycaster>().enabled = false;

            // Tiny resource readout — top-center under the title bar.
            var labelGO = new GameObject("Resources", typeof(RectTransform), typeof(Text));
            labelGO.transform.SetParent(canvasGO.transform, false);
            var rt = (RectTransform)labelGO.transform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -30f);
            rt.sizeDelta = new Vector2(900f, 140f);  // 2-line block
            _resourceText = labelGO.GetComponent<Text>();
            _resourceText.alignment = TextAnchor.UpperCenter;
            _resourceText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _resourceText.fontSize = 28;
            _resourceText.fontStyle = FontStyle.Bold;
            _resourceText.lineSpacing = 1.0f;
            _resourceText.color = new Color(1f, 1f, 0.85f, 0.95f);
            _resourceText.raycastTarget = false;
        }

        void UpdateResourceHud()
        {
            if (_resourceText == null || world == null) return;
            var inv = world.GetInventory(localPlayerTeam);
            if (inv == null) { _resourceText.text = ""; return; }
            var s = inv.Stock;

            // On-screen diagnostic: total alive units + buildings per team. Same place
            // resources show, just an extra line. Cheap iteration since these are tiny
            // lists. Confirms at a glance whether the match scheduler is producing
            // units even when there's nothing visible on the map (rendering bug vs
            // game-state bug).
            int u1 = world.CountAliveUnitsOf(RtsTeam.Team1);
            int b1 = world.CountAliveBuildingsOf(RtsTeam.Team1);
            int u2 = world.CountAliveUnitsOf(RtsTeam.Team2);
            int b2 = world.CountAliveBuildingsOf(RtsTeam.Team2);

            _resourceText.text =
                $"Wood {s.x:0}   Stone {s.y:0}   Crystal {s.z:0}   Sulfur {s.w:0}\n" +
                $"You: {u1}u / {b1}b      Enemy: {u2}u / {b2}b";
        }

        void ShowResultPanel(bool playerWon, RtsTeam winner)
        {
            // Full-screen overlay panel.
            var panelGO = new GameObject("ResultPanel",
                typeof(RectTransform), typeof(Image), typeof(GraphicRaycaster));
            panelGO.transform.SetParent(_overlayCanvas.transform, false);
            var rt = (RectTransform)panelGO.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var bg = panelGO.GetComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.85f);
            bg.raycastTarget = true;
            // The HUD canvas had raycaster disabled — enable for this overlay.
            _overlayCanvas.GetComponent<GraphicRaycaster>().enabled = true;

            // Title text.
            var titleGO = new GameObject("Title", typeof(RectTransform), typeof(Text));
            titleGO.transform.SetParent(panelGO.transform, false);
            var trt = (RectTransform)titleGO.transform;
            trt.anchorMin = new Vector2(0.5f, 0.5f); trt.anchorMax = new Vector2(0.5f, 0.5f);
            trt.pivot = new Vector2(0.5f, 0.5f);
            trt.anchoredPosition = new Vector2(0f, 200f);
            trt.sizeDelta = new Vector2(900f, 180f);
            var t = titleGO.GetComponent<Text>();
            t.alignment = TextAnchor.MiddleCenter;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = 96;
            t.fontStyle = FontStyle.Bold;
            t.text = playerWon ? "VICTORY" : (winner == RtsTeam.Neutral ? "DRAW" : "DEFEAT");
            t.color = playerWon ? new Color(0.55f, 0.95f, 0.55f) : new Color(0.95f, 0.55f, 0.55f);

            // Back-to-menu button.
            var btnGO = new GameObject("BackBtn",
                typeof(RectTransform), typeof(Image), typeof(Button));
            btnGO.transform.SetParent(panelGO.transform, false);
            var brt = (RectTransform)btnGO.transform;
            brt.anchorMin = new Vector2(0.5f, 0.5f); brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = new Vector2(0f, -50f);
            brt.sizeDelta = new Vector2(600f, 140f);
            btnGO.GetComponent<Image>().color = new Color(0.20f, 0.55f, 0.85f, 0.95f);

            var lblGO = new GameObject("Label", typeof(RectTransform), typeof(Text));
            lblGO.transform.SetParent(btnGO.transform, false);
            var lrt = (RectTransform)lblGO.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            var lt = lblGO.GetComponent<Text>();
            lt.text = "Return to Main Menu";
            lt.alignment = TextAnchor.MiddleCenter;
            lt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            lt.fontSize = 48;
            lt.fontStyle = FontStyle.Bold;
            lt.color = Color.white;
            lt.raycastTarget = false;

            btnGO.GetComponent<Button>().onClick.AddListener(() =>
            {
                Time.timeScale = 1f;
                VoxV2MatchLauncher.ReturnToMenu(mainMenuSceneName);
            });
        }
    }
}

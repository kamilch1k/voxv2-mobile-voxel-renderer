using UnityEngine;
using UnityEngine.SceneManagement;

namespace VoxV2
{
    /// <summary>
    /// Static handoff between the main menu and the match scene. The menu sets
    /// <see cref="PendingMode"/> + <see cref="PendingLevel"/> and loads the match scene;
    /// the match scene's bootstrap reads them on Awake and configures generation /
    /// spawns / AI accordingly.
    ///
    /// Static state survives scene loads but resets on app launch — exactly the lifetime
    /// we want. No `[DontDestroyOnLoad]` GameObject needed.
    /// </summary>
    public static class VoxV2MatchLauncher
    {
        public static VoxRtsMode  PendingMode;
        public static VoxRtsLevel PendingLevel;
        public static MatchSource Source = MatchSource.Quickplay;

        public enum MatchSource { Quickplay, Campaign, Multiplayer }

        public static void StartQuickplay(VoxRtsMode mode, string matchSceneName = "VoxV2_Match")
        {
            PendingMode  = mode;
            PendingLevel = null;
            Source       = MatchSource.Quickplay;
            SceneManager.LoadScene(matchSceneName, LoadSceneMode.Single);
        }

        public static void StartCampaignLevel(VoxRtsLevel level, string matchSceneName = "VoxV2_Match")
        {
            PendingLevel = level;
            PendingMode  = level != null ? level.mode : null;
            Source       = MatchSource.Campaign;
            SceneManager.LoadScene(matchSceneName, LoadSceneMode.Single);
        }

        public static void ReturnToMenu(string mainMenuSceneName = "VoxV2_MainMenu")
        {
            PendingMode = null;
            PendingLevel = null;
            SceneManager.LoadScene(mainMenuSceneName, LoadSceneMode.Single);
        }
    }
}

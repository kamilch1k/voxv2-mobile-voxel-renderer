using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// PlayerPrefs-backed campaign progress. Same pattern as VoxV2 settings save / the
    /// ClashCraft main-menu profile.
    /// Keys: <c>VoxV2.Campaign.&lt;levelId&gt;.Completed</c> (0/1) and
    ///       <c>VoxV2.Campaign.&lt;levelId&gt;.Stars</c> (int).
    /// </summary>
    public static class VoxV2CampaignProgress
    {
        const string kCompletedKey = "VoxV2.Campaign.{0}.Completed";
        const string kStarsKey     = "VoxV2.Campaign.{0}.Stars";

        public static bool IsCompleted(string levelId)
        {
            if (string.IsNullOrEmpty(levelId)) return false;
            return PlayerPrefs.GetInt(string.Format(kCompletedKey, levelId), 0) != 0;
        }

        public static int GetStars(string levelId)
        {
            if (string.IsNullOrEmpty(levelId)) return 0;
            return PlayerPrefs.GetInt(string.Format(kStarsKey, levelId), 0);
        }

        public static void MarkCompleted(string levelId, int stars = 1)
        {
            if (string.IsNullOrEmpty(levelId)) return;
            PlayerPrefs.SetInt(string.Format(kCompletedKey, levelId), 1);
            int prevStars = GetStars(levelId);
            if (stars > prevStars)
                PlayerPrefs.SetInt(string.Format(kStarsKey, levelId), stars);
            PlayerPrefs.Save();
        }

        public static void ResetAll(VoxV2CampaignMap map)
        {
            if (map == null) return;
            for (int i = 0; i < map.nodes.Count; i++)
            {
                var n = map.nodes[i];
                if (n == null || string.IsNullOrEmpty(n.id)) continue;
                PlayerPrefs.DeleteKey(string.Format(kCompletedKey, n.id));
                PlayerPrefs.DeleteKey(string.Format(kStarsKey, n.id));
            }
            PlayerPrefs.Save();
        }

        /// <summary>True if every prerequisite of the node is completed (or there are none).</summary>
        public static bool IsUnlocked(VoxV2CampaignMap map, CampaignNode node)
        {
            if (node == null) return false;
            if (node.prerequisites == null || node.prerequisites.Count == 0) return true;
            for (int i = 0; i < node.prerequisites.Count; i++)
                if (!IsCompleted(node.prerequisites[i])) return false;
            return true;
        }
    }
}

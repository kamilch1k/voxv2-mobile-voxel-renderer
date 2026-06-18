using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// A campaign level. Wraps a <see cref="VoxRtsMode"/> with level-specific overrides:
    /// terrain seed (so the level always looks the same), enemy composition strength
    /// multipliers, a one-line objective shown in the briefing.
    ///
    /// Concrete levels live under <c>Assets/VoxV2/Resources/Campaign/Levels/</c>.
    /// </summary>
    [CreateAssetMenu(menuName = "VoxV2/RTS Level", fileName = "NewLevel")]
    public sealed class VoxRtsLevel : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Stable ID. Used in PlayerPrefs key 'VoxV2.Campaign.<id>.Completed'.")]
        public string id = "level_01";
        public string displayName = "Level 1";
        [TextArea(2, 4)] public string briefing = "Defeat the enemy commander.";

        [Header("Match config")]
        public VoxRtsMode mode;
        public int terrainSeed = 42;
        [Range(0.5f, 2f)] public float enemyStrengthMultiplier = 1f;
        [Range(0.5f, 2f)] public float playerStartingResourceMultiplier = 1f;

        [Header("Rewards")]
        public int starsForCompletion = 1;
    }
}

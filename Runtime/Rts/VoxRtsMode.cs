using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// One row in the mode picker. Defines team count, starting resources, win condition,
    /// and AI difficulty. The match scene reads this at boot and configures itself.
    /// Concrete mode instances live in <c>Assets/VoxV2/Resources/Modes/</c> so the menu
    /// can <see cref="Resources.LoadAll{T}"/> them without inspector wiring.
    /// </summary>
    [CreateAssetMenu(menuName = "VoxV2/RTS Mode", fileName = "NewRtsMode")]
    public sealed class VoxRtsMode : ScriptableObject
    {
        public enum WinCondition
        {
            DestroyEnemyBase,
            LastStanding,
            BreakDefenseLine,
        }

        [Header("Identity")]
        [Tooltip("Stable ID used by saves / PlayerPrefs. Don't rename in production.")]
        public string id = "duel";
        public string displayName = "1v1 Duel";
        [TextArea(2, 4)] public string description = "Mirrored map, both players start with the same resources.";

        [Header("Match setup")]
        [Range(2, 8)] public int teamCount = 2;
        public Vector2Int worldSize = new Vector2Int(128, 128);
        public Vector3[]  teamSpawns = new Vector3[]
        {
            new Vector3(-40f, 50f, -40f),
            new Vector3( 40f, 50f,  40f),
        };

        [Header("Starting resources (Wood / Stone / Crystal / Sulfur)")]
        public Vector4 startingResources = new Vector4(200, 200, 0, 0);

        [Header("Win condition")]
        public WinCondition winCondition = WinCondition.DestroyEnemyBase;

        [Header("AI")]
        [Range(0f, 1f)] public float aiDifficulty = 0.5f;
    }
}

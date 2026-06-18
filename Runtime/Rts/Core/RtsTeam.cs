using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Up to 9 teams plus Neutral. Stored as a byte so a unit's team takes 1 B in net
    /// sync. <see cref="Neutral"/> is the no-team default (used for unowned mined blocks,
    /// projectiles in flight after their owner died, etc).
    /// </summary>
    public enum RtsTeam : byte
    {
        Neutral = 0,
        Team1   = 1,
        Team2   = 2,
        Team3   = 3,
        Team4   = 4,
        Team5   = 5,
        Team6   = 6,
        Team7   = 7,
        Team8   = 8,
        Team9   = 9,
    }

    public static class RtsTeamPalette
    {
        // Same hues each match so the player builds muscle memory ("blue = me, red = bad").
        // Team1 is reserved for the human player by convention; the AI picks others.
        static readonly Color[] kColors = new Color[10]
        {
            new Color(0.45f, 0.45f, 0.50f, 1f), // Neutral — slate
            new Color(0.30f, 0.55f, 0.95f, 1f), // 1 blue
            new Color(0.90f, 0.30f, 0.30f, 1f), // 2 red
            new Color(0.30f, 0.80f, 0.45f, 1f), // 3 green
            new Color(0.95f, 0.80f, 0.25f, 1f), // 4 yellow
            new Color(0.75f, 0.40f, 0.85f, 1f), // 5 purple
            new Color(0.95f, 0.55f, 0.20f, 1f), // 6 orange
            new Color(0.30f, 0.85f, 0.85f, 1f), // 7 teal
            new Color(0.95f, 0.45f, 0.65f, 1f), // 8 pink
            new Color(0.55f, 0.70f, 0.30f, 1f), // 9 olive
        };

        public static Color ColorOf(RtsTeam t)
        {
            int i = (int)t;
            if (i < 0 || i >= kColors.Length) return kColors[0];
            return kColors[i];
        }
    }
}

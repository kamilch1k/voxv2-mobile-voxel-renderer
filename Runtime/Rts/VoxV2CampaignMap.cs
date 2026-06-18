using System;
using System.Collections.Generic;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// 9 Kings-style campaign map. The screen background is <see cref="mapBackground"/>;
    /// each <see cref="CampaignNode"/> draws as a button on top at <c>position</c>
    /// (normalised 0..1 of the background). Prerequisites gate unlock: a node becomes
    /// playable when every prereq node is marked completed in
    /// <see cref="VoxV2CampaignProgress"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "VoxV2/Campaign Map", fileName = "NewCampaignMap")]
    public sealed class VoxV2CampaignMap : ScriptableObject
    {
        public Sprite mapBackground;
        public List<CampaignNode> nodes = new List<CampaignNode>();
    }

    [Serializable]
    public sealed class CampaignNode
    {
        [Tooltip("Stable id (matches level.id by convention but can differ).")]
        public string id;
        [Tooltip("Level played when this node is selected.")]
        public VoxRtsLevel level;
        [Tooltip("Normalised position on the map background, (0,0) bottom-left to (1,1) top-right.")]
        public Vector2 position;
        [Tooltip("Other node ids that must be completed before this node unlocks.")]
        public List<string> prerequisites = new List<string>();
    }
}

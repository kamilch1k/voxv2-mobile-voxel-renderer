using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Input mode override. <see cref="VoxInputMode.Auto"/> picks Touch on mobile platforms
    /// or when a touchscreen is detected, Desktop otherwise. Override to force one or the
    /// other while testing.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoxV2InputConfig : MonoBehaviour
    {
        public VoxInputMode mode = VoxInputMode.Auto;
    }
}

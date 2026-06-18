namespace VoxV2
{
    /// <summary>Four primary resource types. Stored as a Vector4 on
    /// <see cref="ResourceInventory"/> so we can add/subtract resources in one op.</summary>
    public enum RtsResource : byte
    {
        Wood    = 0,
        Stone   = 1,
        Crystal = 2,
        Sulfur  = 3,
        Count   = 4,
    }
}

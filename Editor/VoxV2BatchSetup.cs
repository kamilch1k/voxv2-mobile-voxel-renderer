using UnityEditor;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Convenience entrypoint for <c>-executeMethod VoxV2.EditorTools.VoxV2BatchSetup.RunAll</c>
    /// — bakes the texture array and writes the test scene in one batchmode invocation.
    /// </summary>
    public static class VoxV2BatchSetup
    {
        public static void RunAll()
        {
            VoxV2BuildTextureArray.Build();
            VoxV2BuildMaterials.Build();
            VoxV2CreateTestScene.Create();
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
    }
}

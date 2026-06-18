using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Creates the VoxV2 test scene programmatically. The scene contains a single empty
    /// GameObject with <see cref="VoxV2Bootstrap"/> attached — everything else (world,
    /// player, camera, UI) is built at runtime. Avoids hand-authored .unity YAML.
    /// </summary>
    public static class VoxV2CreateTestScene
    {
        const string ScenePath = "Assets/VoxV2/Scenes/VoxV2_Test.unity";

        [MenuItem("VoxV2/Create Test Scene", priority = 200)]
        public static void Create()
        {
            // Make sure the texture array exists. If not, build it now so the scene is
            // immediately runnable.
            if (Resources.Load<Texture2DArray>("VoxV2BlockArray") == null)
            {
                Debug.Log("[VoxV2] Texture array not found — baking it before creating scene.");
                VoxV2BuildTextureArray.Build();
            }

            string dir = Path.GetDirectoryName(ScenePath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var bootstrapGO = new GameObject("VoxV2Bootstrap");
            bootstrapGO.AddComponent<VoxV2Bootstrap>();

            SceneManager.SetActiveScene(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorUtility.FocusProjectWindow();
            var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            if (sceneAsset != null) Selection.activeObject = sceneAsset;
            Debug.Log($"[VoxV2] Created test scene at {ScenePath}. Press Play to enter the world.");
        }
    }
}

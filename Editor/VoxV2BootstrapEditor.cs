using UnityEditor;
using UnityEngine;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Inspector for <see cref="VoxV2Bootstrap"/> that puts two big buttons at the very top:
    /// "Clear All Configs" wipes every sibling config component so the user can start fresh,
    /// and "Setup Configs Now" recreates them with defaults. Default field list is drawn below.
    /// </summary>
    [CustomEditor(typeof(VoxV2Bootstrap))]
    public sealed class VoxV2BootstrapEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var boot = (VoxV2Bootstrap)target;
            GUILayout.Space(4);
            EditorGUILayout.LabelField("VoxV2 Setup", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Clear All Configs removes every sibling config component (world / generation / player / input) " +
                "so you can set them up cleanly. Setup Configs Now re-adds the four configs with default values.",
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.backgroundColor = new Color(1.0f, 0.55f, 0.55f);
                if (GUILayout.Button("Clear All Configs", GUILayout.Height(30)))
                {
                    if (EditorUtility.DisplayDialog(
                            "Clear VoxV2 setup",
                            "Remove every VoxV2 config component (world / generation / player / input) from this GameObject? " +
                            "The Bootstrap script itself is kept.",
                            "Clear", "Cancel"))
                    {
                        ClearConfigs(boot.gameObject);
                        EditorUtility.SetDirty(boot);
                    }
                }
                GUI.backgroundColor = new Color(0.55f, 1.0f, 0.55f);
                if (GUILayout.Button("Setup Configs Now", GUILayout.Height(30)))
                {
                    SetupConfigs(boot);
                    EditorUtility.SetDirty(boot);
                }
                GUI.backgroundColor = Color.white;
            }

            GUILayout.Space(8);
            DrawDefaultInspector();
        }

        static void ClearConfigs(GameObject go)
        {
            DestroyImmediateSafe(go.GetComponent<VoxV2WorldConfig>());
            DestroyImmediateSafe(go.GetComponent<VoxV2GenerationConfig>());
            DestroyImmediateSafe(go.GetComponent<VoxV2PlayerConfig>());
            DestroyImmediateSafe(go.GetComponent<VoxV2InputConfig>());
        }

        static void DestroyImmediateSafe(Component c)
        {
            if (c != null) Object.DestroyImmediate(c);
        }

        static void SetupConfigs(VoxV2Bootstrap boot)
        {
            var go = boot.gameObject;
            boot.worldConfig      = go.GetComponent<VoxV2WorldConfig>()      ?? Undo.AddComponent<VoxV2WorldConfig>(go);
            boot.generationConfig = go.GetComponent<VoxV2GenerationConfig>() ?? Undo.AddComponent<VoxV2GenerationConfig>(go);
            boot.playerConfig     = go.GetComponent<VoxV2PlayerConfig>()     ?? Undo.AddComponent<VoxV2PlayerConfig>(go);
            boot.inputConfig      = go.GetComponent<VoxV2InputConfig>()      ?? Undo.AddComponent<VoxV2InputConfig>(go);
        }
    }
}

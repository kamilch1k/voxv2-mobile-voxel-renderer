using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Bakes the four VoxV2 materials (Opaque / Cutout / Water / Sky) as asset files under
    /// <c>Assets/VoxV2/Resources/</c> and force-includes their shaders in
    /// ProjectSettings → Graphics → Always Included Shaders.
    ///
    /// Why this matters: a material created at runtime with <c>new Material(Shader.Find(...))</c>
    /// does not survive Unity's build-time shader stripping — the shader gets dropped because
    /// no asset references it statically, and the player ships with the magenta error material
    /// for every chunk. Persisting the materials as assets in <c>Resources/</c> makes them
    /// (and their keyword variants like <c>_ALPHACUTOUT_ON</c>) part of the build, and
    /// always-including the shaders pins the variant set we actually use.
    /// </summary>
    public static class VoxV2BuildMaterials
    {
        const string OutputDir   = "Assets/VoxV2/Resources";
        const string OpaquePath  = OutputDir + "/VoxV2_Opaque.mat";
        const string CutoutPath  = OutputDir + "/VoxV2_Cutout.mat";
        const string WaterPath   = OutputDir + "/VoxV2_Water.mat";
        const string SkyPath     = OutputDir + "/VoxV2_Sky.mat";
        const string TexArrayPath = OutputDir + "/VoxV2BlockArray.asset";

        [MenuItem("VoxV2/Build Runtime Materials", priority = 110)]
        public static void Build()
        {
            if (!Directory.Exists(OutputDir)) Directory.CreateDirectory(OutputDir);

            // Texture array must already exist — bake it first if not.
            var tex = AssetDatabase.LoadAssetAtPath<Texture2DArray>(TexArrayPath);
            if (tex == null)
            {
                Debug.Log("[VoxV2] Texture array missing — building it before materials.");
                VoxV2BuildTextureArray.Build();
                tex = AssetDatabase.LoadAssetAtPath<Texture2DArray>(TexArrayPath);
                if (tex == null)
                {
                    Debug.LogError("[VoxV2] Failed to load texture array after building.");
                    return;
                }
            }

            var blockShader = Shader.Find("VoxV2/BlockArray");
            var waterShader = Shader.Find("VoxV2/Water");
            var skyShader   = Shader.Find("VoxV2/Sky");
            if (blockShader == null || waterShader == null || skyShader == null)
            {
                Debug.LogError("[VoxV2] Shaders not found. Reimport Assets/VoxV2/Shaders/ and try again.");
                return;
            }

            UpsertMaterial(OpaquePath, blockShader, m =>
            {
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", Color.white);
                m.DisableKeyword("_ALPHACUTOUT_ON");
                m.SetFloat("_AlphaCutout", 0f);
                m.renderQueue = -1; // shader default (Geometry)
            });

            UpsertMaterial(CutoutPath, blockShader, m =>
            {
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", Color.white);
                m.EnableKeyword("_ALPHACUTOUT_ON");
                m.SetFloat("_AlphaCutout", 1f);
                m.SetFloat("_AlphaClip", 0.5f);
                m.renderQueue = 2450; // AlphaTest
            });

            UpsertMaterial(WaterPath, waterShader, m =>
            {
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", new Color(0.4f, 0.6f, 0.95f, 0.75f));
                m.renderQueue = -1;
            });

            UpsertMaterial(SkyPath, skyShader, _ => { /* defaults are good */ });

            ForceIncludeShaders(blockShader, waterShader, skyShader);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VoxV2] Materials baked to Resources/, shaders pinned to Always Included.");
        }

        static void UpsertMaterial(string path, Shader shader, System.Action<Material> configure)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                if (existing.shader != shader) existing.shader = shader;
                configure(existing);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                var m = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                configure(m);
                AssetDatabase.CreateAsset(m, path);
            }
        }

        /// <summary>
        /// Ensure the given shaders appear in <c>Project Settings → Graphics → Always Included
        /// Shaders</c>. Without this, the URP variant stripper may discard them at build time
        /// because nothing in a scene/Resources references them statically *enough*.
        /// </summary>
        static void ForceIncludeShaders(params Shader[] shaders)
        {
            var graphicsSettings = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettings == null)
            {
                Debug.LogWarning("[VoxV2] Could not load GraphicsSettings — skipping Always Included Shaders update.");
                return;
            }

            var so = new SerializedObject(graphicsSettings);
            var arr = so.FindProperty("m_AlwaysIncludedShaders");
            if (arr == null || !arr.isArray) return;

            // Build a set of currently-included shader instance IDs to dedupe.
            var existing = new HashSet<int>();
            for (int i = 0; i < arr.arraySize; i++)
            {
                var element = arr.GetArrayElementAtIndex(i);
                var s = element.objectReferenceValue as Shader;
                if (s != null) existing.Add(s.GetInstanceID());
            }

            bool changed = false;
            foreach (var s in shaders)
            {
                if (s == null || existing.Contains(s.GetInstanceID())) continue;
                arr.InsertArrayElementAtIndex(arr.arraySize);
                arr.GetArrayElementAtIndex(arr.arraySize - 1).objectReferenceValue = s;
                existing.Add(s.GetInstanceID());
                changed = true;
            }

            if (changed)
            {
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
            }
        }
    }
}

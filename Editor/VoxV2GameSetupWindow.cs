using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// One-window setup tool for the RTS game pipeline. Reachable from
    /// <c>VoxV2 → Game Setup...</c> in the menu bar.
    ///
    /// What it does:
    /// - Scaffolds missing scenes: <c>VoxV2_MainMenu</c> + <c>VoxV2_Match</c>.
    /// - Generates a default set of mode SOs (Duel, Conquest, Invasion) under
    ///   <c>Assets/VoxV2/Resources/Modes/</c>.
    /// - Generates a default campaign map + 3 starter levels under
    ///   <c>Assets/VoxV2/Resources/Campaign/</c>.
    /// - Lists every <see cref="VoxRtsMode"/> / <see cref="VoxRtsLevel"/> /
    ///   <see cref="VoxV2CampaignMap"/> in the project; one click to select.
    /// - Syncs the Build Settings scene list to include the scaffolded scenes.
    ///
    /// The tool is idempotent — running it twice is safe; it only creates assets that
    /// don't already exist.
    /// </summary>
    public sealed class VoxV2GameSetupWindow : EditorWindow
    {
        const string kSceneFolder    = "Assets/VoxV2/Scenes";
        const string kMainMenuScene  = "Assets/VoxV2/Scenes/VoxV2_MainMenu.unity";
        const string kMatchScene     = "Assets/VoxV2/Scenes/VoxV2_Match.unity";
        const string kTestScene      = "Assets/VoxV2/Scenes/VoxV2_Test.unity";
        const string kModesFolder    = "Assets/VoxV2/Resources/Modes";
        const string kCampaignFolder = "Assets/VoxV2/Resources/Campaign";
        const string kLevelsFolder   = "Assets/VoxV2/Resources/Campaign/Levels";
        const string kCampaignAsset  = "Assets/VoxV2/Resources/Campaign/DefaultCampaign.asset";

        Vector2 _scroll;

        [MenuItem("VoxV2/Game Setup...", priority = 1)]
        public static void Open()
        {
            var w = GetWindow<VoxV2GameSetupWindow>("VoxV2 Game Setup");
            w.minSize = new Vector2(560f, 600f);
            w.Show();
        }

        void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("Scenes", EditorStyles.boldLabel);
            DrawScenesSection();
            EditorGUILayout.Space(12);

            EditorGUILayout.LabelField("Modes", EditorStyles.boldLabel);
            DrawModesSection();
            EditorGUILayout.Space(12);

            EditorGUILayout.LabelField("Campaign", EditorStyles.boldLabel);
            DrawCampaignSection();
            EditorGUILayout.Space(12);

            EditorGUILayout.LabelField("Build Settings", EditorStyles.boldLabel);
            DrawBuildSettingsSection();
            EditorGUILayout.Space(12);

            EditorGUILayout.LabelField("Reset / utilities", EditorStyles.boldLabel);
            DrawResetSection();
            EditorGUILayout.Space(20);

            EditorGUILayout.HelpBox(
                "Scaffold and Create buttons are idempotent — they only create what's " +
                "missing. The Recreate buttons OVERWRITE existing assets in place " +
                "(GUIDs preserved so other references don't break).",
                MessageType.Info);

            EditorGUILayout.EndScrollView();
        }

        // ── Reset / utilities ──────────────────────────────────────────────────────
        void DrawResetSection()
        {
            EditorGUILayout.HelpBox(
                "Use these when changes to code don't appear in-game (a stale serialized " +
                "asset is sometimes the cause), or when you want a clean slate.",
                MessageType.None);

            if (GUILayout.Button("Recreate default modes (OVERWRITE existing)", GUILayout.Height(30)))
                RecreateDefaultModes();

            if (GUILayout.Button("Recreate starter campaign (OVERWRITE existing)", GUILayout.Height(30)))
                RecreateDefaultCampaign();

            if (GUILayout.Button("Re-scaffold match scene (add VoxV2MatchBootstrap + defaultMode + save)", GUILayout.Height(30)))
                ConfigureMatchScene();

            if (GUILayout.Button("Wipe VoxV2 PlayerPrefs (settings + campaign progress)", GUILayout.Height(30)))
            {
                if (EditorUtility.DisplayDialog("Wipe VoxV2 PlayerPrefs?",
                        "Clears saved performance/look settings and all campaign-level " +
                        "completion + stars. Cannot be undone.", "Wipe", "Cancel"))
                {
                    WipeVoxV2PlayerPrefs();
                }
            }

            if (GUILayout.Button("Force script + asset reimport (refresh Unity caches)", GUILayout.Height(30)))
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                Debug.Log("[VoxV2 Setup] AssetDatabase.Refresh(ForceUpdate) issued.");
            }
        }

        void RecreateDefaultModes()
        {
            EnsureFolder(kModesFolder);
            OverwriteModeAsset("duel", "1v1 Duel",
                "Mirrored map. Two opposing bases. Destroy the enemy base to win.",
                2, new Vector2Int(128, 128),
                new Vector3[] { new Vector3(-50f, 50f, -50f), new Vector3(50f, 50f, 50f) },
                new Vector4(200, 200, 0, 0), VoxRtsMode.WinCondition.DestroyEnemyBase, 0.5f);

            OverwriteModeAsset("conquest", "Conquest (FFA)",
                "Up to 4 teams. Last base standing wins.",
                4, new Vector2Int(256, 256),
                new Vector3[]
                {
                    new Vector3(-100f, 50f, -100f),
                    new Vector3( 100f, 50f, -100f),
                    new Vector3(-100f, 50f,  100f),
                    new Vector3( 100f, 50f,  100f),
                },
                new Vector4(150, 150, 0, 0), VoxRtsMode.WinCondition.LastStanding, 0.5f);

            OverwriteModeAsset("invasion", "Invasion",
                "Player at one corner with extra resources. Break the enemy defensive line.",
                2, new Vector2Int(192, 384),
                new Vector3[] { new Vector3(-80f, 50f, -180f), new Vector3(80f, 50f, 180f) },
                new Vector4(500, 500, 50, 50), VoxRtsMode.WinCondition.BreakDefenseLine, 0.65f);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VoxV2 Setup] Modes recreated.");
        }

        static void OverwriteModeAsset(string id, string displayName, string desc,
            int teamCount, Vector2Int worldSize, Vector3[] spawns, Vector4 startRes,
            VoxRtsMode.WinCondition win, float aiDiff)
        {
            string path = $"{kModesFolder}/Mode_{id}.asset";
            var fresh = ScriptableObject.CreateInstance<VoxRtsMode>();
            fresh.id = id;
            fresh.displayName = displayName;
            fresh.description = desc;
            fresh.teamCount = teamCount;
            fresh.worldSize = worldSize;
            fresh.teamSpawns = spawns;
            fresh.startingResources = startRes;
            fresh.winCondition = win;
            fresh.aiDifficulty = aiDiff;

            var existing = AssetDatabase.LoadAssetAtPath<VoxRtsMode>(path);
            if (existing != null)
            {
                // CopySerialized preserves the asset GUID so any references (e.g.
                // VoxV2MatchBootstrap.defaultMode, level.mode) stay valid.
                EditorUtility.CopySerialized(fresh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(fresh);
            }
            else
            {
                AssetDatabase.CreateAsset(fresh, path);
            }
        }

        void RecreateDefaultCampaign()
        {
            EnsureFolder(kCampaignFolder);
            EnsureFolder(kLevelsFolder);

            // Ensure modes exist (overwrite path).
            RecreateDefaultModes();
            var duelMode = AssetDatabase.LoadAssetAtPath<VoxRtsMode>(kModesFolder + "/Mode_duel.asset");

            var l1 = OverwriteLevel("level_01", "First Skirmish", duelMode, 101, 0.8f, 1.2f,
                "Take out the lone enemy commander.");
            var l2 = OverwriteLevel("level_02", "Twin Camps",     duelMode, 202, 1.0f, 1.0f,
                "Two enemy outposts. Both must fall.");
            var l3 = OverwriteLevel("level_03", "Crystal Crossing", duelMode, 303, 1.2f, 0.9f,
                "Heavy resistance — bring everything you've got.");

            var freshMap = ScriptableObject.CreateInstance<VoxV2CampaignMap>();
            freshMap.nodes = new List<CampaignNode>
            {
                new CampaignNode { id = "level_01", level = l1, position = new Vector2(0.25f, 0.30f), prerequisites = new List<string>() },
                new CampaignNode { id = "level_02", level = l2, position = new Vector2(0.50f, 0.55f), prerequisites = new List<string> { "level_01" } },
                new CampaignNode { id = "level_03", level = l3, position = new Vector2(0.75f, 0.70f), prerequisites = new List<string> { "level_02" } },
            };
            var existing = AssetDatabase.LoadAssetAtPath<VoxV2CampaignMap>(kCampaignAsset);
            if (existing != null)
            {
                EditorUtility.CopySerialized(freshMap, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(freshMap);
            }
            else
            {
                AssetDatabase.CreateAsset(freshMap, kCampaignAsset);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[VoxV2 Setup] Campaign recreated.");
        }

        static VoxRtsLevel OverwriteLevel(string id, string name, VoxRtsMode mode,
            int seed, float enemyMult, float resMult, string briefing)
        {
            string path = $"{kLevelsFolder}/Level_{id}.asset";
            var fresh = ScriptableObject.CreateInstance<VoxRtsLevel>();
            fresh.id = id;
            fresh.displayName = name;
            fresh.briefing = briefing;
            fresh.mode = mode;
            fresh.terrainSeed = seed;
            fresh.enemyStrengthMultiplier = enemyMult;
            fresh.playerStartingResourceMultiplier = resMult;
            fresh.starsForCompletion = 1;

            var existing = AssetDatabase.LoadAssetAtPath<VoxRtsLevel>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(fresh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(fresh);
                return existing;
            }
            AssetDatabase.CreateAsset(fresh, path);
            return fresh;
        }

        static void WipeVoxV2PlayerPrefs()
        {
            // Settings save keys (per VoxV2PerformanceSettings + VoxV2LookSettings).
            PlayerPrefs.DeleteKey("VoxV2.PerformanceSettings");
            PlayerPrefs.DeleteKey("VoxV2.LookSettings");

            // Campaign progress: scan every level under Resources/Campaign/Levels and
            // delete its Completed + Stars keys. Safe even if levels don't exist yet.
            var levels = LoadAll<VoxRtsLevel>(kLevelsFolder);
            foreach (var l in levels)
            {
                if (l == null || string.IsNullOrEmpty(l.id)) continue;
                PlayerPrefs.DeleteKey($"VoxV2.Campaign.{l.id}.Completed");
                PlayerPrefs.DeleteKey($"VoxV2.Campaign.{l.id}.Stars");
            }
            PlayerPrefs.Save();
            Debug.Log("[VoxV2 Setup] PlayerPrefs wiped: settings + campaign progress.");
        }

        // ── Scenes ─────────────────────────────────────────────────────────────────
        void DrawScenesSection()
        {
            DrawSceneRow("Main Menu",  kMainMenuScene);
            DrawSceneRow("Match",      kMatchScene);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Scaffold missing scenes", GUILayout.Height(32)))
                ScaffoldScenes();
            if (GUILayout.Button("Sync to Build Settings", GUILayout.Height(32)))
                SyncBuildSettings();
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Configure match scene (add VoxV2MatchBootstrap + defaultMode)", GUILayout.Height(32)))
                ConfigureMatchScene();
        }

        static void DrawSceneRow(string label, string path)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, GUILayout.Width(100));
            bool exists = File.Exists(path);
            GUI.color = exists ? Color.green : new Color(1f, 0.5f, 0.5f);
            EditorGUILayout.LabelField(exists ? "✓ exists" : "✗ missing", GUILayout.Width(80));
            GUI.color = Color.white;
            EditorGUILayout.LabelField(path);
            if (exists && GUILayout.Button("Open", GUILayout.Width(60)))
                EditorSceneManager.OpenScene(path);
            EditorGUILayout.EndHorizontal();
        }

        void ScaffoldScenes()
        {
            EnsureFolder(kSceneFolder);

            // Main menu — fresh empty scene with a VoxV2MainMenuBootstrap GO.
            if (!File.Exists(kMainMenuScene))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("VoxV2_MainMenuBootstrap");
                go.AddComponent<VoxV2MainMenuBootstrap>();

                // Also drop in a default Camera so the empty scene renders something usable.
                var camGO = new GameObject("MainCamera", typeof(Camera), typeof(AudioListener));
                camGO.tag = "MainCamera";
                var cam = camGO.GetComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.06f, 0.07f, 0.10f, 1f);
                cam.orthographic = true;
                cam.orthographicSize = 5f;

                EditorSceneManager.SaveScene(scene, kMainMenuScene);
                Debug.Log("[VoxV2 Setup] Created " + kMainMenuScene);
            }

            // Match scene — start as a duplicate of VoxV2_Test if it exists, otherwise
            // an empty scene with a VoxV2Bootstrap. The user can edit the result.
            if (!File.Exists(kMatchScene))
            {
                if (File.Exists(kTestScene))
                {
                    AssetDatabase.CopyAsset(kTestScene, kMatchScene);
                    Debug.Log("[VoxV2 Setup] Copied " + kTestScene + " -> " + kMatchScene);
                }
                else
                {
                    var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    var go = new GameObject("VoxV2_Bootstrap");
                    go.AddComponent<VoxV2Bootstrap>();
                    go.AddComponent<VoxV2MatchBootstrap>();
                    EditorSceneManager.SaveScene(scene, kMatchScene);
                    Debug.Log("[VoxV2 Setup] Created " + kMatchScene + " with VoxV2Bootstrap + VoxV2MatchBootstrap.");
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        void ConfigureMatchScene()
        {
            if (!File.Exists(kMatchScene))
            {
                Debug.LogWarning("[VoxV2 Setup] " + kMatchScene + " doesn't exist yet. Run Scaffold missing scenes first.");
                return;
            }

            var scene = EditorSceneManager.OpenScene(kMatchScene);

            // Find or create the bootstrap GO. By convention there's one VoxV2Bootstrap
            // per match scene — usually called "VoxV2_Bootstrap".
            var bootstrap = Object.FindFirstObjectByType<VoxV2Bootstrap>();
            if (bootstrap == null)
            {
                var go = new GameObject("VoxV2_Bootstrap");
                bootstrap = go.AddComponent<VoxV2Bootstrap>();
            }

            // Add VoxV2MatchBootstrap on the same GO if missing.
            var matchBoot = bootstrap.GetComponent<VoxV2MatchBootstrap>();
            if (matchBoot == null)
            {
                matchBoot = bootstrap.gameObject.AddComponent<VoxV2MatchBootstrap>();
                Debug.Log("[VoxV2 Setup] Added VoxV2MatchBootstrap to " + bootstrap.gameObject.name);
            }

            // Wire the default mode so the scene plays without going through the menu.
            if (matchBoot.defaultMode == null)
            {
                var duel = AssetDatabase.LoadAssetAtPath<VoxRtsMode>(kModesFolder + "/Mode_duel.asset");
                if (duel != null)
                {
                    matchBoot.defaultMode = duel;
                    Debug.Log("[VoxV2 Setup] Wired Mode_duel as defaultMode.");
                }
                else
                {
                    Debug.LogWarning("[VoxV2 Setup] Couldn't find Mode_duel.asset — run Create default modes first.");
                }
            }

            EditorUtility.SetDirty(matchBoot);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[VoxV2 Setup] Saved configured match scene.");
        }

        // ── Modes ──────────────────────────────────────────────────────────────────
        void DrawModesSection()
        {
            var modes = LoadAll<VoxRtsMode>(kModesFolder);
            if (modes.Count == 0)
            {
                EditorGUILayout.HelpBox("No VoxRtsMode assets found in " + kModesFolder, MessageType.None);
            }
            else
            {
                foreach (var m in modes)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(m.displayName, GUILayout.Width(200));
                    EditorGUILayout.LabelField(m.id, EditorStyles.miniLabel, GUILayout.Width(120));
                    if (GUILayout.Button("Select", GUILayout.Width(70)))
                        Selection.activeObject = m;
                    EditorGUILayout.EndHorizontal();
                }
            }
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Create default modes (Duel / Conquest / Invasion)", GUILayout.Height(32)))
                CreateDefaultModes();
            if (GUILayout.Button("New blank mode", GUILayout.Height(32), GUILayout.Width(160)))
                CreateAsset<VoxRtsMode>(kModesFolder, "NewMode");
            EditorGUILayout.EndHorizontal();
        }

        void CreateDefaultModes()
        {
            EnsureFolder(kModesFolder);
            CreateModeIfMissing("duel", "1v1 Duel",
                "Mirrored map. Two opposing bases. Destroy the enemy base to win.",
                2, new Vector2Int(128, 128),
                new Vector3[] { new Vector3(-40f, 50f, -40f), new Vector3(40f, 50f, 40f) },
                new Vector4(200, 200, 0, 0), VoxRtsMode.WinCondition.DestroyEnemyBase, 0.5f);

            CreateModeIfMissing("conquest", "Conquest (FFA)",
                "Up to 4 teams. Last base standing wins.",
                4, new Vector2Int(256, 256),
                new Vector3[]
                {
                    new Vector3(-80f, 50f, -80f),
                    new Vector3( 80f, 50f, -80f),
                    new Vector3(-80f, 50f,  80f),
                    new Vector3( 80f, 50f,  80f),
                },
                new Vector4(150, 150, 0, 0), VoxRtsMode.WinCondition.LastStanding, 0.5f);

            CreateModeIfMissing("invasion", "Invasion",
                "You start at one corner with extra resources. Break through the enemy " +
                "defensive line and destroy their command tent.",
                2, new Vector2Int(192, 384),
                new Vector3[] { new Vector3(-80f, 50f, -180f), new Vector3(80f, 50f, 180f) },
                new Vector4(500, 500, 50, 50), VoxRtsMode.WinCondition.BreakDefenseLine, 0.65f);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        static void CreateModeIfMissing(string id, string displayName, string desc,
            int teamCount, Vector2Int worldSize, Vector3[] spawns, Vector4 startRes,
            VoxRtsMode.WinCondition win, float aiDiff)
        {
            string path = $"{kModesFolder}/Mode_{id}.asset";
            if (File.Exists(path)) return;
            var m = ScriptableObject.CreateInstance<VoxRtsMode>();
            m.id = id;
            m.displayName = displayName;
            m.description = desc;
            m.teamCount = teamCount;
            m.worldSize = worldSize;
            m.teamSpawns = spawns;
            m.startingResources = startRes;
            m.winCondition = win;
            m.aiDifficulty = aiDiff;
            AssetDatabase.CreateAsset(m, path);
            Debug.Log("[VoxV2 Setup] Created " + path);
        }

        // ── Campaign ───────────────────────────────────────────────────────────────
        void DrawCampaignSection()
        {
            bool mapExists = File.Exists(kCampaignAsset);
            EditorGUILayout.BeginHorizontal();
            GUI.color = mapExists ? Color.green : new Color(1f, 0.5f, 0.5f);
            EditorGUILayout.LabelField(mapExists ? "✓ campaign map exists" : "✗ no campaign map");
            GUI.color = Color.white;
            if (mapExists && GUILayout.Button("Select", GUILayout.Width(70)))
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<VoxV2CampaignMap>(kCampaignAsset);
            EditorGUILayout.EndHorizontal();

            var levels = LoadAll<VoxRtsLevel>(kLevelsFolder);
            EditorGUILayout.LabelField($"Levels found: {levels.Count}", EditorStyles.miniLabel);
            foreach (var l in levels)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(l.displayName, GUILayout.Width(200));
                EditorGUILayout.LabelField(l.id, EditorStyles.miniLabel, GUILayout.Width(120));
                if (GUILayout.Button("Select", GUILayout.Width(70)))
                    Selection.activeObject = l;
                EditorGUILayout.EndHorizontal();
            }

            if (GUILayout.Button("Create starter campaign (map + 3 chained levels)", GUILayout.Height(32)))
                CreateDefaultCampaign();
        }

        void CreateDefaultCampaign()
        {
            EnsureFolder(kCampaignFolder);
            EnsureFolder(kLevelsFolder);

            // Make sure duel mode exists so the levels can point at it.
            CreateDefaultModes();
            var duelMode = AssetDatabase.LoadAssetAtPath<VoxRtsMode>(kModesFolder + "/Mode_duel.asset");

            // Three levels chained: level_01 unlocks level_02, level_02 unlocks level_03.
            var l1 = CreateLevelIfMissing("level_01", "First Skirmish", duelMode, 101, 0.8f, 1.2f,
                "Take out the lone enemy commander.");
            var l2 = CreateLevelIfMissing("level_02", "Twin Camps",     duelMode, 202, 1.0f, 1.0f,
                "Two enemy outposts. Both must fall.");
            var l3 = CreateLevelIfMissing("level_03", "Crystal Crossing", duelMode, 303, 1.2f, 0.9f,
                "Heavy resistance — bring everything you've got.");

            // Campaign map asset.
            if (!File.Exists(kCampaignAsset))
            {
                var map = ScriptableObject.CreateInstance<VoxV2CampaignMap>();
                map.nodes = new List<CampaignNode>
                {
                    new CampaignNode { id = "level_01", level = l1, position = new Vector2(0.25f, 0.30f), prerequisites = new List<string>() },
                    new CampaignNode { id = "level_02", level = l2, position = new Vector2(0.50f, 0.55f), prerequisites = new List<string> { "level_01" } },
                    new CampaignNode { id = "level_03", level = l3, position = new Vector2(0.75f, 0.70f), prerequisites = new List<string> { "level_02" } },
                };
                AssetDatabase.CreateAsset(map, kCampaignAsset);
                Debug.Log("[VoxV2 Setup] Created " + kCampaignAsset);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        static VoxRtsLevel CreateLevelIfMissing(string id, string name, VoxRtsMode mode,
            int seed, float enemyMult, float resMult, string briefing)
        {
            string path = $"{kLevelsFolder}/Level_{id}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<VoxRtsLevel>(path);
            if (existing != null) return existing;
            var l = ScriptableObject.CreateInstance<VoxRtsLevel>();
            l.id = id;
            l.displayName = name;
            l.briefing = briefing;
            l.mode = mode;
            l.terrainSeed = seed;
            l.enemyStrengthMultiplier = enemyMult;
            l.playerStartingResourceMultiplier = resMult;
            l.starsForCompletion = 1;
            AssetDatabase.CreateAsset(l, path);
            Debug.Log("[VoxV2 Setup] Created " + path);
            return l;
        }

        // ── Build Settings ─────────────────────────────────────────────────────────
        void DrawBuildSettingsSection()
        {
            var scenes = EditorBuildSettings.scenes;
            EditorGUILayout.LabelField($"Build Settings scenes ({scenes.Length})", EditorStyles.miniLabel);
            foreach (var s in scenes)
            {
                EditorGUILayout.BeginHorizontal();
                GUI.color = s.enabled ? Color.green : new Color(0.7f, 0.7f, 0.7f);
                EditorGUILayout.LabelField(s.enabled ? "[on]" : "[off]", GUILayout.Width(50));
                GUI.color = Color.white;
                EditorGUILayout.LabelField(s.path);
                EditorGUILayout.EndHorizontal();
            }
        }

        void SyncBuildSettings()
        {
            var wanted = new List<string>();
            if (File.Exists(kMainMenuScene)) wanted.Add(kMainMenuScene);
            if (File.Exists(kMatchScene))    wanted.Add(kMatchScene);
            if (wanted.Count == 0)
            {
                Debug.LogWarning("[VoxV2 Setup] No scaffolded scenes exist. Run Scaffold missing scenes first.");
                return;
            }

            var existing = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            // Add missing.
            foreach (var path in wanted)
            {
                bool found = false;
                for (int i = 0; i < existing.Count; i++)
                    if (existing[i].path == path) { existing[i] = new EditorBuildSettingsScene(path, true); found = true; break; }
                if (!found)
                    existing.Insert(0, new EditorBuildSettingsScene(path, true));
            }
            EditorBuildSettings.scenes = existing.ToArray();
            Debug.Log("[VoxV2 Setup] Build Settings updated: " + wanted.Count + " VoxV2 scenes ensured.");
        }

        // ── Asset helpers ──────────────────────────────────────────────────────────
        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            string leaf   = Path.GetFileName(assetPath);
            if (!AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        static List<T> LoadAll<T>(string folder) where T : Object
        {
            var list = new List<T>();
            if (!AssetDatabase.IsValidFolder(folder)) return list;
            var guids = AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { folder });
            foreach (var g in guids)
            {
                var a = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g));
                if (a != null) list.Add(a);
            }
            return list;
        }

        static T CreateAsset<T>(string folder, string name) where T : ScriptableObject
        {
            EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
            var asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = asset;
            return asset;
        }
    }
}

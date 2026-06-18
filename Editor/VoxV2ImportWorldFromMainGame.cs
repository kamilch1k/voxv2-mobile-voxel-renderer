using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VoxV2;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Imports a saved main-game world (a folder under <c>Assets/AddressableContent/Worlds/</c>
    /// containing one <c>World.asset</c> + many <c>Chunk_X_Z.asset</c> files) into a single
    /// <see cref="VoxV2ImportedWorldData"/> ScriptableObject under
    /// <c>Assets/VoxV2/Resources/</c>.
    ///
    /// Parses the YAML directly so this assembly doesn't need to reference Assembly-CSharp's
    /// VoxelChunkData / VoxelWorldData. Block bytes are remapped from the main game's
    /// BlockType enum to VoxV2's VoxBlock enum at import time so the runtime path stays simple.
    /// </summary>
    public static class VoxV2ImportWorldFromMainGame
    {
        const string DefaultMainGameWorldsRoot = "Assets/AddressableContent/Worlds";
        const string OutputResourcesFolder    = "Assets/VoxV2/Resources";

        [MenuItem("ClashCraft/VoxV2/Import Main Game World...")]
        public static void ImportMenu()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath); // <project>
            string startDir = Path.Combine(projectRoot, DefaultMainGameWorldsRoot.Replace("/", Path.DirectorySeparatorChar.ToString()));
            if (!Directory.Exists(startDir)) startDir = Application.dataPath;

            string folderAbs = EditorUtility.OpenFolderPanel(
                "Pick a main-game world folder (must contain World.asset + Chunk_*.asset)",
                startDir, string.Empty);
            if (string.IsNullOrEmpty(folderAbs)) return;

            ImportFromAbsolutePath(folderAbs);
        }

        public static void ImportFromAbsolutePath(string folderAbs)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string projectAssets = Application.dataPath;
            string folderAssetPath;
            if (folderAbs.StartsWith(projectAssets, System.StringComparison.OrdinalIgnoreCase))
                folderAssetPath = "Assets" + folderAbs.Substring(projectAssets.Length).Replace("\\", "/");
            else
            {
                EditorUtility.DisplayDialog("VoxV2 Import",
                    "The selected folder must live inside this project's Assets/ tree.", "OK");
                return;
            }

            string worldYaml = Path.Combine(folderAbs, "World.asset");
            if (!File.Exists(worldYaml))
            {
                EditorUtility.DisplayDialog("VoxV2 Import",
                    "No World.asset found in the selected folder. Pick a folder produced by " +
                    "the main game's world save (e.g. generation_template).", "OK");
                return;
            }

            try
            {
                EditorUtility.DisplayProgressBar("VoxV2 Import", "Parsing World.asset…", 0.05f);
                var worldMeta = ParseWorldAsset(worldYaml);
                Debug.Log($"[VoxV2 Import] World.asset → seed={worldMeta.seed}, chunkSize={worldMeta.chunkSize}, " +
                          $"totalBlocks={worldMeta.totalBlocksX}×{worldMeta.totalBlocksZ}, height={worldMeta.worldHeightBlocks}");

                string[] chunkFiles = Directory.GetFiles(folderAbs, "Chunk_*.asset");
                if (chunkFiles.Length == 0)
                {
                    EditorUtility.DisplayDialog("VoxV2 Import",
                        "No Chunk_*.asset files found in the folder. Aborting.", "OK");
                    return;
                }

                var chunks = new List<VoxV2ImportedChunk>(chunkFiles.Length);
                for (int i = 0; i < chunkFiles.Length; i++)
                {
                    if ((i & 7) == 0)
                        EditorUtility.DisplayProgressBar("VoxV2 Import",
                            $"Reading chunk {i + 1}/{chunkFiles.Length}…",
                            0.05f + 0.85f * ((float)i / chunkFiles.Length));
                    var c = ParseChunkAsset(chunkFiles[i]);
                    if (c.blocks != null) chunks.Add(c);
                }

                EditorUtility.DisplayProgressBar("VoxV2 Import", "Writing VoxV2_ImportedWorld.asset…", 0.95f);

                if (!Directory.Exists(OutputResourcesFolder))
                    Directory.CreateDirectory(OutputResourcesFolder);

                string sourceName = new DirectoryInfo(folderAbs).Name;
                string outputAssetPath = $"{OutputResourcesFolder}/VoxV2_ImportedWorld_{Sanitize(sourceName)}.asset";
                var so = AssetDatabase.LoadAssetAtPath<VoxV2ImportedWorldData>(outputAssetPath);
                if (so == null)
                {
                    so = ScriptableObject.CreateInstance<VoxV2ImportedWorldData>();
                    AssetDatabase.CreateAsset(so, outputAssetPath);
                }
                so.sourceWorldName  = sourceName;
                so.seed             = worldMeta.seed;
                so.chunkSize        = worldMeta.chunkSize;
                so.worldHeightBlocks = worldMeta.worldHeightBlocks;
                so.chunksX          = worldMeta.chunkSize > 0 ? worldMeta.totalBlocksX / worldMeta.chunkSize : 0;
                so.chunksZ          = worldMeta.chunkSize > 0 ? worldMeta.totalBlocksZ / worldMeta.chunkSize : 0;
                so.waterLevel       = 16; // matches main-game default; can be edited on the asset
                so.chunks           = chunks.ToArray();

                EditorUtility.SetDirty(so);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Selection.activeObject = so;
                EditorGUIUtility.PingObject(so);
                Debug.Log($"[VoxV2 Import] Saved {chunks.Count} chunks → {outputAssetPath}. " +
                          $"Drop it on VoxV2WorldConfig.importedWorld to use it.");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ─── YAML parsing ──────────────────────────────────────────────────────────

        struct WorldMeta
        {
            public int seed, chunkSize, worldHeightBlocks, totalBlocksX, totalBlocksZ;
        }

        static WorldMeta ParseWorldAsset(string path)
        {
            string text = File.ReadAllText(path);
            return new WorldMeta
            {
                seed              = ReadInt(text, "seed", 42),
                chunkSize         = ReadInt(text, "chunkSize", 16),
                worldHeightBlocks = ReadInt(text, "worldHeightBlocks", 64),
                totalBlocksX      = ReadInt(text, "totalBlocksX", 0),
                totalBlocksZ      = ReadInt(text, "totalBlocksZ", 0),
            };
        }

        static VoxV2ImportedChunk ParseChunkAsset(string path)
        {
            string text = File.ReadAllText(path);
            int chunkX = ReadInt(text, "chunkX", 0);
            int chunkZ = ReadInt(text, "chunkZ", 0);
            int sizeX  = ReadInt(text, "sizeX",  0);
            int sizeY  = ReadInt(text, "sizeY",  0);
            int sizeZ  = ReadInt(text, "sizeZ",  0);
            string hex = ReadString(text, "blocks");
            byte[] blocks = HexToBytesRemapped(hex);
            return new VoxV2ImportedChunk
            {
                chunkX = chunkX, chunkZ = chunkZ,
                sizeX = sizeX, sizeY = sizeY, sizeZ = sizeZ,
                blocks = blocks,
            };
        }

        static int ReadInt(string text, string key, int defaultValue)
        {
            var m = Regex.Match(text, $@"(^|\n)\s*{Regex.Escape(key)}:\s*(-?\d+)");
            return m.Success ? int.Parse(m.Groups[2].Value) : defaultValue;
        }

        static string ReadString(string text, string key)
        {
            var m = Regex.Match(text, $@"(^|\n)\s*{Regex.Escape(key)}:\s*([^\r\n]*)");
            return m.Success ? m.Groups[2].Value.Trim() : string.Empty;
        }

        static byte[] HexToBytesRemapped(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            if ((hex.Length & 1) != 0) hex = hex.TrimEnd();
            if ((hex.Length & 1) != 0) return null;
            int n = hex.Length / 2;
            byte[] dst = new byte[n];
            byte[] map = BlockTypeToVoxBlockMap;
            for (int i = 0; i < n; i++)
            {
                int hi = HexNibble(hex[i * 2]);
                int lo = HexNibble(hex[i * 2 + 1]);
                if (hi < 0 || lo < 0) return null;
                int srcId = (hi << 4) | lo;
                dst[i] = srcId < map.Length ? map[srcId] : (byte)0;
            }
            return dst;
        }

        static int HexNibble(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        static string Sanitize(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }
            return sb.ToString();
        }

        // ─── BlockType → VoxBlock remap ────────────────────────────────────────────
        // Indexed by main game's BlockType ordinal; produces the matching VoxBlock byte.
        // Where the main game has more granularity than VoxV2 (e.g. wood slabs / stairs /
        // tower trim variants), we collapse onto the closest VoxV2 block.
        static readonly byte[] BlockTypeToVoxBlockMap = new byte[]
        {
            /*  0 Air                  */ (byte)VoxBlock.Air,
            /*  1 Grass                */ (byte)VoxBlock.Grass,
            /*  2 Dirt                 */ (byte)VoxBlock.Dirt,
            /*  3 Water                */ (byte)VoxBlock.Water,
            /*  4 Sand                 */ (byte)VoxBlock.Sand,
            /*  5 Rock                 */ (byte)VoxBlock.Rock,
            /*  6 TreeTrunk            */ (byte)VoxBlock.TreeTrunk,
            /*  7 Leaves               */ (byte)VoxBlock.Leaves,
            /*  8 TowerWall            */ (byte)VoxBlock.BuildingWall,
            /*  9 TowerTrim            */ (byte)VoxBlock.BuildingWall,
            /* 10 BirchTrunk           */ (byte)VoxBlock.BirchTrunk,
            /* 11 PineLeaves           */ (byte)VoxBlock.PineLeaves,
            /* 12 FlowerRed            */ (byte)VoxBlock.FlowerRed,
            /* 13 FlowerYellow         */ (byte)VoxBlock.FlowerYellow,
            /* 14 FlowerPurple         */ (byte)VoxBlock.FlowerPurple,
            /* 15 SurfaceRock          */ (byte)VoxBlock.SurfaceRock,
            /* 16 Ice                  */ (byte)VoxBlock.Ice,
            /* 17 Snow                 */ (byte)VoxBlock.Snow,
            /* 18 PortalFrame          */ (byte)VoxBlock.BuildingWall,
            /* 19 PortalCore           */ (byte)VoxBlock.RuneCrystal,
            /* 20 PortalEdge           */ (byte)VoxBlock.BuildingWall,
            /* 21 BuildingWall         */ (byte)VoxBlock.BuildingWall,
            /* 22 BuildingRoof         */ (byte)VoxBlock.BuildingRoof,
            /* 23 BuildingDoor         */ (byte)VoxBlock.BuildingDoor,
            /* 24 BuildingWindow       */ (byte)VoxBlock.BuildingWindow,
            /* 25 EnemyBuildingWall    */ (byte)VoxBlock.BuildingWall,
            /* 26 EnemyBuildingRoof    */ (byte)VoxBlock.BuildingRoof,
            /* 27 RuneCrystal          */ (byte)VoxBlock.RuneCrystal,
            /* 28 OakWoodSlab          */ (byte)VoxBlock.TreeTrunk,
            /* 29 BirchWoodSlab        */ (byte)VoxBlock.BirchTrunk,
            /* 30 DarkWoodSlab         */ (byte)VoxBlock.TreeTrunk,
            /* 31 OakWoodStairs        */ (byte)VoxBlock.TreeTrunk,
            /* 32 BirchWoodStairs      */ (byte)VoxBlock.BirchTrunk,
            /* 33 DarkWoodStairs       */ (byte)VoxBlock.TreeTrunk,
            /* 34 OakWoodCornerStairs  */ (byte)VoxBlock.TreeTrunk,
            /* 35 BirchWoodCornerStairs*/ (byte)VoxBlock.BirchTrunk,
            /* 36 DarkWoodCornerStairs */ (byte)VoxBlock.TreeTrunk,
            /* 37 Bush                 */ (byte)VoxBlock.Bush,
            /* 38 FlowerNectar         */ (byte)VoxBlock.FlowerYellow,
            /* 39 FlowerPetalRed       */ (byte)VoxBlock.FlowerRed,
            /* 40 FlowerPetalYellow    */ (byte)VoxBlock.FlowerYellow,
            /* 41 FlowerPetalPurple    */ (byte)VoxBlock.FlowerPurple,
            /* 42 FlowerStem           */ (byte)VoxBlock.Bush,
            /* 43 FlowerPetalOrange    */ (byte)VoxBlock.FlowerYellow,
            /* 44 FlowerPetalBlue      */ (byte)VoxBlock.FlowerPurple,
            /* 45 MushroomStem         */ (byte)VoxBlock.MushroomStem,
            /* 46 MushroomCapRed       */ (byte)VoxBlock.MushroomCapRed,
            /* 47 MushroomCapSpotted   */ (byte)VoxBlock.MushroomCapSpotted,
            /* 48 DarkPineLeaves       */ (byte)VoxBlock.DarkPineLeaves,
            /* 49 SulfurBlock          */ (byte)VoxBlock.SulfurBlock,
            /* 50 FlowerHeadCenter     */ (byte)VoxBlock.FlowerYellow,
            /* 51 FlowerHeadEdge       */ (byte)VoxBlock.FlowerYellow,
            /* 52 FlowerHeadCorner     */ (byte)VoxBlock.FlowerYellow,
            /* 53 MossStone            */ (byte)VoxBlock.MossStone,
            /* 54 CrackedStone         */ (byte)VoxBlock.CrackedStone,
            /* 55 PalmTrunk            */ (byte)VoxBlock.PalmTrunk,
            /* 56 PalmLeaves           */ (byte)VoxBlock.PalmLeaves,
        };
    }
}

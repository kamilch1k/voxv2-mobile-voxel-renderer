using System.IO;
using UnityEditor;
using UnityEngine;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Bakes the existing Px4 block-face PNGs at <c>Assets/AddressableContent/BlockTextures/Px4/</c>
    /// into a single <see cref="Texture2DArray"/> asset under <c>Assets/VoxV2/Resources/</c>.
    /// Ordering matches <see cref="VoxBlockInfo.SliceIndex"/>: 6 slices per block in
    /// (+X, -X, +Y, -Y, +Z, -Z) order.
    /// </summary>
    public static class VoxV2BuildTextureArray
    {
        const string SourceDir = "Assets/AddressableContent/BlockTextures/Px4";
        const string OutputDir = "Assets/VoxV2/Resources";
        const string OutputAsset = OutputDir + "/VoxV2BlockArray.asset";

        static readonly string[] kFaceSuffixes =
        {
            "PositiveX", "NegativeX", "PositiveY", "NegativeY", "PositiveZ", "NegativeZ"
        };

        // Maps VoxBlock (skipping Air at 0) to the source PNG basename. Order MUST match
        // the VoxBlock enum in VoxBlock.cs.
        static readonly string[] kBlockBaseName =
        {
            null,           // Air
            "Grass",
            "Dirt",
            "Sand",
            "Rock",
            "Snow",
            "Ice",
            "Water",
            "TreeTrunk",
            "BirchTrunk",
            "Leaves",
            "PineLeaves",
            "DarkPineLeaves",
            "PalmTrunk",
            "PalmLeaves",
            "Bush",
            "SurfaceRock",
            "MossStone",
            "CrackedStone",
            "RuneCrystal",
            "SulfurBlock",
            "MushroomStem",
            "MushroomCapRed",
            "MushroomCapSpotted",
            "FlowerRed",
            "FlowerYellow",
            "FlowerPurple",
            "BuildingWall",
            "BuildingRoof",
            "BuildingDoor",
            "BuildingWindow",
        };

        [MenuItem("VoxV2/Build Block Texture Array", priority = 100)]
        public static void Build()
        {
            if (!Directory.Exists(OutputDir))
                Directory.CreateDirectory(OutputDir);

            // Load every face PNG. Px4 sources can be mixed sizes (Grass is 4×4, FlowerRed is
            // 16×16, etc. — depends on whether the source PNG is the auto-generated 4-pixel
            // pack or a hand-painted 16-pixel one). We resolve to the largest dimensions seen
            // and nearest-neighbor upscale anything smaller, so pixel art stays crisp.
            int blockCount = (int)VoxBlock.Count;
            int totalSlices = (blockCount - 1) * 6;
            var sources = new Texture2D[totalSlices];

            int maxW = 0, maxH = 0;
            for (int b = 1; b < blockCount; b++)
            {
                string baseName = kBlockBaseName[b];
                if (string.IsNullOrEmpty(baseName))
                {
                    Debug.LogError($"[VoxV2] No source baseName mapped for block index {b}");
                    return;
                }
                for (int f = 0; f < 6; f++)
                {
                    string path = $"{SourceDir}/{baseName}_{kFaceSuffixes[f]}.png";
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (tex == null)
                    {
                        Debug.LogError($"[VoxV2] Missing texture: {path}");
                        return;
                    }
                    int slice = (b - 1) * 6 + f;
                    sources[slice] = tex;
                    if (tex.width  > maxW) maxW = tex.width;
                    if (tex.height > maxH) maxH = tex.height;
                }
            }

            if (maxW == 0)
            {
                Debug.LogError("[VoxV2] No source textures loaded.");
                return;
            }

            // Force every source to be readable so GetPixels32 works at edit time. The Px4
            // pack already ships with isReadable: 1, so this is a no-op for the common case.
            for (int i = 0; i < sources.Length; i++)
                EnsureReadable(sources[i]);

            var array = new Texture2DArray(maxW, maxH, totalSlices, TextureFormat.RGBA32, mipChain: true, linear: false);
            array.filterMode = FilterMode.Point;
            array.wrapMode = TextureWrapMode.Repeat;
            array.anisoLevel = 0;
            array.name = "VoxV2BlockArray";

            int upscaledCount = 0;
            for (int s = 0; s < totalSlices; s++)
            {
                var src = sources[s];
                Color32[] px;
                if (src.width == maxW && src.height == maxH)
                {
                    px = src.GetPixels32();
                }
                else
                {
                    px = NearestUpscale(src.GetPixels32(), src.width, src.height, maxW, maxH);
                    upscaledCount++;
                }
                array.SetPixels32(px, s, 0);
            }
            array.Apply(updateMipmaps: true, makeNoLongerReadable: false);

            // Save as asset.
            var existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(OutputAsset);
            if (existing != null)
            {
                EditorUtility.CopySerialized(array, existing);
                AssetDatabase.SaveAssets();
                Debug.Log($"[VoxV2] Updated texture array at {OutputAsset} ({totalSlices} slices, {maxW}×{maxH}; upscaled {upscaledCount} smaller sources).");
            }
            else
            {
                AssetDatabase.CreateAsset(array, OutputAsset);
                AssetDatabase.SaveAssets();
                Debug.Log($"[VoxV2] Created texture array at {OutputAsset} ({totalSlices} slices, {maxW}×{maxH}; upscaled {upscaledCount} smaller sources).");
            }
            AssetDatabase.Refresh();
        }

        /// <summary>
        /// Nearest-neighbor upscale. Output size must be an integer multiple of the input;
        /// if not, falls back to nearest sample (still pixel-art-friendly, no bilinear blur).
        /// </summary>
        static Color32[] NearestUpscale(Color32[] src, int sw, int sh, int dw, int dh)
        {
            var dst = new Color32[dw * dh];
            for (int y = 0; y < dh; y++)
            {
                int sy = (y * sh) / dh;
                if (sy >= sh) sy = sh - 1;
                int srcRow = sy * sw;
                int dstRow = y * dw;
                for (int x = 0; x < dw; x++)
                {
                    int sx = (x * sw) / dw;
                    if (sx >= sw) sx = sw - 1;
                    dst[dstRow + x] = src[srcRow + sx];
                }
            }
            return dst;
        }

        static void EnsureReadable(Texture2D tex)
        {
            string path = AssetDatabase.GetAssetPath(tex);
            if (string.IsNullOrEmpty(path)) return;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            if (!importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }
    }
}

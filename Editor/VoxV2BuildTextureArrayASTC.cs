using System.IO;
using UnityEditor;
using UnityEngine;

namespace VoxV2.EditorTools
{
    /// <summary>
    /// Mobile companion to <see cref="VoxV2BuildTextureArray"/>. Bakes the same Px4 face
    /// PNGs into a Texture2DArray, but compressed as ASTC 6×6 instead of RGBA32 —
    /// ~4.5× smaller in VRAM and on disk. The runtime bootstrap prefers
    /// <c>VoxV2BlockArray_ASTC.asset</c> when on mobile platforms; PC builds keep using
    /// the uncompressed array for pixel-perfect rendering.
    ///
    /// Output dimensions are snapped up to the next multiple of 6 (the ASTC block size).
    /// For 4×4 Px4 sources that means a 6×6 array; for 16×16 sources it means 18×18.
    /// Nearest-neighbor upscale preserves pixel-art crispness.
    /// </summary>
    public static class VoxV2BuildTextureArrayASTC
    {
        const string SourceDir   = "Assets/AddressableContent/BlockTextures/Px4";
        const string OutputDir   = "Assets/VoxV2/Resources";
        const string OutputAsset = OutputDir + "/VoxV2BlockArray_ASTC.asset";

        static readonly string[] kFaceSuffixes =
        {
            "PositiveX", "NegativeX", "PositiveY", "NegativeY", "PositiveZ", "NegativeZ"
        };

        // Must match VoxBlock enum order from VoxBlock.cs. Index 0 = Air = null.
        static readonly string[] kBlockBaseName =
        {
            null, "Grass", "Dirt", "Sand", "Rock", "Snow", "Ice", "Water",
            "TreeTrunk", "BirchTrunk", "Leaves", "PineLeaves", "DarkPineLeaves",
            "PalmTrunk", "PalmLeaves", "Bush",
            "SurfaceRock", "MossStone", "CrackedStone", "RuneCrystal", "SulfurBlock",
            "MushroomStem", "MushroomCapRed", "MushroomCapSpotted",
            "FlowerRed", "FlowerYellow", "FlowerPurple",
            "BuildingWall", "BuildingRoof", "BuildingDoor", "BuildingWindow",
        };

        const int kAstcBlock = 6;

        [MenuItem("VoxV2/Build Block Texture Array (ASTC 6x6 Mobile)", priority = 101)]
        public static void Build()
        {
            if (!Directory.Exists(OutputDir))
                Directory.CreateDirectory(OutputDir);

            int blockCount = (int)VoxBlock.Count;
            int totalSlices = (blockCount - 1) * 6;
            var sources = new Texture2D[totalSlices];

            int maxW = 0, maxH = 0;
            for (int b = 1; b < blockCount; b++)
            {
                string baseName = kBlockBaseName[b];
                if (string.IsNullOrEmpty(baseName))
                {
                    Debug.LogError($"[VoxV2 ASTC] No source baseName mapped for block index {b}");
                    return;
                }
                for (int f = 0; f < 6; f++)
                {
                    string path = $"{SourceDir}/{baseName}_{kFaceSuffixes[f]}.png";
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (tex == null)
                    {
                        Debug.LogError($"[VoxV2 ASTC] Missing texture: {path}");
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
                Debug.LogError("[VoxV2 ASTC] No source textures loaded.");
                return;
            }

            int targetW = SnapUp(maxW, kAstcBlock);
            int targetH = SnapUp(maxH, kAstcBlock);

            for (int i = 0; i < sources.Length; i++)
                EnsureReadable(sources[i]);

            // ASTC compressed Texture2DArray. Cannot SetPixels32 into it — must copy from
            // already-compressed Texture2Ds via Graphics.CopyTexture.
            var array = new Texture2DArray(targetW, targetH, totalSlices, TextureFormat.ASTC_6x6, mipChain: true, linear: false);
            array.filterMode = FilterMode.Point;
            array.wrapMode = TextureWrapMode.Repeat;
            array.anisoLevel = 0;
            array.name = "VoxV2BlockArray_ASTC";

            // Reusable scratch slice texture.
            for (int s = 0; s < totalSlices; s++)
            {
                var src = sources[s];
                Color32[] px;
                if (src.width == targetW && src.height == targetH)
                {
                    px = src.GetPixels32();
                }
                else
                {
                    px = NearestUpscale(src.GetPixels32(), src.width, src.height, targetW, targetH);
                }

                var slice2D = new Texture2D(targetW, targetH, TextureFormat.RGBA32, mipChain: true, linear: false);
                slice2D.filterMode = FilterMode.Point;
                slice2D.SetPixels32(px);
                slice2D.Apply(updateMipmaps: true, makeNoLongerReadable: false);

                // Compress in place: format changes from RGBA32 → ASTC_6x6.
                EditorUtility.CompressTexture(slice2D, TextureFormat.ASTC_6x6, TextureCompressionQuality.Normal);

                int mipCount = slice2D.mipmapCount;
                for (int mip = 0; mip < mipCount; mip++)
                {
                    Graphics.CopyTexture(slice2D, 0, mip, array, s, mip);
                }

                Object.DestroyImmediate(slice2D);
            }

            var existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(OutputAsset);
            if (existing != null)
            {
                EditorUtility.CopySerialized(array, existing);
                AssetDatabase.SaveAssets();
                Debug.Log($"[VoxV2 ASTC] Updated ASTC texture array at {OutputAsset} ({totalSlices} slices, {targetW}×{targetH}).");
            }
            else
            {
                AssetDatabase.CreateAsset(array, OutputAsset);
                AssetDatabase.SaveAssets();
                Debug.Log($"[VoxV2 ASTC] Created ASTC texture array at {OutputAsset} ({totalSlices} slices, {targetW}×{targetH}).");
            }
            AssetDatabase.Refresh();
        }

        static int SnapUp(int v, int block)
        {
            int r = v % block;
            return r == 0 ? v : v + (block - r);
        }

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

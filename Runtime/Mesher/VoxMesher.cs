using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace VoxV2
{
    /// <summary>
    /// Burst-compiled greedy mesher with light-aware merging. One Mesh per section. Submeshes
    /// emitted in (Opaque, Cutout, Water) order, only for buckets that produced geometry.
    ///
    /// Algorithm: for each face direction, sweep slice-by-slice through the section. For each
    /// slice build a 2D (u,v) mask of the cells that need a face emitted, including each cell's
    /// 4 corner light values (face_shade × AO). Then merge cells into rectangles using equality
    /// of (block_id, all 4 corner lights at the shared seam) so we don't merge across an AO/light
    /// discontinuity (the dark inner corner stays dark). Texture tiling on the merged quad is
    /// handled by the Texture2DArray's Repeat wrap mode.
    ///
    /// Vertex layout: position (3 floats) + uv-with-slice (3 floats) + light (1 float) = 28B.
    /// </summary>
    public sealed class VoxMesher
    {
        // ─── Static face data ──────────────────────────────────────────────────────

        // 6 face directions. Order: +X, -X, +Y, -Y, +Z, -Z.
        static readonly int3[] kFaceDir =
        {
            new int3( 1,  0,  0), new int3(-1,  0,  0),
            new int3( 0,  1,  0), new int3( 0, -1,  0),
            new int3( 0,  0,  1), new int3( 0,  0, -1),
        };

        // For each face: which axis is the face normal (d), which two axes form the face
        // plane (u, v). Signs encode which way along each axis "right/up" go on the rendered
        // face — chosen so the resulting quad has CCW-from-outside winding (matches the
        // existing per-block mesher's BL,BR,TR,TL convention).
        struct FaceAxes
        {
            public int dAxis, dSign;
            public int uAxis, uSign;
            public int vAxis, vSign;
        }
        static readonly FaceAxes[] kAxes =
        {
            new FaceAxes { dAxis=0, dSign=+1, uAxis=2, uSign=-1, vAxis=1, vSign=+1 }, // +X
            new FaceAxes { dAxis=0, dSign=-1, uAxis=2, uSign=+1, vAxis=1, vSign=+1 }, // -X
            new FaceAxes { dAxis=1, dSign=+1, uAxis=0, uSign=+1, vAxis=2, vSign=-1 }, // +Y
            new FaceAxes { dAxis=1, dSign=-1, uAxis=0, uSign=+1, vAxis=2, vSign=+1 }, // -Y
            new FaceAxes { dAxis=2, dSign=+1, uAxis=0, uSign=+1, vAxis=1, vSign=+1 }, // +Z
            new FaceAxes { dAxis=2, dSign=-1, uAxis=0, uSign=-1, vAxis=1, vSign=+1 }, // -Z
        };

        // Per-face base brightness (Minecraft-style): top brightest, bottom darkest.
        static readonly float[] kFaceShade = { 0.78f, 0.78f, 1.00f, 0.50f, 0.85f, 0.85f };

        // ─── Native buffers (allocated once, reused) ───────────────────────────────

        NativeArray<byte> _center;
        NativeArray<byte> _negXSlab, _posXSlab; // [y * CS + z]
        NativeArray<byte> _negYSlab, _posYSlab; // [x * CS + z]
        NativeArray<byte> _negZSlab, _posZSlab; // [x * SH + y]

        const int kBucketCount = 3;
        NativeList<float3>[] _verts;
        NativeList<float3>[] _uvs;
        NativeList<float>[]  _light;
        NativeList<int>[]    _tris;

        // Job-side static tables.
        NativeArray<int4>   _axesPacked;   // (dAxis, dSign, uAxis, uSign) per face; vAxis/vSign in second array
        NativeArray<int2>   _axesV;        // (vAxis, vSign) per face
        NativeArray<float>  _faceShadeN;
        NativeArray<int3>   _aoOffsets;    // 6*4*3 — side1, side2, corner per (face, vertex)

        // Mask buffers reused across slices. Index = v * MaskSize + u, MaskSize = 16.
        const int kMaskSize = VoxConstants.ChunkSize;
        NativeArray<byte>  _maskBlock;     // 0 = no face here, else block id (1..)
        NativeArray<float> _maskLightBL, _maskLightBR, _maskLightTR, _maskLightTL;
        NativeArray<bool>  _maskVisited;

        public VoxMesher()
        {
            _center  = new NativeArray<byte>(VoxConstants.SectionVolume, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _negXSlab = new NativeArray<byte>(VoxConstants.SectionHeight * VoxConstants.ChunkSize, Allocator.Persistent);
            _posXSlab = new NativeArray<byte>(VoxConstants.SectionHeight * VoxConstants.ChunkSize, Allocator.Persistent);
            _negYSlab = new NativeArray<byte>(VoxConstants.ChunkSize    * VoxConstants.ChunkSize, Allocator.Persistent);
            _posYSlab = new NativeArray<byte>(VoxConstants.ChunkSize    * VoxConstants.ChunkSize, Allocator.Persistent);
            _negZSlab = new NativeArray<byte>(VoxConstants.ChunkSize    * VoxConstants.SectionHeight, Allocator.Persistent);
            _posZSlab = new NativeArray<byte>(VoxConstants.ChunkSize    * VoxConstants.SectionHeight, Allocator.Persistent);

            _verts = new NativeList<float3>[kBucketCount];
            _uvs   = new NativeList<float3>[kBucketCount];
            _light = new NativeList<float>[kBucketCount];
            _tris  = new NativeList<int>[kBucketCount];
            for (int i = 0; i < kBucketCount; i++)
            {
                _verts[i] = new NativeList<float3>(1024, Allocator.Persistent);
                _uvs[i]   = new NativeList<float3>(1024, Allocator.Persistent);
                _light[i] = new NativeList<float>(1024, Allocator.Persistent);
                _tris[i]  = new NativeList<int>(1536, Allocator.Persistent);
            }

            _axesPacked   = new NativeArray<int4>(6, Allocator.Persistent);
            _axesV        = new NativeArray<int2>(6, Allocator.Persistent);
            _faceShadeN   = new NativeArray<float>(6, Allocator.Persistent);
            _aoOffsets    = new NativeArray<int3>(72, Allocator.Persistent);

            for (int f = 0; f < 6; f++)
            {
                var ax = kAxes[f];
                _axesPacked[f] = new int4(ax.dAxis, ax.dSign, ax.uAxis, ax.uSign);
                _axesV[f]      = new int2(ax.vAxis, ax.vSign);
                _faceShadeN[f] = kFaceShade[f];

                int3 d = kFaceDir[f];
                int dAxisLocal = ax.dAxis;

                // Each face has 4 corners in BL,BR,TR,TL order. The corner cube-local position
                // depends on which face. We enumerate the 4 corners as (uSignBit, vSignBit)
                // pairs the same way the greedy emitter will: BL=(0,0), BR=(1,0), TR=(1,1),
                // TL=(0,1). Then map (uSignBit, vSignBit) back to a cube-local corner so AO
                // offsets are computed consistently with the per-vertex emission.
                for (int c = 0; c < 4; c++)
                {
                    int uBit = (c == 1 || c == 2) ? 1 : 0; // BR/TR have +u side
                    int vBit = (c >= 2)            ? 1 : 0; // TR/TL have +v side
                    // cube-local corner along uAxis: 1 if (uBit XOR uSign<0) — BL of +X (uSign=-1)
                    // sits at the +Z (cube-local z=1) corner because uSign=-1 flips the mapping.
                    int cubeU = ax.uSign > 0 ? uBit : 1 - uBit;
                    int cubeV = ax.vSign > 0 ? vBit : 1 - vBit;
                    int cubeD = ax.dSign > 0 ? 1 : 0; // +X face → cube-local x=1, -X → x=0

                    // Compose cube-local corner (cx, cy, cz) ∈ {0,1}^3 from cubeD/cubeU/cubeV
                    // along the (dAxis, uAxis, vAxis) axes.
                    int3 corner = int3.zero;
                    SetAxisVal(ref corner, ax.dAxis, cubeD);
                    SetAxisVal(ref corner, ax.uAxis, cubeU);
                    SetAxisVal(ref corner, ax.vAxis, cubeV);

                    // AO occluder offsets (relative to the cube origin): same derivation as the
                    // old per-block mesher.
                    int sx = corner.x * 2 - 1;
                    int sy = corner.y * 2 - 1;
                    int sz = corner.z * 2 - 1;
                    int3 side1, side2, cornerOff;
                    if (dAxisLocal == 0)
                    {
                        side1 = new int3(d.x, sy, 0);
                        side2 = new int3(d.x, 0, sz);
                        cornerOff = new int3(d.x, sy, sz);
                    }
                    else if (dAxisLocal == 1)
                    {
                        side1 = new int3(sx, d.y, 0);
                        side2 = new int3(0, d.y, sz);
                        cornerOff = new int3(sx, d.y, sz);
                    }
                    else
                    {
                        side1 = new int3(sx, 0, d.z);
                        side2 = new int3(0, sy, d.z);
                        cornerOff = new int3(sx, sy, d.z);
                    }
                    int baseIdx = (f * 4 + c) * 3;
                    _aoOffsets[baseIdx + 0] = side1;
                    _aoOffsets[baseIdx + 1] = side2;
                    _aoOffsets[baseIdx + 2] = cornerOff;
                }
            }

            int maskLen = kMaskSize * kMaskSize;
            _maskBlock   = new NativeArray<byte>(maskLen,  Allocator.Persistent);
            _maskLightBL = new NativeArray<float>(maskLen, Allocator.Persistent);
            _maskLightBR = new NativeArray<float>(maskLen, Allocator.Persistent);
            _maskLightTR = new NativeArray<float>(maskLen, Allocator.Persistent);
            _maskLightTL = new NativeArray<float>(maskLen, Allocator.Persistent);
            _maskVisited = new NativeArray<bool>(maskLen,  Allocator.Persistent);
        }

        static void SetAxisVal(ref int3 v, int axis, int val)
        {
            if (axis == 0) v.x = val;
            else if (axis == 1) v.y = val;
            else v.z = val;
        }

        public void Dispose()
        {
            if (_center.IsCreated) _center.Dispose();
            if (_negXSlab.IsCreated) _negXSlab.Dispose();
            if (_posXSlab.IsCreated) _posXSlab.Dispose();
            if (_negYSlab.IsCreated) _negYSlab.Dispose();
            if (_posYSlab.IsCreated) _posYSlab.Dispose();
            if (_negZSlab.IsCreated) _negZSlab.Dispose();
            if (_posZSlab.IsCreated) _posZSlab.Dispose();
            for (int i = 0; i < kBucketCount; i++)
            {
                if (_verts[i].IsCreated) _verts[i].Dispose();
                if (_uvs[i].IsCreated)   _uvs[i].Dispose();
                if (_light[i].IsCreated) _light[i].Dispose();
                if (_tris[i].IsCreated)  _tris[i].Dispose();
            }
            if (_axesPacked.IsCreated)   _axesPacked.Dispose();
            if (_axesV.IsCreated)        _axesV.Dispose();
            if (_faceShadeN.IsCreated)   _faceShadeN.Dispose();
            if (_aoOffsets.IsCreated)    _aoOffsets.Dispose();
            if (_maskBlock.IsCreated)    _maskBlock.Dispose();
            if (_maskLightBL.IsCreated)  _maskLightBL.Dispose();
            if (_maskLightBR.IsCreated)  _maskLightBR.Dispose();
            if (_maskLightTR.IsCreated)  _maskLightTR.Dispose();
            if (_maskLightTL.IsCreated)  _maskLightTL.Dispose();
            if (_maskVisited.IsCreated)  _maskVisited.Dispose();
        }

        // ─── Public entrypoint ─────────────────────────────────────────────────────

        public void BuildSection(VoxWorld world, VoxChunk chunk, int sectionIndex, Mesh outMesh, List<VoxBucket> outBuckets)
        {
            outBuckets.Clear();

            if (chunk.sectionEmpty[sectionIndex] || chunk.sections[sectionIndex] == null)
            {
                outMesh.Clear();
                return;
            }

            byte[] sec = chunk.sections[sectionIndex];
            NativeArray<byte>.Copy(sec, _center, VoxConstants.SectionVolume);
            FillNeighborSlabs(world, chunk, sectionIndex);

            for (int b = 0; b < kBucketCount; b++)
            {
                _verts[b].Clear(); _uvs[b].Clear(); _light[b].Clear(); _tris[b].Clear();
            }

            var job = new GreedyMeshSectionJob
            {
                center      = _center,
                negXSlab    = _negXSlab, posXSlab = _posXSlab,
                negYSlab    = _negYSlab, posYSlab = _posYSlab,
                negZSlab    = _negZSlab, posZSlab = _posZSlab,
                axesPacked  = _axesPacked,
                axesV       = _axesV,
                faceShade   = _faceShadeN,
                aoOffsets   = _aoOffsets,
                maskBlock   = _maskBlock,
                maskLightBL = _maskLightBL,
                maskLightBR = _maskLightBR,
                maskLightTR = _maskLightTR,
                maskLightTL = _maskLightTL,
                maskVisited = _maskVisited,
                vertsOpaque = _verts[0], uvsOpaque = _uvs[0], lightOpaque = _light[0], trisOpaque = _tris[0],
                vertsCutout = _verts[1], uvsCutout = _uvs[1], lightCutout = _light[1], trisCutout = _tris[1],
                vertsWater  = _verts[2], uvsWater  = _uvs[2], lightWater  = _light[2], trisWater  = _tris[2],
            };
            job.Schedule().Complete();

            UploadToMesh(outMesh, outBuckets);
        }

        void FillNeighborSlabs(VoxWorld world, VoxChunk chunk, int s)
        {
            int cx = chunk.chunkX, cz = chunk.chunkZ;
            int yBase = s * VoxConstants.SectionHeight;

            for (int y = 0; y < VoxConstants.SectionHeight; y++)
            for (int z = 0; z < VoxConstants.ChunkSize; z++)
            {
                _negXSlab[y * VoxConstants.ChunkSize + z] = (byte)world.GetBlockWorld(cx * VoxConstants.ChunkSize - 1, yBase + y, cz * VoxConstants.ChunkSize + z);
                _posXSlab[y * VoxConstants.ChunkSize + z] = (byte)world.GetBlockWorld((cx + 1) * VoxConstants.ChunkSize, yBase + y, cz * VoxConstants.ChunkSize + z);
            }
            for (int x = 0; x < VoxConstants.ChunkSize; x++)
            for (int z = 0; z < VoxConstants.ChunkSize; z++)
            {
                _negYSlab[x * VoxConstants.ChunkSize + z] = (byte)world.GetBlockWorld(cx * VoxConstants.ChunkSize + x, yBase - 1, cz * VoxConstants.ChunkSize + z);
                _posYSlab[x * VoxConstants.ChunkSize + z] = (byte)world.GetBlockWorld(cx * VoxConstants.ChunkSize + x, yBase + VoxConstants.SectionHeight, cz * VoxConstants.ChunkSize + z);
            }
            for (int x = 0; x < VoxConstants.ChunkSize; x++)
            for (int y = 0; y < VoxConstants.SectionHeight; y++)
            {
                _negZSlab[x * VoxConstants.SectionHeight + y] = (byte)world.GetBlockWorld(cx * VoxConstants.ChunkSize + x, yBase + y, cz * VoxConstants.ChunkSize - 1);
                _posZSlab[x * VoxConstants.SectionHeight + y] = (byte)world.GetBlockWorld(cx * VoxConstants.ChunkSize + x, yBase + y, (cz + 1) * VoxConstants.ChunkSize);
            }
        }

        void UploadToMesh(Mesh mesh, List<VoxBucket> outBuckets)
        {
            mesh.Clear();
            int totalVerts = 0;
            for (int b = 0; b < kBucketCount; b++) totalVerts += _verts[b].Length;
            if (totalVerts == 0) return;

            mesh.indexFormat = IndexFormat.UInt32;

            var packed = new NativeArray<VertexPacked>(totalVerts, Allocator.Temp);
            int vOffset = 0;

            var descriptors = new List<SubMeshDescriptor>(kBucketCount);
            var combinedTris = new List<int>(totalVerts / 4 * 6);

            for (int b = 0; b < kBucketCount; b++)
            {
                int vCount = _verts[b].Length;
                if (vCount == 0) continue;

                var bv = _verts[b].AsArray();
                var bu = _uvs[b].AsArray();
                var bl = _light[b].AsArray();
                for (int i = 0; i < vCount; i++)
                {
                    packed[vOffset + i] = new VertexPacked
                    {
                        pos   = bv[i],
                        uv    = bu[i],
                        light = bl[i],
                    };
                }

                int triStart = combinedTris.Count;
                var bucketTris = _tris[b];
                for (int i = 0; i < bucketTris.Length; i++)
                    combinedTris.Add(bucketTris[i] + vOffset);
                int triCount = combinedTris.Count - triStart;

                descriptors.Add(new SubMeshDescriptor
                {
                    indexStart  = triStart,
                    indexCount  = triCount,
                    topology    = MeshTopology.Triangles,
                    baseVertex  = 0,
                    firstVertex = vOffset,
                    vertexCount = vCount,
                });
                outBuckets.Add((VoxBucket)b);
                vOffset += vCount;
            }

            mesh.SetVertexBufferParams(totalVerts,
                new VertexAttributeDescriptor(VertexAttribute.Position,  VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 1));
            mesh.SetVertexBufferData(packed, 0, 0, totalVerts);
            packed.Dispose();

            mesh.SetIndexBufferParams(combinedTris.Count, mesh.indexFormat);
            mesh.SetIndexBufferData(combinedTris, 0, 0, combinedTris.Count);

            mesh.subMeshCount = descriptors.Count;
            for (int i = 0; i < descriptors.Count; i++)
                mesh.SetSubMesh(i, descriptors[i], MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);

            float halfX = VoxConstants.ChunkSize    * VoxConstants.BlockSize * 0.5f;
            float halfY = VoxConstants.SectionHeight * VoxConstants.BlockSize * 0.5f;
            float halfZ = VoxConstants.ChunkSize    * VoxConstants.BlockSize * 0.5f;
            mesh.bounds = new Bounds(new Vector3(halfX, halfY, halfZ), new Vector3(halfX*2, halfY*2, halfZ*2));
        }

        struct VertexPacked
        {
            public float3 pos;
            public float3 uv;
            public float  light;
        }

        // ─── The Burst job ──────────────────────────────────────────────────────────

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast, CompileSynchronously = false)]
        struct GreedyMeshSectionJob : IJob
        {
            [ReadOnly] public NativeArray<byte> center;
            [ReadOnly] public NativeArray<byte> negXSlab, posXSlab, negYSlab, posYSlab, negZSlab, posZSlab;
            [ReadOnly] public NativeArray<int4>   axesPacked; // (dAxis, dSign, uAxis, uSign)
            [ReadOnly] public NativeArray<int2>   axesV;      // (vAxis, vSign)
            [ReadOnly] public NativeArray<float>  faceShade;
            [ReadOnly] public NativeArray<int3>   aoOffsets;

            // Mask buffers (reused for every slice). MaskSize is constant 16.
            public NativeArray<byte>  maskBlock;
            public NativeArray<float> maskLightBL, maskLightBR, maskLightTR, maskLightTL;
            public NativeArray<bool>  maskVisited;

            public NativeList<float3> vertsOpaque, uvsOpaque; public NativeList<float> lightOpaque; public NativeList<int> trisOpaque;
            public NativeList<float3> vertsCutout, uvsCutout; public NativeList<float> lightCutout; public NativeList<int> trisCutout;
            public NativeList<float3> vertsWater,  uvsWater;  public NativeList<float> lightWater;  public NativeList<int> trisWater;

            const int CS = VoxConstants.ChunkSize;
            const int SH = VoxConstants.SectionHeight;
            const int MS = CS; // mask side length (square sections, CS == SH for our config)
            const float BS = VoxConstants.BlockSize;

            public void Execute()
            {
                for (int f = 0; f < 6; f++)
                {
                    int4 ax = axesPacked[f];
                    int2 axV = axesV[f];
                    int dAxis = ax.x, dSign = ax.y, uAxis = ax.z, uSign = ax.w;
                    int vAxis = axV.x, vSign = axV.y;

                    int dSize = AxisSize(dAxis);
                    int uSize = AxisSize(uAxis);
                    int vSize = AxisSize(vAxis);

                    for (int d = 0; d < dSize; d++)
                    {
                        BuildMask(f, d, dAxis, uAxis, vAxis, uSign, vSign, dSign, uSize, vSize);
                        GreedyMerge(f, d, dAxis, uAxis, vAxis, uSign, vSign, dSign, uSize, vSize);
                    }
                }
            }

            static int AxisSize(int axis)
            {
                if (axis == 1) return SH;
                return CS;
            }

            // Map cell (u, v) on slice d to the block coordinates inside the section.
            void CellToBlock(int d, int u, int v, int dAxis, int uAxis, int vAxis,
                             int uSign, int vSign, int uSize, int vSize,
                             out int bx, out int by, out int bz)
            {
                int dCoord = d;
                int uCoord = uSign > 0 ? u : (uSize - 1 - u);
                int vCoord = vSign > 0 ? v : (vSize - 1 - v);
                int3 b = int3.zero;
                SetAxis(ref b, dAxis, dCoord);
                SetAxis(ref b, uAxis, uCoord);
                SetAxis(ref b, vAxis, vCoord);
                bx = b.x; by = b.y; bz = b.z;
            }

            static void SetAxis(ref int3 v, int axis, int val)
            {
                if (axis == 0) v.x = val;
                else if (axis == 1) v.y = val;
                else v.z = val;
            }

            void BuildMask(int f, int d, int dAxis, int uAxis, int vAxis,
                           int uSign, int vSign, int dSign, int uSize, int vSize)
            {
                for (int v = 0; v < vSize; v++)
                for (int u = 0; u < uSize; u++)
                {
                    int idx = v * MS + u;
                    maskBlock[idx] = 0;
                    maskVisited[idx] = false;

                    CellToBlock(d, u, v, dAxis, uAxis, vAxis, uSign, vSign, uSize, vSize,
                                out int bx, out int by, out int bz);
                    byte selfRaw = center[(bx * CS + bz) * SH + by];
                    if (selfRaw == 0) continue;

                    int3 dDir = new int3();
                    SetAxis(ref dDir, dAxis, dSign);
                    byte neighbor = SampleNeighbor(bx + dDir.x, by + dDir.y, bz + dDir.z);

                    if (!ShouldEmitFace((VoxBlock)selfRaw, (VoxBlock)neighbor)) continue;

                    maskBlock[idx] = selfRaw;

                    // Compute the 4 corner light values for this face cell. AO offsets are
                    // indexed by (face, vertex) — vertex order BL, BR, TR, TL must match
                    // exactly how we read them out at emission time.
                    maskLightBL[idx] = ComputeLight(f, 0, bx, by, bz);
                    maskLightBR[idx] = ComputeLight(f, 1, bx, by, bz);
                    maskLightTR[idx] = ComputeLight(f, 2, bx, by, bz);
                    maskLightTL[idx] = ComputeLight(f, 3, bx, by, bz);
                }
            }

            float ComputeLight(int f, int vertex, int bx, int by, int bz)
            {
                int aoBase = (f * 4 + vertex) * 3;
                int3 s1 = aoOffsets[aoBase + 0];
                int3 s2 = aoOffsets[aoBase + 1];
                int3 cn = aoOffsets[aoBase + 2];
                bool b1 = IsSolidNeighbor(bx + s1.x, by + s1.y, bz + s1.z);
                bool b2 = IsSolidNeighbor(bx + s2.x, by + s2.y, bz + s2.z);
                bool bc = IsSolidNeighbor(bx + cn.x, by + cn.y, bz + cn.z);
                int aoCount = (b1 && b2) ? 3 : ((b1 ? 1 : 0) + (b2 ? 1 : 0) + (bc ? 1 : 0));
                float ao = 1f - aoCount * (1f / 6f);
                return faceShade[f] * ao;
            }

            void GreedyMerge(int f, int d, int dAxis, int uAxis, int vAxis,
                             int uSign, int vSign, int dSign, int uSize, int vSize)
            {
                for (int v = 0; v < vSize; v++)
                {
                    for (int u = 0; u < uSize; u++)
                    {
                        int idx = v * MS + u;
                        if (maskVisited[idx]) continue;
                        byte block = maskBlock[idx];
                        if (block == 0) continue;

                        // Light-aware merge: cells join only if they have identical block id AND
                        // identical 4 corner light values. Seam-matching alone is insufficient
                        // because two cells can have continuous seams but different internal
                        // bilinear interpolations — merging would smooth that out incorrectly.
                        // Identical-corners means the merged quad's bilinear function is exactly
                        // the per-cell bilinear stretched (with a tiny midline artifact that's
                        // imperceptible on blocky terrain).
                        float refBL = maskLightBL[idx];
                        float refBR = maskLightBR[idx];
                        float refTR = maskLightTR[idx];
                        float refTL = maskLightTL[idx];

                        int width = 1;
                        while (u + width < uSize)
                        {
                            int next = v * MS + (u + width);
                            if (maskVisited[next]) break;
                            if (maskBlock[next] != block) break;
                            if (maskLightBL[next] != refBL) break;
                            if (maskLightBR[next] != refBR) break;
                            if (maskLightTR[next] != refTR) break;
                            if (maskLightTL[next] != refTL) break;
                            width++;
                        }

                        int height = 1;
                        bool canExpand = true;
                        while (canExpand && v + height < vSize)
                        {
                            for (int w = 0; w < width; w++)
                            {
                                int n = (v + height) * MS + (u + w);
                                if (maskVisited[n]) { canExpand = false; break; }
                                if (maskBlock[n] != block) { canExpand = false; break; }
                                if (maskLightBL[n] != refBL) { canExpand = false; break; }
                                if (maskLightBR[n] != refBR) { canExpand = false; break; }
                                if (maskLightTR[n] != refTR) { canExpand = false; break; }
                                if (maskLightTL[n] != refTL) { canExpand = false; break; }
                            }
                            if (canExpand) height++;
                        }

                        // Mark visited.
                        for (int hv = 0; hv < height; hv++)
                        for (int hw = 0; hw < width;  hw++)
                            maskVisited[(v + hv) * MS + (u + hw)] = true;

                        EmitMergedQuad(f, d, u, v, width, height,
                                       dAxis, uAxis, vAxis,
                                       dSign, uSign, vSign,
                                       uSize, vSize, block);
                    }
                }
            }

            void EmitMergedQuad(int f, int d, int u0, int v0, int width, int height,
                                int dAxis, int uAxis, int vAxis,
                                int dSign, int uSign, int vSign,
                                int uSize, int vSize, byte block)
            {
                int u1 = u0 + width;
                int v1 = v0 + height;

                // Outer-corner light values: the BL of the merged quad uses the BL light of
                // the bottom-left cell, etc. Internal seams have already been verified to be
                // continuous.
                float lBL = maskLightBL[v0 * MS + u0];
                float lBR = maskLightBR[v0 * MS + (u1 - 1)];
                float lTR = maskLightTR[(v1 - 1) * MS + (u1 - 1)];
                float lTL = maskLightTL[(v1 - 1) * MS + u0];

                // World position of the 4 outer corners.
                float dPos = (dSign > 0 ? d + 1 : d) * BS;
                float u0w  = (uSign > 0 ? u0 : uSize - u0) * BS;
                float u1w  = (uSign > 0 ? u1 : uSize - u1) * BS;
                float v0w  = (vSign > 0 ? v0 : vSize - v0) * BS;
                float v1w  = (vSign > 0 ? v1 : vSize - v1) * BS;

                float3 BL = MakePoint(dAxis, uAxis, vAxis, dPos, u0w, v0w);
                float3 BR = MakePoint(dAxis, uAxis, vAxis, dPos, u1w, v0w);
                float3 TR = MakePoint(dAxis, uAxis, vAxis, dPos, u1w, v1w);
                float3 TL = MakePoint(dAxis, uAxis, vAxis, dPos, u0w, v1w);

                int slice = ((int)block - 1) * 6 + f;

                // UVs: (0..width, 0..height) so the block face texture tiles across the merged
                // region (Texture2DArray wrap mode is Repeat).
                float3 uvBL = new float3(0f,        0f,        slice);
                float3 uvBR = new float3((float)width, 0f,     slice);
                float3 uvTR = new float3((float)width, (float)height, slice);
                float3 uvTL = new float3(0f,        (float)height, slice);

                int bucket = BucketOf((VoxBlock)block);
                NativeList<float3> verts, uvs; NativeList<float> light; NativeList<int> tris;
                switch (bucket)
                {
                    case 1: verts = vertsCutout; uvs = uvsCutout; light = lightCutout; tris = trisCutout; break;
                    case 2: verts = vertsWater;  uvs = uvsWater;  light = lightWater;  tris = trisWater;  break;
                    default: verts = vertsOpaque; uvs = uvsOpaque; light = lightOpaque; tris = trisOpaque; break;
                }

                int v0i = verts.Length;
                verts.Add(BL); uvs.Add(uvBL); light.Add(lBL);
                verts.Add(BR); uvs.Add(uvBR); light.Add(lBR);
                verts.Add(TR); uvs.Add(uvTR); light.Add(lTR);
                verts.Add(TL); uvs.Add(uvTL); light.Add(lTL);
                tris.Add(v0i + 0); tris.Add(v0i + 1); tris.Add(v0i + 2);
                tris.Add(v0i + 0); tris.Add(v0i + 2); tris.Add(v0i + 3);
            }

            static float3 MakePoint(int dAxis, int uAxis, int vAxis, float dPos, float uPos, float vPos)
            {
                float3 p = float3.zero;
                if (dAxis == 0) p.x = dPos; else if (dAxis == 1) p.y = dPos; else p.z = dPos;
                if (uAxis == 0) p.x = uPos; else if (uAxis == 1) p.y = uPos; else p.z = uPos;
                if (vAxis == 0) p.x = vPos; else if (vAxis == 1) p.y = vPos; else p.z = vPos;
                return p;
            }

            byte SampleNeighbor(int x, int y, int z)
            {
                if ((uint)x < CS && (uint)y < SH && (uint)z < CS)
                    return center[(x * CS + z) * SH + y];
                if (x < 0)  return negXSlab[y * CS + z];
                if (x >= CS) return posXSlab[y * CS + z];
                if (y < 0)  return negYSlab[x * CS + z];
                if (y >= SH) return posYSlab[x * CS + z];
                if (z < 0)  return negZSlab[x * SH + y];
                return posZSlab[x * SH + y];
            }

            bool IsSolidNeighbor(int x, int y, int z)
            {
                byte b;
                if ((uint)x < CS && (uint)y < SH && (uint)z < CS)
                {
                    b = center[(x * CS + z) * SH + y];
                }
                else if ((uint)y < SH && (uint)z < CS && (x == -1 || x == CS))
                {
                    b = (x == -1) ? negXSlab[y * CS + z] : posXSlab[y * CS + z];
                }
                else if ((uint)x < CS && (uint)z < CS && (y == -1 || y == SH))
                {
                    b = (y == -1) ? negYSlab[x * CS + z] : posYSlab[x * CS + z];
                }
                else if ((uint)x < CS && (uint)y < SH && (z == -1 || z == CS))
                {
                    b = (z == -1) ? negZSlab[x * SH + y] : posZSlab[x * SH + y];
                }
                else
                {
                    return false;
                }
                // Mirror VoxBlockInfo.IsSolid here — Burst doesn't naturally inline calls into
                // shared static methods, and the mesher hot-path needs the predicate cheap.
                if (b == 0) return false;
                if (b == (byte)VoxBlock.Water) return false;
                if (b == (byte)VoxBlock.Leaves) return false;
                if (b == (byte)VoxBlock.PineLeaves) return false;
                if (b == (byte)VoxBlock.DarkPineLeaves) return false;
                if (b == (byte)VoxBlock.PalmLeaves) return false;
                if (b == (byte)VoxBlock.Bush) return false;
                if (b == (byte)VoxBlock.RuneCrystal) return false;
                if (b == (byte)VoxBlock.MushroomStem) return false;
                if (b == (byte)VoxBlock.MushroomCapRed) return false;
                if (b == (byte)VoxBlock.MushroomCapSpotted) return false;
                if (b == (byte)VoxBlock.FlowerRed) return false;
                if (b == (byte)VoxBlock.FlowerYellow) return false;
                if (b == (byte)VoxBlock.FlowerPurple) return false;
                return true;
            }

            static bool IsTransparent(VoxBlock b)
            {
                switch (b)
                {
                    case VoxBlock.Air:
                    case VoxBlock.Water:
                    case VoxBlock.Ice:
                    case VoxBlock.Leaves:
                    case VoxBlock.PineLeaves:
                    case VoxBlock.DarkPineLeaves:
                    case VoxBlock.PalmLeaves:
                    case VoxBlock.Bush:
                    case VoxBlock.RuneCrystal:
                    case VoxBlock.MushroomStem:
                    case VoxBlock.MushroomCapRed:
                    case VoxBlock.MushroomCapSpotted:
                    case VoxBlock.FlowerRed:
                    case VoxBlock.FlowerYellow:
                    case VoxBlock.FlowerPurple:
                        return true;
                    default:
                        return false;
                }
            }

            static bool ShouldEmitFace(VoxBlock self, VoxBlock neighbor)
            {
                if (self == VoxBlock.Water) return neighbor == VoxBlock.Air;
                if (neighbor == VoxBlock.Air) return true;
                if (IsTransparent(neighbor) && neighbor != self) return true;
                return false;
            }

            static int BucketOf(VoxBlock b)
            {
                if (b == VoxBlock.Water) return 2;
                switch (b)
                {
                    case VoxBlock.Leaves:
                    case VoxBlock.PineLeaves:
                    case VoxBlock.DarkPineLeaves:
                    case VoxBlock.PalmLeaves:
                    case VoxBlock.Bush:
                    case VoxBlock.RuneCrystal:
                    case VoxBlock.MushroomStem:
                    case VoxBlock.MushroomCapRed:
                    case VoxBlock.MushroomCapSpotted:
                    case VoxBlock.FlowerRed:
                    case VoxBlock.FlowerYellow:
                    case VoxBlock.FlowerPurple:
                        return 1;
                    default:
                        return 0;
                }
            }
        }
    }
}

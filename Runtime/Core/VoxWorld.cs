using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Top-level voxel world. Owns the chunk dictionary, the mesher, and the world generator.
    /// One MonoBehaviour for the whole prototype: callers go through here for block queries
    /// (collision, picking) and re-meshing.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class VoxWorld : MonoBehaviour
    {
        [Header("World Size (chunks)")]
        [Min(1)] public int radiusChunks = 4;

        [Header("Materials (assigned by VoxV2Bootstrap)")]
        public Material opaqueMaterial;
        public Material cutoutMaterial;
        public Material waterMaterial;

        [Header("Generation (assigned by Bootstrap)")]
        public VoxV2WorldConfig      worldConfig;
        public VoxV2GenerationConfig generationConfig;

        public readonly Dictionary<int2, VoxChunk> chunks = new Dictionary<int2, VoxChunk>(512);
        readonly Dictionary<int3, VoxSectionRenderer> sectionRenderers = new Dictionary<int3, VoxSectionRenderer>(2048);

        VoxMesher _mesher;
        VoxWorldGen _gen;

        public bool IsReady { get; private set; }

        public void Initialize()
        {
            if (IsReady) return;
            if (worldConfig == null || generationConfig == null)
            {
                Debug.LogError("[VoxV2] VoxWorld.Initialize: world/generation config missing.");
                return;
            }
            _mesher = new VoxMesher();

            // Imported-world path takes priority over procedural gen. The radius is implied by
            // the imported world's chunk grid (centered at origin). Procedural gen uses
            // worldConfig.radiusChunks as before.
            if (worldConfig.importedWorld != null && worldConfig.importedWorld.chunks != null
                && worldConfig.importedWorld.chunks.Length > 0)
            {
                LoadFromImported(worldConfig.importedWorld);
            }
            else
            {
                radiusChunks = worldConfig.radiusChunks;
                _gen = new VoxWorldGen(worldConfig, generationConfig);
                BuildAllChunks();
            }

            BuildAllMeshes();
            IsReady = true;
        }

        void LoadFromImported(VoxV2ImportedWorldData data)
        {
            // The main-game world uses chunks indexed (0..chunksX-1, 0..chunksZ-1). VoxV2 uses
            // chunks centered around the origin so the player can spawn at (0, y, 0) inside the
            // map. Translate by half the grid to center it.
            int halfX = data.chunksX / 2;
            int halfZ = data.chunksZ / 2;
            radiusChunks = Mathf.Max(halfX, halfZ);

            int chunkBlocks = VoxConstants.ChunkSize;
            int worldH      = VoxConstants.WorldHeight;
            for (int i = 0; i < data.chunks.Length; i++)
            {
                ref var src = ref data.chunks[i];
                if (src.blocks == null) continue;

                int destCX = src.chunkX - halfX;
                int destCZ = src.chunkZ - halfZ;
                var key = new int2(destCX, destCZ);
                if (chunks.ContainsKey(key)) continue;
                var chunk = new VoxChunk(destCX, destCZ);

                // Source layout: (x * sizeY + y) * sizeZ + z (matches VoxelChunkColumn pillar bytes).
                int copyX = Mathf.Min(src.sizeX, chunkBlocks);
                int copyZ = Mathf.Min(src.sizeZ, chunkBlocks);
                int copyY = Mathf.Min(src.sizeY, worldH);

                for (int x = 0; x < copyX; x++)
                for (int y = 0; y < copyY; y++)
                {
                    int srcRow = (x * src.sizeY + y) * src.sizeZ;
                    bool rowAir = true;
                    for (int z = 0; z < copyZ; z++)
                    {
                        if (src.blocks[srcRow + z] != 0) { rowAir = false; break; }
                    }
                    if (rowAir) continue;
                    int section = y >> 4;
                    byte[] sec = chunk.GetOrAllocSection(section);
                    int ly = y & 15;
                    for (int z = 0; z < copyZ; z++)
                    {
                        byte b = src.blocks[srcRow + z];
                        if (b == 0) continue;
                        sec[VoxConstants.Index(x, ly, z)] = b;
                    }
                }

                chunks[key] = chunk;
            }
        }

        void OnDestroy()
        {
            _mesher?.Dispose();
        }

        void BuildAllChunks()
        {
            // Pass 1 — terrain. Each chunk fills its own bytes; no inter-chunk dependency.
            for (int cz = -radiusChunks; cz <= radiusChunks; cz++)
            for (int cx = -radiusChunks; cx <= radiusChunks; cx++)
            {
                var key = new int2(cx, cz);
                if (chunks.ContainsKey(key)) continue;
                var chunk = new VoxChunk(cx, cz);
                _gen.GenerateTerrain(chunk);
                chunks[key] = chunk;
            }

            // Pass 2 — global structures (corner mountains). Stamps blocks across many chunks
            // at once via SetBlockWorld. Must run before vegetation so mountain surfaces get
            // their own tree placements in the next pass.
            _gen.PlaceCornerMountains(this);

            // Pass 3 — vegetation + per-column structures.
            for (int cz = -radiusChunks; cz <= radiusChunks; cz++)
            for (int cx = -radiusChunks; cx <= radiusChunks; cx++)
            {
                _gen.PlaceVegetation(this, cx, cz);
            }
        }

        void BuildAllMeshes()
        {
            foreach (var kv in chunks)
            {
                VoxChunk chunk = kv.Value;
                for (int s = 0; s < VoxConstants.SectionsPerChunk; s++)
                    BuildSectionMesh(chunk, s);
            }
        }

        void BuildSectionMesh(VoxChunk chunk, int sectionIndex)
        {
            int3 key = new int3(chunk.chunkX, sectionIndex, chunk.chunkZ);
            if (!sectionRenderers.TryGetValue(key, out VoxSectionRenderer sr))
            {
                var go = new GameObject($"Section_{chunk.chunkX}_{sectionIndex}_{chunk.chunkZ}");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(
                    chunk.chunkX * VoxConstants.ChunkSize * VoxConstants.BlockSize,
                    sectionIndex * VoxConstants.SectionHeight * VoxConstants.BlockSize,
                    chunk.chunkZ * VoxConstants.ChunkSize * VoxConstants.BlockSize);
                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                // Default OFF — this is the original (pre-settings) behaviour and matches
                // the perf budget VoxV2 was tuned for. VoxV2LookSettings flips these to
                // On + receive when the user enables Soft Sun Shadows; otherwise the
                // section pays no shadow cost (no ShadowCaster pass, no per-fragment
                // shadow sampling in ForwardLit).
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows    = false;
                mr.lightProbeUsage   = UnityEngine.Rendering.LightProbeUsage.Off;
                mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                mr.allowOcclusionWhenDynamic = true;
                sr = new VoxSectionRenderer
                {
                    go = go, mf = mf, mr = mr,
                    mesh = new Mesh(),
                    buckets = new List<VoxBucket>(3),
                };
                sr.mesh.MarkDynamic();
                mf.sharedMesh = sr.mesh;
                sectionRenderers[key] = sr;
            }
            _mesher.BuildSection(this, chunk, sectionIndex, sr.mesh, sr.buckets);
            ApplyMaterials(sr);
        }

        void ApplyMaterials(VoxSectionRenderer sr)
        {
            int sub = sr.buckets.Count;
            if (sub == 0)
            {
                sr.mr.sharedMaterials = System.Array.Empty<Material>();
                return;
            }
            if (sr.cachedMats == null || sr.cachedMats.Length != sub)
                sr.cachedMats = new Material[sub];
            for (int i = 0; i < sub; i++)
                sr.cachedMats[i] = MaterialFor(sr.buckets[i]);
            sr.mr.sharedMaterials = sr.cachedMats;
        }

        Material MaterialFor(VoxBucket bucket)
        {
            switch (bucket)
            {
                case VoxBucket.Cutout: return cutoutMaterial != null ? cutoutMaterial : opaqueMaterial;
                case VoxBucket.Water:  return waterMaterial  != null ? waterMaterial  : opaqueMaterial;
                default:               return opaqueMaterial;
            }
        }

        // ─── World-space block queries (used by character collision and picking) ─────

        public VoxBlock GetBlockWorld(int wx, int wy, int wz)
        {
            if ((uint)wy >= VoxConstants.WorldHeight) return VoxBlock.Air;
            int cx = FloorDiv(wx, VoxConstants.ChunkSize);
            int cz = FloorDiv(wz, VoxConstants.ChunkSize);
            if (!chunks.TryGetValue(new int2(cx, cz), out VoxChunk chunk)) return VoxBlock.Air;
            int lx = wx - cx * VoxConstants.ChunkSize;
            int lz = wz - cz * VoxConstants.ChunkSize;
            return chunk.GetBlock(lx, wy, lz);
        }

        public bool IsBlockSolidWorld(int wx, int wy, int wz)
        {
            VoxBlock b = GetBlockWorld(wx, wy, wz);
            return VoxBlockInfo.IsSolid(b);
        }

        /// <summary>
        /// World-space block setter. Returns true if the block actually changed AND the chunk
        /// existed. Used by the world generator's vegetation pass (trees spanning chunk
        /// borders) and by gameplay (placement / breaking).
        /// </summary>
        public bool SetBlockWorld(int wx, int wy, int wz, VoxBlock b)
        {
            if ((uint)wy >= VoxConstants.WorldHeight) return false;
            int cx = FloorDiv(wx, VoxConstants.ChunkSize);
            int cz = FloorDiv(wz, VoxConstants.ChunkSize);
            if (!chunks.TryGetValue(new int2(cx, cz), out VoxChunk chunk)) return false;
            int lx = wx - cx * VoxConstants.ChunkSize;
            int lz = wz - cz * VoxConstants.ChunkSize;
            return chunk.SetBlock(lx, wy, lz, b);
        }

        /// <summary>Re-mesh every section of the chunk that owns the given world block.</summary>
        public void RebuildChunkAt(int wx, int wz)
        {
            int cx = FloorDiv(wx, VoxConstants.ChunkSize);
            int cz = FloorDiv(wz, VoxConstants.ChunkSize);
            if (!chunks.TryGetValue(new int2(cx, cz), out VoxChunk chunk)) return;
            for (int s = 0; s < VoxConstants.SectionsPerChunk; s++)
                BuildSectionMesh(chunk, s);
        }

        /// <summary>Re-mesh just the section containing the given world Y on the chunk at (cx, cz).</summary>
        public void RebuildSection(int cx, int cz, int sectionIndex)
        {
            if (!chunks.TryGetValue(new int2(cx, cz), out VoxChunk chunk)) return;
            BuildSectionMesh(chunk, sectionIndex);
        }

        public void RebuildSectionsAffectedBy(int wx, int wy, int wz)
        {
            int cx = FloorDiv(wx, VoxConstants.ChunkSize);
            int cz = FloorDiv(wz, VoxConstants.ChunkSize);
            int s = wy >> 4;
            int lx = wx - cx * VoxConstants.ChunkSize;
            int lz = wz - cz * VoxConstants.ChunkSize;
            int ly = wy & 15;
            RebuildSection(cx, cz, s);
            // Edits on the boundary need the neighbor section / chunk to refresh too because
            // their face-culling depends on what we just changed.
            if (ly == 0  && s > 0) RebuildSection(cx, cz, s - 1);
            if (ly == 15 && s < VoxConstants.SectionsPerChunk - 1) RebuildSection(cx, cz, s + 1);
            if (lx == 0)  RebuildChunkAt(wx - 1, wz);
            if (lx == 15) RebuildChunkAt(wx + 1, wz);
            if (lz == 0)  RebuildChunkAt(wx, wz - 1);
            if (lz == 15) RebuildChunkAt(wx, wz + 1);
        }

        static int FloorDiv(int a, int b) => (a >= 0) ? a / b : -((-a + b - 1) / b);
    }

    public sealed class VoxSectionRenderer
    {
        public GameObject go;
        public MeshFilter mf;
        public MeshRenderer mr;
        public Mesh mesh;
        public List<VoxBucket> buckets;
        public Material[] cachedMats;
    }
}

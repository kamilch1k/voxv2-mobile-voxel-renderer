using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Three-pass generator ported from the main game's VoxelMapGenerator.
    /// • <see cref="GenerateTerrain"/> — heightmap (continent + hills + detail), river carving,
    ///   biome surface, water fill, optional DefaultDuel zone pedestal.
    /// • <see cref="PlaceCornerMountains"/> — global, runs once after terrain. Stamps two
    ///   anti-diagonal mountain landmarks (TL + BR corners) with multi-peak silhouette,
    ///   biome-aware foundations, snow caps, optional tunnel.
    /// • <see cref="PlaceVegetation"/> — per-chunk surface scan. Picks tree species by biome
    ///   + corner bias, places bushes / surface rocks / rock piles / large rock blobs /
    ///   fallen trunks / stone arches / sulfur ponds / crystal clusters / mushroom rings /
    ///   red mushrooms / tiny flowers. Uses world-space writes so structures crossing
    ///   chunk borders don't get clipped.
    ///
    /// Still deferred (tracked in OPTIMIZATION_NOTES.md):
    ///   • Tower ruins, rock ruins, flower trees, large flowers, complex bushes.
    ///   • Per-petal flower stacks (we use 1-block flowers as cutouts here).
    /// </summary>
    public sealed class VoxWorldGen
    {
        readonly VoxV2WorldConfig      _world;
        readonly VoxV2GenerationConfig _gen;
        readonly int    _radiusChunks;
        readonly int    _worldBlocksPerSide;
        readonly int    _minBlockX;
        readonly int    _minBlockZ;
        readonly float  _seedOffX, _seedOffZ;

        int _massivePineCount;

        public VoxWorldGen(VoxV2WorldConfig world, VoxV2GenerationConfig gen)
        {
            _world = world;
            _gen = gen;
            _radiusChunks = world.radiusChunks;
            _worldBlocksPerSide = (2 * _radiusChunks + 1) * VoxConstants.ChunkSize;
            _minBlockX = -_radiusChunks * VoxConstants.ChunkSize;
            _minBlockZ = -_radiusChunks * VoxConstants.ChunkSize;

            var rng = new System.Random(world.seed);
            _seedOffX = (float)(rng.NextDouble() * 1e4);
            _seedOffZ = (float)(rng.NextDouble() * 1e4);
        }

        // ─── Pass 1 — terrain ──────────────────────────────────────────────────────

        public void GenerateTerrain(VoxChunk chunk)
        {
            int cx = chunk.chunkX, cz = chunk.chunkZ;
            int heightRange = _gen.maxTerrainHeight - _gen.minTerrainHeight;

            for (int x = 0; x < VoxConstants.ChunkSize; x++)
            for (int z = 0; z < VoxConstants.ChunkSize; z++)
            {
                int wx = cx * VoxConstants.ChunkSize + x;
                int wz = cz * VoxConstants.ChunkSize + z;

                float continent = FBM(wx, wz, _gen.continentNoiseScale, 4);
                float hills     = FBM(wx, wz, _gen.hillNoiseScale, 3);
                float detail    = FBM(wx, wz, _gen.detailNoiseScale, 2);

                float baseH = _gen.minTerrainHeight + continent * heightRange;
                float hillH = hills * _gen.hillStrength * Mathf.Clamp01(continent * 1.5f - 0.2f);
                float detailH = (detail - 0.5f) * _gen.detailNoiseStrength;

                int height = Mathf.Clamp(
                    Mathf.RoundToInt(baseH + hillH + detailH),
                    1, VoxConstants.WorldHeight - 2);

                // DefaultDuel — three-zone pedestal influence pushes spawn pads above water.
                float duelInfluence = ComputeDuelZoneInfluence(wx, wz);
                if (duelInfluence > 0f)
                {
                    int duelMin = _world.waterLevel + _world.sandBandWidth + 1;
                    int target = duelMin + Mathf.RoundToInt(duelInfluence * 2f);
                    if (height < target)
                        height = Mathf.RoundToInt(Mathf.Lerp(height, target, duelInfluence));
                }

                // River carving (skipped inside duel zones).
                float riverNoise = NoiseAt(wx, wz, _gen.riverNoiseScale, 3000f, 5000f);
                float riverDist  = Mathf.Abs(riverNoise - 0.5f);
                bool isRiver = riverDist < _gen.riverWidth && height > _world.waterLevel;
                if (duelInfluence > 0.4f) isRiver = false;
                if (isRiver)
                {
                    float blend = 1f - (riverDist / _gen.riverWidth);
                    height = Mathf.Min(height, _world.waterLevel - Mathf.RoundToInt(_gen.riverDepth * blend));
                    height = Mathf.Max(height, 2);
                }

                bool isUnderwater = height < _world.waterLevel;
                int effectiveSandBand = _world.worldType == VoxWorldType.DefaultDuel
                    ? Mathf.Min(_world.sandBandWidth, 1)
                    : _world.sandBandWidth;
                bool isNearWater = height >= _world.waterLevel - effectiveSandBand
                                && height <= _world.waterLevel + effectiveSandBand;
                bool isHighAlt = height > VoxConstants.WorldHeight - 12;

                int columnTop = Mathf.Min(VoxConstants.WorldHeight - 1, Mathf.Max(height, _world.waterLevel));
                for (int y = 0; y <= columnTop; y++)
                {
                    VoxBlock bt;
                    if (y == 0)              bt = VoxBlock.Rock;
                    else if (y < height - 4) bt = VoxBlock.Rock;
                    else if (y < height)     bt = (isUnderwater || isNearWater || isRiver) ? VoxBlock.Sand : VoxBlock.Dirt;
                    else if (y == height)
                    {
                        if (isUnderwater || isRiver || isNearWater) bt = VoxBlock.Sand;
                        else if (isHighAlt) bt = VoxBlock.Snow;
                        else                bt = VoxBlock.Grass;
                    }
                    else if (y <= _world.waterLevel && y > height) bt = VoxBlock.Water;
                    else                                            continue;

                    SetFast(chunk, x, y, z, bt);
                }
            }
        }

        // ─── Pass 2 — corner mountains (global) ───────────────────────────────────

        public void PlaceCornerMountains(VoxWorld world)
        {
            if (!_gen.generateCornerMountains) return;
            // Two anti-diagonal landmarks. Hash salt differs so silhouettes vary.
            PlaceCornerMountain(world, isTopLeft: true,  mountainIndex: 0);
            PlaceCornerMountain(world, isTopLeft: false, mountainIndex: 1);
        }

        void PlaceCornerMountain(VoxWorld world, bool isTopLeft, int mountainIndex)
        {
            int totalBlocks = _worldBlocksPerSide;
            int localHeight = Mathf.Max(4, _gen.cornerMountainHeight + Mathf.RoundToInt(
                (CMHash(isTopLeft, mountainIndex, 41) * 2f - 1f) * _gen.cornerMountainHeightVariation));
            int radius = Mathf.Max(3, Mathf.RoundToInt(totalBlocks * _gen.cornerMountainRadius));
            int foundationRadius = Mathf.Max(radius + 2, Mathf.RoundToInt(radius * _gen.cornerMountainFoundationScale));
            int offsetBlocks = Mathf.RoundToInt(totalBlocks * _gen.cornerMountainOffset);
            float jitterX = (CMHash(isTopLeft, mountainIndex, 11) * 2f - 1f) * totalBlocks * _gen.cornerMountainRandomOffset;
            float jitterZ = (CMHash(isTopLeft, mountainIndex, 23) * 2f - 1f) * totalBlocks * _gen.cornerMountainRandomOffset;

            // World coords: minX..(minX + totalBlocks - 1), minZ..(minZ + totalBlocks - 1)
            int centerX, centerZ;
            if (isTopLeft)
            {
                centerX = _minBlockX + offsetBlocks + Mathf.RoundToInt(jitterX);
                centerZ = _minBlockZ + totalBlocks - 1 - offsetBlocks + Mathf.RoundToInt(jitterZ);
            }
            else
            {
                centerX = _minBlockX + totalBlocks - 1 - offsetBlocks + Mathf.RoundToInt(jitterX);
                centerZ = _minBlockZ + offsetBlocks + Mathf.RoundToInt(jitterZ);
            }
            // Clamp so the foundation skirt doesn't poke past the world edge.
            int minCX = _minBlockX + foundationRadius;
            int maxCX = _minBlockX + totalBlocks - 1 - foundationRadius;
            int minCZ = _minBlockZ + foundationRadius;
            int maxCZ = _minBlockZ + totalBlocks - 1 - foundationRadius;
            if (minCX <= maxCX) centerX = Mathf.Clamp(centerX, minCX, maxCX);
            if (minCZ <= maxCZ) centerZ = Mathf.Clamp(centerZ, minCZ, maxCZ);

            int peakCount = Mathf.Clamp(_gen.cornerMountainMinPeakCount + Mathf.FloorToInt(
                CMHash(isTopLeft, mountainIndex, 53) * (_gen.cornerMountainMaxPeakCount - _gen.cornerMountainMinPeakCount + 1)),
                _gen.cornerMountainMinPeakCount, _gen.cornerMountainMaxPeakCount);
            float peakWidth = Mathf.Max(0.35f, _gen.cornerMountainPeakWidth);
            Vector2[] peakCenters = new Vector2[peakCount];
            float[]   peakRadii = new float[peakCount];
            float[]   peakStrengths = new float[peakCount];
            for (int i = 0; i < peakCount; i++)
            {
                float angle = CMHash(isTopLeft, mountainIndex, 101 + i * 13) * Mathf.PI * 2f;
                float dist  = i == 0 ? 0f : radius * Mathf.Lerp(0.12f, 0.48f, CMHash(isTopLeft, mountainIndex, 151 + i * 17));
                peakCenters[i]   = new Vector2(centerX + Mathf.Cos(angle) * dist, centerZ + Mathf.Sin(angle) * dist);
                peakRadii[i]     = radius * peakWidth * Mathf.Lerp(0.62f, 1.02f, CMHash(isTopLeft, mountainIndex, 211 + i * 19));
                peakStrengths[i] = i == 0 ? 1f : Mathf.Lerp(0.62f, 0.92f, CMHash(isTopLeft, mountainIndex, 271 + i * 23));
            }

            bool hasHole = CMHash(isTopLeft, mountainIndex, 307) < _gen.cornerMountainHoleChance;
            float holeAngle = CMHash(isTopLeft, mountainIndex, 311) * Mathf.PI * 2f;
            Vector2 holeDir = new Vector2(Mathf.Cos(holeAngle), Mathf.Sin(holeAngle));
            Vector2 holeCenter = new Vector2(centerX, centerZ);
            Vector2 holeStart = holeCenter - holeDir * foundationRadius * 0.82f;
            Vector2 holeEnd   = holeCenter + holeDir * foundationRadius * 0.82f;
            int centerSurfaceY = FindTerrainSurfaceY(world, centerX, centerZ);
            if (centerSurfaceY < 1) centerSurfaceY = Mathf.Max(1, _world.waterLevel);

            // Cap localHeight so the tallest column can't pierce the world ceiling.
            int basePeakY = Mathf.Max(centerSurfaceY, _world.waterLevel);
            int headroom = Mathf.Max(4, VoxConstants.WorldHeight - 4 - basePeakY);
            int maxLocalHeight = Mathf.Max(4, Mathf.FloorToInt(headroom / 1.4f));
            if (localHeight > maxLocalHeight) localHeight = maxLocalHeight;

            int holeY = Mathf.Clamp(centerSurfaceY + Mathf.RoundToInt(localHeight * Mathf.Lerp(0.18f, 0.34f,
                                    CMHash(isTopLeft, mountainIndex, 317))), _world.waterLevel + 2, VoxConstants.WorldHeight - 3);
            int holeRadius = Mathf.Clamp(_gen.cornerMountainHoleRadius, 1, 6);

            int minX = centerX - foundationRadius;
            int maxX = centerX + foundationRadius;
            int minZ = centerZ - foundationRadius;
            int maxZ = centerZ + foundationRadius;

            for (int x = minX; x <= maxX; x++)
            for (int z = minZ; z <= maxZ; z++)
            {
                float dx = (x - centerX) / (float)foundationRadius;
                float dz = (z - centerZ) / (float)foundationRadius;
                float foundationDist = Mathf.Sqrt(dx * dx + dz * dz);
                if (foundationDist > 1f) continue;

                float foundation = Smooth01(1f - foundationDist);
                float peakShape = 0f;
                for (int i = 0; i < peakCount; i++)
                {
                    float px = (x - peakCenters[i].x) / peakRadii[i];
                    float pz = (z - peakCenters[i].y) / peakRadii[i];
                    float pDist = Mathf.Sqrt(px * px + pz * pz);
                    if (pDist > 1f) continue;
                    float p = Smooth01(1f - pDist) * peakStrengths[i];
                    if (p > peakShape) peakShape = p;
                }

                float cragNoise = NoiseAt(x, z, 0.16f, 15000f + mountainIndex * 370f, 17000f);
                float chipNoise = NoiseAt(x, z, 0.48f, 18000f, 21000f + mountainIndex * 530f);
                float ridgeNoise = Mathf.Abs(NoiseAt(x, z, 0.08f, 23000f, 25000f) - 0.5f) * 2f;
                float roughness = Mathf.Lerp(0.9f, 1.15f, cragNoise) + (chipNoise - 0.5f) * 0.10f;
                // rockyBaseExtra was 0.28 * height which made the foundation skirt a 5-block-tall
                // bulge way out at the foundation rim — shrunk so the silhouette concentrates on
                // the actual peaks instead of a wide shelf.
                float rockyBaseExtra = foundation * foundation * localHeight * 0.12f;
                float peakExtra = peakShape * localHeight * roughness;
                peakExtra += peakShape * ridgeNoise * localHeight * 0.10f;
                int extra = Mathf.RoundToInt(Mathf.Max(rockyBaseExtra, peakExtra));
                if (extra <= 0) continue;

                int baseY = FindTerrainSurfaceY(world, x, z);
                if (baseY < 1) baseY = Mathf.Max(1, _world.waterLevel);
                int newHeight = Mathf.Clamp(Mathf.Max(baseY, _world.waterLevel) + extra, 1, VoxConstants.WorldHeight - 2);
                bool snowCap = peakShape > 0.68f && extra >= Mathf.RoundToInt(localHeight * 0.66f);
                int snowLine = newHeight - Mathf.Max(1, _gen.cornerMountainSnowDepth);
                float grassNoise = NoiseAt(x, z, 0.34f, 26000f + mountainIndex * 410f, 28000f);
                bool lowerPeak = peakShape > 0.18f && peakShape <= 0.68f && extra < localHeight * 0.72f;
                bool lowerPeakSoil = lowerPeak && grassNoise < Mathf.Clamp01(_gen.cornerMountainGrassCoverage * 1.75f);
                bool foundationSoil = foundation > 0.08f && foundation < 0.72f && peakShape < 0.45f
                                   && grassNoise < _gen.cornerMountainGrassCoverage;
                bool soilCap = !snowCap && (lowerPeakSoil || foundationSoil);

                // Biome-aware foundation skirt: lower 14% of the mountain reads as the same
                // surface block as the surrounding terrain.
                VoxBlock biomeSurface = VoxBlock.Grass;
                VoxBlock biomeSub = VoxBlock.Dirt;
                if (baseY > 0 && baseY < VoxConstants.WorldHeight)
                {
                    VoxBlock natural = world.GetBlockWorld(x, baseY, z);
                    if (natural == VoxBlock.Sand) { biomeSurface = VoxBlock.Sand; biomeSub = VoxBlock.Sand; }
                    else if (natural == VoxBlock.Snow) { biomeSurface = VoxBlock.Snow; biomeSub = VoxBlock.Dirt; }
                }
                int foundationBlendTop = baseY + Mathf.Max(2, Mathf.RoundToInt(localHeight * 0.14f));
                float tunnelDist = hasHole
                    ? DistanceToSegment(new Vector2(x, z), holeStart, holeEnd)
                    : float.MaxValue;
                float tunnelRoughness = Mathf.Lerp(0.82f, 1.22f, NoiseAt(x, z, 0.7f, 30000f, 31000f + mountainIndex * 640f));

                for (int y = 1; y < VoxConstants.WorldHeight; y++)
                {
                    if (y > newHeight) continue;
                    if (hasHole && y >= holeY - 1 && y <= holeY + holeRadius)
                    {
                        float effRadius = holeRadius * tunnelRoughness;
                        float yFalloff = 1f - Mathf.Abs(y - (holeY + holeRadius * 0.5f)) / Mathf.Max(1f, holeRadius * 0.85f);
                        if (yFalloff > 0f && tunnelDist < effRadius * yFalloff)
                        {
                            world.SetBlockWorld(x, y, z, VoxBlock.Air);
                            continue;
                        }
                    }
                    VoxBlock blk;
                    if (y <= foundationBlendTop)
                        blk = (y == foundationBlendTop) ? biomeSurface : biomeSub;
                    else if (snowCap && y >= snowLine)
                        blk = VoxBlock.Snow;
                    else if (soilCap && y == newHeight)
                        blk = biomeSurface;
                    else
                        blk = VoxBlock.Rock;
                    world.SetBlockWorld(x, y, z, blk);
                }
            }
        }

        // ─── Pass 3 — vegetation + structures (per chunk) ─────────────────────────

        public void PlaceVegetation(VoxWorld world, int cx, int cz)
        {
            for (int x = 0; x < VoxConstants.ChunkSize; x++)
            for (int z = 0; z < VoxConstants.ChunkSize; z++)
            {
                int wx = cx * VoxConstants.ChunkSize + x;
                int wz = cz * VoxConstants.ChunkSize + z;

                // Surface scan: find the topmost grass-or-sand block. Stop early at water —
                // submerged sand (riverbeds, lake floors, ocean floors) must NOT spawn surface
                // vegetation (otherwise palms appear at water level on top of river sand,
                // which was the visible bug from the main game's port).
                int surfaceY = -1;
                VoxBlock surface = VoxBlock.Air;
                bool submerged = false;
                for (int y = VoxConstants.WorldHeight - 1; y >= 0; y--)
                {
                    VoxBlock b = world.GetBlockWorld(wx, y, wz);
                    if (b == VoxBlock.Water) { submerged = true; continue; } // keep scanning below
                    if (b == VoxBlock.Grass || b == VoxBlock.Sand) { surfaceY = y; surface = b; break; }
                    if (b != VoxBlock.Air) break; // some other terrain block (rock, snow) — no veg
                }
                if (surfaceY < 0) continue;
                if (submerged) continue; // riverbed / lakebed — no trees, bushes, flowers, structures
                bool sand  = surface == VoxBlock.Sand;
                bool grass = surface == VoxBlock.Grass;

                int clearance = Mathf.Max(4, _gen.maxTreeHeight + _gen.leafRadius + 1);
                if (!IsColumnClear(world, wx, wz, surfaceY, clearance)) continue;

                float h1 = ColumnHash01(wx, wz, 12.9898f, 78.233f);
                float h2 = ColumnHash01(wx, wz, 39.346f, 11.135f);
                float h3 = ColumnHash01(wx, wz, 83.731f, 19.417f);
                float h4 = ColumnHash01(wx, wz, 17.131f, 89.917f);
                float h5 = ColumnHash01(wx, wz, 113.571f, 31.197f);
                float h6 = ColumnHash01(wx, wz, 7.917f, 127.631f);
                float treeNoise = NoiseAt(wx, wz, 0.3f, 7000f, 8000f);
                float decoNoise = NoiseAt(wx, wz, 0.5f, 4000f, 6000f);
                float duelInfluence = ComputeDuelZoneInfluence(wx, wz);

                // Suppress most decorations inside duel zone cores so spawn pads stay clean.
                bool inDuelCore = duelInfluence > 0.45f;

                if (h1 <= _gen.treeDensity && treeNoise > 0.4f)
                {
                    PlaceTree(world, wx, surfaceY, wz, sand, grass, h1, h2);
                    continue;
                }

                if (!inDuelCore)
                {
                    if (PlaceMidTierStructure(world, wx, surfaceY, wz, h1, h2, h3, h4, h5, h6, decoNoise)) continue;
                }

                if (grass && h3 <= _gen.bushDensity && decoNoise > 0.3f)
                {
                    if (surfaceY + 1 < VoxConstants.WorldHeight)
                        world.SetBlockWorld(wx, surfaceY + 1, wz, VoxBlock.Bush);
                    continue;
                }

                if (grass && !inDuelCore && _gen.flowerDensity > 0f
                    && ColumnHash01(wx, wz, 501.7f, 19.31f) <= _gen.flowerDensity && decoNoise > 0.25f)
                {
                    PlaceTinyFlower(world, wx, surfaceY, wz, PickFlowerColor(wx, wz));
                }
            }
        }

        bool PlaceMidTierStructure(VoxWorld w, int wx, int sy, int wz,
                                   float h1, float h2, float h3, float h4, float h5, float h6, float decoNoise)
        {
            // Surface rocks (single block).
            if (_gen.surfaceRockDensity > 0f && h1 > _gen.treeDensity
                && h1 <= _gen.treeDensity + _gen.surfaceRockDensity && decoNoise > 0.35f)
            {
                if (sy + 1 < VoxConstants.WorldHeight && w.GetBlockWorld(wx, sy + 1, wz) == VoxBlock.Air)
                    w.SetBlockWorld(wx, sy + 1, wz, VoxBlock.SurfaceRock);
                return true;
            }

            // Rock pile (3-6 surface rocks clustered).
            if (_gen.rockPileDensity > 0f && h4 <= _gen.rockPileDensity && decoNoise > 0.35f)
            {
                PlaceRockPile(w, wx, sy, wz, h4);
                return true;
            }

            // Large rock blob.
            if (_gen.largeRockBlobDensity > 0f && h5 <= _gen.largeRockBlobDensity && decoNoise > 0.4f
                && DistFromCenter(wx, wz) > 16)
            {
                PlaceLargeRockBlob(w, wx, sy, wz, h5);
                return true;
            }

            // Fallen trunks.
            if (_gen.fallenTrunkDensity > 0f && h6 <= _gen.fallenTrunkDensity && decoNoise > 0.45f)
            {
                PlaceFallenTrunk(w, wx, sy, wz, h6);
                return true;
            }

            // Stone arch.
            if (_gen.stoneArchDensity > 0f && ColumnHash01(wx, wz, 173.13f, 41.7f) <= _gen.stoneArchDensity
                && decoNoise > 0.5f)
            {
                PlaceStoneArch(w, wx, sy, wz, h1);
                return true;
            }

            // Sulfur ponds — only in the corner band, away from the world center.
            float edge = AntiDiagonalCornerBias(wx, wz);
            if (_gen.sulfurPondDensity > 0f
                && ColumnHash01(wx, wz, 213.41f, 19.71f) <= _gen.sulfurPondDensity * Mathf.Max(0.1f, edge)
                && DistFromCenter(wx, wz) > _gen.sulfurPondMinDistanceFromCenter)
            {
                PlaceSulfurPond(w, wx, sy, wz, h2);
                return true;
            }

            // Crystal clusters — same edge bias.
            if (_gen.crystalClusterDensity > 0f
                && ColumnHash01(wx, wz, 311.7f, 47.13f) <= _gen.crystalClusterDensity * Mathf.Max(0.1f, edge)
                && DistFromCenter(wx, wz) > _gen.crystalClusterMinDistanceFromCenter)
            {
                PlaceCrystalCluster(w, wx, sy, wz, h3);
                return true;
            }

            // Mushroom rings (rare).
            if (_gen.mushroomRingDensity > 0f && ColumnHash01(wx, wz, 421.5f, 23.9f) <= _gen.mushroomRingDensity)
            {
                PlaceMushroomRing(w, wx, sy, wz, h2);
                return true;
            }

            // Red mushrooms.
            if (_gen.redMushroomDensity > 0f && ColumnHash01(wx, wz, 617.23f, 11.7f) <= _gen.redMushroomDensity
                && decoNoise > 0.36f)
            {
                PlaceRedMushroom(w, wx, sy, wz, h4);
                return true;
            }

            return false;
        }

        // ─── Tree picker + placers ─────────────────────────────────────────────────

        void PlaceTree(VoxWorld w, int wx, int sy, int wz, bool sand, bool grass, float h1, float h2)
        {
            float edge = AntiDiagonalCornerBias(wx, wz);

            float oakW, birchW, pineW, tallW, palmW, massiveW;
            if (sand)
            {
                oakW = birchW = pineW = tallW = massiveW = 0f;
                palmW = _gen.palmTreeWeight * 8f;
            }
            else
            {
                oakW = _gen.oakWeight;
                birchW = _gen.birchWeight;
                pineW = _gen.pineWeight * (1f + edge * 2.0f);
                tallW = _gen.tallBlobTreeWeight * (1f - edge * 0.6f);
                palmW = 0f;
                massiveW = _gen.massivePineTreeWeight * (1f + edge * 9f);
            }
            float total = oakW + birchW + pineW + tallW + palmW + massiveW;
            if (total <= 0f) total = 1f;
            float thOak  = oakW / total;
            float thBir  = thOak + birchW / total;
            float thPin  = thBir + pineW / total;
            float thTall = thPin + tallW / total;
            float thPalm = thTall + palmW / total;

            if      (h2 < thOak)  PlaceOak(w, wx, sy, wz, h1);
            else if (h2 < thBir)  PlaceBirch(w, wx, sy, wz, h1);
            else if (h2 < thPin)  PlacePine(w, wx, sy, wz, h1);
            else if (h2 < thTall) PlaceTallBlob(w, wx, sy, wz, h1);
            else if (h2 < thPalm) PlacePalm(w, wx, sy, wz, h1);
            else
            {
                if (_massivePineCount >= _gen.massivePineTreeMaxCount) PlacePine(w, wx, sy, wz, h1);
                else { PlaceMassivePine(w, wx, sy, wz, h1); _massivePineCount++; }
            }
        }

        void PlaceOak(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int treeH = _gen.minTreeHeight + Mathf.FloorToInt(hash * 7919f) % (_gen.maxTreeHeight - _gen.minTreeHeight + 1);
            for (int ty = 1; ty <= treeH; ty++) Set(w, wx, sy + ty, wz, VoxBlock.TreeTrunk);
            int topY = sy + treeH;
            int r = _gen.leafRadius;
            for (int lx = -r; lx <= r; lx++)
            for (int ly = -1; ly <= r; ly++)
            for (int lz = -r; lz <= r; lz++)
            {
                if (lx*lx + ly*ly + lz*lz > r*r + 1) continue;
                SetIfAir(w, wx+lx, topY+ly, wz+lz, VoxBlock.Leaves);
            }
        }

        void PlaceBirch(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int treeH = _gen.minTreeHeight + 2 + Mathf.FloorToInt(hash * 5347f) % 3;
            for (int ty = 1; ty <= treeH; ty++) Set(w, wx, sy + ty, wz, VoxBlock.BirchTrunk);
            int topY = sy + treeH;
            int r = Mathf.Max(1, _gen.leafRadius - 1);
            for (int lx = -r; lx <= r; lx++)
            for (int ly = -1; ly <= r; ly++)
            for (int lz = -r; lz <= r; lz++)
            {
                if (lx*lx + ly*ly + lz*lz > r*r + 1) continue;
                SetIfAir(w, wx+lx, topY+ly, wz+lz, VoxBlock.Leaves);
            }
        }

        void PlacePine(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int treeH = _gen.maxTreeHeight + Mathf.FloorToInt(hash * 3571f) % 3;
            for (int ty = 1; ty <= treeH + 2; ty++) Set(w, wx, sy + ty, wz, VoxBlock.TreeTrunk);
            int canopyBase = sy + Mathf.Max(2, _gen.minTreeHeight - 1);
            int totalCanopy = treeH - _gen.minTreeHeight + 3;
            int tiers = 3;
            int tierH = Mathf.Max(2, totalCanopy / tiers);
            for (int tier = 0; tier < tiers; tier++)
            {
                int tierBottom = canopyBase + tier * tierH;
                int maxR = Mathf.Max(1, _gen.leafRadius + 1 - tier);
                for (int layer = 0; layer < tierH; layer++)
                {
                    int y = tierBottom + layer;
                    if (y >= VoxConstants.WorldHeight) break;
                    float taper = (float)layer / tierH;
                    int r = Mathf.Max(1, Mathf.RoundToInt(maxR * (1f - taper * 0.7f)));
                    for (int lx = -r; lx <= r; lx++)
                    for (int lz = -r; lz <= r; lz++)
                    {
                        if (Mathf.Abs(lx) + Mathf.Abs(lz) > r + 1) continue;
                        if (lx == 0 && lz == 0) continue;
                        SetIfAir(w, wx+lx, y, wz+lz, VoxBlock.PineLeaves);
                    }
                }
            }
            int tipBase = canopyBase + tiers * tierH;
            for (int i = 0; i < 2; i++) Set(w, wx, tipBase + i, wz, VoxBlock.PineLeaves);
        }

        void PlacePalm(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int trunkH = 6 + Mathf.FloorToInt(hash * 8893f) % 4;
            int bendDir = Mathf.FloorToInt(hash * 311f) % 4;
            int bendDx = bendDir == 0 ? 1 : bendDir == 1 ? -1 : 0;
            int bendDz = bendDir == 2 ? 1 : bendDir == 3 ? -1 : 0;
            int bendStart = trunkH / 2;
            int topX = wx, topZ = wz;
            for (int ty = 1; ty <= trunkH; ty++)
            {
                int by = sy + ty;
                if (by >= VoxConstants.WorldHeight) break;
                int bx = wx + (ty >= bendStart ? bendDx : 0);
                int bz = wz + (ty >= bendStart ? bendDz : 0);
                if (w.GetBlockWorld(bx, by, bz) == VoxBlock.Air) w.SetBlockWorld(bx, by, bz, VoxBlock.PalmTrunk);
                if (ty == trunkH) { topX = bx; topZ = bz; }
            }
            int crownY = sy + trunkH + 1;
            if (crownY >= VoxConstants.WorldHeight) return;
            SetIfAir(w, topX, crownY, topZ, VoxBlock.PalmLeaves);
            int[] cdx = {1,-1,0,0}; int[] cdz = {0,0,1,-1};
            int frondLen = 3;
            for (int i = 0; i < 4; i++)
            for (int s = 1; s <= frondLen; s++)
            {
                int by = crownY - (s == frondLen ? 1 : 0);
                SetIfAir(w, topX + cdx[i]*s, by, topZ + cdz[i]*s, VoxBlock.PalmLeaves);
            }
            int[] ddx = {1,1,-1,-1}; int[] ddz = {1,-1,1,-1};
            for (int i = 0; i < 4; i++) SetIfAir(w, topX + ddx[i], crownY, topZ + ddz[i], VoxBlock.PalmLeaves);
        }

        void PlaceTallBlob(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int treeH = _gen.maxTreeHeight + 4 + Mathf.FloorToInt(hash * 4567f) % 4;
            for (int ty = 1; ty <= treeH; ty++) Set(w, wx, sy + ty, wz, VoxBlock.TreeTrunk);
            int topY = sy + treeH;
            float radius = Mathf.Max(2.15f, _gen.leafRadius + 0.35f);
            int r = Mathf.CeilToInt(radius);
            int centerY = topY + 1;
            for (int lx = -r; lx <= r; lx++)
            for (int ly = -r; ly <= r; ly++)
            for (int lz = -r; lz <= r; lz++)
            {
                float dy = ly * 0.92f;
                if (lx*lx + dy*dy + lz*lz > radius*radius) continue;
                SetIfAir(w, wx+lx, centerY+ly, wz+lz, VoxBlock.PineLeaves);
            }
        }

        void PlaceMassivePine(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int treeH = Mathf.Max(8, Mathf.RoundToInt((_gen.maxTreeHeight + 8) * Mathf.Max(1f, _gen.massivePineTreeHeightMultiplier)));
            treeH += Mathf.FloorToInt(hash * 4153f) % 5;
            int trunkTopY = sy + treeH;
            for (int ty = 1; ty <= treeH; ty++) Set(w, wx, sy + ty, wz, VoxBlock.TreeTrunk);
            int baseR = Mathf.Max(2, _gen.massivePineTreeBaseRadius);
            int leavesBottom = sy + 2;
            int leavesTop = trunkTopY + 2;
            int leafLayers = Mathf.Max(1, leavesTop - leavesBottom);
            for (int layer = 0; layer < leafLayers; layer++)
            {
                int y = leavesBottom + layer;
                if (y < 0 || y >= VoxConstants.WorldHeight) continue;
                float t = (float)layer / leafLayers;
                float jitter = (Mathf.PerlinNoise((wx + layer) * 0.21f, (wz - layer) * 0.21f) - 0.5f) * 1.0f;
                int r = Mathf.Max(0, Mathf.RoundToInt(baseR * (1f - t) + jitter * 0.6f));
                if (r <= 0) { Set(w, wx, y, wz, VoxBlock.PineLeaves); continue; }
                for (int lx = -r; lx <= r; lx++)
                for (int lz = -r; lz <= r; lz++)
                {
                    float d2 = lx*lx + lz*lz;
                    float maxD2 = r*r + r*0.5f;
                    if (d2 > maxD2) continue;
                    bool nearShell = d2 >= Mathf.Max(0f, (r - 1) * (r - 1));
                    if (!nearShell && t > 0.6f)
                    {
                        float roll = Mathf.Abs(Mathf.Sin((wx+lx)*13.7f + (wz+lz)*27.3f + y*5.1f)) % 1f;
                        if (roll > 0.85f) continue;
                    }
                    if (lx == 0 && lz == 0 && y < trunkTopY) continue;
                    SetIfAir(w, wx+lx, y, wz+lz, VoxBlock.PineLeaves);
                }
            }
        }

        // ─── Surface decorations ──────────────────────────────────────────────────

        void PlaceRockPile(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int count = 3 + Mathf.FloorToInt(hash * 2137f) % 4;
            SetIfAir(w, wx, sy + 1, wz, VoxBlock.SurfaceRock);
            int placed = 1;
            int[] dxs = {1,-1,0,0,1,-1};
            int[] dzs = {0,0,1,-1,1,-1};
            for (int i = 0; i < dxs.Length && placed < count; i++)
            {
                int bx = wx + dxs[i], bz = wz + dzs[i];
                int sy2 = FindTerrainSurfaceY(w, bx, bz);
                if (sy2 < 0) continue;
                VoxBlock below = w.GetBlockWorld(bx, sy2, bz);
                if (VoxBlockInfo.IsTerrain(below) && w.GetBlockWorld(bx, sy2 + 1, bz) == VoxBlock.Air)
                {
                    w.SetBlockWorld(bx, sy2 + 1, bz, VoxBlock.SurfaceRock);
                    placed++;
                }
            }
            if (count > 4 && w.GetBlockWorld(wx, sy + 2, wz) == VoxBlock.Air)
                w.SetBlockWorld(wx, sy + 2, wz, VoxBlock.SurfaceRock);
        }

        void PlaceLargeRockBlob(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int r = 2 + Mathf.FloorToInt(hash * 571f) % 2;
            for (int lx = -r; lx <= r; lx++)
            for (int lz = -r; lz <= r; lz++)
            {
                int manhattan = Mathf.Abs(lx) + Mathf.Abs(lz);
                if (manhattan > r + 1) continue;
                int bx = wx + lx, bz = wz + lz;
                int sy2 = FindTerrainSurfaceY(w, bx, bz);
                if (sy2 < 0) continue;
                VoxBlock below = w.GetBlockWorld(bx, sy2, bz);
                if (!VoxBlockInfo.IsTerrain(below)) continue;
                int columnH = Mathf.Clamp(r + 1 - manhattan / 2, 1, 3);
                float chip = Mathf.Abs(Mathf.Sin((wx+lx)*21.17f + (wz+lz)*61.43f + hash*97f)) % 1f;
                if (chip < 0.25f) columnH--;
                if (columnH <= 0) continue;
                for (int y = 1; y <= columnH; y++)
                {
                    int by = sy2 + y;
                    if (by >= VoxConstants.WorldHeight) break;
                    if (w.GetBlockWorld(bx, by, bz) == VoxBlock.Air)
                        w.SetBlockWorld(bx, by, bz, y == columnH ? VoxBlock.SurfaceRock : VoxBlock.Rock);
                }
            }
        }

        void PlaceFallenTrunk(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            bool alongX = hash < 0.5f;
            int length = 3 + Mathf.FloorToInt(hash * 7919f) % 4;
            int start = -length / 2;
            VoxBlock trunk = hash < 0.25f ? VoxBlock.BirchTrunk : VoxBlock.TreeTrunk;
            for (int i = 0; i < length; i++)
            {
                int bx = wx + (alongX ? start + i : 0);
                int bz = wz + (alongX ? 0 : start + i);
                int sy2 = FindTerrainSurfaceY(w, bx, bz);
                if (sy2 < 0 || sy2 + 1 >= VoxConstants.WorldHeight) continue;
                if (!VoxBlockInfo.IsTerrain(w.GetBlockWorld(bx, sy2, bz))) continue;
                if (w.GetBlockWorld(bx, sy2 + 1, bz) != VoxBlock.Air) continue;
                w.SetBlockWorld(bx, sy2 + 1, bz, trunk);
            }
        }

        void PlaceStoneArch(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int height = 3;
            int[] colXs = { -2, 2 };
            for (int c = 0; c < colXs.Length; c++)
            {
                int bx = wx + colXs[c];
                for (int y = 1; y <= height; y++)
                {
                    int by = sy + y;
                    if (by >= VoxConstants.WorldHeight) break;
                    VoxBlock blk = (y == height) ? VoxBlock.SurfaceRock : VoxBlock.Rock;
                    SetIfAir(w, bx, by, wz, blk);
                }
            }
            int lintelY = sy + height + 1;
            if (lintelY < VoxConstants.WorldHeight)
            {
                for (int lx = -2; lx <= 2; lx++)
                    SetIfAir(w, wx + lx, lintelY, wz, VoxBlock.SurfaceRock);
            }
            float chip = Mathf.Abs(Mathf.Sin(wx * 31.7f + wz * 12.3f + hash * 41f)) % 1f;
            if (chip > 0.5f)
            {
                int bx = wx + (chip > 0.75f ? 3 : -3);
                int sy2 = FindTerrainSurfaceY(w, bx, wz);
                if (sy2 >= 0 && VoxBlockInfo.IsTerrain(w.GetBlockWorld(bx, sy2, wz)))
                    SetIfAir(w, bx, sy2 + 1, wz, VoxBlock.SurfaceRock);
            }
        }

        void PlaceSulfurPond(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            const int outerR = 3;
            const int innerR = 2;
            int depth = 1 + (Mathf.FloorToInt(hash * 113f) & 1);
            for (int lx = -outerR; lx <= outerR; lx++)
            for (int lz = -outerR; lz <= outerR; lz++)
            {
                int bx = wx + lx, bz = wz + lz;
                float n = Mathf.PerlinNoise((bx + 500) * 0.45f, (bz - 500) * 0.45f);
                float jitter = (n - 0.5f) * 1.6f;
                float dx = lx + jitter * 0.6f;
                float dz = lz + jitter * 0.6f;
                float waterDist = Mathf.Sqrt(dx*dx + dz*dz);
                float plainDist = Mathf.Sqrt((float)(lx*lx + lz*lz));
                int sy2 = FindTerrainSurfaceY(w, bx, bz);
                if (sy2 < 0) continue;
                int basinTop = sy2 - 1;
                if (basinTop < 1) continue;
                bool isWater = waterDist <= innerR + 0.4f && n > 0.32f;
                if (isWater)
                {
                    for (int y = 0; y < depth; y++)
                    {
                        int by = basinTop - y;
                        if (by < 1) break;
                        w.SetBlockWorld(bx, by, bz, VoxBlock.Water);
                    }
                    if (sy2 < VoxConstants.WorldHeight)     w.SetBlockWorld(bx, sy2,     bz, VoxBlock.Air);
                    if (sy2 + 1 < VoxConstants.WorldHeight) w.SetBlockWorld(bx, sy2 + 1, bz, VoxBlock.Air);
                    continue;
                }
                if (plainDist <= outerR + 0.2f)
                {
                    if (sy2 < VoxConstants.WorldHeight) w.SetBlockWorld(bx, sy2, bz, VoxBlock.Air);
                    if (basinTop < VoxConstants.WorldHeight)
                        w.SetBlockWorld(bx, basinTop, bz, VoxBlock.SulfurBlock);
                }
            }
        }

        void PlaceCrystalCluster(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int centreH = 3 + (Mathf.FloorToInt(hash * 4111f) % 2);
            for (int y = 1; y <= centreH; y++) Set(w, wx, sy + y, wz, VoxBlock.RuneCrystal);
            int[] dxs = {1,-1,0,0,1,-1,1,-1};
            int[] dzs = {0,0,1,-1,1,1,-1,-1};
            for (int i = 0; i < dxs.Length; i++)
            {
                int bx = wx + dxs[i], bz = wz + dzs[i];
                float pick = Mathf.Abs(Mathf.Sin(bx * 9.31f + bz * 17.7f + hash * 23f)) % 1f;
                if (pick > 0.55f) continue;
                int h = pick > 0.30f ? 1 : 2;
                for (int y = 1; y <= h; y++) SetIfAir(w, bx, sy + y, bz, VoxBlock.RuneCrystal);
            }
        }

        void PlaceMushroomRing(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int stemH = 2;
            for (int y = 1; y <= stemH; y++) Set(w, wx, sy + y, wz, VoxBlock.MushroomStem);
            int capY = sy + stemH + 1;
            if (capY < VoxConstants.WorldHeight) Set(w, wx, capY, wz, VoxBlock.MushroomCapSpotted);

            int[] rx = {2, 1, -1, -2, -2, -1, 1, 2};
            int[] rz = {1, 2,  2,  1, -1, -2, -2, -1};
            for (int i = 0; i < rx.Length; i++)
            {
                int bx = wx + rx[i], bz = wz + rz[i];
                float jitter = Mathf.Abs(Mathf.Sin(bx * 8.13f + bz * 14.21f + hash * 39f)) % 1f;
                if (jitter > 0.85f) continue;
                int sy2 = FindTerrainSurfaceY(w, bx, bz);
                if (sy2 < 0 || !VoxBlockInfo.IsTerrain(w.GetBlockWorld(bx, sy2, bz))) continue;
                SetIfAir(w, bx, sy2 + 1, bz, VoxBlock.MushroomCapSpotted);
            }
        }

        void PlaceRedMushroom(VoxWorld w, int wx, int sy, int wz, float hash)
        {
            int stemH = 1 + Mathf.FloorToInt(hash * 3571f) % 2;
            for (int y = 1; y <= stemH; y++) Set(w, wx, sy + y, wz, VoxBlock.MushroomStem);
            int capY = sy + stemH + 1;
            int topY = capY + 1;
            int crownY = topY + 1;
            if (crownY >= VoxConstants.WorldHeight) return;
            for (int lx = -2; lx <= 2; lx++)
            for (int lz = -2; lz <= 2; lz++)
            {
                if (Mathf.Abs(lx) + Mathf.Abs(lz) > 3) continue;
                SetIfAir(w, wx + lx, capY, wz + lz, VoxBlock.MushroomCapRed);
            }
            for (int lx = -1; lx <= 1; lx++)
            for (int lz = -1; lz <= 1; lz++)
                SetIfAir(w, wx + lx, topY, wz + lz, VoxBlock.MushroomCapRed);
            SetIfAir(w, wx, crownY, wz, VoxBlock.MushroomCapRed);
        }

        void PlaceTinyFlower(VoxWorld w, int wx, int sy, int wz, VoxBlock petalType)
        {
            int by = sy + 1;
            if (by < VoxConstants.WorldHeight && w.GetBlockWorld(wx, by, wz) == VoxBlock.Air)
                w.SetBlockWorld(wx, by, wz, petalType);
        }

        VoxBlock PickFlowerColor(int wx, int wz)
        {
            float h = ColumnHash01(wx, wz, 91.7f, 53.3f);
            if (h < 0.4f) return VoxBlock.FlowerRed;
            if (h < 0.7f) return VoxBlock.FlowerYellow;
            return VoxBlock.FlowerPurple;
        }

        // ─── Helpers ───────────────────────────────────────────────────────────────

        float ComputeDuelZoneInfluence(int wx, int wz)
        {
            if (_world.worldType != VoxWorldType.DefaultDuel) return 0f;
            // Three zones in world-space: bottom-left, center, top-right of the bounded world.
            float total = _worldBlocksPerSide;
            float radius = total * 0.18f;
            if (radius < 1f) return 0f;
            float minX = _minBlockX;
            float minZ = _minBlockZ;
            float cx0 = minX + 0.18f * total, cz0 = minZ + 0.18f * total;
            float cx1 = minX + 0.50f * total, cz1 = minZ + 0.50f * total;
            float cx2 = minX + 0.82f * total, cz2 = minZ + 0.82f * total;

            float Inf(float cx, float cz)
            {
                float dx = wx - cx, dz = wz - cz;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                return 1f - Mathf.Clamp01(d / radius);
            }
            float t = Mathf.Max(Inf(cx0, cz0), Mathf.Max(Inf(cx1, cz1), Inf(cx2, cz2)));
            return t * t * (3f - 2f * t);
        }

        float AntiDiagonalCornerBias(int wx, int wz)
        {
            // World coordinates normalized to 0..1 within the bounded world.
            float total = _worldBlocksPerSide;
            float u = (wx - _minBlockX) / total;
            float v = (wz - _minBlockZ) / total;
            // Anti-diagonal d∈[-1..+1] where -1=BL/TR (suppressed), 0=center, +1=TL/BR.
            float d = (1f - u) - v;       // -1..+1, positive in TL+BR direction
            d = Mathf.Abs(d);              // fold so both TL and BR get high values
            return Mathf.Clamp01((d - 0.55f) * 3f) * _gen.antiDiagonalCornerBiasStrength;
        }

        int DistFromCenter(int wx, int wz)
        {
            int dx = wx, dz = wz;
            return Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dz * dz));
        }

        bool IsColumnClear(VoxWorld w, int wx, int wz, int sy, int clearance)
        {
            for (int cy = 1; cy <= clearance; cy++)
            {
                int y = sy + cy;
                if (y >= VoxConstants.WorldHeight) break;
                if (w.GetBlockWorld(wx, y, wz) != VoxBlock.Air) return false;
            }
            return true;
        }

        int FindTerrainSurfaceY(VoxWorld w, int wx, int wz)
        {
            for (int y = VoxConstants.WorldHeight - 1; y >= 0; y--)
            {
                VoxBlock b = w.GetBlockWorld(wx, y, wz);
                if (b != VoxBlock.Air && b != VoxBlock.Water) return y;
            }
            return -1;
        }

        float CMHash(bool isTopLeft, int mountainIndex, int salt)
        {
            int locKey = isTopLeft ? 1 : 2;
            int s = (locKey * 31 + mountainIndex) * 71 + salt + _world.seed;
            float v = Mathf.Abs(Mathf.Sin(s * 12.9898f + 78.233f)) % 1f;
            return v;
        }

        float FBM(float wx, float wz, float scale, int octaves)
        {
            float value = 0f, amp = 1f, freq = 1f, total = 0f;
            for (int i = 0; i < octaves; i++)
            {
                float nx = (wx + _seedOffX) * scale * freq;
                float nz = (wz + _seedOffZ) * scale * freq;
                value += Mathf.PerlinNoise(nx, nz) * amp;
                total += amp;
                amp *= 0.5f;
                freq *= 2f;
            }
            return value / total;
        }

        float NoiseAt(float wx, float wz, float scale, float oX, float oZ)
        {
            float nx = (wx + _seedOffX + oX) * scale;
            float nz = (wz + _seedOffZ + oZ) * scale;
            return Mathf.PerlinNoise(nx, nz);
        }

        static float Smooth01(float v) { v = Mathf.Clamp01(v); return v * v * (3f - 2f * v); }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = Vector2.Dot(ab, ab);
            if (lenSq <= 0.0001f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }

        static float ColumnHash01(int wx, int wz, float a, float b)
        {
            return Mathf.Abs(Mathf.Sin(wx * a + wz * b)) % 1f;
        }

        static void Set(VoxWorld w, int wx, int wy, int wz, VoxBlock b)
        {
            if ((uint)wy >= VoxConstants.WorldHeight) return;
            w.SetBlockWorld(wx, wy, wz, b);
        }

        static void SetIfAir(VoxWorld w, int wx, int wy, int wz, VoxBlock b)
        {
            if ((uint)wy >= VoxConstants.WorldHeight) return;
            if (w.GetBlockWorld(wx, wy, wz) != VoxBlock.Air) return;
            w.SetBlockWorld(wx, wy, wz, b);
        }

        static void SetFast(VoxChunk chunk, int x, int y, int z, VoxBlock b)
        {
            int s = y >> 4;
            byte[] sec = chunk.GetOrAllocSection(s);
            sec[VoxConstants.Index(x, y & 15, z)] = (byte)b;
        }
    }
}

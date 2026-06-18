# VoxV2 — Optimization & Look Improvement Notes

Living scratchpad for ideas that didn't make a turn but should be picked up later.
Not a roadmap; not a spec. Order is rough priority, not deadline order.

## Performance — likely biggest wins first

### 1. Pack the vertex format from 28 B → ~10 B
Current: `Position(12) + UV(12) + Light(4)` = 28 B/vertex.
Target: `Position(int16×3 = 6) + UV+Slice packed(byte×3 = 3) + Light(byte = 1)` = 10 B.
Mobile GPUs are bandwidth-bound on chunk geometry; this is ~3× less VBO traffic.
Position fits in int16 because section-local coordinates are 0..16. UV is 0..N where N
is the merged width (cap at 64, fits in 6 bits). Slice fits in 8 bits up to 255 blocks
× 6 faces = 1530 — needs 11 bits. Use a short for slice.

### 2. Chunk-level occlusion culling
Skip chunks hidden behind other chunks. Cave-culling style: walk from the camera chunk,
visit reachable chunks via shared faces, mark them visible. Pays off above ~12 chunk
render distance.

### 3. Async chunk meshing
Currently `BuildSection` schedules a single Burst job and waits via `.Complete()`. For
larger render distances or block edits, schedule on a worker thread and complete next
frame.

### 4. SRP Batcher / GPU instancing on shared materials
Every chunk-section already shares the same opaque/cutout/water material. Confirm SRP
Batcher is enabled in the URP asset (default).

### 5. Static neighbor pointers per chunk
`FillNeighborSlabs` calls `world.GetBlockWorld` 1536× per section. Cache per-chunk
pointers to the 4 cardinal neighbors and read directly from neighbor `byte[]`.

### 6. Mip bias / anisotropic filtering for greedy-merged textures
Long merged quads sample low mips at distance — can shimmer. Set `anisoLevel = 4` on
the texture array or apply a -0.5 mip-bias.

## Look — cheap improvements that lift the project visibly

### A. Distance fog
One `lerp(color, fogColor, fogFactor)` in the fragment shader; `fogColor` = horizon
sky color. Hides world edge, gives depth.

### B. Baked sky-light occlusion
For each block, vertical raycast upward; bake the result (sky-visible factor) into the
vertex `light` term. Caves, tree shade, mountain hollows auto-darken. Free at runtime;
the merge predicate already handles non-uniform light values.

### C. Baked block-light propagation
When emissive blocks land (torches, lava), flood-fill outward, decreasing intensity per
step. Bake into vertex light. Free at runtime.

### D. Subtle water animation
`pos.y += sin(time + pos.x * 0.5 + pos.z * 0.5) * 0.05` in water vertex shader.
3 ALU ops, no fillrate cost.

### E. Day/night cycle
Two uniforms: a global tint multiplier on the chunk shader, sun direction + colors on
the skybox. Modulate from a tiny script.

### F. Tonemapping pass
URP's built-in Color Adjustments + Tonemapping Volume override at low strength gives
the world that "shaded" filmic feel. Budget ~0.3 ms on mid-range mobile.

## World-gen — what's still deferred

### Already ported (as of this turn)
- Heightmap (continent + hills + detail noise)
- Rivers
- Biomes (grass / sand / snow at altitude / rock cliffs)
- 6 tree types (oak, birch, pine, palm, tall blob, massive pine)
- Bush ground decoration
- Surface rocks (1-block + clusters + large blobs)
- Fallen trunks (laid-down log segments)
- Stone arches (3-block landmarks)
- Sulfur ponds (with sunken basin + skirt)
- Crystal clusters (RuneCrystal landmarks)
- Mushroom rings + Red mushrooms (MushroomCap/Stem)
- Tiny flowers (Red, Yellow, Purple)
- Corner mountains (full faithful port: multi-peak silhouette, biome-aware foundation,
  optional tunnel/hole, snow caps, soil caps)
- WorldType enum (Default / DefaultDuel) + DefaultDuel zone pedestal
- Anti-diagonal corner bias (proper bounded-world formula)

### Still deferred (need new block types or substantial new code)
- **Tower ruins** — needs MossStone/CrackedStone walls + crown frame + damage pass.
  Texture assets exist (MossStone, CrackedStone in Px4); roughly 200 lines of port.
- **Rock ruins** — corner pillar pattern + edge wall chips. ~80 lines.
- **Flower trees** — multi-block stem+leaf+petal stack. Need per-petal cube emission;
  uses existing FlowerPetal* textures (not yet added to VoxBlock enum).
- **Per-petal flower stacks** (large flowers) — same texture set as flower trees.
- **Complex bushes** — multi-block leaf cluster pattern variant.
- **Buildings / portal frames** — ClashCraft gameplay-tied, defer until VoxV2 grows
  team systems.

## Greedy-meshing concerns to watch

1. **Block edits re-mesh the whole merged section** they were part of. Already handled
   via `RebuildSectionsAffectedBy`; instrument once edits are common.
2. **Per-block highlight breaks merging.** Solved by rendering aim ghosts as separate
   wire/fill cubes (see VoxAimGhost) — never try to express highlights in merged geometry.
3. **Future stairs/slabs/fences won't merge at all.** Plan for a separate non-merged
   "shaped block" mesher pass for those.

## Architecture — refactors that pay off later

- **Extract neighbor-slab filling into `VoxChunk` directly** so `VoxMesher` doesn't reach
  back through `VoxWorld` for each boundary sample.
- **A `VoxBlockRegistry`** (data-driven block definitions: name, bucket, isSolid,
  isTransparent, emit-light, breakable, drop-block, hardness) so `VoxBlockInfo` and the
  mesher don't need hand-maintained switch statements.
- **Async chunk streaming** — drop chunks outside ~32-chunk distance from the player,
  rebuild on approach.
- **Ditch IDE-stale `Component` lookups via `GetOrAddConfig<T>`** in bootstrap once
  config components become the standard authoring path; `[RequireComponent]` declarations
  on Bootstrap would document the dependency without runtime cost.

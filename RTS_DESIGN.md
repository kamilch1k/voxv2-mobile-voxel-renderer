# VoxV2 RTS — Design & Implementation Plan

Living design doc for the gameplay layer that turns VoxV2's voxel sandbox into an
RTS. Nothing in here is implemented yet — this is the plan we'll execute over
the next handful of sessions. Each section ends with a **Build order** note that
lists concrete files / scripts to write, smallest-shippable-slice first.

Voxel rendering / settings panel / world gen are already done and stay
untouched. The RTS layer sits on top.

---

## 1. Core loop (all modes except Invasion)

```
                 mine blocks  ──▶  resources
player runs around                                         ┌──▶ farm (forestry, mine)
                                  build placement   ──▶    │
                                  (ghost preview)          ├──▶ defense (archer tower)
                                          │                │
                                  building "drinks"        └──▶ spawn (barracks → units)
                                  resources from           ─────────┐
                                  player while                      │
                                  player stays nearby               │
                                          │                         │
                                  block-by-block                    ▼
                                  construction                units auto-path → enemy base
                                  (every 0.1 s a               attack on contact
                                  block placed)
```

- **Mining**: any naturally-spawned solid block (stone, dirt, wood blocks of trees,
  surface rocks). Building-owned blocks (Wall / Roof / Door / Window) are protected
  unless owned by an enemy team.
- **Resources** (initial set): `Wood`, `Stone`, `Crystal` (rare), `Sulfur` (rare).
  Add `Gold` if we need a universal currency later.
- **Building placement**: select a blueprint from the palette (already exists —
  `VoxBlueprintSystem`), ghost-preview snaps to grid, tap to commit. The blueprint
  enters a **construction queue** rather than instant-stamping.
- **Construction tick**: a building under construction places **one block every 0.1 s**
  *while the owning player is within `constructRadius` (e.g. 6 blocks)* and pays
  resources from their inventory per block. If the player walks away the timer
  pauses — no progress-loss, just stall. When the last block lands, the building's
  behaviour script activates.
- **Building behaviours** (each on a building's root GO):
  - `BuildingFarm` — periodically spawns a tree in a nearby tile, then auto-chops
    it into `Wood` inventory. Drives a sub-state machine: plant → grow → chop.
  - `BuildingTower` — every `attackCooldown` seconds, looks for the closest enemy
    unit/building inside `range` (e.g. 18 blocks), fires a hit-scan or fast
    projectile.
  - `BuildingBarracks` — every `spawnInterval` seconds, spawns 1 unit. Unit
    inherits the building's `Team`. Caps at `populationCap` to avoid runaway.

### Build order
1. `RtsResource` enum + `ResourceInventory` component (per team).
2. `Team` enum + `TeamMember` tiny component placed on every unit/building.
3. Re-skin `VoxBuildSystem` to feed into `ConstructionQueue` instead of
   instant-placing blocks.
4. `ConstructionQueue` MonoBehaviour: holds pending block list, ticks 1
   block / 0.1s while player in radius, deducts resources.
5. `Building` base class + three subclasses (Farm, Tower, Barracks).

---

## 2. Modes

| Mode | Players | Map layout | Starting resources | Win condition |
|---|---|---|---|---|
| **Quickplay 1v1 Duel** | 2 | mirrored, equidistant from center | small | enemy base HQ destroyed |
| **Conquest (FFA)** | 3–8 | radial; bases at cardinal points | small | last base standing |
| **Invasion** | 1 vs AI | player at corner, enemies on a defensive line ahead | large for player, small for each enemy | break through and destroy enemy command tent |

- **Map size** scales with mode: Duel 128×128 blocks, Conquest 256×256, Invasion
  192×384 (long).
- Mode is a `ScriptableObject` (`VoxRtsMode`) defining team count, spawn
  positions, starting resources, win condition, AI difficulty. The bootstrap
  loads the chosen mode asset and seeds the world accordingly.

### Build order
1. `VoxRtsMode` SO with the fields above.
2. `VoxRtsMatchController` MonoBehaviour: spawns teams, sets up bases, evaluates
   win condition once per second.
3. Three mode assets in `Resources/Modes/`: `Duel.asset`, `Conquest.asset`,
   `Invasion.asset`.

---

## 3. Factions

Factions are visual + behavioural variants, sharing the same building/unit
contract. Start with three:

- **Mountainfolk** — stone-heavy, slow, high HP. Tower has armor-piercing shots.
- **Forestkin** — wood-heavy, fast melee units, cheap farms.
- **Sulfurborn** — sulfur-heavy, ranged + AoE attacks, expensive but lethal.

A `VoxFaction` SO carries: faction name, palette colors, unit prefab refs,
building prefab refs, resource-cost multipliers, audio cues.

### Build order
1. `VoxFaction` SO.
2. One asset per faction in `Resources/Factions/`.
3. `Team.faction` ref → applied at match start by `VoxRtsMatchController`.

---

## 4. Units

Each unit is a `VoxUnit` MonoBehaviour with:
- `team`, `faction`, `state` (Idle / Moving / Attacking / Dying)
- `targetPos` (current waypoint) and `engageTarget` (transform of enemy in range)
- Stats: `hp`, `damage`, `attackRange`, `attackCooldown`, `moveSpeed`, `sightRange`
- A simple AABB body that walks the voxel world the same way the player does
  (`VoxAabbMove.Move` — reuses existing collision math, no Unity Rigidbody).

### AI tick

Units don't `Update()` every frame. We run a **bucketed scheduler** that ticks
1/N of all units per frame at 10 Hz target:

```
total ticks/sec = 10
units per bucket = ceil(totalUnits / (10 / unityFps * unityFps)) → at 60 fps,
  ~6 buckets, each bucket holds ~totalUnits/6 units.
```

Per tick a unit:
1. If `engageTarget` is alive + in range → attack (cooldown gated).
2. Else scan nearby enemies inside `sightRange` (spatial hash, see §6).
3. Else move toward `targetPos` (flow field or direct steering).

Position interpolation between ticks is done in `Update` so the visual is smooth
even though logic runs at 10 Hz — same trick Factorio uses.

### Skin generator

Units use the **same blocky skin approach as the player**
(`VoxPlayerSkinController`). A unit skin is parameterised by a `VoxUnitSkin` SO:
```
- size scaler (tiny / normal / large)
- shirt color   ← faction palette
- pants color   ← faction palette
- skin tone     ← faction palette
- weapon attachment point + weapon mesh ref
```
Generator is just `VoxPlayerSkinController` with public proportion fields →
factor it into a `VoxBlockySkin` base class, then `VoxPlayerSkinController` and
`VoxUnitSkinController` both inherit it. Materials are pooled per faction so a
faction-wide draw call count stays at ~3 (skin / shirt / pants).

### LOD

Three distance bands measured from the **active camera**:
| Band | Distance | Visual |
|---|---|---|
| `Near`  | 0–25 blocks   | Full blocky skin + animations |
| `Mid`   | 25–80 blocks  | Skin frozen at idle pose (no per-frame swing) |
| `Far`   | 80+ blocks    | One rectangular quad billboard, faction-colored |

The LOD switch happens in `VoxUnitLodManager` — one global manager scans all
units once per second, swaps their visual children for the appropriate prefab.
Cheaper than per-unit `Update` checks.

For the **Far** band: an instanced quad mesh (one shared mesh, one
`MaterialPropertyBlock` per unit to set the team color) so 1000 distant units
cost ~1 draw call total via `Graphics.DrawMeshInstanced`.

### Build order
1. `VoxUnit` base + state machine.
2. `VoxUnitScheduler` (bucketed tick).
3. `VoxBlockySkin` base, refactor `VoxPlayerSkinController` to extend it.
4. `VoxUnitSkin` SO + `VoxUnitSkinController`.
5. `VoxUnitLodManager`.
6. `VoxUnitBillboard` shader (1 quad + 2 colors).

---

## 5. Main menu

A separate scene (`Assets/VoxV2/Scenes/VoxV2_MainMenu.unity`) that loads at game
start. UI tree:

```
Main Menu
├─ Quickplay   ──┬─ 1v1 Duel
│                ├─ Conquest
│                └─ Invasion
├─ Multiplayer  ──┬─ Host Local Game (start LAN server)
│                 └─ Join Local Game (LAN discovery)
├─ Settings     ── reuses VoxV2SettingsPanelUI (already exists)
└─ Quit
```

The main menu also picks **faction** and (for Conquest) **player count**.

Once "Start" is hit, the menu loads `VoxV2_Match.unity` with the chosen
`VoxRtsMode` asset injected via a static handoff
(`VoxV2MatchLauncher.NextMode = ...`).

### Build order
1. New scene `VoxV2_MainMenu.unity` with one `MainMenuBootstrap` GO.
2. `VoxV2MenuBootstrap.cs` builds the UI (same builder pattern as
   `VoxV2SettingsPanelUI` — no prefab dependencies, all runtime).
3. `VoxV2MatchLauncher` static handoff + scene loader.
4. Mode + faction selection screens.

---

## 6. Spatial queries (units finding each other)

Naive: every unit asks "is there an enemy in range?" → O(n²) per tick. With 200
units that's 40 000 distance checks per tick.

Use a **uniform-grid spatial hash**: world divided into 8×8-block cells, each
cell holds a list of unit refs. Unit-vs-unit queries scan the 9 nearest cells
(2D, ignore Y because units stay on terrain mostly). At ~1 unit per cell on
average, that's ~9 checks per query instead of 200.

`VoxUnitSpatialHash` is a singleton on the match controller. Units register
themselves on enable, unregister on disable, and call `Move(oldPos, newPos)`
when crossing cell boundaries.

### Build order
1. `VoxUnitSpatialHash` (after `VoxUnit` exists).
2. Use it from `VoxUnit.Tick` for enemy lookup and from `BuildingTower` for
   target acquisition.

---

## 7. Multiplayer

User request: **client-authoritative movement, server-authoritative buildings.**

That's an unusual split but defensible — units are too high-frequency to
authoritate from the server cheaply, and movement cheating in an RTS is less
damaging than economy / spawning cheating.

Transport: **Unity Netcode for GameObjects** (NGO) over **UnityTransport**
(UDP), with the host running as a "listen server" (local hosting).

| Concept | Authority | Sync style |
|---|---|---|
| Player movement (the player character) | Client | NetworkTransform, client-authoritative |
| Resource counts | Server | NetworkVariable, server-only-writes |
| Block placement / construction | Server (with client-prediction echo) | RPC: client requests, server validates + broadcasts |
| Unit spawn / move / attack | Server | NetworkVariable + state-snapshot, ~10 Hz |
| Building destruction | Server | RPC, broadcasts to all |
| Chat / UI events | Server | RPCs |

**Anti-cheat**: server validates every block placement (does the player have the
resources? are they within build range? is the cell empty?). Client just
echoes the placement locally to hide latency; if server rejects, client rolls
back.

### Build order (later — single-player first)
1. Get full SP loop working before any networking code lands.
2. Add NGO package, configure UnityTransport.
3. `NetworkBootstrap.cs` to host / join.
4. Wrap `VoxBuildSystem` block-place into an `RpcServer.RequestPlace(blockPos, blueprintId)` flow.
5. `ResourceInventory` becomes a NetworkBehaviour with server-only writes.
6. `VoxUnit` syncs position + state at 10 Hz.

---

## 8. Optimization roadmap (gameplay-layer)

These are gameplay perf concerns. Voxel-render perf is already covered in
`OPTIMIZATION_NOTES.md`.

| Win | Cost | Notes |
|---|---|---|
| **Bucketed unit ticks (§4)** | Low | Critical for >100 units. |
| **Spatial hash (§6)** | Low | Drops unit-vs-unit lookup from O(n²) to ~O(n). |
| **Unit billboard LOD (§4)** | Low | 1 draw call for all distant units via `DrawMeshInstanced`. |
| **Building destruction = mark cells, defer mesh rebuild** | Low | When a building dies, don't rebuild the chunk meshes immediately — coalesce destruction into one rebuild per frame per chunk. |
| **Flow fields for pathfinding** | Medium | Instead of A* per unit, compute one flow field per enemy base direction. All units sharing a target reuse the same field. Recompute when world changes within radius. |
| **Pool everything** | Trivial | Units, projectiles, hit FX, ghosts. Never `Instantiate` mid-match. `ObjectPool<T>` from `UnityEngine.Pool`. |
| **Compress unit state for net sync** | Low | Position as Vector3Half + 1 byte facing + 1 byte state = 9 B/unit/tick instead of 20+. |
| **Cull units fully outside camera frustum** | Low | Manager checks once per second; disables MeshRenderer on far units (logic still ticks). |
| **Don't allocate in tick** | Trivial | `Physics.OverlapSphereNonAlloc`, struct enumerators, cached lists. |

---

## 9. Settings reset (already done, here for reference)

`VoxV2SettingsPanelUI.AddResetRow` builds a **Reset All to Defaults** button at
the bottom of the panel. It calls `VoxV2PerformanceSettings.ResetToDefaults()`
and `VoxV2LookSettings.ResetToDefaults()`, which delete the PlayerPrefs keys,
restore hardcoded defaults, and re-apply.

---

## 10. Order we should build this in (concrete next sessions)

1. **Single-player core loop, minimum viable:**
   - `Team` / `ResourceInventory` / `RtsResource` enum.
   - Mining: tapping a stone/wood block puts the resource in player inventory.
   - One building: `BuildingBarracks`. Place it via existing blueprint system,
     it ticks construction over time, on completion spawns a unit every N
     seconds.
   - One unit: walks toward a hardcoded enemy spawn point at the opposite
     corner, attacks anything it meets (only the enemy units exist as targets
     for now).
   - One enemy: same barracks at opposite corner, also spawns units.
   - Match ends when one team's barracks is destroyed.
2. **Modes + factions:**
   - Add `VoxRtsMode` SO, three mode assets.
   - Add `VoxFaction` SO, three faction assets.
   - Main menu scene wires them up.
3. **Optimization pass once unit count > 100:**
   - Bucketed ticks → spatial hash → unit LOD → billboards.
4. **Multiplayer last** — never network-code something whose single-player
   feel isn't right yet.

---

## 11. Loose ends to figure out before we code

- **Block ownership** — currently any block can be mined by anyone. We need a
  per-cell team tag for building blocks (so enemies can mine yours but neutrals
  can't accidentally). One byte per chunk-section is fine. Air-cells don't
  need ownership; we only tag occupied cells.
- **Pathfinding strategy** — flow field is faster but harder to implement.
  Start with a simple A* on a 2.5-D heightmap and upgrade later if perf
  demands it. A* on a 256×256 grid is fine for ~10 units recomputing each.
- **Building footprint vs construction queue interactions** — what if the
  player starts a building, walks away while it's at 30%, an enemy unit
  destroys a placed block? Define: construction queue holds a *plan*; if a
  block in the plan is destroyed mid-build, the queue re-queues that block on
  the next tick instead of skipping.
- **UI for resources** — small HUD strip top-center showing Wood/Stone/Crystal/Sulfur
  counts per player. Already have a HUD canvas; just add a `VoxRtsResourceHud`.
- **Map authoring** — the current world generator (`VoxWorldGen`) already
  spawns sulfur ponds, ruined towers (still deferred per session log), crystal
  clusters. We just need to wire mode-specific spawn points to the world
  generator, e.g. `mode.playerSpawn` + `mode.enemySpawns[]`.

When you wake up, pick item **1 in §10** ("Single-player core loop, minimum
viable") and we'll start there. Everything below it depends on it.

---

## 12. Architecture for performance (mobile + multiplayer)

The game has four entity kinds with very different cardinality / update needs.
Treat them differently — uniform "one MonoBehaviour per thing with Update()"
will not survive contact with 1000+ active entities on a phone.

### Entity counts (target)

| Kind        | Per match (peak) | Update frequency we can afford on mobile |
|---|---|---|
| Characters  | up to 9 (one per team) | 60 Hz / full Update — low count, doesn't matter |
| Buildings   | ~40–80 per team, ~300 total | 1–4 Hz, bucketed |
| Units       | hundreds, target up to ~1000 across all teams | 10 Hz logic, 60 Hz interpolation |
| Projectiles | up to ~500 in flight | 60 Hz position, 10 Hz collision (Burst job) |

### Characters (1 per team)

Each character is a regular MonoBehaviour with full per-frame logic — fine, low
count. The player's character runs from input; AI characters run from a tiny
behaviour tree (mine → build → defend → push). Passive abilities (axe AoE,
mining bonus, etc.) live as components on the character GO. Reuse the existing
`VoxTopdownController` for movement on all 9.

### Buildings (~300 total)

Each building is a regular GO with a cube mesh / simple structure (no
animations). Update frequency is **low** — farms tick "is the tree grown yet?"
once per second, towers do enemy lookups 4 times per second.

Strategy: **one global `VoxBuildingScheduler` ticks all buildings**, dividing
them into ~10 buckets and ticking one bucket per game-second-divided-by-10
(i.e. 4 Hz aggregate per building). Avoids 300 individual `Update()` calls and
keeps the scheduler hot in cache.

Construction queue is the same scheduler — once a building enters
"under construction", its queue advances 1 block per 0.1 s while the owning
player is in range. The chunk re-mesh is deferred to the existing
`VoxWorld.RebuildSectionsAffectedBy` path (which already coalesces).

### Units — the hot path (up to ~1000)

This is where mobile perf lives or dies. Three tricks combine:

**A. Bucketed 10 Hz logic** *(already in design doc §4)*. Each unit's state
machine runs at 10 Hz, NOT 60 Hz. With 1000 units split into 6 buckets, each
frame ticks ~166 units. Visual position is interpolated in `Update` at 60 Hz
for smoothness.

**B. Spatial hash for enemy lookups** *(already in design doc §6)*. Drops
O(n²) lookups to O(n) on average. Critical above ~100 units.

**C. Megabonk-style baked-pose skins + GPU instancing.** This is the big new
piece.

#### How megabonk does it (and what we copy)

Megabonk's monsters aren't using Unity's `Animator` / skeletal animation.
Instead each monster has:
- **A small set of pre-baked pose meshes** (idle, run_1, run_2, attack_1,
  attack_2, death). Each is a static `Mesh` with the body in that pose.
- **All instances of the same monster type share the same set of meshes.**
- **Per-instance state** (position, facing, current pose, team color) is held
  in plain arrays. No `GameObject` per monster.
- **Rendering = `Graphics.RenderMeshInstanced`** once per (mesh × material)
  pair. 200 monsters in the "run_1" pose render in **1 draw call** with the
  positions / colors uploaded as instance data.
- The "animation" is just picking the next pose mesh each frame (`pose =
  walk1 vs walk2` alternates every N frames; `attack` overrides when in
  range, etc).

#### VoxV2's adaptation

For our blocky aesthetic the pose meshes are tiny (24 cubes worth of
geometry, ~144 verts total). They're trivially baked at editor time by
posing the existing `VoxPlayerSkinController` rig and snapshotting.

Skeleton plan (write later, not tonight):

```
VoxV2UnitMeshSet (ScriptableObject)
  ├─ Mesh idle
  ├─ Mesh walk_a, walk_b
  ├─ Mesh attack_a, attack_b
  └─ Mesh death

VoxV2UnitRenderer (singleton)
  per faction:
    NativeArray<Matrix4x4> matrices  // up to 1023 per InstancingBatch
    NativeArray<Vector4>   teamColors // SetVectorArray on MPB
  each frame:
    for each pose in {idle, walk_a, walk_b, attack_a, attack_b, death}:
      collect matrices of units currently in that pose
      Graphics.RenderMeshInstanced(mesh, mat, matrices, instanceCount, mpb)

VoxV2UnitState (plain class, no MonoBehaviour)
  Vector3 pos
  Quaternion rot
  Pose currentPose
  Team team
  float poseTimer
  byte hp
  ...etc
```

**Cost estimate**: 1000 active units, 6 poses, 3 factions → 18 draw calls
worst case (one per pose-faction combo). On a mid-range phone that's ~1.5 ms
of GPU + ~0.3 ms CPU for the matrix uploads. Fits the mobile budget easily.

Compared to a `GameObject`-per-unit approach (1000 GOs, each with MeshFilter
+ MeshRenderer + Animator) you'd be looking at 1000+ draw calls, several ms
of Animator overhead, and `GetComponent` thrash. Not viable.

#### Skin animation states are just integer enums

```
enum UnitPose : byte { Idle, WalkA, WalkB, AttackA, AttackB, Death }
```

State transitions are trivial:
- Moving (velocity > 0.5) → alternate WalkA/WalkB every 0.2 s
- In attack range + cooldown ready → AttackA → 0.25 s later AttackB → cooldown
- Health hits 0 → Death, freeze, fade out, remove

No animation curves, no Animator state machines. Easy to multiplayer-sync
because state is one byte + a timer.

### Projectiles

Up to ~500 in flight. Don't use Unity physics. Three pieces:

1. **Pool of `ProjectileState` structs** in a `NativeArray<>`. Updated each
   frame by a Burst job: `pos += vel * dt`. Single job, vectorisable.
2. **Collision via spatial hash + line-AABB tests**. Sample 1–2 cells along
   the projectile's path each frame; if a unit/building/character is in
   that cell, do the precise hit test.
3. **Rendering via `Graphics.DrawMeshInstancedIndirect`** with a single
   shared mesh (one short cylinder or a flat quad billboard). 500 arrows in
   1 draw call.

### Multiplayer netcode considerations (already in design doc §7)

The pose-based skin approach is **cheap to sync**: per unit you send
position (Vector3Half = 6 B), facing (1 B), pose (1 byte enum), hp (1 B) = 9
bytes. At 10 Hz × 1000 units that's 90 KB/sec — too much for a phone modem.

Mitigations (apply in order until target is hit):

1. **Server only sends units within ~80 blocks of the receiving client's
   camera.** Distant units are predicted client-side from their last known
   velocity. Typical visible count: ~150.
2. **Delta-encode position** as Int16 offset from a per-team origin (~ms per
   frame to compute, halves bytes).
3. **Bucket the net tick at 5 Hz** — most RTSes do this. Visual smooth
   between snapshots; doesn't feel laggy.

90 KB/s → 9 KB/s after these three. Fine on 4G.

### Concrete build order (for this perf layer)

When we start building the actual gameplay (§10.1), bring up the cheap
single-player version first:
- `VoxV2UnitState` as a plain class
- `VoxV2UnitScheduler` as the bucketed ticker
- `VoxV2UnitRenderer` doing the instanced render
- Three poses to start (idle / walk / death) — flesh out attack later

Then we benchmark. If the cheap version handles 500 units smoothly on the
target phone we don't need everything in this section. The plan exists so we
have a known scaling path when it's needed.

---

## 13. Settings, pause menu, return-to-menu (already implemented)

Reference for future-me:

- **In-match ≡ button (top-left)** opens the **pause menu** (`VoxV2PauseMenuUI`).
- Pause menu: **Resume** (closes itself + restores timescale) / **Settings**
  (opens `VoxV2SettingsPanelUI`) / **Exit to Main Menu** (loads
  `VoxV2_MainMenu`).
- Single-player → pausing sets `Time.timeScale = 0`. Multiplayer → pause is
  local-only (mode picked via `VoxV2MatchLauncher.Source`).
- Settings panel is built without its auto-gear button; the pause menu owns
  the entry point in match scenes. The main menu's Settings button opens it
  directly. Both paths use the same `VoxV2SettingsPanelUI.Open()` API.


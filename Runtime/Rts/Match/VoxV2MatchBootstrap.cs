using UnityEngine;

namespace VoxV2
{
    /// <summary>
    /// Match-scene bootstrap. Sits as a sibling of <see cref="VoxV2Bootstrap"/>. Reads
    /// <see cref="VoxV2MatchLauncher.PendingMode"/> set by the menu, then on Start:
    /// 1. Creates the <see cref="VoxRtsWorld"/> singleton bound to the voxel world.
    /// 2. Allocates per-team resource inventories.
    /// 3. Spawns the starting building (a Barracks) at each team's spawn position.
    /// 4. Adds a <see cref="VoxV2MatchController"/> to watch win conditions.
    ///
    /// If <see cref="VoxV2MatchLauncher.PendingMode"/> is null (e.g. you pressed Play in
    /// the match scene directly without going through the menu), falls back to
    /// <see cref="defaultMode"/> so testing in editor still works.
    /// </summary>
    [DefaultExecutionOrder(100)]  // after VoxV2Bootstrap (which is default 0)
    public sealed class VoxV2MatchBootstrap : MonoBehaviour
    {
        [Header("Fallback (used when launched directly without going through the menu)")]
        public VoxRtsMode defaultMode;

        [Header("Local player team — convention: Team1 is the human")]
        public RtsTeam localPlayerTeam = RtsTeam.Team1;

        VoxRtsWorld _rtsWorld;

        void Start()
        {
            var mode = VoxV2MatchLauncher.PendingMode != null
                ? VoxV2MatchLauncher.PendingMode
                : defaultMode;

            // ALWAYS start a match — fall back to a runtime-built duel so any scene with
            // VoxV2Bootstrap + enableRtsMatch=true gets the RTS layer even when no mode
            // SO is wired. This is what fixes the "nothing happens in the match scene"
            // symptom when the editor tool wasn't run.
            if (mode == null)
            {
                mode = ScriptableObject.CreateInstance<VoxRtsMode>();
                mode.id = "duel_runtime";
                mode.displayName = "1v1 Duel (runtime fallback)";
                mode.teamCount = 2;
                mode.worldSize = new Vector2Int(160, 160);
                mode.teamSpawns = new[] { new Vector3(-140f, 50f, -140f), new Vector3(140f, 50f, 140f) };
                mode.startingResources = new Vector4(200, 200, 0, 0);
                mode.winCondition = VoxRtsMode.WinCondition.DestroyEnemyBase;
                Debug.Log("[VoxV2 MatchBootstrap] No mode wired — using runtime fallback Duel.");
            }

            var voxelBootstrap = GetComponent<VoxV2Bootstrap>();
            VoxWorld voxelWorld = voxelBootstrap != null
                ? voxelBootstrap.GetComponentInChildren<VoxWorld>(true)
                : FindFirstObjectByType<VoxWorld>();

            // World singleton — added as a child so it cleans up with the bootstrap.
            var worldGO = new GameObject("VoxRtsWorld");
            worldGO.transform.SetParent(transform, false);
            _rtsWorld = worldGO.AddComponent<VoxRtsWorld>();
            _rtsWorld.Initialize(voxelWorld);

            // Per-team inventories.
            for (int i = 0; i < mode.teamCount; i++)
            {
                var team = (RtsTeam)(i + 1);
                _rtsWorld.GetOrCreateInventory(team, mode.startingResources);
            }

            // For 1v1 Duel: force the spawns into the bottom-left / top-right 10% corners
            // of the world regardless of what the mode asset says. Conquest / Invasion can
            // still use their authored spawn arrays.
            Vector3[] spawns = ComputeSpawnPoints(mode);

            // Spawn one Barracks per team. Ground-snap so the building lands on terrain.
            for (int i = 0; i < mode.teamCount && i < spawns.Length; i++)
            {
                var team = (RtsTeam)(i + 1);
                var spawn = spawns[i];
                if (_rtsWorld.World != null && _rtsWorld.World.IsReady)
                    spawn.y = _rtsWorld.SampleGroundY(spawn.x, spawn.z);
                SpawnBarracks(team, spawn);
            }

            // Relocate the human player to their team's starting position (next to the
            // Team1 barracks). VoxV2Bootstrap spawned them at the world-config default;
            // override here so the player wakes up at the corner with their base.
            RelocatePlayer(spawns[0]);

            // Match controller — drives win condition + result UI.
            var ctlGO = new GameObject("VoxV2MatchController");
            ctlGO.transform.SetParent(transform, false);
            var ctl = ctlGO.AddComponent<VoxV2MatchController>();
            ctl.localPlayerTeam = localPlayerTeam;
            ctl.mode = mode;
            ctl.world = _rtsWorld;

            // Hide the voxel-sandbox bottom hotbar + the blueprint palette in match
            // scenes — they're testing UIs that don't belong in the RTS layer.
            HideVoxelSandboxUI();

            // Mining: subscribe the resource-mining component to the player's
            // VoxBuildSystem so chopping trees / breaking stones awards Team1 resources.
            WireResourceMining();

            // Bottom-of-screen building menu: one card per RTS building, click to spawn.
            BuildBuildingMenu();
        }

        Vector3[] ComputeSpawnPoints(VoxRtsMode mode)
        {
            // Pick spawns 20 blocks in from the actual voxel-world edges. Read the world
            // half-width from VoxV2WorldConfig (radiusChunks * 16) — falls back to mode
            // worldSize or 160 if the config isn't reachable. This way Team1 always lands
            // exactly 20 blocks from the bottom-left corner and Team2 exactly 20 from the
            // top-right, regardless of how big the actual world is.
            float halfW = 160f;
            var bs = GetComponent<VoxV2Bootstrap>();
            var wcfg = bs != null ? bs.GetComponent<VoxV2WorldConfig>() : null;
            if (wcfg != null) halfW = wcfg.radiusChunks * 16f;
            else if (mode != null && mode.worldSize.x > 0) halfW = mode.worldSize.x * 0.5f;

            const float kInsetFromEdge = 20f;
            float p = halfW - kInsetFromEdge;          // distance from origin to spawn
            int teamCount = (mode != null) ? Mathf.Max(2, mode.teamCount) : 2;
            var result = new Vector3[teamCount];
            result[0] = new Vector3(-p, 50f, -p);      // Team1 : bottom-left
            result[1] = new Vector3( p, 50f,  p);      // Team2 : top-right
            for (int i = 2; i < result.Length; i++)
            {
                if (mode != null && i < mode.teamSpawns.Length) result[i] = mode.teamSpawns[i];
                else                                            result[i] = new Vector3(0f, 50f, 0f);
            }
            return result;
        }

        void RelocatePlayer(Vector3 cornerSpawn)
        {
            // The player GameObject is created at scene root by VoxV2Bootstrap (NOT
            // parented under the Bootstrap GO), so GetComponentInChildren returns
            // null. FindFirstObjectByType is what actually finds it. Fixing this is
            // what makes RelocatePlayer take effect at all — previous builds silently
            // bailed here, which is why the player kept spawning at the world center.
            var top = FindFirstObjectByType<VoxTopdownController>();
            if (top == null) return;

            // Spawn NEAR the base, not inside it. Doorway is on the -Z side of the
            // 5x5 barracks footprint, so we put the player 5 blocks south of the
            // building center — right outside the door, clearly outside the walls,
            // facing the map.
            Vector3 target = cornerSpawn + new Vector3(0f, 0f, -5f);
            if (_rtsWorld.World != null && _rtsWorld.World.IsReady)
                target.y = _rtsWorld.SampleGroundY(target.x, target.z);
            top.transform.position = target;

            // Buffed jump. v=18 yields ~7.4 blocks peak height — enough to vault the
            // 3-block barracks walls. Wall-climb step-ups in VoxAabbMove (chain when
            // ascending) handle taller terrain.
            top.jumpVelocity = 18f;

            // Faster baseline movement so the player can actually traverse the corner
            // arena. 1.5× the sandbox default.
            top.walkSpeed *= 1.5f;
        }

        void HideVoxelSandboxUI()
        {
            // Hide the single-block hotbar (block-level inventory doesn't belong in
            // an RTS match — placing individual cubes is testing UX only).
            var hotbar = GameObject.Find("HotbarRoot");
            if (hotbar != null) hotbar.SetActive(false);

            // Hide the top blueprint palette in match — the user wants the only
            // building UI to be the VoxRtsBuildingMenuUI bottom bar, nothing at the
            // top. (Sandbox scenes still see the palette as before.)
            var palette = GameObject.Find("BlueprintPaletteRoot");
            if (palette != null) palette.SetActive(false);

            // Hide the BREAK hold-button (ModeButton) in match. Per-block break is
            // sandbox-only; in match the player chops by walking up to a tree.
            var modeBtn = GameObject.Find("ModeButton");
            if (modeBtn != null) modeBtn.SetActive(false);
        }

        void WireResourceMining()
        {
            var top = FindFirstObjectByType<VoxTopdownController>();
            if (top == null) return;
            var build = top.GetComponent<VoxBuildSystem>();
            if (build == null) return;

            // Listener: maps block -> resource on every break (manual LMB OR proximity).
            var miner = top.gameObject.AddComponent<VoxRtsResourceMining>();
            miner.build = build;
            miner.team  = localPlayerTeam;

            // Trigger: auto-chop nearby harvestable blocks every 0.5s. Drives
            // build.BreakBlock(), which fires the same OnBlockBroken the listener
            // above already consumes. Means: stand near a tree -> resources tick up.
            var prox = top.gameObject.AddComponent<VoxRtsProximityMining>();
            prox.controller = top;
            prox.build = build;
        }

        void BuildBuildingMenu()
        {
            var top = FindFirstObjectByType<VoxTopdownController>();
            if (top == null) return;
            // Find the gameplay UI canvas. Bootstrap names it VoxV2_UI.
            var canvas = GameObject.Find("VoxV2_UI");
            if (canvas == null) return;

            // Find the player camera transform so the menu can place buildings forward.
            Camera cam = null;
            var camGO = GameObject.Find("PlayerCamera");
            if (camGO != null) cam = camGO.GetComponent<Camera>();

            var menuGO = new GameObject("VoxRtsBuildingMenuHost");
            menuGO.transform.SetParent(transform, false);
            var menu = menuGO.AddComponent<VoxRtsBuildingMenuUI>();
            menu.Build(canvas.transform, top.transform, cam != null ? cam.transform : null, localPlayerTeam);
        }

        void SpawnBarracks(RtsTeam team, Vector3 pos)
        {
            // Building is a logic-only GameObject (no MeshRenderer). The visual is the
            // voxel structure stamped into VoxWorld by VoxRtsBuildingBarracks.OnEnable.
            var go = new GameObject($"Barracks_{team}");
            go.transform.position = pos;

            var b = go.AddComponent<VoxRtsBuildingBarracks>();
            b.team = team;
            b.kind = RtsBuildingKind.Barracks;
            b.maxHp = 400;
            b.currentHp = 400;
            b.spawnInterval = 3f;
            b.populationCap = 30;
        }
    }
}

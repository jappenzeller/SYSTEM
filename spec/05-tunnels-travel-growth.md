# Tunnels, world travel and world growth

Scope: quantum tunnel activation and decay, the `travel_to_world` and `check_and_spawn_world` reducers, the Unity and bot sides of world travel, and why the world map cannot grow today. How tunnels gain charge is in `04-inventory-transfers-routing-charging.md` section 7. Spire and world creation at deploy are in `02-world-spires.md`.

## 1. Tunnel row and states

Table `quantum_tunnel` (`SYSTEM-server/src/lib.rs:577-591`). One row per spire, 26 per world, created with `ring_charge = 0.0`, `tunnel_status = "Inactive"`, `connected_to_world = None` (`lib.rs:4721-4732`).

| Tag | Field | Notes |
|---|---|---|
| **[verified]** | `tunnel_id` | u64, primary key, auto-inc. |
| **[verified]** | `world_coords` | World the tunnel sits on. |
| **[verified]** | `cardinal_direction` | One of the 26 spire names (`"North"`, `"NorthEast"`, `"NorthEastForward"`...). Used to match the sphere and to pick the neighbour world. |
| **[verified]** | `ring_charge` | 0 to 100. |
| **[verified]** | `tunnel_status` | String: `"Inactive"`, `"Charging"`, `"Active"`. |
| **[verified]** | `connected_to_world` | Set only by `activate_tunnel`; cleared by decay to 0. |
| **[untested]** | `connected_to_sphere_id` | Never set by any code. Always `None`. |
| **[verified]** | `tunnel_color` | Spire tier color string. |
| **[verified]** | `formed_at` | Set by `activate_tunnel`; cleared by decay to 0. |

Status transitions (all in the server):

| Tag | From | To | Trigger | Where |
|---|---|---|---|---|
| **[verified]** | Inactive | Charging | Any transfer arrival at the tunnel's sphere | `lib.rs:4954-4956`, `5013-5015` |
| **[verified]** | Charging | Active | `activate_tunnel`, needs charge ≥ 100 | `lib.rs:6067-6073`, `6089` |
| **[untested]** | Active | Charging | Decay leaves charge below 50 | `lib.rs:6154-6158` |
| **[untested]** | Charging or Active | Inactive | Decay leaves charge at 0 | `lib.rs:6148-6153` |

- **[verified]** There is no automatic Charging to Active step at 100. Someone must call `activate_tunnel`.
- **[verified]** An Active tunnel keeps gaining charge from arrivals (capped at 100) and stays Active.

## 2. `activate_tunnel(tunnel_id)` (`SYSTEM-server/src/lib.rs:6053-6108`)

- **[verified]** Errors `"Quantum tunnel not found"` if no row.
- **[verified]** Errors if `ring_charge < 100.0` (`lib.rs:6067-6069`).
- **[verified]** Errors unless `tunnel_status == "Charging"` (`lib.rs:6071-6073`). So an already Active tunnel cannot be re-activated, and an Inactive one at 100 is impossible in the current pipeline.
- **[verified]** No caller check. Any connected identity can activate any tunnel on any world; no proximity, ownership or cost.
- **[verified]** Neighbour world from the tunnel direction via `direction_to_offset` (`lib.rs:6041-6051`):

  $$
  \mathbf{w}' = \mathbf{w} + \Delta(\text{dir})
  $$

  where $\mathbf{w}$ is the tunnel's `world_coords`, $\mathbf{w}'$ the neighbour coords, and $\Delta$:

  | Direction string | $\Delta$ |
  |---|---|
  | `North` | (0, 1, 0) |
  | `South` | (0, −1, 0) |
  | `East` | (1, 0, 0) |
  | `West` | (−1, 0, 0) |
  | `Forward` or `Up` | (0, 0, 1) |
  | `Back` or `Down` | (0, 0, −1) |

- **[verified]** Any other direction returns `Err("Unknown cardinal direction for activation: ...")`. So the 20 edge and vertex tunnels can charge to 100 but can never be activated. Spires are never named `Up`/`Down`; those aliases are unused.
- **[verified]** On success: `tunnel_status = "Active"`, `formed_at = now`. If a `world` row exists at $\mathbf{w}'$, `connected_to_world = Some(w')` (`lib.rs:6092-6095`). Verified by the February 3-bot run: tunnel 1 (North) on (0,0,0) connected to the EXISTING world (0,1,0) (`.claude/current-session-status.md:334-351`).
- **[untested]** If no world exists at $\mathbf{w}'$: the tunnel still becomes Active, with `connected_to_world = None` (`lib.rs:6096-6099`). It does not create the world and does not call `check_and_spawn_world`.
- **[verified]** Callers: only the headless bot (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:490`) and the CLI. The Unity autogen has no `ActivateTunnel` binding (`.claude/inventory-2026-12-20.md:328-334`).

## 3. Tunnel decay: `process_tunnel_decay` (`SYSTEM-server/src/lib.rs:6110-6169`)

- **[untested]** Called from `game_loop` when `tick_count % 3000 == 0` (`lib.rs:4846-4849`). At 100 ms per tick that is every 300 s (5 min).
- **[untested]** Tunnels on world (0,0,0) are skipped entirely (`lib.rs:6126-6129`). All February activity was on (0,0,0), so decay has never acted on a real tunnel.
- **[untested]** Per tunnel:

  $$
  c' = \max(c - \delta,\ 0), \qquad
  \delta =
  \begin{cases}
  0 & \text{Inactive (and any unknown status)} \\
  0.5 & \text{Charging} \\
  1.0 & \text{Active}
  \end{cases}
  $$

  where $c$ is `ring_charge` before and $c'$ after one decay run. Charging decays at any charge, including 100. The doc comment says "charge < 100" (`lib.rs:6113`) but the code has no such condition.
- **[untested]** Then, in this order: if $c' \le 0$ and status is not Inactive, set `"Inactive"`, `connected_to_world = None`, `formed_at = None`. Else if status is Active and $c' < 50$, set `"Charging"` (`connected_to_world` and `formed_at` are kept).
- **[untested]** Resulting timeline for an untouched Active tunnel at 100: it drops to Charging after 51 runs, about 255 min, then reaches 0 after 98 more runs, about 490 min.
- **[untested]** A Charging tunnel at 100 that is not activated before the next decay run drops to 99.5 and can no longer be activated until charged again.

## 4. `travel_to_world(world_coords)` (`SYSTEM-server/src/lib.rs:1386-1444`)

- **[untested]** Caller must have a `Player` row (`lib.rs:1396-1399`).
- **[untested]** Errors `"Target world does not exist"` if no `world` row has those coords (`lib.rs:1409-1417`). That is the ONLY check.
- **[broken]** No check for an Active tunnel, for `connected_to_world`, for the player's distance to a tunnel, or that the target differs from the current world. Any client can jump to any existing world.
- **[untested]** Sets `current_world`, sets `position` to the spawn point below, sets `last_update` to now in ms. Rotation is not changed (`lib.rs:1427-1436`).
- **[untested]** Spawn point (`calculate_spawn_position`, `lib.rs:1157-1188`):

  $$
  \mathbf{p} = 10000\,\mathbf{w} + (0,\ R + s,\ 0)
  $$

  where $\mathbf{p}$ is the new player position, $\mathbf{w}$ the target world coords as floats, $R$ = `WORLD_RADIUS` = 300 and $s$ = `SURFACE_OFFSET` = 1. For (0,0,0) the code has a special case with the same result (0, 301, 0).
- **[untested]** Looks wrong: positions on other worlds are offset by 10000 per world unit, while spires on every world are stored in world-local coordinates (`lib.rs:4700-4705`, `6212-6213`) and the Unity client has no 10000 spacing anywhere. A traveller to (0,1,0) lands at (0, 10301, 0), far from that world's local frame.
- **[untested]** Only caller: Unity `TunnelTravelTrigger` (`SYSTEM-client-3d/Assets/Scripts/Game/TunnelTravelTrigger.cs:190`). The bot never calls it.

## 5. `check_and_spawn_world(x, y, z)` (`SYSTEM-server/src/lib.rs:6267-6330`)

- **[untested]** If a `world` row exists at the coords, returns `Ok` and does nothing (`lib.rs:6276-6284`). It never adds spires or circuits to an existing world.
- **[broken]** Otherwise counts tunnels with `tunnel_status == "Active"` and `connected_to_world == Some(target)` (`lib.rs:6287-6293`). If fewer than 1, returns `Ok` without spawning. See section 8 for why this count is always 0 for a missing world.
- **[untested]** If it ever passed, it would insert a world with `shell_level` and `world_type`:

  $$
  \text{shell} = \max(|x|,\ |y|,\ |z|)
  $$

  where $x, y, z$ are the target coords. `world_type` is `"Genesis"` for (0,0,0) else `"Cardinal"`; `world_name` is `"World (x,y,z)"` (`lib.rs:6305-6307`). These differ from `init_worlds`, which uses `"Core"`/`"Prime"` and names like `"North Prime"` (`lib.rs:1497-1524`).
- **[untested]** Then calls `spawn_spires_for_world` (`lib.rs:6172-6244`): 26 spheres + 26 tunnels, same names and colors as `spawn_all_26_spires`, but spheres at radius exactly 300 with no +10 height. Looks wrong: `spawn_all_26_spires` puts spheres at 310 (`lib.rs:4690-4705`). Both radii stay under `MAX_NEIGHBOR_DISTANCE` for the same links.
- **[untested]** Then `spawn_circuits_for_world` (`lib.rs:6247-6265`): 6 cardinal circuits, `"Basic"`, 1 qubit, 8 sources per emission, every 10000 ms. Same values as `spawn_6_cardinal_circuits` (`lib.rs:4609-4621`), but without the sphere-exists check.
- **[untested]** No caller. Nothing in the server, Unity or the bot calls it. The bot autogen has the binding; Unity's does not.

## 6. Worlds that exist at start

- **[verified]** `init_worlds` (`lib.rs:1493-1532`) runs from `create_player` when no (0,0,0) world exists (`lib.rs:1204-1208`). It creates 7 rows: Genesis (0,0,0) shell 0, and the six face neighbours (±1 on one axis) at shell 1.
- **[verified]** `__init__` (`lib.rs:6337-6353`) creates spires and circuits for (0,0,0) only.
- **[verified]** The six shell-1 worlds therefore exist with no spheres, no tunnels and no circuits.

## 7. Client-side travel flow (Unity)

- **[untested]** The whole Unity flow below: Unity was not run in the February sessions and `.claude/current-session-status.md:3-6` marks world travel as in progress.

### 7.1 Trigger attachment

- **[untested]** `EnergySpireManager.CreateTunnelVisualization` adds a `TunnelTravelTrigger` to every tunnel GameObject and calls `Initialize(tunnel)` (`SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs:334-335`). Tunnels are placed at the cardinal position plus 20 along the normal (`EnergySpireManager.cs:28`, `324-326`).
- **[untested]** `UpdateTunnelVisualization` forwards every row update to `UpdateTunnelData` (`EnergySpireManager.cs:403-407`).
- **[untested]** `UpdateTunnelData` copies `tunnel_status` and, only when `ConnectedToWorld` has a value, the connected world (`TunnelTravelTrigger.cs:71-86`). When the server clears `connected_to_world`, the trigger keeps the old value.

### 7.2 Order of operations

1. **[untested]** Trigger: `SphereCollider` radius 10, trigger mode, plus a kinematic, gravity-free `Rigidbody` (`TunnelTravelTrigger.cs:15`, `49-65`). `OnTriggerEnter` reacts to any collider with an enabled `PlayerController` (`TunnelTravelTrigger.cs:108-127`). `IsLocalPlayer` does not check identity; it assumes any enabled `PlayerController` is the local player (`TunnelTravelTrigger.cs:209-219`).
2. **[untested]** With `requireKeyPress = false` (default, `TunnelTravelTrigger.cs:16`) it calls `TryTravel` on enter when `tunnelStatus == "Active"`. With key press enabled, key `E` while in range (`TunnelTravelTrigger.cs:99-105`).
3. **[untested]** `TryTravel` (`TunnelTravelTrigger.cs:149-207`): 2 s cooldown (`cooldownSeconds`, line 18, check at 152). Requires Active. If the stored connected world is (0,0,0) and the player is already in (0,0,0), it stops (`TunnelTravelTrigger.cs:168-179`).
   - Looks wrong: an Active tunnel with `connected_to_world = None` leaves the trigger's world at its default (0,0,0). From any non-Genesis world that sends the player to Genesis.
   - Looks wrong: the trigger does not check that the tunnel is on the player's current world.
4. **[untested]** Calls `conn.Reducer.TravelToWorld(connectedWorld)` (`TunnelTravelTrigger.cs:190`). It does not wait for the result.
5. **[untested]** Immediately calls `GameData.Instance.SetCurrentWorldCoords(connectedWorld)` (`TunnelTravelTrigger.cs:193`), a client-side prediction.
6. **[untested]** `GameData.SetCurrentWorldCoords` (`SYSTEM-client-3d/Assets/Scripts/Core/GameData.cs:88-120`) returns if unchanged; otherwise stores the coords and calls `SceneTransitionManager.Instance.OnPlayerWorldChanged` inside a try/catch. If the manager does not exist yet the change is silently not forwarded.
7. **[untested]** `SceneTransitionManager.OnPlayerWorldChanged` (`SYSTEM-client-3d/Assets/Scripts/Game/SceneTransitionManager.cs:398-441`) updates its own coords and only starts a scene transition when the expected scene differs from the active one. Both `centerWorldSceneName` and `worldSceneName` are `"WorldScene"` (`SceneTransitionManager.cs:19`, `22`), so world-to-world travel never loads a scene.
8. **[broken]** `TryTravel` then publishes `WorldTransitionStartedEvent` with `FromWorld` read from `GameData` AFTER step 5 overwrote it, so `FromWorld == ToWorld` (`TunnelTravelTrigger.cs:196-200`). Today only log lines read `FromWorld` (`SYSTEM-client-3d/Assets/Scripts/Game/WorldManager.cs:273`, `Circuits/CircuitVisualizationManager.cs:716`).
9. **[untested]** `WorldManager.OnWorldTransitionStartedEvent` (`WorldManager.cs:270-282`, subscribed at 164) calls `LoadWorld(evt.ToWorld)` unless a scene transition is running (it never is here).
10. **[untested]** `WorldManager.LoadWorld` (`WorldManager.cs:399-447`): no-op if already in that world; else unload the current world, set coords, create the world surface first, load world data, ask `PlayerTracker` to replay join events, fire `OnWorldLoaded`, set state `InGame`.
11. **[untested]** Fallback handshake: `WorldManager.Start` loads `GameData.CurrentWorldCoords` if it differs from its own (`WorldManager.cs:172-188`), for the case where a scene reload happened after `GameData` was set.
12. **[untested]** Other `WorldTransitionStartedEvent` listeners: `WavePacketSourceManager` destroys all source objects (`SYSTEM-client-3d/Assets/Scripts/Game/WavePacketSourceManager.cs:182-194`); `StorageDeviceManager` destroys all device objects (`SYSTEM-client-3d/Assets/Scripts/Game/StorageDeviceManager.cs:122-133`); `CircuitVisualizationManager` and `NeighborWorldRenderer` also listen.
    - Looks wrong: nothing reloads sources, devices or spires for the new world. `SpacetimeDBEventBridge` only loads them on scene load (`SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs:142-146`), first player check (`SpacetimeDBEventBridge.cs:178-204`, runs once) or a matching `World` insert (`SpacetimeDBEventBridge.cs:467-482`). None of these fire on tunnel travel.
    - Looks wrong: `EnergySpireManager` does not listen for the event, so the old world's tunnels (with live triggers) stay in the scene.

### 7.3 No confirmation or rollback

- **[broken]** The client switches worlds before the server answers. If `travel_to_world` fails (target world missing, `lib.rs:1413-1417`) nothing undoes the switch. There is no reducer-result handler in `TunnelTravelTrigger`. The client stays in the wrong world until some later `Player` update happens to reconcile it.

## 8. Bot side

- **[verified]** `TickAssessWorld` (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:478-499`) loops over EVERY `QuantumTunnel` row the bot can see (all worlds) and calls `ActivateTunnel` for each with `RingCharge >= TunnelActivationThreshold` (100, `SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs:65`) and status `"Charging"`. This produced the verified (0,0,0) to (0,1,0) connection.
- **[verified]** It runs on every tick of the state for about 1 s before going to `FindOrb`, so the same tunnel can be sent several activation calls; later ones fail server-side once the status is Active.
- **[untested]** An edge or vertex tunnel at 100 would be sent `ActivateTunnel` on every AssessWorld visit and fail every time (direction not in `direction_to_offset`).
- **[verified]** The bot never calls `TravelToWorld` or `CheckAndSpawnWorld`. It stays on its world.

## 9. Why world growth is blocked

Step by step:

1. **[verified]** Only 7 worlds exist: Genesis and its six face neighbours (section 6).
2. **[broken]** The six neighbours have no spires, tunnels or circuits. So no packets can be routed there (`find_nearest_spire` fails), no tunnels there can charge, and no sources spawn there. Nothing ever adds them: `check_and_spawn_world` returns early for existing worlds (`lib.rs:6281-6284`), and `__init__` only seeds (0,0,0).
3. **[verified]** `activate_tunnel` sets `connected_to_world` only when the neighbour world already exists (`lib.rs:6092-6097`). From Genesis that is always true, so Genesis cardinal tunnels can connect, as verified for North.
4. **[broken]** For a missing neighbour, `activate_tunnel` stores `None`. `check_and_spawn_world` needs an Active tunnel with `connected_to_world == Some(target)` (`lib.rs:6291`). `activate_tunnel` is the only code that sets that field, and it never sets it to a missing world. The condition can never be true.
5. **[broken]** Nothing calls `check_and_spawn_world` anyway (section 5).
6. **[broken]** Missing neighbours only exist beyond shell 1, which needs tunnels on shell-1 worlds, which have none (step 2). So growth fails at two independent points.
7. **[broken]** Travel bypasses tunnels entirely: `travel_to_world` checks only that the world exists (section 4), and lands the player at a 10000-unit offset position.
8. **[untested]** Only the 6 cardinal tunnels per world can ever activate (section 2). The 20 edge and vertex tunnels have no target world defined.

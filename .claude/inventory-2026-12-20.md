# SYSTEM repo inventory, 2026-12-20

Read-only inventory taken before an upgrade and refactor. SYSTEM is a multiplayer wave-packet mining game: a Unity client, a .NET headless bot client, and an authoritative Rust module on SpacetimeDB. Repo root is `h:\SpaceTime\SYSTEM`; paths below are relative to it unless absolute. Nothing was built, published or called. Line numbers refer to the working tree on this date, including uncommitted changes.

Secrets were found in tracked files (section 2.4). Their values are deliberately not reproduced here.

## 1. Versions

| Component | Version | Source |
|---|---|---|
| Unity editor | 6000.1.5f1 (923722cbbcfc) | `SYSTEM-client-3d/ProjectSettings/ProjectVersion.txt` |
| SpacetimeDB Unity SDK | 1.1.5, commit `f1c584d68a89638ef3df794eceb4974a86880e4c` | Git URL **with no tag** in `SYSTEM-client-3d/Packages/manifest.json:3`; commit from `packages-lock.json` (tracked); version from `package.json` in `Library/PackageCache` |
| URP | 17.1.0 | `Packages/manifest.json` |
| Input System | 1.14.0 | `Packages/manifest.json` |
| Cinemachine | 3.1.4 (CLAUDE.md says both that it is used and that it is not) | `Packages/manifest.json` |
| Other notable packages | AI Navigation 2.0.7, Post Processing 3.4.0, Timeline 1.8.7, UGUI 2.0.0, Visual Scripting 1.9.7, Test Framework 1.5.1, Multiplayer Center 1.0.0 | `Packages/manifest.json` |
| `spacetimedb` crate | `"1.1.2"` requested, 1.1.2 resolved | `SYSTEM-server/Cargo.toml:12`, `SYSTEM-server/Cargo.lock` |
| Rust toolchain | Not pinned (no `rust-toolchain` file). Installed: rustc 1.87.0, cargo 1.87.0. Target `wasm32-unknown-unknown` | `SYSTEM-server/.cargo/config.toml`, CLI |
| Headless target framework | net8.0 | `SYSTEM-headless-client/SYSTEM.HeadlessClient.csproj:4` |
| Headless SpacetimeDB SDK | `SpacetimeDB.ClientSDK` 1.1.1 requested and resolved (`BSATN.Runtime` 1.1.1) | `.csproj:13`, `obj/project.assets.json` |
| Other headless packages | AWSSDK.BedrockRuntime 4.0.14.3, TwitchLib 3.5.3, Discord.Net 3.14.1, Microsoft.Extensions.Configuration 8.0.0 | `.csproj` |
| `spacetime` CLI | 1.1.2 (commit b5a698fc) | `spacetime --version` |
| `dotnet` CLI | 9.0.103 | `dotnet --version` |

**MISMATCH.** The CLI and Rust crate are both 1.1.2. The Unity SDK is 1.1.5 and the headless SDK is 1.1.1. The comment at `.csproj:11` says the headless version matches Unity; it does not. All are in the 1.1 line, and this inventory did not test whether the differences cause failures.

Two further version risks:
- The Unity SDK URL has no tag. Only `packages-lock.json` holds it at 1.1.5; updating the package or losing the lock file would fetch whatever is on the default branch.
- `SYSTEM-server/Cargo.lock` is ignored (`SYSTEM-server/.gitignore:8`) and untracked. `"1.1.2"` in Cargo.toml permits any later 1.x, so a fresh clone can resolve a different crate version.

CLAUDE.md:92 and README.md:40, 50, 76 and 86 say Unity 2022.3 LTS. The project is on Unity 6.

## 2. Git state

### 2.1 Branch and status

- Branch `main`, 6 commits ahead of `origin/main` as last fetched (no fetch was run).
- Last commit: `9dc3113`, 2026-02-21 14:38:47 -0500, "Verify full game loop with automaton FSM".
- **Tags: none.**
- Seven tracked files modified, about 322 insertions and 14 deletions:
  - `.claude/current-session-status.md`, `.claude/settings.local.json`
  - `SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs`, `.../Game/WorldManager.cs`
  - `SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs`, `AutomatonRunner.cs`, `AutomatonState.cs`
- Five untracked files:
  - `SYSTEM-client-3d/Assets/Scripts/Game/NeighborWorldRenderer.cs` and `TunnelTravelTrigger.cs`. Neither has a Unity `.meta` file, which suggests the editor has not imported them since they were written.
  - `SYSTEM-headless-client/.token-bot1`, `.token-bot2`, `.token-bot3`. These are SpacetimeDB identity tokens and are **not ignored**, so `git add .` would commit them.

The modified and untracked code is the unfinished world-travel feature. `EnergySpireManager.cs:334` adds `TunnelTravelTrigger` to tunnels.

### 2.2 Tracked backup files: 23

| Bytes | Path |
|---:|---|
| 7,201 | `.claude/debug-commands-reference.md.bak` |
| 53,685 | `CLAUDE.md.backup` |
| 31,270 | `CLAUDE.md.bak` |
| 30,559 | `SYSTEM-client-3d/Assets/Scripts/Core/GameEventBus.cs.backup` |
| 27,930 | `SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs.backup` |
| 3,155 | `SYSTEM-client-3d/Assets/Scripts/Debug/CursorController.cs.bak` |
| 6,075 | `SYSTEM-client-3d/Assets/Scripts/Debug/SystemDebug.cs.backup` |
| 16,555 | `SYSTEM-client-3d/Assets/Scripts/Game/CameraManager.cs.bak` |
| 15,110 | `SYSTEM-client-3d/Assets/Scripts/Game/OrbVisualizationManager.cs.backup` |
| 8,791 | `SYSTEM-client-3d/Assets/Scripts/Game/WavePacketVisual.cs.bak` |
| 10,618 | `SYSTEM-client-3d/Assets/Scripts/UI/CrystalMiningWindow.cs.backup` |
| 8,187 | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/WavePacketDisplay.cs.backup` |
| 6,389 | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/WavePacketDisplay.cs.bak` |
| 8,976 | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/WavePacketRenderer.cs.backup` |
| 41,184 | `SYSTEM-client-3d/Assets/Scripts/WavePacketMiningSystem.cs.bak` |
| 146,268 | `SYSTEM-server/src/lib.rs.backup` |
| 163,442 | `SYSTEM-server/src/lib.rs.before_batching` |
| 132,118 | `SYSTEM-server/src/lib.rs.before_fix` |
| 162,438 | `SYSTEM-server/src/lib.rs.before_game_loop_fix` |
| 186,364 | `SYSTEM-server/src/lib.rs.before_movement` |
| 185,682 | `SYSTEM-server/src/lib.rs.before_source_rename` |
| 121,630 | `SYSTEM-server/src/lib.rs.original` |
| 174,775 | `SYSTEM-server/src/lib.rs.working_backup` |

### 2.3 `.gitignore` coverage

None of the listed patterns is covered by any of the four `.gitignore` files (root, Unity client, headless client, server). Confirmed with `git check-ignore`.

### 2.4 Secrets in tracked files

- Four tracked files each contain a different plaintext Twitch OAuth token: `SYSTEM-headless-client/appsettings.json:26`, and line 10 of `appsettings.Development.json`, `appsettings.Test.json` and `appsettings.Production.json`. All four are also on `origin/main`. Whether they are still valid was not tested.
- `SYSTEM-headless-client/appsettings.local.json` holds a Discord bot token. It is ignored and has never been committed.
- Removing the tokens from current files does not remove them from history. They need revoking.

---

## 3. Server (`h:\SpaceTime\SYSTEM\SYSTEM-server\src\lib.rs`)

### 3.1 Size and counts

| Metric | Value |
|---|---|
| Total lines in `lib.rs` | **6,354** |
| Tables (`#[spacetimedb::table]`) | **21** |
| Reducers (`#[spacetimedb::reducer]`, incl. lifecycle/scheduled) | **58** (55 ordinary + `__init__` (init), `__identity_disconnected__` (client_disconnected), `game_loop` (scheduled)) |

Other files in `src/`: `math.rs` (119 lines) and `create_storage_device_enhanced.rs` (71 lines) exist but there is **no `mod` declaration for either in `lib.rs`**, so neither is compiled into the module (dead files). `patch1.txt` and 8 `lib.rs.*` backup files also sit in `src/` (listed in the Git-state section of the main report).

Tables (attribute line numbers): account 415, player_session 429, session_result 446, player 459, logged_out_player 477, player_inventory 496, world 513, world_circuit 525, energy_spire 543, distribution_sphere 559, quantum_tunnel 577, storage_device 595, packet_transfer 612, wave_packet_source 693, player_crystal 716, wave_packet_extraction 727, mining_session 756, broadcast_message 777, game_loop_schedule 4782 (scheduled(game_loop)), game_tick_counter 4792, player_chat_message 5875.

### 3.2 Every reducer with line number (of the `pub fn`)

| # | Reducer | Line | Notes |
|---|---|---|---|
| 1 | `register_account` | 816 | |
| 2 | `login` | 872 | |
| 3 | `login_with_session` | 1001 | |
| 4 | `restore_session` | 1018 | |
| 5 | `logout` | 1095 | |
| 6 | `cleanup_expired_sessions` | 1120 | |
| 7 | `create_player` | 1195 | |
| 8 | `update_player_position` | 1350 | |
| 9 | `travel_to_world` | 1387 | |
| 10 | `choose_crystal` | 1451 | |
| 11 | `__identity_disconnected__` | 1540 | lifecycle (client_disconnected) |
| 12 | `disconnect` | 1612 | |
| 13 | `tick` | 1674 | legacy manual tick |
| 14 | `emit_wave_packet_source` | 1818 | |
| 15 | `debug_give_crystal` | 2014 | debug |
| 16 | `debug_mining_status` | 2058 | debug |
| 17 | `debug_list_extractions` | 2092 | debug |
| 18 | `debug_reset_spawn_position` | 2128 | debug |
| 19 | `debug_test_spawn_positions` | 2168 | debug |
| 20 | `debug_test_tunnel_charging` | 2216 | debug — in NEITHER autogen copy (see §4) |
| 21 | `debug_validate_all_players` | 2254 | debug |
| 22 | `spawn_test_orb` | 2345 | debug |
| 23 | `spawn_mixed_orb` | 2419 | debug |
| 24 | `spawn_full_spectrum_orb` | 2514 | debug |
| 25 | `spawn_debug_orbs` | 2645 | debug |
| 26 | `start_mining_v2` | 2847 | |
| 27 | `extract_packets_v2` | 2932 | |
| 28 | `capture_extracted_packet_v2` | 3133 | |
| 29 | `stop_mining_v2` | 3227 | |
| 30 | `cleanup_my_mining_sessions` | 3280 | |
| 31 | `clear_all_sources` | 3322 | debug/admin |
| 32 | `clear_all_storage_devices` | 3341 | debug/admin |
| 33 | `set_orb_packets` | 3360 | debug |
| 34 | `list_active_mining` | 3393 | debug |
| 35 | `initialize_player_inventory` | 3532 | |
| 36 | `ensure_player_inventory` | 3564 | |
| 37 | `debug_add_test_packets` | 3592 | debug |
| 38 | `initiate_transfer` | 3775 | |
| 39 | `complete_transfer` | 3927 | legacy transfer path |
| 40 | `tick_player_transfers` | 4024 | legacy transfer path |
| 41 | `world_sphere_pulse` | 4113 | legacy transfer path |
| 42 | `add_test_inventory` | 4251 | debug |
| 43 | `create_storage_device` | 4357 | |
| 44 | `create_energy_spire` | 4395 | setup |
| 45 | `spawn_main_spires` | 4474 | setup |
| 46 | `spawn_circuit_at_spire` | 4528 | setup |
| 47 | `spawn_6_cardinal_circuits` | 4576 | setup (called by `__init__`) |
| 48 | `spawn_all_26_spires` | 4640 | setup (called by `__init__`) |
| 49 | `debug_create_storage_device` | 4743 | debug |
| 50 | `game_loop` | 4806 | **scheduled** (game_loop_schedule, 100 ms) |
| 51 | `start_game_loop` | 4856 | called by `__init__` |
| 52 | `stop_game_loop` | 4874 | |
| 53 | `broadcast_chat_message` | 5823 | |
| 54 | `send_player_chat` | 5893 | |
| 55 | `claim_mining_session_packets` | 5952 | |
| 56 | `activate_tunnel` | 6056 | |
| 57 | `check_and_spawn_world` | 6270 | |
| 58 | `__init__` | 6338 | lifecycle (init) |

### 3.3 Call graph from `game_loop` (line 4806)

`game_loop` is driven by the scheduled table `game_loop_schedule` at 10 Hz (100 ms), installed by `start_game_loop` (4856), which `__init__` (6338) calls on fresh deploy. Tick cadence gates each branch:

```
game_loop (4806)                                    [every 100ms tick]
├─ game_tick_counter read/increment (inline, 4808-4825)
├─ process_packet_transfers (4889)                  [EVERY tick — arrivals]
│   │  dispatches on transfer.current_leg_type:
│   ├─ "ObjectToSphere"  → process_object_to_sphere_arrival (4926)
│   │     └─ add_to_buffer (5478)   [+ inline tunnel-charge block]
│   ├─ "SphereToSphere"  → process_sphere_to_sphere_arrival (4980)
│   │     └─ add_to_buffer (5478)   [+ inline tunnel-charge block]
│   └─ "SphereToObject"  → process_sphere_to_object_arrival (5039)
│         └─ add_to_buffer (5478)   [StorageDevice only; Player/Miner are TODO stubs]
├─ process_source_movement (5689)                   [EVERY tick — source FSM]
│   ├─ SOURCE_STATE_MOVING_H   → process_horizontal_movement (5721)
│   │     └─ rotate_vector (5705)  [Rodrigues rotation]
│   ├─ SOURCE_STATE_ARRIVED_H0 → start_rising (5774)
│   └─ SOURCE_STATE_RISING     → process_vertical_movement (5790)
├─ two_second_pulse (5093)                          [every 20 ticks = 2s — departures]
│   ├─ depart_object_to_sphere (5280)      [for "PendingAtObject"; 1 per source/pulse]
│   │     ├─ get_object_position (5453)
│   │     ├─ calculate_distance (5413)
│   │     └─ calculate_travel_time (5422)
│   └─ depart_sphere_to_object (5320)      [for "ArrivedAtSphere" at last sphere]
│         ├─ get_object_position (5453)
│         ├─ calculate_distance (5413)
│         └─ calculate_travel_time (5422)
├─ ten_second_pulse (5211)                          [every 100 ticks = 10s]
│   ├─ merge_sphere_transfers (5152)       [bundles transfers sharing (sphere, next-hop)]
│   ├─ depart_sphere_to_sphere (5362)
│   │     ├─ calculate_distance (5413)
│   │     └─ calculate_travel_time (5422)
│   ├─ process_circuit_emission (1717)     [per WorldCircuit on its emission interval]
│   │     ├─ get_cardinal_position (4433)
│   │     ├─ get_direction_frequency (5571)
│   │     ├─ get_tangent_direction (5500)
│   │     ├─ rotate_around_normal (5525)
│   │     ├─ travel_on_sphere_surface (5542)
│   │     ├─ closest_cardinal_direction (5592)
│   │     └─ create_mixed_composition (5648)
│   └─ process_orb_dissipation (1889)      [50% chance −1 packet per source / 10s]
├─ cleanup_expired_broadcast_messages (5855)        [every 100 ticks]
├─ cleanup_expired_player_chat_messages (5928)      [every 100 ticks]
└─ process_tunnel_decay (6116)                      [every 3000 ticks = 5 min]
```

Reducers that `game_loop` calls: **none** — it calls only plain helper functions. Conversely, the legacy reducers `tick` (1674), `tick_player_transfers` (4024), `world_sphere_pulse` (4113), and `complete_transfer` (3927) are NOT reachable from `game_loop`; they are a parallel, older pipeline (see 3.4).

### 3.4 Duplicated logic

All four functions below (plus `complete_transfer`) implement overlapping pieces of "move a packet transfer along its route". There are effectively **two coexisting transfer pipelines**:

- **Legacy pipeline** driven by the transfer's `state` string (`"PlayerPulse"` → `"InTransit"` → `"Completed"`): `tick_player_transfers`, `world_sphere_pulse`, `complete_transfer`. Nothing calls these anymore (no client call sites, not called by `game_loop`).
- **Current pipeline** driven by `current_leg_type` (`"PendingAtObject"` → `"ObjectToSphere"` → `"ArrivedAtSphere"` → `"SphereToSphere"`/`"SphereToObject"` → `"Completed"`): the `process_*_arrival` / `depart_*` / pulse functions called from `game_loop`.

Per-function summary:

| Function (line) | What it does | Overlap with the others |
|---|---|---|
| `tick_player_transfers` (4024) | For every transfer in `"PlayerPulse"` state older than 2 s: merges `transfer.composition` into the first route sphere's `transit_buffer` (inline frequency-merge loop), bumps `packets_routed`/`last_packet_time`, charges the matching quantum tunnel +1.0 (cap 100, `Inactive`→`Charging` **only if charge ≥ 100**), advances `current_leg`, sets state `"InTransit"`. | Inline duplicate of `add_to_buffer`; duplicate sphere-stat update; duplicate tunnel-charge block; duplicate delete+re-insert row pattern. Functionally the same job as `depart_object_to_sphere` + `process_object_to_sphere_arrival` combined. |
| `world_sphere_pulse` (4113) | For every `"InTransit"` transfer whose player is in the given world: if at final leg, merges composition into storage device `stored_composition` (inline merge loop) and marks transfer `"Completed"`; otherwise merges composition into next sphere's `transit_buffer` (second inline merge loop), bumps sphere stats, charges tunnel (+1.0, ≥100 gate), advances leg. | Contains BOTH the sphere-arrival logic of `process_object_to_sphere_arrival`/`process_sphere_to_sphere_arrival` AND the storage-delivery logic of `process_sphere_to_object_arrival`, all re-implemented inline. Two more copies of the frequency-merge loop and another copy of the tunnel-charge block. |
| `process_object_to_sphere_arrival` (4926) | On predicted arrival of leg 0: `add_to_buffer` into sphere `transit_buffer`, bump `packets_routed`/`last_packet_time`, charge tunnel +1.0 (cap 100, `Inactive`→`Charging` **unconditionally**, no ≥100 gate), set `current_leg_type = "ArrivedAtSphere"`, clear `predicted_arrival_time`. | Body is **near-identical to `process_sphere_to_sphere_arrival`** — the only real differences are the route index used (`route_spire_ids[0]` vs `route_spire_ids[current_leg]`, plus a bounds check) and log text. Shares tunnel-charge and sphere-stat blocks with all of the above. |
| `process_sphere_to_sphere_arrival` (4980) | Same as above for an intermediate hop: resolve sphere at `route_spire_ids[current_leg]`, `add_to_buffer`, bump stats, charge tunnel (same unconditional `Inactive`→`Charging`), mark `"ArrivedAtSphere"`. | ~55 lines, ~50 of which are copy-paste of `process_object_to_sphere_arrival`. |

Also overlapping: `complete_transfer` (3927, client-callable legacy) replays the whole route at once — per-sphere `packets_routed` bump + tunnel charge (+1.0, ≥100 gate) in a loop, then a fourth inline copy of the frequency-merge loop into storage `stored_composition`, then marks completed. And `process_sphere_to_object_arrival` (5039) is the current-pipeline version of that final delivery (using `add_to_buffer`).

Concrete duplicated blocks and counts:

1. **Frequency-merge loop** (`(existing.frequency - sample.frequency).abs() < 0.01` then `count +=` else push): 5 copies — inline in `tick_player_transfers` (4053–4066), twice in `world_sphere_pulse` (4148–4160, 4189–4201), inline in `complete_transfer` (3988–4000), and as the helper `add_to_buffer` (5478) used by the three arrival handlers.
2. **Tunnel-charging block** (find tunnel by `world_coords` + `cardinal_direction`, `ring_charge = (x + 1.0).min(100.0)`, status bump, delete+insert): 5 copies — `complete_transfer` 3956–3973, `tick_player_transfers` 4074–4091, `world_sphere_pulse` 4209–4226, `process_object_to_sphere_arrival` 4946–4963, `process_sphere_to_sphere_arrival` 5005–5022. A sixth copy is in `debug_test_tunnel_charging` (2236-2248). **Inconsistency:** the legacy three transition `Inactive`→`Charging` only when `ring_charge >= 100.0`; the two arrival handlers transition on ANY charge while `Inactive`. Related to commit `62bae4e` "Fix tunnel charging pipeline - add to actual arrival handlers".
3. **Sphere stat update** (`packets_routed += packet_count`, `last_packet_time = now`, delete+insert sphere): same 5 places.
4. **Storage delivery + mark completed**: 3 copies — `world_sphere_pulse` (final-leg branch), `complete_transfer`, `process_sphere_to_object_arrival`.
5. **Row update via `delete(old)` + `insert(new)`** instead of a single update call: pervasive in all of the above (and most of the file).

### 3.5 Reducers no client calls

Method: every actual call site in both clients was enumerated with `grep -rnoE "Reducers?\.[A-Za-z0-9]+\("` over `SYSTEM-client-3d/Assets/Scripts` (excluding `Assets/Scripts/autogen`) and `SYSTEM-headless-client/src`. (A plain name-grep was done first; generic names like `Tick`, `Disconnect`, `Login`, `CompleteTransfer` produced false positives — e.g. headless `AutomatonState.CompleteTransfer` is an FSM state, not a reducer call — so the `Reducer(s).Name(` pattern is authoritative.)

**Called by at least one client (20):**
- Both clients: `register_account`, `create_player`, `update_player_position`, `start_mining_v2`, `extract_packets_v2`, `capture_extracted_packet_v2`, `stop_mining_v2`, `initiate_transfer`, `create_storage_device`
- Unity only: `login_with_session`, `logout`, `travel_to_world` (new `TunnelTravelTrigger.cs:190`), `debug_reset_spawn_position`, `cleanup_my_mining_sessions`, `ensure_player_inventory`, `send_player_chat`
- Headless only: `login`, `broadcast_chat_message`, `claim_mining_session_packets`, `activate_tunnel`

(Note: `MiningManager.cs:1152` contains a commented-out `// [DEPRECATED] conn.Reducers.ExtractWavePacket();` — that reducer no longer exists on the server; not counted.)

**Lifecycle / scheduled (clients never call directly, by design):**
- `__init__` (6338) — init; calls `spawn_all_26_spires`, `spawn_6_cardinal_circuits`, `start_game_loop`
- `__identity_disconnected__` (1540) — client_disconnected
- `game_loop` (4806) — scheduled at 100 ms via `game_loop_schedule`

**Uncalled debug/test reducers (17):** Many are invoked from the CLI (`spacetime call`) per docs/scripts — marked (CLI).
`debug_give_crystal` (CLI), `debug_mining_status` (CLI), `debug_list_extractions` (CLI), `debug_test_spawn_positions` (CLI), `debug_test_tunnel_charging` (CLI), `debug_validate_all_players` (CLI), `spawn_test_orb` (CLI), `spawn_mixed_orb` (CLI), `spawn_full_spectrum_orb`, `spawn_debug_orbs` (CLI), `clear_all_sources`¹, `clear_all_storage_devices` (CLI), `set_orb_packets` (CLI), `list_active_mining` (CLI), `debug_add_test_packets`, `add_test_inventory`, `debug_create_storage_device`.

¹ Docs/CLAUDE.md still say `spacetime call system clear_all_orbs` — that name no longer exists; the reducer is now `clear_all_sources`. Doc-referenced reducers that no longer exist on the server at all: `clear_all_orbs`, `debug_wave_packet_status`, `debug_quanta_status`, `debug_test_quanta_emission` (printed by `rebuild.ps1` itself!), `debug_list_circuits`, `debug_set_circuit_energy`, `debug_test_circuit_visual`.

**Uncalled non-debug reducers (18):**
- `restore_session` (1018)
- `cleanup_expired_sessions` (1120) — (CLI per `.claude` docs). Its only internal caller is `tick` (line 1687), which nothing calls, so **expired sessions are not cleaned up automatically**
- `choose_crystal` (1451) — no `Reducer.ChooseCrystal(` call site in either client
- `disconnect` (1612)
- `tick` (1674) — legacy manual tick. `game_loop` took over its circuit emission and dissipation, but not its hourly `cleanup_expired_sessions` or its `cleanup_old_extractions` call
- `emit_wave_packet_source` (1818)
- `complete_transfer` (3927) — legacy transfer pipeline
- `tick_player_transfers` (4024) — legacy transfer pipeline
- `world_sphere_pulse` (4113) — legacy transfer pipeline
- `initialize_player_inventory` (3532) — (CLI per docs)
- `create_energy_spire` (4395)
- `spawn_main_spires` (4474) — (CLI per docs)
- `spawn_circuit_at_spire` (4528) — (CLI per docs)
- `spawn_6_cardinal_circuits` (4576) — called internally by `__init__` only
- `spawn_all_26_spires` (4640) — called internally by `__init__` only
- `stop_game_loop` (4874) / `start_game_loop` (4856) — `start_game_loop` called by `__init__`; neither called by clients
- `check_and_spawn_world` (6270) — nothing calls it (candidate caller would be the new world-travel flow; `TunnelTravelTrigger` calls `travel_to_world` instead)

### 3.6 TODO / FIXME

- `lib.rs`: **3 TODO, 0 FIXME** — lines 5060 ("Implement player inventory delivery when ready"), 5064 ("Implement miner delivery when ready"), 5470 ("Add miner position lookup when implemented").
- `math.rs`, `create_storage_device_enhanced.rs`: 0 each (and both are not compiled — no `mod` declaration).
- Backup files (`lib.rs.backup`, `.before_*`, `.original`, `.working_backup`) contain 17 more TODO hits; not counted as active code.

### 3.7 Incidental finding: world growth is blocked

- `init_worlds` (1493, called from `create_player`'s path at 1207) creates seven world rows: (0,0,0) and its six face neighbours. `__init__` creates spires and circuits only for (0,0,0).
- `activate_tunnel` (6056) sets `connected_to_world` only if the adjacent world **already exists** (6092-6097); otherwise it stores `None`.
- `check_and_spawn_world` (6270) creates a missing world only if an active tunnel already has `connected_to_world == target` (6291). For a missing world that value is always `None`, so the condition cannot be met through `activate_tunnel`, the only code that sets it. Nothing calls this reducer anyway.
- It also returns early when the world row exists, so it never adds spires or circuits to the six pre-created neighbours. They stay without them unless `spawn_all_26_spires` and `spawn_6_cardinal_circuits` are run for those coordinates by hand.
- `travel_to_world` (1387) checks only that the target world exists. It does not check for an active tunnel or the player's distance to one, so any client can travel to any existing world.

---

## 4. Autogen

### 4.1 Locations

| Client | Autogen path |
|---|---|
| Unity | `h:\SpaceTime\SYSTEM\SYSTEM-client-3d\Assets\Scripts\autogen\` (subfolders `Reducers/`, `Tables/`, `Types/` + `SpacetimeDBClient.g.cs`) |
| Headless | `h:\SpaceTime\SYSTEM\SYSTEM-headless-client\autogen\` (same structure; sits beside `src/`, picked up by the SDK-style csproj's default glob; it even contains Unity `.meta` files, indicating it was copied from the Unity folder at some point) |

### 4.2 Regeneration commands

- **Unity** — `SYSTEM-server\rebuild.ps1` step 2 (also in `rebuild-clean.ps1:47`, `republish.ps1:30`, and CLAUDE.md):
  ```powershell
  spacetime generate --lang cs --out-dir ../SYSTEM-client-3d/Assets/scripts/autogen
  ```
  `Scripts\deploy-spacetimedb.ps1:179` and `Scripts\deploy-spacetimedb.sh:241` use the same command with `Assets/Scripts/autogen` (capital S — same folder on Windows's case-insensitive filesystem, but would diverge on Linux/macOS).
- **Headless** — no script exists. The only documented procedure is `SYSTEM-headless-client\Documentation\Claude_Code_Prompt__Headless_Client_Phase1.md:74-83`:
  ```bash
  # from SYSTEM-server:
  spacetime generate --lang cs --out-dir ../SYSTEM-headless-client/autogen
  # OR copy from Unity:
  cp -r SYSTEM-client-3d/Assets/Scripts/autogen/* SYSTEM-headless-client/autogen/
  ```
  So headless regeneration is manual; it is NOT part of `rebuild.ps1` or the deploy scripts — an easy way for the two copies to drift (and they have, see below).

### 4.3 Drift: autogen copies vs current `lib.rs`

Server has 57 generatable reducers (58 less the lifecycle `__init__`, which is not generated; `__identity_disconnected__` and `game_loop` ARE generated as `IdentityDisconnected.g.cs` / `GameLoop.g.cs`). Unity autogen has 53 reducer files; headless has 56 (53 + 3). `diff -rq` of the two trees shows the only differences are 3 reducer files plus `SpacetimeDBClient.g.cs`.

**Missing from the Unity copy (present on server):**
- `ActivateTunnel.g.cs` (`activate_tunnel`, lib.rs:6056)
- `CheckAndSpawnWorld.g.cs` (`check_and_spawn_world`, lib.rs:6270)
- `ClaimMiningSessionPackets.g.cs` (`claim_mining_session_packets`, lib.rs:5952)
- `DebugTestTunnelCharging.g.cs` (`debug_test_tunnel_charging`, lib.rs:2216)
- Unity's `SpacetimeDBClient.g.cs` correspondingly lacks these registrations (file differs from headless copy).
- Consequence: the Unity client **cannot call `activate_tunnel` or `check_and_spawn_world`** until bindings are regenerated — directly relevant to the in-progress tunnel-travel work (`TunnelTravelTrigger.cs` currently calls only `TravelToWorld`).

**Missing from the headless copy (present on server):**
- `DebugTestTunnelCharging.g.cs` only.

So: headless autogen is newer than Unity's (has the 3 tunnel/world reducers) but both predate `debug_test_tunnel_charging`.

**Present in a copy but no longer on the server:** none. All 53 Unity / 56 headless reducer files map to current server reducers; no stale reducer files.

**Tables:** both copies contain the identical 21 table files (`Account, BroadcastMessage, DistributionSphere, EnergySpire, GameLoopSchedule, GameTickCounter, LoggedOutPlayer, MiningSession, PacketTransfer, Player, PlayerChatMessage, PlayerCrystal, PlayerInventory, PlayerSession, QuantumTunnel, SessionResult, StorageDevice, WavePacketExtraction, WavePacketSource, World, WorldCircuit`), exactly matching the server's 21 tables. No missing and no stale tables in either copy. `Types/` folders are identical between the two copies. Field names and order in the generated types were also compared with the structs in `lib.rs` and match for all 21 tables and their nested types (field types were not compared). One server struct, `WavePacketSignature`, has no generated file in either copy.

---

## 5. Unity client (`h:\SpaceTime\SYSTEM\SYSTEM-client-3d`)

### 5.1 `.cs` file counts under `Assets\Scripts`

| Scope | Count |
|---|---|
| Total (including autogen) | **199** |
| Excluding `autogen` folder | **97** |
| Autogen folder only (`Assets\Scripts\autogen`) | **102** |

Note: the autogen folder is `Assets\Scripts\autogen` (lower-case `scripts` in CLAUDE.md; actual casing on disk is `Assets\Scripts\autogen`). Counts exclude `.cs.bak` / `.cs.backup` files (12 of those exist under `Assets\Scripts`, listed in 5.4).

### 5.2 Fifteen largest `.cs` files (excluding autogen), by line count

| Lines | File |
|---:|---|
| 1704 | `Assets\Scripts\MiningManager.cs` |
| 1081 | `Assets\Scripts\PlayerInputActions.cs` (generated by Unity Input System) |
| 943 | `Assets\Scripts\Game\WorldManager.cs` |
| 935 | `Assets\Scripts\Circuits\CircuitVisualizationManager.cs` |
| 932 | `Assets\Scripts\Core\GameEventBus.cs` |
| 918 | `Assets\Scripts\Core\SpacetimeDBEventBridge.cs` |
| 752 | `Assets\Scripts\Game\LoginUIController.cs` |
| 723 | `Assets\Scripts\Game\GameManager.cs` |
| 706 | `Assets\Scripts\Game\PlayerController.cs` |
| 685 | `Assets\Scripts\Circuits\QuantumTunnelRenderer.cs` |
| 670 | `Assets\Scripts\Circuits\RingAssemblyController.cs` |
| 664 | `Assets\Scripts\Game\TransferWindow.cs` |
| 610 | `Assets\Scripts\Circuits\DistributionSphere.cs` |
| 609 | `Assets\Scripts\Game\DistributionManager.cs` |
| 605 | `Assets\Scripts\Game\TransferManager.cs` |

(If autogen is included, `autogen\SpacetimeDBClient.g.cs` at 626 lines ranks 13th. Next: `WavePacketSourceManager.cs` 574, `ProceduralMeshCreator.cs` 571, `EnergySpireManager.cs` 571.)

### 5.3 Singleton classes (static `Instance` property/field)

| Class | File |
|---|---|
| `GameData` | `Assets\Scripts\Core\GameData.cs:10` |
| `GameEventBus` | `Assets\Scripts\Core\GameEventBus.cs:26-27` |
| `CameraManager` | `Assets\Scripts\Game\CameraManager.cs:35` |
| `DistributionManager` | `Assets\Scripts\Game\DistributionManager.cs:22-23` |
| `FrameTickManager` | `Assets\Scripts\Game\FrameTickManager.cs:14-15` |
| `GameManager` | `Assets\Scripts\Game\GameManager.cs:18-19` |
| `MiningVisualizationManager` | `Assets\Scripts\Game\MiningVisualizationManager.cs:14` |
| `SceneTransitionManager` | `Assets\Scripts\Game\SceneTransitionManager.cs:12` |
| `TransferManager` | `Assets\Scripts\Game\TransferManager.cs:22-23` |
| `MiningManager` | `Assets\Scripts\MiningManager.cs:17-18` |
| `SubscriptionOrchestrator` | `Assets\Scripts\SubscriptionOrchestrator.cs:15` |

Two more classes keep a private static `_instance` with no public accessor: `WebGLConsoleLogger` (`Debug\WebGLConsoleLogger.cs:48`) and `WebGLExceptionDebugger` (`Debug\WebGLExceptionDebugger.cs:21`).

Notable discrepancy: **`WorldManager` has NO static `Instance`** (verified by grep of `Game\WorldManager.cs`), although CLAUDE.md's "Singleton Pattern" section lists `WorldManager.Instance`. CLAUDE.md is stale here. (Backup copies `GameEventBus.cs.backup` and `CameraManager.cs.bak` also contain `Instance` but are not compiled.)

### 5.4 World-travel chain trace

Files read: `Assets\Scripts\Game\TunnelTravelTrigger.cs` (untracked, new), `Assets\Scripts\Core\GameData.cs`, `Assets\Scripts\Game\SceneTransitionManager.cs`, `Assets\Scripts\Game\WorldManager.cs`.

**Order of operations:**

1. **`TunnelTravelTrigger` (trigger)** — attached to active quantum-tunnel GameObjects (`[RequireComponent(SphereCollider)]`, trigger radius 10, kinematic Rigidbody added in `Initialize()`). `OnTriggerEnter` (line 108) fires for a `PlayerController`; `IsLocalPlayer()` (line 209) **assumes any enabled `PlayerController` in the trigger is the local player** (comment at lines 215-217 admits this). With `requireKeyPress=false` (default) it auto-travels; 2s cooldown (`cooldownSeconds`).
2. **Reducer call** — `TryTravel()` line 190: `conn.Reducer.TravelToWorld(connectedWorld)` (the only caller of this reducer in the Unity client).
3. **`GameData` (client-side prediction)** — line 193: `GameData.Instance?.SetCurrentWorldCoords(connectedWorld)` immediately, before any server confirmation.
4. **`GameData.SetCurrentWorldCoords`** (`Core\GameData.cs:88-120`) — no-ops if coords unchanged; otherwise updates `CurrentWorldCoords` then calls `SceneTransitionManager.Instance.OnPlayerWorldChanged(coords)` inside a try/catch (null-checked; silently skipped if STM not yet created).
5. **`SceneTransitionManager.OnPlayerWorldChanged`** (`SceneTransitionManager.cs:398-441`) — bails if already transitioning or already in that world; updates its own `CurrentWorldCoords`; then compares current scene to expected scene. **Both `centerWorldSceneName` and `worldSceneName` are `"WorldScene"` (lines 19, 22), so for world↔world travel the expected scene always equals the current scene and NO scene transition is started.** The actual world reload is therefore driven entirely by the event in step 6, not by a scene load.
6. **`WorldTransitionStartedEvent`** — published by `TunnelTravelTrigger.TryTravel()` lines 196-200. **Bug/quirk:** `FromWorld` is read from `GameData.Instance?.GetCurrentWorldCoords()` *after* step 3 already overwrote it, so `FromWorld == ToWorld` in the published event.
7. **`WorldManager.OnWorldTransitionStartedEvent`** (`WorldManager.cs:270-282`, subscribed at line 164 in `Start()`) — if `SceneTransitionManager` is not mid-transition (which per step 5 it never is for tunnel travel), calls `LoadWorld(evt.ToWorld)`.
8. **`WorldManager.LoadWorld`** (`WorldManager.cs:399-447`) — skips if already in that world; `UnloadCurrentWorld()` (destroys player objects, world surface, circuit); sets `currentWorldCoords`; `CreateWorldSurface()` **before** anything spawns (comment line 428); `LoadWorldData()` (manual `.Iter()` over `World` table); `RequestPlayerTrackerRefresh()` so PlayerTracker re-emits join events now that the surface exists; fires `OnWorldLoaded`; finally `GameEventBus.Instance.TrySetState(GameState.InGame)`.
9. **Server round-trip** — when the server's `travel_to_world` updates `Player.CurrentWorld`, `GameManager` (line ~159, in its LocalPlayerReady path) and PlayerTracker events reconcile; `GameData.SetCurrentWorldCoords` no-ops because step 3 already set the same coords.
10. **Fallback handshake** — `WorldManager.Start()` (lines 172-188) checks `GameData.Instance.GetCurrentWorldCoords()` on init and calls `LoadWorld()` if it differs from `currentWorldCoords` ("context handshake" — covers the case where the scene reloaded after GameData was set).

Other consumers of `WorldTransitionStartedEvent`: `CircuitVisualizationManager.cs:144/712`, `NeighborWorldRenderer.cs:58/96` (untracked new file), `StorageDeviceManager.cs:55/122`.

**Where timing matters:**
- `GameData.CurrentWorldCoords` must be set **before** `WorldManager` initializes in a (re)loaded scene — the `Start()` handshake (WorldManager.cs:172-188) depends on it. TunnelTravelTrigger sets it synchronously before publishing the event, so this holds.
- The `FromWorld` value in `WorldTransitionStartedEvent` is wrong (equal to `ToWorld`) because GameData is mutated before the event is built (TunnelTravelTrigger.cs:193 vs 198). Today this only produces wrong log lines: the two places that read `FromWorld` (`WorldManager.cs:273`, `CircuitVisualizationManager.cs:716`) only log it.
- `WorldManager` only spawns players after `worldSurfaceObject` exists (`HandlePlayerJoinedWorld`, WorldManager.cs:293-297 defers otherwise); `LoadWorld` creates the surface then calls `RequestPlayerTrackerRefresh()` to replay join events — subscription/event order is load-bearing here.
- `SceneTransitionManager` subscribes to EventBus in `Start()` (line 75), and `GameData.SetCurrentWorldCoords` null-checks `SceneTransitionManager.Instance`; a world change before STM's `Awake()` would be silently dropped (comment at GameData.cs:112).
- `WorldManager.OnWorldTransitionStartedEvent` guards on `SceneTransitionManager.Instance?.IsTransitioning` — if a real scene transition were ever in progress, the direct `LoadWorld` would be skipped and the scene-load path would have to do the work. Since both scene names are "WorldScene", that path is currently dead for world-to-world travel.
- Server confirmation is not awaited: travel is client-predicted. If the server rejected `travel_to_world`, (it does when the target world does not exist, `lib.rs:1413-1418`), the client would be in the wrong world until the next `Player` row update reconciled it (no explicit rollback found).

### 5.5 Unused / deprecated-looking scripts

| File | Evidence | Referenced? |
|---|---|---|
| `Assets\Scripts\Game\ProceduralSphereGenerator.cs` | `[System.Obsolete(...)]` at line 12; header comment line 7 "[DEPRECATED] - Use prefab-based world system instead" | Yes — one live reference: `Assets\Scripts\Editor\HighResSphereCreator.cs:49` calls `ProceduralSphereGenerator.GenerateIcosphere(...)` (Editor-only tooling). Not safe to delete without touching that editor tool. |
| `Assets\Scripts\UI\CrystalMiningWindow_DEPRECATED.cs` | Class is literally named `CrystalMiningWindow_DEPRECATED`; comment line 12 "DEPRECATED: Use CrystalConfigWindow instead (UI Toolkit version)" | No. No other `.cs` file refers to it, and its GUID is in no scene, prefab or asset file. Dead. |
| `Assets\Scripts\MiningManager.cs` lines 1147-1153 | Block of `// [DEPRECATED]` commented-out code (`RequestExtraction()`) | Commented out; dead code inside a live file. |
| `Assets\Scripts\Game\TestRKeyInput.cs` | Test script by name (also still uses direct `Debug.Log`, 5 calls) | Yes, by `Assets\Scenes\BuilderScene.unity`. |
| `Assets\Scripts\CameraConrolDebugger.cs` | Debug utility with typo in the name ("Conrol"; the class inside is `CameraControlDebugger`); direct Debug.Log user | No code, scene, prefab or asset references found. |
| `Assets\Scripts\WavePacket\Test\WavePacketOrbTestController.cs` | Lives in `Test\` folder, retains old "Orb" naming (refactored away Nov 2025); line 155 comment "Radian range (legacy)" | Yes, by `Assets\Scenes\BuilderScene.unity`. |
| 12 backup files under `Assets\Scripts` (not compiled, but checked into Unity folders): `Core\GameEventBus.cs.backup`, `Core\SpacetimeDBEventBridge.cs.backup`, `Debug\CursorController.cs.bak`, `Debug\SystemDebug.cs.backup`, `Game\CameraManager.cs.bak`, `Game\OrbVisualizationManager.cs.backup`, `Game\WavePacketVisual.cs.bak`, `UI\CrystalMiningWindow.cs.backup`, `WavePacket\Core\WavePacketDisplay.cs.backup`, `WavePacket\Core\WavePacketDisplay.cs.bak`, `WavePacket\Core\WavePacketRenderer.cs.backup`, `WavePacketMiningSystem.cs.bak` | Backup extensions; Unity does not compile them | Dead by definition (source control is the backup). |
| `Assets\Scripts\Game\DistributionManager.cs:313` | comment "legacy path, shouldn't happen with batching enabled" | live file, minor. |

### 5.6 Direct `UnityEngine.Debug` vs `SystemDebug` calls (Assets\Scripts, excluding autogen)

Pattern counted: `Debug.Log|LogWarning|LogError|LogException|Log*Format|Assert` (bare or `UnityEngine.`-qualified), `*.cs` files only.

| Metric | Count |
|---|---:|
| Direct `UnityEngine.Debug` matches, total (excl. autogen and `SystemDebug.cs`) | 385 |
| — of which **commented out** (line starts with `//`) | 274 |
| — of which **active** | **111** |
| `UnityEngine.Debug` calls inside `Debug\SystemDebug.cs` (legitimate — it is the implementation) | 9 |
| `SystemDebug.Log/LogWarning/LogError` calls (excl. `SystemDebug.cs` itself) | **454** |

Top active direct-Debug offenders: `Editor\MeshVerifier.cs` (22), `UI\CrystalMiningWindow_DEPRECATED.cs` (11), `CameraDebugger.cs` (11), `Editor\HighResSphereCreator.cs` (7), `Editor\AutoGenerateSpheres.cs` (7), `Editor\WorldPrefabSetupEditor.cs` (6), `Game\TestRKeyInput.cs` (5). A large share of the active 111 are Editor-only or debug-utility scripts, so the CLAUDE.md claim "only SystemDebug.cs retains UnityEngine.Debug" is **not true** for Editor/debug/deprecated files (and a handful of runtime files: `RuntimeConfig.cs` 4, `WorldCircuitQueries.cs` 3, WebGL debuggers, etc.).

---

## 6. Headless client (`h:\SpaceTime\SYSTEM\SYSTEM-headless-client`)

### 6.1 Files under `src\` (33 files, recursive)

| File | Purpose (one line) |
|---|---|
| `src\Program.cs` | Entry point: builds config (appsettings chain + env vars + command line), binds `ClientConfig`, applies positional args, runs `HeadlessClient`. |
| `src\HeadlessClient.cs` | Main orchestrator (524 lines): connection lifecycle, wires auth/world/sensing/mining/inventory, selects Automaton FSM vs interactive BehaviorStateMachine, main update loop. |
| `src\Config\ClientConfig.cs` | Root config object: `SpacetimeDB`, `QAI`, `Behavior`, `Twitch`, `Discord`, `Mcp`, `Storage`, `Bedrock` sections plus `AutomatonMode`, `AutomatonBotName`, `PrivilegedUsers`. |
| `src\Connection\SpacetimeConnection.cs` | Wraps SpacetimeDB `DbConnection`: connect/disconnect, state, identity, token events. |
| `src\Connection\ConnectionState.cs` | Enum of connection states. |
| `src\Auth\AuthManager.cs` | Login/registration flow against server reducers; tracks `LocalPlayer`. |
| `src\Auth\TokenStorage.cs` | File-based auth-token persistence (replaces Unity PlayerPrefs); Save/Load token at a configurable path. |
| `src\Automaton\AutomatonAgent.cs` | FSM for the autonomous gameplay loop: mine → collect → transfer → assess world. |
| `src\Automaton\AutomatonState.cs` | FSM state enum: FIND_ORB → START_MINING → COLLECT_PACKETS → FIND_STORAGE → TRANSFER → COMPLETE_TRANSFER → ASSESS_WORLD → loop. |
| `src\Automaton\AutomatonRunner.cs` | Manages AutomatonAgent lifecycle, tick timing, stats, enable/disable API. |
| `src\Automaton\AutomatonConfig.cs` | Tunables for the FSM (ranges, timeouts, thresholds — see 6.2). |
| `src\Behavior\BehaviorStateMachine.cs` | Interactive-mode agent behavior (auto-mine, wander) used when `AutomatonMode` is false. |
| `src\World\WorldManager.cs` | World/position tracking, movement, plan-queue of timed commands (PlanCommandType), travel. |
| `src\Sensing\SourceDetector.cs` | Detects wave-packet sources within mining range (20 units). |
| `src\Mining\MiningController.cs` | Starts/stops/monitors mining via server-authoritative `MiningSession` table. |
| `src\Mining\ExtractionTracker.cs` | Tracks in-flight extracted packets and captures on simulated arrival (no rendering). |
| `src\Inventory\InventoryTracker.cs` | Tracks player inventory from table updates; capacity events (MAX 300). |
| `src\Chat\IChatPlatform.cs` | Chat abstraction: `ChatMessage` + platform interface. |
| `src\Chat\ChatPlatformManager.cs` | Coordinates multiple chat platforms under the single QAI identity. |
| `src\Chat\QaiCommandHandler.cs` | Platform-agnostic `!qai` command handler. |
| `src\Chat\PlayerChatListener.cs` | Listens to in-game `player_chat_message`; processes if player within 15 units of QAI. |
| `src\AI\BedrockConfig.cs` | AWS Bedrock (Claude) config; falls back to canned responses when disabled. |
| `src\AI\QaiChatHandler.cs` | Bedrock-backed natural-language chat responses for QAI. |
| `src\AI\GameContextBuilder.cs` | Builds game-state context injected into QAI prompts. |
| `src\Twitch\TwitchBot.cs` | Twitch IRC bot (`!qai` commands, event announcements). |
| `src\Twitch\TwitchPlatform.cs` | `IChatPlatform` wrapper around TwitchLib. |
| `src\Twitch\TwitchConfig.cs` | Twitch config POCO. |
| `src\Discord\DiscordPlatform.cs` | `IChatPlatform` implementation via Discord.Net. |
| `src\Discord\DiscordConfig.cs` | Discord config POCO. |
| `src\Api\CommandServer.cs` | Small HTTP server for external QAI control/status (testing). |
| `src\Api\CommandHandler.cs` | Dispatches API commands to the appropriate subsystem. |
| `src\Mcp\McpServer.cs` | MCP server exposing tools/resources for AI-orchestration control of the bot. |
| `src\Mcp\McpProtocol.cs` | JSON-RPC 2.0 request/response types for MCP. |

### 6.2 AutomatonMode path in `src\HeadlessClient.cs`

**How the mode is entered** (confirmed):
- `ClientConfig.AutomatonMode` (bool, default `false`; `src\Config\ClientConfig.cs:23`) and `AutomatonBotName` (default `"Bot1"`, line 29). Set via `appsettings.json` (both keys present there, `AutomatonMode: false`), environment variables, or command line (`Program.cs` adds `.AddCommandLine(args)`, so `--AutomatonMode=true` works).
- `HeadlessClient.cs:82-84` prints `Mode: AUTOMATON (<name>)` at startup when true.
- `HeadlessClient.cs:291-309`: after login, when `_auth.LocalPlayer != null` and `AutomatonMode` is true, constructs `AutomatonRunner(_connection, _worldManager, _sourceDetector, _miningController, _inventoryTracker, automatonConfig)` and calls `.Enable()`. Otherwise it builds the interactive `BehaviorStateMachine`.
- `HeadlessClient.cs:132-134`: main loop ticks `_automatonRunner?.Update(currentTime)`; line 175-178 includes automaton status in the periodic status print; line 500 `Disable()`s on shutdown.

**Important nuance:** the `AutomatonConfig` passed in is created **inline** at `HeadlessClient.cs:294-298` with only `AutomationEnabled = true` and `VerboseLogging = true` set — it is **not bound from appsettings**, so the remaining keys always use code defaults.

`AutomatonConfig` keys (`src\Automaton\AutomatonConfig.cs`, all `{ get; set; }` with defaults):
- `MiningRange` = 20f
- `FindOrbTimeoutSeconds` = 30f
- `ExploreWanderDistance` = 50f
- `InventoryFullThreshold` = 0.9f
- `PacketCollectionTimeoutSeconds` = 10f
- `MaxPacketsInFlight` = 5
- `StorageSearchRange` = 100f
- `StorageInteractionRange` = 15f
- `TransferTimeoutSeconds` = 30f
- `TunnelActivationThreshold` = 100f
- `ExploreNewWorlds` = true
- `AutomationEnabled` = true
- `TickIntervalSeconds` = 0.5f
- `StateTimeoutSeconds` = 300f
- `VerboseLogging` = true

Top-level config keys relevant to automaton mode (bindable from appsettings/CLI/env): `AutomatonMode`, `AutomatonBotName`, plus `Storage:TokenFilePath` (default `.qai-token`, `ClientConfig.cs:71`).

### 6.3 Launch arguments for multiple bots

Positional args (`Program.cs:29-37`): `args[0]` = QAI.Username, `args[1]` = QAI.Pin, `args[2]` (optional) = QAI.DisplayName. All other `--Key=Value` pairs flow through `.AddCommandLine(args)` into `ClientConfig`.

The documented multi-bot commands (found in `h:\SpaceTime\SYSTEM\.claude\current-session-status.md:360-362`; run from `SYSTEM-headless-client`):

```
dotnet run --no-build bot1 1234 Bot1 --AutomatonMode=true --AutomatonBotName=Bot1 --Storage:TokenFilePath=.token-bot1 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
dotnet run --no-build bot2 1234 Bot2 --AutomatonMode=true --AutomatonBotName=Bot2 --Storage:TokenFilePath=.token-bot2 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
dotnet run --no-build bot3 1234 Bot3 --AutomatonMode=true --AutomatonBotName=Bot3 --Storage:TokenFilePath=.token-bot3 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
```

**Token files:** `.token-bot1`, `.token-bot2`, `.token-bot3` (90 bytes each, untracked; see git status) sit in the headless-client root alongside `.qai-token` (90 B) and `.bot-token` (93 B). Each is a `Storage:TokenFilePath` target: `HeadlessClient.cs:67` constructs `TokenStorage(config.Storage.TokenFilePath)`; `TokenStorage` (`src\Auth\TokenStorage.cs`) saves the SpacetimeDB auth token on connect and reloads it on the next run, so each bot keeps a stable SpacetimeDB identity. A per-bot token file is what lets three bots connect as three distinct identities from the same working directory.

Unlike `.qai-token` and `.bot-token`, the three `.token-bot*` files are not covered by `.gitignore`.

---

## 7. Docs

### 7.1 Tracked files in `.claude/` by last commit date

| Last commit | File |
|---|---|
| 2026-02-21 | `.claude/settings.local.json` |
| 2026-02-21 | `.claude/current-session-status.md` |
| 2025-12-06 | `.claude/documentation-plan.md` |
| 2025-12-06 | `.claude/debug-commands-reference.md` |
| 2025-11-22 | `.claude/bot-mvp-implementation-plan.md` |
| 2025-11-10 | `.claude/sdk-patterns-doc.md` |
| 2025-11-10 | `.claude/implementation-roadmap-doc.md` |
| 2025-11-10 | `.claude/gameplay-systems-doc.md` |
| 2025-11-08 | `.claude/storage-device-debug-session-guide.md` |
| 2025-10-18 | `.claude/transfer-system-fixes-2025-10-14.md` |
| 2025-10-18 | `.claude/technical-architecture-doc.md` |
| 2025-10-18 | `.claude/documentation-sync-2025-10-18.md` |
| 2025-10-13 | `.claude/quantum-minigame-implementation.md` |
| 2025-10-13 | `.claude/inventory-system-migration-2025-10-13.md` |
| 2025-10-13 | `.claude/energy-spire-unity-design.md` |
| 2025-10-13 | `.claude/energy-spire-server-implementation.md` |
| 2025-10-12 | `.claude/performance-investigation-log.md` |
| 2025-10-12 | `.claude/documentation-sync-summary-2025-10-12.md` |
| 2025-10-12 | `.claude/bloch-sphere-standardization-summary.md` |
| 2025-10-12 | `.claude/bloch-sphere-coordinates-reference.md` |
| 2025-10-12 | `.claude/README.md` |
| 2025-10-04 | `.claude/wave-packet-visualization-architecture.md` |
| 2025-10-04 | `.claude/documentation-updates-2025-10-04.md` |
| 2025-10-03 | `.claude/current-status-2025-10-03.md` |
| 2025-10-02 | `.claude/session-2025-10-02.md` |
| 2025-10-02 | `.claude/session-2025-10-02-mining-v2.md` |
| 2025-10-02 | `.claude/mining-system-reconciliation.md` |
| 2025-10-02 | `.claude/debug-commands-reference.md.bak` |
| 2025-10-02 | `.claude/debug-commands-reference-new.md` |
| 2025-10-01 | `.claude/game-design-doc.md` |
| 2025-09-29 | `.claude/CONSISTENCY_REVIEW.md` |

`current-session-status.md` and `settings.local.json` also have uncommitted changes. `settings.local.json` is a per-machine file but is tracked.

### 7.2 CLAUDE.md status banner

Lines 7-10: last completed "In-Game Chat System with Player-QAI Proximity Communication"; status "COMPLETE - Two-way chat between players and QAI"; **date 2026-01-10**; commit `8848d84`. CLAUDE.md was also last committed 2026-01-10, so it predates the February work on the automaton, tunnel charging and world travel. `.claude/current-session-status.md` is the newer status document.

### 7.3 Documents that reference names that no longer exist

Each name below has zero matches in current `lib.rs` and in Unity `.cs` files. Counts are matching lines.

| Dead name | Documents |
|---|---|
| `wave_packet_orb` | CONSISTENCY_REVIEW (2), current-status-2025-10-03 (1), debug-commands-reference (1), technical-architecture-doc (4), transfer-system-fixes-2025-10-14 (1), CLAUDE.md (1) |
| `WavePacketOrb` (as a substring) | CONSISTENCY_REVIEW (1), documentation-updates-2025-10-04 (3), gameplay-systems-doc (1), quantum-minigame-implementation (2), sdk-patterns-doc (9), technical-architecture-doc (20), wave-packet-visualization-architecture (13), CLAUDE.md (1) |
| `orb_id` | current-status-2025-10-03 (6), gameplay-systems-doc (2), inventory-system-migration-2025-10-13 (3), mining-system-reconciliation (1), sdk-patterns-doc (1), technical-architecture-doc (10), CLAUDE.md (1) |
| `OrbVisualizationManager` | current-status-2025-10-03 (2), documentation-updates-2025-10-04 (1), energy-spire-unity-design (2), implementation-roadmap-doc (1), sdk-patterns-doc (3), technical-architecture-doc (8), wave-packet-visualization-architecture (4), CLAUDE.md (1) |
| `WavePacketDisplay` | documentation-updates-2025-10-04 (4), energy-spire-server-implementation (1), performance-investigation-log (8), wave-packet-visualization-architecture (16), CLAUDE.md (1) |
| `OrbInsertedEvent` / `InitialOrbsLoadedEvent` | sdk-patterns-doc, technical-architecture-doc, CLAUDE.md; the first also in wave-packet-visualization-architecture |
| `WavePacketMiningSystem` (now `MiningManager`) | CONSISTENCY_REVIEW, current-status-2025-10-03, gameplay-systems-doc, inventory-system-migration, mining-system-reconciliation, session-2025-10-02, session-2025-10-02-mining-v2, technical-architecture-doc, transfer-system-fixes, CLAUDE.md (3), README.md (2), `Assets/Scripts/Game/MINING_VISUALIZATION_SETUP.md` |
| `clear_all_orbs` (now `clear_all_sources`) | gameplay-systems-doc (2), technical-architecture-doc (1), CLAUDE.md (3) |
| `debug_wave_packet_status` | current-status-2025-10-03, debug-commands-reference (3), gameplay-systems-doc (2), mining-system-reconciliation, session-2025-10-02-mining-v2, technical-architecture-doc, CLAUDE.md |
| `PlayerSubscriptionController` | CLAUDE.md |
| `WorldManager.Instance` | technical-architecture-doc, CLAUDE.md |

`technical-architecture-doc.md` is the most affected. Some hits are legitimate history: CLAUDE.md names several old identifiers inside its rename notes. CLAUDE.md's claim that the server "still uses `orb_id`" is false. `rebuild.ps1`, `rebuild-clean.ps1` and `republish.ps1` print two commands that no longer exist, `debug_test_quanta_emission` and `debug_quanta_status`.

This was a search for known renamed identifiers, not a check of every identifier in every document.

## 8. Summary

### Blocks the upgrade

1. **No rollback point.** The world-travel feature is uncommitted, 6 commits are unpushed and there are no tags. Commit or stash the work, push, and tag before changing versions.
2. **SpacetimeDB versions differ in three ways:** CLI and crate 1.1.2, Unity SDK 1.1.5, headless SDK 1.1.1. Choose one target version and move all four together.
3. **Versions are not reproducibly pinned.** The Unity SDK URL has no tag, and `Cargo.lock` is ignored.
4. **Both sets of bindings are behind the server, and no script regenerates the headless set.** Unity lacks 4 reducers and headless lacks 1. Both need regenerating with the new CLI in the same step as the SDK change.

Not version blockers, but worth settling around the same time:
- **Revoke the four Twitch tokens now** (section 2.4). This does not depend on the upgrade.
- `Assets/StreamingAssets/build-config.json` is tracked and set to `test` / `system-test`. CLAUDE.md says the editor uses this file when it exists, so editor testing would hit the cloud test server instead of local.
- World growth beyond the starting seven worlds cannot work as written (section 3.7).

### Safe to delete

- **The 23 tracked backup files in section 2.2.** None has a compiled extension, and all are committed, so they stay recoverable from git history.
- **`SYSTEM-server/src/math.rs` and `SYSTEM-server/src/create_storage_device_enhanced.rs`.** `lib.rs` contains no `mod` declaration or other reference to either, so they are never compiled.
- **`SYSTEM-client-3d/Assets/Scripts/UI/CrystalMiningWindow_DEPRECATED.cs`** (and its `.meta`). Marked `[Obsolete]`, no references from other code, and its GUID appears in no `.unity`, `.prefab` or `.asset` file under `Assets`.

Probably dead, but confirm first:
- `SYSTEM-client-3d/Assets/Scripts/CameraConrolDebugger.cs`: no code or asset references, but it is a debug component someone may attach by hand.
- Reducers `tick`, `tick_player_transfers`, `world_sphere_pulse` and `complete_transfer`: no callers in code, but still callable from the CLI. Before removing `tick`, move its hourly `cleanup_expired_sessions` call and its `cleanup_old_extractions` call somewhere live.

**Not** safe to delete: `ProceduralSphereGenerator.cs` (used by `Editor/HighResSphereCreator.cs:49`), and `TestRKeyInput.cs` and `WavePacketOrbTestController.cs` (both referenced by `Assets/Scenes/BuilderScene.unity`).

### Unknowns

- Whether the current SpacetimeDB version differences cause runtime failures. Nothing was built or run.
- Which SpacetimeDB and Unity versions are the upgrade targets, and what breaking changes they bring. No target was given and no release notes were checked.
- Whether the uncommitted world-travel code compiles in Unity.
- Whether the four Twitch tokens are still valid, and who can read the GitHub repo.
- Which module version is deployed to the local, test and production servers. Finding out would have meant contacting them.
- Whether anyone runs the uncalled reducers by hand from the CLI. Only code, scripts and docs were searched.
- Whether `BuilderScene.unity`, the only scene using two of the test scripts, is still needed.

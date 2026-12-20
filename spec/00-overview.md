# 00 — Overview: world model, tables, constants, game loop

Scope: the shared world model (world grid, world radius, the 26-spire layout), every table and stored type in the server module, every server constant and its client mirrors, and the `game_loop` schedule. Behavior of individual systems lives in files 01-07; this file is the reference they build on.

---

## 1. World model

### 1.1 World grid (`WorldCoords`)

- **[verified]** A world is addressed by an integer triple `WorldCoords { x: i32, y: i32, z: i32 }` (`SYSTEM-server/src/lib.rs:313-318`). It derives `PartialEq, Eq, Hash`, so it is compared field by field everywhere (`world_coords == ...` scans).
- **[verified]** The genesis world is `(0,0,0)`. The six face neighbours `(±1,0,0)`, `(0,±1,0)`, `(0,0,±1)` are "shell 1" (`SYSTEM-server/src/lib.rs:1507-1528`). World rows and how they are created are in `02-world-spires.md`.
- **[untested]** Shell level of a world created by `check_and_spawn_world` is the Chebyshev distance from genesis (`SYSTEM-server/src/lib.rs:6305`):

  $$
  s = \max(|x|,\ |y|,\ |z|)
  $$

  where $x, y, z$ are the world's `WorldCoords` and $s$ is `shell_level` (cast to `u8`).
- **[untested]** Only the six cardinal tunnel directions map to a neighbour world offset (`direction_to_offset`, `SYSTEM-server/src/lib.rs:6041-6051`): North `(0,1,0)`, South `(0,-1,0)`, East `(1,0,0)`, West `(-1,0,0)`, Forward/"Up" `(0,0,1)`, Back/"Down" `(0,0,-1)`. Every other direction returns an error. Travel and growth are in `05-tunnels-travel-growth.md`.

### 1.2 Local coordinates per world

- **[verified]** Every per-world object (spheres, tunnels, circuits, sources, storage devices) stores a position in the world's LOCAL frame, centred on the world centre at the origin. Positions do not include any world offset; the `world_coords` column says which world the row belongs to. Evidence: spire positions are the same literals for every world (`SYSTEM-server/src/lib.rs:4655-4687`, `6178-6210`), and source emission uses `get_cardinal_position` with no world offset (`SYSTEM-server/src/lib.rs:1722`, `1773`).
- **[untested]** Exception: `calculate_spawn_position` (`SYSTEM-server/src/lib.rs:1157-1188`) puts the world centre at an offset of 10000 units per grid step for any world other than genesis:

  $$
  \vec{p}_{spawn} = (10000\,x,\ \ 10000\,y + R + h,\ \ 10000\,z)
  $$

  where $x, y, z$ are the target `WorldCoords`, $R = 300$ is `WORLD_RADIUS` and $h = 1$ is `SURFACE_OFFSET`. For genesis it returns the local north pole (`SYSTEM-server/src/lib.rs:1165-1176`):

  $$
  \vec{p}_{spawn} = (0,\ R + h,\ 0)
  $$ It is used by `create_player` (1323), `travel_to_world` (1420), `debug_reset_spawn_position` (2142) and the debug validators (2182, 2291). Looks wrong: a player travelling to `(0,1,0)` is placed at y = 10301 while everything else on that world is in the local frame.
- **[untested]** The Unity client has a different lattice spacing, `LATTICE_SPACING = 3000` (10 R) in `SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:25`, used by `LogicalToWorldPosition` (`CircuitConstants.cs:169-203`). Mismatch with the server's 10000 (see section 4).

### 1.3 World radius and surface

- **[verified]** The world is a sphere of radius $R = 300$ units (`WORLD_RADIUS`, `SYSTEM-server/src/lib.rs:14`). The spire helpers repeat the literal as a local `const R: f32 = 300.0` (`SYSTEM-server/src/lib.rs:4434`, `4650`, `6173`).
- **[verified]** "Up" at any point is the outward normal:

  $$
  \hat{n}(\vec{p}) = \frac{\vec{p}}{\lVert \vec{p} \rVert}
  $$

  where $\vec{p}$ is a local position. `DbVector3::normalize` returns the zero vector when $\lVert \vec{p} \rVert \le 0.0001$ (`SYSTEM-server/src/lib.rs:347-358`).
- **[verified]** A height above the surface means a point at radius $R + h$ along $\hat{n}$. Players walk at $h = 1$ (`SURFACE_OFFSET`, `SYSTEM-server/src/lib.rs:17`). Sources rise from $h = 0$ to $h = 1$ (`SYSTEM-server/src/lib.rs:40-42`). Distribution spheres sit at $h = 10$ (`SYSTEM-server/src/lib.rs:4690`).

### 1.4 The 26-spire FCC layout

Each world has up to 26 spire positions: 6 cardinal (cube face centres), 12 edge (cube edge midpoints), 8 vertex (cube corners). All 26 base points lie ON the surface at radius $R$. The base point for a direction with axis signs $(a_x, a_y, a_z) \in \{-1,0,1\}^3$ is:

$$
\vec{b} = \frac{R}{\sqrt{k}}\,(a_x,\ a_y,\ a_z)
$$

where $k$ is the number of non-zero signs (1 cardinal, 2 edge, 3 vertex) and $R = 300$. So every coordinate is $\pm R$ (cardinal), $\pm R/\sqrt{2} \approx \pm 212.132$ (edge) or $\pm R/\sqrt{3} \approx \pm 173.205$ (vertex). The server stores $\sqrt{2} = 1.414213562373095$ and $\sqrt{3} = 1.732050807568877$ as local consts (`SYSTEM-server/src/lib.rs:4651-4652`).

**[verified]** Base points, names and colors, in insertion order (`spawn_all_26_spires`, `SYSTEM-server/src/lib.rs:4655-4687`). The `#` column is the `sphere_id` / `tunnel_id` on a fresh database, because rows are inserted in this order with `auto_inc` (evidence: routing log "Forward(5)", "NorthForward(11)", "North(1)" in `CLAUDE.md`, and "Tunnel 1 activated ... (0,0,0) → (0,1,0)" for North in `.claude/current-session-status.md:349`).

| # | Direction | Class | Base point $\vec{b}$ (x, y, z) | Tunnel color | Circuit frequency (`get_direction_frequency`) |
|---|---|---|---|---|---|
| 1 | North | cardinal | (0, 300, 0) | Green | Green 2.094 |
| 2 | South | cardinal | (0, −300, 0) | Green | Green 2.094 |
| 3 | East | cardinal | (300, 0, 0) | Red | Red 0.0 |
| 4 | West | cardinal | (−300, 0, 0) | Red | Red 0.0 |
| 5 | Forward | cardinal | (0, 0, 300) | Blue | Blue 4.189 |
| 6 | Back | cardinal | (0, 0, −300) | Blue | Blue 4.189 |
| 7 | NorthEast | edge (XY) | (212.132, 212.132, 0) | Yellow | Yellow 1.047 |
| 8 | NorthWest | edge (XY) | (−212.132, 212.132, 0) | Yellow | Yellow 1.047 |
| 9 | SouthEast | edge (XY) | (212.132, −212.132, 0) | Yellow | Yellow 1.047 |
| 10 | SouthWest | edge (XY) | (−212.132, −212.132, 0) | Yellow | Yellow 1.047 |
| 11 | NorthForward | edge (YZ) | (0, 212.132, 212.132) | Cyan | Cyan 3.142 |
| 12 | NorthBack | edge (YZ) | (0, 212.132, −212.132) | Cyan | Cyan 3.142 |
| 13 | SouthForward | edge (YZ) | (0, −212.132, 212.132) | Cyan | Cyan 3.142 |
| 14 | SouthBack | edge (YZ) | (0, −212.132, −212.132) | Cyan | Cyan 3.142 |
| 15 | EastForward | edge (XZ) | (212.132, 0, 212.132) | Magenta | Magenta 5.236 |
| 16 | EastBack | edge (XZ) | (212.132, 0, −212.132) | Magenta | Magenta 5.236 |
| 17 | WestForward | edge (XZ) | (−212.132, 0, 212.132) | Magenta | Magenta 5.236 |
| 18 | WestBack | edge (XZ) | (−212.132, 0, −212.132) | Magenta | Magenta 5.236 |
| 19 | NorthEastForward | vertex | (173.205, 173.205, 173.205) | White | Red 0.0 (fallback) |
| 20 | NorthEastBack | vertex | (173.205, 173.205, −173.205) | White | Red 0.0 (fallback) |
| 21 | NorthWestForward | vertex | (−173.205, 173.205, 173.205) | White | Red 0.0 (fallback) |
| 22 | NorthWestBack | vertex | (−173.205, 173.205, −173.205) | White | Red 0.0 (fallback) |
| 23 | SouthEastForward | vertex | (173.205, −173.205, 173.205) | White | Red 0.0 (fallback) |
| 24 | SouthEastBack | vertex | (173.205, −173.205, −173.205) | White | Red 0.0 (fallback) |
| 25 | SouthWestForward | vertex | (−173.205, −173.205, 173.205) | White | Red 0.0 (fallback) |
| 26 | SouthWestBack | vertex | (−173.205, −173.205, −173.205) | White | Red 0.0 (fallback) |

- **[verified]** Naming convention: Y axis = North (+) / South (−), X axis = East (+) / West (−), Z axis = Forward (+) / Back (−). Compound names are written in the order Y, X, Z (e.g. `NorthEastForward`). Exact strings matter: they are matched with `==` everywhere.
- **[verified]** Tunnel color by class (`get_tunnel_color`, `SYSTEM-server/src/lib.rs:4447-4465`, and the inline literals at 4657-4686): cardinal = primary color of the axis (Y Green, X Red, Z Blue); edge = secondary color of the plane (XY Yellow, YZ Cyan, XZ Magenta); vertex = White; any unknown name = "Grey".
- **[verified]** Frequency by direction (`get_direction_frequency`, `SYSTEM-server/src/lib.rs:5571-5589`) follows the same color scheme. Vertex names fall through to `FREQ_RED` (5587). Only the six cardinal entries are used today, because circuits exist only at cardinals.
- **[verified]** `closest_cardinal_direction` (`SYSTEM-server/src/lib.rs:5592-5645`) holds the same 26 directions as unit vectors and returns the one with the largest dot product with the normalized input (ties keep the earlier entry; start value "North"). It is used to pick the secondary color of an emitted source from its travel direction (`SYSTEM-server/src/lib.rs:1777`).
- **[verified]** Actual stored sphere positions are the base point pushed out 10 units along the normal (radius 310). The tunnel ring is drawn by Unity at radius 320. Details, distances and the routing graph are in `02-world-spires.md`.

### 1.5 Mirrored copies of the layout

| Copy | Location | Same 26 names and base points? |
|---|---|---|
| `spawn_all_26_spires` | `SYSTEM-server/src/lib.rs:4655-4687` | reference |
| `spawn_spires_for_world` | `SYSTEM-server/src/lib.rs:6178-6210` | yes (but stores base point, not +10; see file 02) |
| `closest_cardinal_direction` | `SYSTEM-server/src/lib.rs:5599-5631` | yes (unit vectors) |
| `get_cardinal_position` | `SYSTEM-server/src/lib.rs:4433-4444` | only the 6 cardinals; anything else returns North |
| `get_tunnel_color` | `SYSTEM-server/src/lib.rs:4447-4465` | yes (colors) |
| Unity `EnergySpireManager.GetCardinalPosition` | `SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs:513-555` | yes; unknown name returns North |

---

## 2. Stored types (`SpacetimeType`)

| Type | Kind | Fields | Line | Used in |
|---|---|---|---|---|
| `WorldCoords` | struct, `Copy, PartialEq, Eq, Hash` | `x: i32`, `y: i32`, `z: i32` | `SYSTEM-server/src/lib.rs:313-318` | most tables |
| `DbVector3` | struct, `Copy` | `x: f32`, `y: f32`, `z: f32` | `SYSTEM-server/src/lib.rs:320-325` | positions, velocities, waypoints |
| `DbQuaternion` | struct, `Copy`; `Default` = identity `(0,0,0,1)` | `x, y, z, w: f32` | `SYSTEM-server/src/lib.rs:397-409` | `player`, `logged_out_player` |
| `WavePacketSample` | struct, `Copy, PartialEq` | `frequency: f32`, `amplitude: f32`, `phase: f32`, `count: u32` | `SYSTEM-server/src/lib.rs:673-679` | every composition / buffer column |
| `CrystalType` | enum | `Red`, `Green`, `Blue` | `SYSTEM-server/src/lib.rs:682-687` | `player_crystal` |
| `ExtractionRequest` | struct | `frequency: f32`, `count: u32` | `SYSTEM-server/src/lib.rs:748-752` | reducer argument of `extract_packets_v2` (`SYSTEM-server/src/lib.rs:2935`), not a table column |
| `WavePacketSignature` | struct | `frequency`, `amplitude`, `phase: f32` | `SYSTEM-server/src/lib.rs:642-671` | nothing |
| `ScheduleAt` | SDK type | — | `SYSTEM-server/src/lib.rs:4788` | `game_loop_schedule` |

- **[verified]** `DbVector3` helper math (`SYSTEM-server/src/lib.rs:327-395`): `distance_to`, `magnitude`, `normalize` (zero below 0.0001), `scale`, `add`, `sub`, `dot`, `cross`.
- **[legacy]** `WavePacketSignature` is defined with `to_color_string` (radian thresholds 0.5 / 1.5 / 2.5 / 3.5 / 4.5 → Red / Yellow / Green / Cyan / Blue / else Magenta, `SYSTEM-server/src/lib.rs:654-670`) but no table, reducer or helper uses it.

---

## 3. Tables

All 21 tables are declared with `#[spacetimedb::table(name = ...)]`. There are NO secondary indexes (`#[index(btree)]` or similar) anywhere in `lib.rs`. The only constraints are each table's `#[primary_key]` and two `#[unique]` columns (`account.username`, `player.identity`). Every other lookup (by `world_coords`, `cardinal_direction`, `player_identity`, `source_id`, etc.) is a full table scan with `.iter().filter(...)`.

"Public" below means the attribute contains `public`; tables without it are private to the module (clients cannot subscribe).

Row updates are done almost everywhere as `delete(old)` then `insert(new)` with the same primary key, not as an in-place update (see inventory 3.4 item 5). Clients therefore may see delete+insert instead of an update event, depending on SDK batching.

### 3.1 Summary

| Table | Line | Public | Primary key | auto_inc | Unique | Scheduled |
|---|---|---|---|---|---|---|
| `account` | `SYSTEM-server/src/lib.rs:415` | no | `account_id: u64` | yes | `username` | no |
| `player_session` | `SYSTEM-server/src/lib.rs:429` | no | `session_id: u64` | yes | — | no |
| `session_result` | `SYSTEM-server/src/lib.rs:446` | yes | `identity: Identity` | no | — | no |
| `player` | `SYSTEM-server/src/lib.rs:459` | yes | `player_id: u64` | yes | `identity` | no |
| `logged_out_player` | `SYSTEM-server/src/lib.rs:477` | no | `identity: Identity` | no | — | no |
| `player_inventory` | `SYSTEM-server/src/lib.rs:496` | yes | `player_id: u64` | no | — | no |
| `world` | `SYSTEM-server/src/lib.rs:513` | yes | `world_id: u64` | yes | — | no |
| `world_circuit` | `SYSTEM-server/src/lib.rs:525` | yes | `circuit_id: u64` | yes | — | no |
| `energy_spire` | `SYSTEM-server/src/lib.rs:543` | yes | `spire_id: u64` | yes | — | no |
| `distribution_sphere` | `SYSTEM-server/src/lib.rs:559` | yes | `sphere_id: u64` | yes | — | no |
| `quantum_tunnel` | `SYSTEM-server/src/lib.rs:577` | yes | `tunnel_id: u64` | yes | — | no |
| `storage_device` | `SYSTEM-server/src/lib.rs:595` | yes | `device_id: u64` | yes | — | no |
| `packet_transfer` | `SYSTEM-server/src/lib.rs:612` | yes | `transfer_id: u64` | yes | — | no |
| `wave_packet_source` | `SYSTEM-server/src/lib.rs:693` | yes | `source_id: u64` | yes | — | no |
| `player_crystal` | `SYSTEM-server/src/lib.rs:716` | yes | `player_id: u64` | no | — | no |
| `wave_packet_extraction` | `SYSTEM-server/src/lib.rs:727` | yes | `extraction_id: u64` | yes | — | no |
| `mining_session` | `SYSTEM-server/src/lib.rs:756` | yes | `session_id: u64` | yes | — | no |
| `broadcast_message` | `SYSTEM-server/src/lib.rs:777` | yes | `message_id: u64` | yes | — | no |
| `game_loop_schedule` | `SYSTEM-server/src/lib.rs:4782` | yes | `scheduled_id: u64` | yes | — | `scheduled(game_loop)` |
| `game_tick_counter` | `SYSTEM-server/src/lib.rs:4792` | yes | `id: u32` | no | — | no |
| `player_chat_message` | `SYSTEM-server/src/lib.rs:5875` | yes | `message_id: u64` | yes | — | no |

Insert convention: rows with `auto_inc` are inserted with the key set to `0` and the database assigns the next value (e.g. `SYSTEM-server/src/lib.rs:4709`, `4864`). Re-inserting an updated row keeps its existing non-zero key.

### 3.2 **[verified]** `account` (private) — `SYSTEM-server/src/lib.rs:415-427`

| Field | Type | Notes |
|---|---|---|
| `account_id` | `u64` | PK, auto_inc |
| `username` | `String` | `#[unique]`; login name |
| `display_name` | `String` | shown in game, "permanent" per comment |
| `pin_hash` | `String` | `"hashed_" + pin` (`hash_pin`, `SYSTEM-server/src/lib.rs:798-801`); not real hashing |
| `created_at` | `u64` | ms since epoch |
| `last_login` | `u64` | ms since epoch |

### 3.3 **[verified]** `player_session` (private) — `SYSTEM-server/src/lib.rs:429-443`

| Field | Type | Notes |
|---|---|---|
| `session_id` | `u64` | PK, auto_inc |
| `account_id` | `u64` | no FK enforcement |
| `identity` | `Identity` | not unique |
| `session_token` | `String` | format in `generate_session_token` (`SYSTEM-server/src/lib.rs:803-813`); see file 01 |
| `device_info` | `String` | |
| `created_at`, `expires_at`, `last_activity` | `u64` | ms since epoch |
| `is_active` | `bool` | |

### 3.4 **[verified]** `session_result` (public) — `SYSTEM-server/src/lib.rs:446-453`

| Field | Type | Notes |
|---|---|---|
| `identity` | `Identity` | PK |
| `session_token` | `String` | lets the client read back its token |
| `created_at` | `u64` | |

Written by `login` (`SYSTEM-server/src/lib.rs:956`) and `restore_session` (`SYSTEM-server/src/lib.rs:1083`).

### 3.5 **[verified]** `player` (public) — `SYSTEM-server/src/lib.rs:459-475`

| Field | Type | Notes |
|---|---|---|
| `player_id` | `u64` | PK, auto_inc |
| `identity` | `Identity` | `#[unique]`; one player per identity |
| `name` | `String` | 1-20 chars (`SYSTEM-server/src/lib.rs:1199-1202`) |
| `account_id` | `Option<u64>` | link to `account` |
| `current_world` | `WorldCoords` | |
| `position` | `DbVector3` | see 1.2 for the frame problem |
| `rotation` | `DbQuaternion` | |
| `last_update` | `u64` | ms since epoch |

### 3.6 **[untested]** `logged_out_player` (private) — `SYSTEM-server/src/lib.rs:477-490`

| Field | Type | Notes |
|---|---|---|
| `identity` | `Identity` | PK |
| `player_id` | `u64` | restored as-is on `create_player` (`SYSTEM-server/src/lib.rs:1227-1245`) |
| `name` | `String` | |
| `account_id` | `Option<u64>` | |
| `logout_time` | `Timestamp` | |
| `last_world` | `WorldCoords` | |
| `last_position` | `DbVector3` | |
| `last_rotation` | `DbQuaternion` | |

Written by `__identity_disconnected__` (`SYSTEM-server/src/lib.rs:1572`) and `disconnect` (`SYSTEM-server/src/lib.rs:1637`).

### 3.7 **[verified]** `player_inventory` (public) — `SYSTEM-server/src/lib.rs:496-507`

| Field | Type | Notes |
|---|---|---|
| `player_id` | `u64` | PK (not auto_inc; equals `player.player_id`) |
| `inventory_composition` | `Vec<WavePacketSample>` | consolidated by frequency |
| `total_count` | `u32` | max 300 (comment 495, 505; checks e.g. `SYSTEM-server/src/lib.rs:3186-3187`, `3690-3691`) |
| `last_updated` | `Timestamp` | |

### 3.8 **[verified]** `world` (public) — `SYSTEM-server/src/lib.rs:513-523`

| Field | Type | Notes |
|---|---|---|
| `world_id` | `u64` | PK, auto_inc |
| `world_coords` | `WorldCoords` | NOT unique; nothing prevents two rows with the same coords |
| `world_name` | `String` | |
| `world_type` | `String` | "Core", "Prime", "Genesis", "Cardinal" (file 02) |
| `shell_level` | `u8` | |

### 3.9 **[verified]** `world_circuit` (public) — `SYSTEM-server/src/lib.rs:525-538`

| Field | Type | Notes |
|---|---|---|
| `circuit_id` | `u64` | PK, auto_inc |
| `world_coords` | `WorldCoords` | |
| `cardinal_direction` | `String` | one of the 26 names; only cardinals used |
| `circuit_type` | `String` | stored only; "Basic" |
| `qubit_count` | `u8` | stored only; 1 |
| `sources_per_emission` | `u32` | target source count near the circuit (8) |
| `emission_interval_ms` | `u64` | 10000 |
| `last_emission_time` | `u64` | ms since epoch; 0 = never |

### 3.10 **[legacy]** `energy_spire` (public) — `SYSTEM-server/src/lib.rs:540-554`

Marked "DEPRECATED: Use DistributionSphere + QuantumTunnel instead" (`SYSTEM-server/src/lib.rs:542`). No code inserts into or reads from it; it exists only in the schema and both autogen folders.

| Field | Type |
|---|---|
| `spire_id` | `u64` (PK, auto_inc) |
| `world_coords` | `WorldCoords` |
| `sphere_position` | `DbVector3` |
| `direction` | `String` |
| `ring_charge` | `f32` (max 100) |
| `last_charge_time` | `Timestamp` |

### 3.11 **[verified]** `distribution_sphere` (public) — `SYSTEM-server/src/lib.rs:556-572`

| Field | Type | Notes |
|---|---|---|
| `sphere_id` | `u64` | PK, auto_inc; routing table keys on it |
| `world_coords` | `WorldCoords` | |
| `cardinal_direction` | `String` | one of 26 names |
| `sphere_position` | `DbVector3` | local position (radius 310 on fresh deploy) |
| `sphere_radius` | `u8` | always 40; not read by server logic |
| `packets_routed` | `u64` | lifetime stat |
| `last_packet_time` | `Timestamp` | |
| `transit_buffer` | `Vec<WavePacketSample>` | packets currently held; "unlimited capacity" |

### 3.12 **[verified]** `quantum_tunnel` (public) — `SYSTEM-server/src/lib.rs:574-591`

| Field | Type | Notes |
|---|---|---|
| `tunnel_id` | `u64` | PK, auto_inc |
| `world_coords` | `WorldCoords` | |
| `cardinal_direction` | `String` | same name as its sphere; the pair is matched by (`world_coords`, `cardinal_direction`) |
| `ring_charge` | `f32` | 0-100 |
| `tunnel_status` | `String` | "Inactive", "Charging", "Active" |
| `connected_to_world` | `Option<WorldCoords>` | set by `activate_tunnel` only if the neighbour world exists |
| `connected_to_sphere_id` | `Option<u64>` | never set to `Some` anywhere |
| `tunnel_color` | `String` | see 1.4 |
| `formed_at` | `Option<Timestamp>` | set on activation (`SYSTEM-server/src/lib.rs:6090`), cleared on collapse (6151) |

### 3.13 **[verified]** `storage_device` (public) — `SYSTEM-server/src/lib.rs:593-608`

| Field | Type | Notes |
|---|---|---|
| `device_id` | `u64` | PK, auto_inc |
| `owner_player_id` | `u64` | |
| `world_coords` | `WorldCoords` | |
| `position` | `DbVector3` | |
| `device_name` | `String` | |
| `capacity_per_frequency` | `u32` | default 1000 (6000 total) |
| `stored_composition` | `Vec<WavePacketSample>` | |
| `created_at` | `Timestamp` | |

### 3.14 **[verified]** `packet_transfer` (public) — `SYSTEM-server/src/lib.rs:610-636`

| Field | Type | Notes |
|---|---|---|
| `transfer_id` | `u64` | PK, auto_inc |
| `player_id` | `u64` | deprecated per comment |
| `composition` | `Vec<WavePacketSample>` | |
| `packet_count` | `u32` | |
| `route_waypoints` | `Vec<DbVector3>` | |
| `route_spire_ids` | `Vec<u64>` | sphere ids in route order |
| `destination_device_id` | `u64` | deprecated per comment |
| `initiated_at` | `Timestamp` | |
| `completed` | `bool` | |
| `current_leg` | `u32` | index into `route_spire_ids` |
| `leg_start_time` | `Timestamp` | |
| `state` | `String` | legacy pipeline state |
| `source_object_type` | `String` | "Player", "StorageDevice", "Miner" |
| `source_object_id` | `u64` | |
| `destination_object_type` | `String` | |
| `destination_object_id` | `u64` | |
| `current_leg_type` | `String` | "PendingAtObject", "ObjectToSphere", "ArrivedAtSphere", "SphereToSphere", "SphereToObject", "Completed" |
| `predicted_arrival_time` | `Timestamp` | |

Semantics are in `04-inventory-transfers-routing-charging.md`.

### 3.15 **[verified]** `wave_packet_source` (public) — `SYSTEM-server/src/lib.rs:693-713`

| Field | Type | Notes |
|---|---|---|
| `source_id` | `u64` | PK, auto_inc |
| `world_coords` | `WorldCoords` | |
| `position` | `DbVector3` | local |
| `velocity` | `DbVector3` | |
| `destination` | `DbVector3` | for client interpolation |
| `state` | `u8` | 0 moving, 1 arrived at h0, 2 rising, 3 stationary (`SYSTEM-server/src/lib.rs:51-54`) |
| `state_start_timestamp` | `u64` | MICROseconds since epoch |
| `wave_packet_composition` | `Vec<WavePacketSample>` | |
| `total_wave_packets` | `u32` | |
| `creation_time` | `u64` | ms |
| `lifetime_ms` | `u32` | stored; expiry cleanup is disabled (`SYSTEM-server/src/lib.rs:5273-5274`) |
| `last_dissipation` | `u64` | ms |
| `active_miner_count` | `u32` | |
| `last_depletion` | `u64` | ms |

The table keeps the old name in field `source_id`; the docs' "orb_id" is gone. Semantics in `03-sources-mining.md`.

### 3.16 **[untested]** `player_crystal` (public) — `SYSTEM-server/src/lib.rs:716-724`

| Field | Type | Notes |
|---|---|---|
| `player_id` | `u64` | PK |
| `crystal_type` | `CrystalType` | |
| `slot_count` | `u8` | 1 free, 2 paid (comment) |
| `chosen_at` | `u64` | |

Written only by `choose_crystal` (`SYSTEM-server/src/lib.rs:1481`, no client calls it) and `debug_give_crystal` (2042).

### 3.17 **[verified]** `wave_packet_extraction` (public) — `SYSTEM-server/src/lib.rs:727-741`

| Field | Type | Notes |
|---|---|---|
| `extraction_id` | `u64` | PK, auto_inc |
| `player_id` | `u64` | |
| `source_type` | `String` | "orb", "circuit", "device" |
| `source_id` | `u64` | |
| `packet_id` | `u64` | |
| `composition` | `Vec<WavePacketSample>` | |
| `total_count` | `u32` | |
| `departure_time` | `u64` | |
| `expected_arrival` | `u64` | |

Inserted by `extract_packets_v2` (`SYSTEM-server/src/lib.rs:3107`).

### 3.18 **[verified]** `mining_session` (public) — `SYSTEM-server/src/lib.rs:755-771`

| Field | Type | Notes |
|---|---|---|
| `session_id` | `u64` | PK, auto_inc |
| `player_identity` | `Identity` | |
| `source_id` | `u64` | |
| `crystal_composition` | `Vec<WavePacketSample>` | frequency filter |
| `circuit_id` | `u64` | always 0, "for future use" |
| `started_at` | `u64` | ms |
| `last_extraction` | `u64` | ms |
| `extraction_multiplier` | `f32` | 1.0 |
| `total_extracted` | `u32` | |
| `is_active` | `bool` | |

### 3.19 **[untested]** `broadcast_message` (public) — `SYSTEM-server/src/lib.rs:777-788`

| Field | Type | Notes |
|---|---|---|
| `message_id` | `u64` | PK, auto_inc |
| `sender_player_id` | `u64` | |
| `sender_name` | `String` | |
| `content` | `String` | |
| `sent_at` | `u64` | ms |
| `expires_at` | `u64` | `sent_at + 60000` (`SYSTEM-server/src/lib.rs:5837`) |

### 3.20 **[untested]** `player_chat_message` (public) — `SYSTEM-server/src/lib.rs:5875-5889`

| Field | Type | Notes |
|---|---|---|
| `message_id` | `u64` | PK, auto_inc |
| `sender_player_id` | `u64` | |
| `sender_name` | `String` | |
| `content` | `String` | |
| `position_x`, `position_y`, `position_z` | `f32` | sender position (not a `DbVector3`) |
| `sent_at` | `u64` | ms |
| `expires_at` | `u64` | `sent_at + 30000` (`SYSTEM-server/src/lib.rs:5907`) |

### 3.21 **[verified]** `game_loop_schedule` (public, scheduled) — `SYSTEM-server/src/lib.rs:4781-4789`

| Field | Type | Notes |
|---|---|---|
| `scheduled_id` | `u64` | PK, auto_inc |
| `scheduled_at` | `ScheduleAt` | `Interval(100 ms)` |

`scheduled(game_loop)` makes SpacetimeDB call `game_loop` with the row as argument each interval.

### 3.22 **[verified]** `game_tick_counter` (public) — `SYSTEM-server/src/lib.rs:4791-4798`

| Field | Type | Notes |
|---|---|---|
| `id` | `u32` | PK, always 0 (singleton) |
| `tick_count` | `u64` | incremented once per `game_loop` call |

---

## 4. Constants

### 4.1 Module-level `const` / `static` in `lib.rs`

| Name | Value | Line | Used for |
|---|---|---|---|
| **[verified]** `WORLD_RADIUS` | `300.0` | `SYSTEM-server/src/lib.rs:14` | spawn, source emission and movement, debug spawns |
| **[verified]** `SURFACE_OFFSET` | `1.0` | `SYSTEM-server/src/lib.rs:17` | player spawn height |
| **[verified]** `PACKET_SPEED` | `5.0` units/s | `SYSTEM-server/src/lib.rs:19` | transfer leg time (`SYSTEM-server/src/lib.rs:5448`) |
| **[legacy]** `MINING_PACKET_HEIGHT` | `1.0` | `SYSTEM-server/src/lib.rs:23` | defined, never read on the server |
| **[verified]** `OBJECT_PACKET_HEIGHT` | `1.0` | `SYSTEM-server/src/lib.rs:25` | leg time vertical part (5427, 5435) |
| **[verified]** `SPHERE_PACKET_HEIGHT` | `10.0` | `SYSTEM-server/src/lib.rs:27` | leg time vertical part (5427, 5435) |
| **[verified]** `SOURCE_MOVE_SPEED` | `6.0` units/s | `SYSTEM-server/src/lib.rs:34` | source horizontal speed |
| **[verified]** `SOURCE_TRAVEL_MIN` | `20.0` | `SYSTEM-server/src/lib.rs:36` | emitted source travel distance (min) |
| **[verified]** `SOURCE_TRAVEL_MAX` | `30.0` | `SYSTEM-server/src/lib.rs:38` | emitted source travel distance (exclusive max) |
| **[verified]** `SOURCE_HEIGHT_0` | `0.0` | `SYSTEM-server/src/lib.rs:40` | source start height |
| **[verified]** `SOURCE_HEIGHT_1` | `1.0` | `SYSTEM-server/src/lib.rs:42` | source final height |
| **[verified]** `SOURCE_RISE_SPEED` | `2.0` units/s | `SYSTEM-server/src/lib.rs:44` | source rise speed |
| **[verified]** `CIRCUIT_CHECK_RADIUS` | `30.0` | `SYSTEM-server/src/lib.rs:46` | count existing sources near a circuit |
| **[verified]** `DIRECTION_VARIANCE` | `0.196` rad | `SYSTEM-server/src/lib.rs:48` | ±π/16 jitter on emission direction |
| **[verified]** `SOURCE_STATE_MOVING_H` | `0` | `SYSTEM-server/src/lib.rs:51` | source FSM |
| **[verified]** `SOURCE_STATE_ARRIVED_H0` | `1` | `SYSTEM-server/src/lib.rs:52` | source FSM |
| **[verified]** `SOURCE_STATE_RISING` | `2` | `SYSTEM-server/src/lib.rs:53` | source FSM |
| **[verified]** `SOURCE_STATE_STATIONARY` | `3` | `SYSTEM-server/src/lib.rs:54` | source FSM |
| **[verified]** `FREQ_RED` | `0.0` | `SYSTEM-server/src/lib.rs:61` | 0 rad |
| **[verified]** `FREQ_YELLOW` | `1.047` | `SYSTEM-server/src/lib.rs:64` | π/3 |
| **[verified]** `FREQ_GREEN` | `2.094` | `SYSTEM-server/src/lib.rs:67` | 2π/3 |
| **[verified]** `FREQ_CYAN` | `3.142` | `SYSTEM-server/src/lib.rs:70` | π |
| **[verified]** `FREQ_BLUE` | `4.189` | `SYSTEM-server/src/lib.rs:73` | 4π/3 |
| **[verified]** `FREQ_MAGENTA` | `5.236` | `SYSTEM-server/src/lib.rs:76` | 5π/3 |
| **[verified]** `MAX_NEIGHBOR_DISTANCE` | `250.0` | `SYSTEM-server/src/lib.rs:84` | sphere adjacency for routing |
| **[verified]** `ROUTING_TABLE` | `static OnceLock<RoutingTable>` | `SYSTEM-server/src/lib.rs:88` | lazily built once per module instance (file 04) |

The six frequencies are rounded radian values on the unit circle:

$$
f_i = \frac{i\,\pi}{3}, \quad i = 0, 1, \dots, 5
$$

where $f_i$ is the frequency of color $i$ in the order Red, Yellow, Green, Cyan, Blue, Magenta. The stored constants are $f_i$ rounded to 3 decimals. Frequencies are compared either with a tolerance (two frequencies are "the same" when they differ by less than 0.01 in the merge loops, inventory 3.4) or exactly by bit pattern (`merge_sphere_transfers`, `SYSTEM-server/src/lib.rs:5172`).

### 4.2 Function-local `const` / `static` in `lib.rs`

| Name | Value | Line | Scope |
|---|---|---|---|
| **[legacy]** `LAST_CLEANUP` | `static OnceLock<Mutex<u64>>` | `SYSTEM-server/src/lib.rs:1681` | in `tick`; hourly session cleanup |
| **[untested]** `DISSIPATION_INTERVAL_MS` | `10000` | `SYSTEM-server/src/lib.rs:1898` | `process_orb_dissipation` |
| **[untested]** `DISSIPATION_RATE` | `1` packet | `SYSTEM-server/src/lib.rs:1899` | `process_orb_dissipation` |
| **[untested]** `DISSIPATION_PROBABILITY` | `0.5` | `SYSTEM-server/src/lib.rs:1900` | `process_orb_dissipation` |
| **[verified]** `EXTRACTION_COOLDOWN_MS` | `2000` | `SYSTEM-server/src/lib.rs:2965` | `extract_packets_v2` |
| **[verified]** `MAX_PER_FREQUENCY` | `5` | `SYSTEM-server/src/lib.rs:3722` | transfer batching |
| **[verified]** `MAX_TOTAL_PER_BATCH` | `30` | `SYSTEM-server/src/lib.rs:3723` | transfer batching |
| **[verified]** `R` | `300.0` | `SYSTEM-server/src/lib.rs:4434`, `4650`, `6173` | spire geometry |
| **[verified]** `SQRT2` | `1.414213562373095` | `SYSTEM-server/src/lib.rs:4651`, `5595`, `6174` | spire geometry |
| **[verified]** `SQRT3` | `1.732050807568877` | `SYSTEM-server/src/lib.rs:4652`, `5596`, `6175` | spire geometry |
| **[verified]** `DISTRIBUTION_SPHERE_HEIGHT` | `10.0` | `SYSTEM-server/src/lib.rs:4690` | sphere height above surface |
| **[legacy]** `QUANTUM_TUNNEL_HEIGHT` | `20.0` | `SYSTEM-server/src/lib.rs:4691` | defined but unused on the server; Unity uses 20 (see 4.4) |
| **[legacy]** `DEBUG_COUNTER` | `static mut u32` | `SYSTEM-server/src/lib.rs:5747` | log throttling in source movement |

### 4.3 Notable inline literals (owned by other files)

These are not `const` but are game rules. Each owning file specifies them.

- **[verified]** Emitted source: 80 to 119 packets (`rng.gen_range(80..120)`, `SYSTEM-server/src/lib.rs:1781`), split 80 % primary / 20 % secondary (`SYSTEM-server/src/lib.rs:5653`), `lifetime_ms = 600000` (`SYSTEM-server/src/lib.rs:1799`). File 03.
- **[verified]** Player inventory cap 300 (`SYSTEM-server/src/lib.rs:3186`, `3690`). File 04.
- **[verified]** Storage capacity 1000 per frequency (`SYSTEM-server/src/lib.rs:605`, `4767`). File 04.
- **[untested]** Broadcast message lifetime 60 s, player chat lifetime 30 s (`SYSTEM-server/src/lib.rs:5837`, `5907`). File 06.
- **[verified]** Player name length 1-20 (`SYSTEM-server/src/lib.rs:1199`). File 01.
- **[untested]** World spacing 10000 in `calculate_spawn_position` (`SYSTEM-server/src/lib.rs:1160-1162`). See 1.2.
- **[verified]** Circuit defaults: 8 sources per emission, 10000 ms interval (`SYSTEM-server/src/lib.rs:4610`, `4620`). File 02.
- **[untested]** Tunnel decay per 5-minute pulse: Charging −0.5, Active −1.0, genesis exempt (`SYSTEM-server/src/lib.rs:6126-6136`). File 05.

### 4.4 Client and bot mirrors of server constants

| Value | Server | Unity client | Headless bot | Match? |
|---|---|---|---|---|
| World radius | 300 (`SYSTEM-server/src/lib.rs:14`) | 300 (`SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:17`); 3000 in fallback spawn (`SYSTEM-client-3d/Assets/Scripts/Game/WorldManager.cs:913`) | 300 (`SYSTEM-headless-client/src/World/WorldManager.cs:66`) | **mismatch** in Unity `WorldManager.CalculateFallbackSpawnPosition` (only used when no `WorldController` radius is available, `WorldManager.cs:916-918`) |
| Surface offset | 1 (`SYSTEM-server/src/lib.rs:17`) | 1 (`SYSTEM-client-3d/Assets/Scripts/Game/PlayerController.cs:79`, `WorldManager.cs:914`) | 1 (`SYSTEM-headless-client/src/World/WorldManager.cs:67`) | yes |
| Mining packet height | 1 (`SYSTEM-server/src/lib.rs:23`) | 1 (`CircuitConstants.cs:78`) | — | yes |
| Object packet height | 1 (`SYSTEM-server/src/lib.rs:25`) | 1 (`CircuitConstants.cs:109`) | — | yes |
| Sphere packet height | 10 (`SYSTEM-server/src/lib.rs:27`) | 10 (`CircuitConstants.cs:115`) | — | yes |
| Source move speed | 6 (`SYSTEM-server/src/lib.rs:34`) | 6 (`CircuitConstants.cs:97`; `SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:26`) | — | yes |
| Source rise speed | 2 (`SYSTEM-server/src/lib.rs:44`) | 2 (`CircuitConstants.cs:103`; `ServerDrivenMovement.cs:27`) | — | yes |
| Source start / final height | 0 / 1 (`SYSTEM-server/src/lib.rs:40-42`) | 0 / 1 (`CircuitConstants.cs:85`, `91`; `ServerDrivenMovement.cs:28-29`) | — | yes |
| Six frequencies | `SYSTEM-server/src/lib.rs:61-76` | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/FrequencyConstants.cs:12-17`; `SYSTEM-client-3d/Assets/Scripts/Game/TransferWindow.cs:39-44` | — | yes |
| Distribution sphere height | 10 (`SYSTEM-server/src/lib.rs:4690`) | sphere drawn at the server position (`SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs:269-271`); but `CircuitConstants.DISTRIBUTION_SPHERE_HEIGHT = 45` (`CircuitConstants.cs:58`, used by `Circuits/DistributionSphere.cs:16`) | — | **mismatch** in the older `Circuits/` visualization path |
| Tunnel ring height | 20 (comment-only const, `SYSTEM-server/src/lib.rs:4691`) | 20 (`EnergySpireManager.cs:28`, applied at 324-326); `CircuitConstants.RING_ASSEMBLY_HEIGHT = 67.5` (`CircuitConstants.cs:64`, used by `Circuits/RingAssemblyController.cs:18`) | — | **mismatch** in the older `Circuits/` path |
| Distribution sphere radius | 40 (stored field, `SYSTEM-server/src/lib.rs:4713`) | 40 (`CircuitConstants.cs:56`); `EnergySpireManager` primitive uses serialized 1.5 (`EnergySpireManager.cs:24`) | — | visual only |
| 26 spire positions | `SYSTEM-server/src/lib.rs:4655-4687` | `EnergySpireManager.cs:513-555` | — | yes |
| Tunnel color names | `SYSTEM-server/src/lib.rs:4447-4465` | `EnergySpireManager.cs:495-510` (unknown → gray) | — | yes |
| World lattice spacing | 10000 (`SYSTEM-server/src/lib.rs:1160`) | 3000 (`CircuitConstants.cs:25`) | — | **mismatch** |
| Mining range | none: `start_mining_v2` has no distance check (`SYSTEM-server/src/lib.rs:2847-2919`) | 20 (`SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:23`) | 20 (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:18`) | client-only rule |
| Extraction interval | 2000 ms cooldown (`SYSTEM-server/src/lib.rs:2965`) | 2 s (`MiningManager.cs:62`) | 2 s (`SYSTEM-headless-client/src/Mining/MiningController.cs:25`) | yes |
| Inventory cap | 300 (`SYSTEM-server/src/lib.rs:3186`) | — | 300 (`SYSTEM-headless-client/src/Inventory/InventoryTracker.cs:12`) | yes |
| Position update interval | — | 0.1 s (`PlayerController.cs:90`) | 0.1 s (`SYSTEM-headless-client/src/World/WorldManager.cs:68`) | client-only |
| Walk speed | comment says source speed 6 = "player walk speed" (`SYSTEM-server/src/lib.rs:33`) | — | 10 (`SYSTEM-headless-client/src/World/WorldManager.cs:69`) | comment disagrees with bot |

Frequency-to-color mapping on each side:

- **[legacy]** Server `to_color_string` (unused) thresholds in radians: below 0.5 Red, below 1.5 Yellow, below 2.5 Green, below 3.5 Cyan, below 4.5 Blue, else Magenta (`SYSTEM-server/src/lib.rs:656-668`).
- **[untested]** Unity `FrequencyConstants.GetColorForFrequency` normalizes first and then thresholds (`FrequencyConstants.cs:42-53`):

  $$
  u = \frac{f}{2\pi}
  $$

  where $f$ is the frequency in radians and $u$ the normalized value. Then: $u$ below 0.1 is Red, below 0.25 Yellow, below 0.4 Green, below 0.55 Cyan, below 0.75 Blue, else Magenta. Both mappings agree on the six standard frequencies; they disagree only for non-standard values.
- **[untested]** Unity display colors (RGBA) `CircuitConstants.cs:142-147`: Red (1, 0.2, 0.2), Green (0.2, 1, 0.2), Blue (0.2, 0.2, 1), Yellow (1, 1, 0.2), Cyan (0.2, 1, 1), Magenta (1, 0.2, 1).

---

## 5. Game loop schedule

### 5.1 Installation

- **[verified]** `__init__` (`#[spacetimedb::reducer(init)]`, `SYSTEM-server/src/lib.rs:6337-6354`) runs once when the database is first published (and again after a `--delete-data` publish). In order it calls `spawn_all_26_spires(0,0,0)`, `spawn_6_cardinal_circuits(0,0,0)`, `start_game_loop`. Any `Err` aborts init. Evidence: `.claude/current-session-status.md:245-257`.
- **[verified]** `start_game_loop` (`SYSTEM-server/src/lib.rs:4855-4870`) returns `Err("Game loop is already running")` if `game_loop_schedule` has any row. Otherwise it inserts one row with `ScheduleAt::Interval(100 ms)`.
- **[verified]** The schedule row persists across normal (non-wipe) publishes, so the loop keeps running (`.claude/current-session-status.md:257`).
- **[untested]** `stop_game_loop` (`SYSTEM-server/src/lib.rs:4873-4881`) deletes every schedule row. Neither it nor `start_game_loop` is called by a client; both are CLI-only.

### 5.2 Tick

- **[verified]** `game_loop(ctx, _arg: GameLoopSchedule)` (`SYSTEM-server/src/lib.rs:4805-4852`) runs every 100 ms (10 Hz). Each call first reads the singleton `game_tick_counter` row `id = 0` and replaces it with `tick_count + 1`; if missing it inserts `tick_count = 1` (`SYSTEM-server/src/lib.rs:4808-4825`). Call the new value $n$.
- **[verified]** A pulse with period $p$ ticks fires on tick $n$ when

  $$
  n \bmod p = 0
  $$

  where $n$ is the post-increment tick count. With a tick of $\Delta t = 100$ ms the pulse period in time is $p \cdot \Delta t$.

| Cadence | Condition | Work, in call order | Line | Tag |
|---|---|---|---|---|
| every tick (100 ms) | always | `process_packet_transfers` — arrivals of transfer legs, dispatched on `current_leg_type` (`SYSTEM-server/src/lib.rs:4889`) | `SYSTEM-server/src/lib.rs:4828` | **[verified]** |
| every tick (100 ms) | always | `process_source_movement` — source FSM: horizontal move, start rising, vertical rise (`SYSTEM-server/src/lib.rs:5689`) | `SYSTEM-server/src/lib.rs:4831` | **[verified]** |
| 20 ticks (2 s) | tick count divisible by 20 | `two_second_pulse` — Object→Sphere departures (max one per source object per pulse), then Sphere→Object departures for transfers at their last sphere (`SYSTEM-server/src/lib.rs:5093-5148`) | `SYSTEM-server/src/lib.rs:4834-4836` | **[verified]** |
| 100 ticks (10 s) | tick count divisible by 100 | `ten_second_pulse` step 1 (`SYSTEM-server/src/lib.rs:5220-5254`): group `ArrivedAtSphere` transfers that still have hops by (current sphere, next sphere); merge each multi-transfer group via `merge_sphere_transfers`; `depart_sphere_to_sphere` | `SYSTEM-server/src/lib.rs:4839-4840` | **[untested]** |
| 100 ticks (10 s) | tick count divisible by 100 | `ten_second_pulse` step 2 (`SYSTEM-server/src/lib.rs:5256-5268`): `process_circuit_emission` for each circuit whose interval elapsed, then set `last_emission_time` to now (bots mined the emitted sources) | `SYSTEM-server/src/lib.rs:4839-4840` | **[verified]** |
| 100 ticks (10 s) | tick count divisible by 100 | `ten_second_pulse` step 3 (`SYSTEM-server/src/lib.rs:5271`): `process_orb_dissipation` (50 % chance to lose 1 packet per source per 10 s) | `SYSTEM-server/src/lib.rs:4839-4840` | **[untested]** |
| 100 ticks (10 s) | tick count divisible by 100 | `cleanup_expired_broadcast_messages` (`SYSTEM-server/src/lib.rs:5855`), `cleanup_expired_player_chat_messages` (`SYSTEM-server/src/lib.rs:5928`): delete rows whose `expires_at` is at or before now | `SYSTEM-server/src/lib.rs:4842-4843` | **[untested]** |
| 3000 ticks (5 min) | tick count divisible by 3000 | `process_tunnel_decay` (`SYSTEM-server/src/lib.rs:6116`) — genesis tunnels skipped | `SYSTEM-server/src/lib.rs:4847-4849` | **[untested]** |

- **[verified]** `game_loop` calls no reducers, only helpers. The legacy reducers `tick`, `tick_player_transfers`, `world_sphere_pulse`, `complete_transfer` are not reachable from it (inventory 3.3).
- **[legacy]** The old manual `tick` reducer (`SYSTEM-server/src/lib.rs:1673-1715`) did circuit emission, dissipation, hourly `cleanup_expired_sessions` (1685-1689) and `cleanup_old_extractions` (1711). `game_loop` took over emission and dissipation only. Nothing runs session cleanup or extraction cleanup now.
- **[untested]** Emission timing: on each 10 s pulse a circuit emits when (`SYSTEM-server/src/lib.rs:5259`)

  $$
  t \ge t_{last} + I
  $$

  where $t$ is the current time in ms since epoch, $t_{last}$ is the circuit's `last_emission_time` and $I$ its `emission_interval_ms` (10000). A fresh circuit (`last_emission_time` 0) emits on the first 10 s pulse. If the scheduler delivers a pulse a few ms early, that circuit skips to the next pulse (20 s). Not observed; flagged in notes.
- **[untested]** Error handling: `process_packet_transfers`, `two_second_pulse` and `ten_second_pulse` are called with `?` (`SYSTEM-server/src/lib.rs:4828`, `4835`, `4840`). Inside `ten_second_pulse`, `depart_sphere_to_sphere`, `merge_sphere_transfers` and `process_circuit_emission` also use `?` (5246, 5251-5252, 5260). Looks wrong: one `Err` rolls back the whole tick including the counter increment, so the same $n$ repeats every 100 ms and the failing pulse retries forever, stalling all later pulses. `two_second_pulse` instead logs and continues per transfer (5115-5124, 5138-5142).

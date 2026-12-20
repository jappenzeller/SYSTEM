# 02 — Worlds and spires

Scope: how `world` rows come into existence, and what per-world infrastructure (distribution spheres, quantum tunnels, world circuits, the legacy energy spire) is created, where, and with which initial values. Tunnel charging, activation, travel and world growth are in `04-inventory-transfers-routing-charging.md` and `05-tunnels-travel-growth.md`; this file only cross-references them.

Geometry terms ($R$, base point $\vec{b}$, the 26 direction names and colors) are defined in `00-overview.md` section 1.4.

---

## 1. World rows

### 1.1 **[verified]** Seven initial worlds: `init_worlds`

`init_worlds` (`SYSTEM-server/src/lib.rs:1493-1532`) is a plain helper, not a reducer.

- **[verified]** Only caller: `create_player` (`SYSTEM-server/src/lib.rs:1204-1208`). It runs when no `world` row has `world_coords == (0,0,0)`. The check happens after the name-length check (1199-1202) and BEFORE the "player already exists" check (1211-1215). If `create_player` later returns `Err`, the transaction rolls back, so the world rows are not kept.
- **[verified]** It inserts seven rows, in this order, with `world_id: 0` so `auto_inc` assigns ids (`SYSTEM-server/src/lib.rs:1497-1525`):

| Coords | `world_name` | `world_type` | `shell_level` |
|---|---|---|---|
| (0, 0, 0) | Genesis | Core | 0 |
| (1, 0, 0) | East Prime | Prime | 1 |
| (−1, 0, 0) | West Prime | Prime | 1 |
| (0, 1, 0) | North Prime | Prime | 1 |
| (0, −1, 0) | South Prime | Prime | 1 |
| (0, 0, 1) | Upper Prime | Prime | 1 |
| (0, 0, −1) | Lower Prime | Prime | 1 |

- **[verified]** Evidence: bots created players on a fresh deploy and `activate_tunnel` connected (0,0,0) → (0,1,0), which requires the (0,1,0) row to exist (`.claude/current-session-status.md:342-349`).
- **[untested]** The guard checks only genesis. If genesis exists, no shell-1 rows are re-created even if some are missing. There is no uniqueness on `world.world_coords` (`SYSTEM-server/src/lib.rs:519`), so duplicates are prevented only by this check.
- **[verified]** Naming: ±Z worlds are called "Upper"/"Lower" here, while the tunnel directions for ±Z are "Forward"/"Back" (`SYSTEM-server/src/lib.rs:6047-6048`). Only the coords matter to code.

### 1.2 **[verified]** `__init__` creates no world rows

`__init__` (`SYSTEM-server/src/lib.rs:6337-6354`) creates spires and circuits for (0,0,0) and starts the game loop, but inserts NO `world` row. Between a fresh deploy and the first `create_player`, the genesis infrastructure exists without its world row. Circuit emission does not check for a world row (`SYSTEM-server/src/lib.rs:1717-1815`), so sources are emitted on genesis from the first 10 s pulse.

### 1.3 **[untested]** Worlds created by `check_and_spawn_world`

`check_and_spawn_world(x, y, z)` (`SYSTEM-server/src/lib.rs:6267-6330`) is the only other code that inserts a `world` row (6316). The conditions and why they can never be met are in `05-tunnels-travel-growth.md`. When it does insert, the row is:

- `world_name` = `"World (x,y,z)"` (6307).
- `world_type` = `"Genesis"` if the coords are (0,0,0), else `"Cardinal"` (6306).
- `shell_level` = Chebyshev distance, see `00-overview.md` 1.1 (6305).

It then calls `spawn_spires_for_world` and `spawn_circuits_for_world` for the new coords (6322, 6325), described in section 3.

### 1.4 **[broken]** Shell-1 worlds have no spires or circuits

- Nothing creates spheres, tunnels or circuits for the six shell-1 worlds. `__init__` covers only (0,0,0) (`SYSTEM-server/src/lib.rs:6342`, `6345`). `check_and_spawn_world` returns early when the world row already exists (`SYSTEM-server/src/lib.rs:6281-6284`), and the six shell-1 rows always exist after the first `create_player`.
- Result: a player who travels to a shell-1 world finds no circuits (so no sources are emitted there) and no spheres or tunnels (so no transfers, no charging, no onward travel). They stay empty unless `spawn_all_26_spires` and `spawn_6_cardinal_circuits` are called by hand for those coords. See inventory 3.7.

---

## 2. Per-world infrastructure

One "spire" in the docs is the pair (distribution sphere, quantum tunnel) at one of the 26 directions, optionally with a world circuit at the same direction. The three rows are linked ONLY by equal (`world_coords`, `cardinal_direction`) strings; there are no id references between them.

### 2.1 **[verified]** Distribution sphere (`distribution_sphere`)

Mid-level routing node. Table definition: `00-overview.md` 3.11.

- **[verified]** Initial values on creation (`SYSTEM-server/src/lib.rs:4708-4717`): `sphere_id` 0 (auto_inc), `world_coords` = target world, `cardinal_direction` = direction name, `sphere_position` as below, `sphere_radius` 40, `packets_routed` 0, `last_packet_time` = creation timestamp, `transit_buffer` empty.
- **[verified]** Position stored by `spawn_all_26_spires` is the base point pushed out along the outward normal by the sphere height (`SYSTEM-server/src/lib.rs:4693-4705`):

  $$
  \vec{s} = \vec{b} + H_s\,\frac{\vec{b}}{\lVert \vec{b} \rVert}
  $$

  where $\vec{b}$ is the direction's base point on the surface (`00-overview.md` 1.4), $H_s = 10$ is `DISTRIBUTION_SPHERE_HEIGHT` (`SYSTEM-server/src/lib.rs:4690`) and $\vec{s}$ is the stored `sphere_position`. Because every base point has length $R = 300$, every sphere sits at radius 310.

  | Class | Each non-zero coordinate of $\vec{s}$ |
  |---|---|
  | cardinal | ±310 |
  | edge | ±219.203 |
  | vertex | ±178.979 |

  Example: Forward = (0, 0, 310), NorthForward = (0, 219.203, 219.203), North = (0, 310, 0). These match the routing example in `CLAUDE.md` ("Forward(5) at (0, 0, 310)", "NorthForward(11) at (0, 219.2, 219.2)").
- **[verified]** `sphere_radius` (40) is stored but never read by server logic. It is the visual size intent only.
- **[verified]** `sphere_id` order: rows are inserted in the order of the table in `00-overview.md` 1.4, so on a fresh database North = 1 ... SouthWestBack = 26. Routing logs and docs rely on these ids (`SYSTEM-server/src/lib.rs:181-202` logs route 5 → 1 specifically). Ids are NOT stable if spires are spawned in a different order or for more worlds.

### 2.2 **[verified]** Routing adjacency between spheres

The routing graph (built in `RoutingTable::build`, `SYSTEM-server/src/lib.rs:101-210`; behavior in file 04) connects two spheres when their straight-line distance is below `MAX_NEIGHBOR_DISTANCE = 250` (`SYSTEM-server/src/lib.rs:84`, `130`). For two points at the same radius the distance is the chord:

$$
d = 2\,r\,\sin\!\left(\frac{\theta}{2}\right)
$$

where $r$ is the sphere radius from the world centre (310 for spheres from `spawn_all_26_spires`, 300 for spheres placed on the surface) and $\theta$ the angle between the two directions.

| Pair | $\theta$ | $d$ at $r = 310$ | $d$ at $r = 300$ | Neighbours? |
|---|---|---|---|---|
| cardinal – adjacent edge (e.g. North–NorthEast) | 45° | 237.26 | 229.61 | yes |
| edge – adjacent vertex (e.g. NorthEast–NorthEastForward) | 35.26° | 187.80 | 181.74 | yes |
| cardinal – adjacent vertex | 54.74° | 285.01 | 275.82 | no |
| edge – edge sharing a cardinal (e.g. NorthEast–NorthForward) | 60° | 310.00 | 300.00 | no |
| cardinal – adjacent cardinal | 90° | 438.41 | 424.26 | no |

- **[verified]** Resulting degrees: each cardinal has 4 edge neighbours, each edge has 2 cardinal + 2 vertex neighbours, each vertex has 3 edge neighbours. The code comment "Cardinal↔Edge (~230) and Edge↔Vertex (~182)" (`SYSTEM-server/src/lib.rs:83`) uses the surface radius 300; the actual spheres at 310 give 237 and 188, still under 250.
- **[verified]** The routing table is a process-wide `static OnceLock` (`SYSTEM-server/src/lib.rs:88`) built once, from the spheres of whichever world is asked for first (`SYSTEM-server/src/lib.rs:276-294`). Today only genesis has spheres, so it is correct for genesis. Cross-file: file 04 covers the multi-world consequence.

### 2.3 **[verified]** Quantum tunnel (`quantum_tunnel`)

Top-level ring; accumulates charge and forms inter-world links. Table definition: `00-overview.md` 3.12.

- **[verified]** Initial values on creation (`SYSTEM-server/src/lib.rs:4721-4731`): `tunnel_id` 0 (auto_inc), `world_coords` = target world, `cardinal_direction` = direction name, `ring_charge` 0.0, `tunnel_status` "Inactive", `connected_to_world` None, `connected_to_sphere_id` None, `tunnel_color` from the direction (Green/Red/Blue cardinal, Yellow/Cyan/Magenta edge, White vertex; `00-overview.md` 1.4), `formed_at` None.
- **[verified]** A tunnel has NO stored position. Its location is implied by its direction. Unity draws it at the surface base point plus 20 units along the normal (`SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs:28`, `324-326`):

  $$
  \vec{t} = \vec{b} + H_t\,\frac{\vec{b}}{\lVert \vec{b} \rVert}
  $$

  where $\vec{b}$ is the base point (Unity's copy, `EnergySpireManager.cs:513-555`), $H_t = 20$ is the serialized `tunnelHeightOffset` and $\vec{t}$ the drawn ring position (radius 320). The server's `QUANTUM_TUNNEL_HEIGHT = 20.0` (`SYSTEM-server/src/lib.rs:4691`) documents the same value but is unused.
- **[verified]** `tunnel_id` order matches `sphere_id` order (1..26 on a fresh database). "Tunnel 1" = North on genesis (`.claude/current-session-status.md:349`).
- **[untested]** `connected_to_sphere_id` is never set to `Some` anywhere in `lib.rs`.
- **[untested]** Only the six cardinal tunnels can ever be activated: `direction_to_offset` errors for the 20 edge and vertex names (`SYSTEM-server/src/lib.rs:6041-6051`). Charging, decay and activation: files 04 and 05.

### 2.4 **[verified]** World circuit (`world_circuit`)

Ground-level source emitter. Table definition: `00-overview.md` 3.9.

- **[verified]** Default circuit created by `spawn_6_cardinal_circuits` (`SYSTEM-server/src/lib.rs:4609-4622`) and `spawn_circuits_for_world` (`SYSTEM-server/src/lib.rs:6251-6260`): `circuit_id` 0 (auto_inc), `world_coords` = target world, `cardinal_direction` ∈ {North, South, East, West, Forward, Back}, `circuit_type` "Basic", `qubit_count` 1, `sources_per_emission` 8, `emission_interval_ms` 10000, `last_emission_time` 0 ("not yet emitted").
- **[verified]** Circuit ids on a fresh database: North 1, South 2, East 3, West 4, Forward 5, Back 6 (insertion order, `SYSTEM-server/src/lib.rs:4588-4595`).
- **[verified]** A circuit has NO stored position. The server places it at the surface point of its direction using `get_cardinal_position` (`SYSTEM-server/src/lib.rs:4433-4444`, used at 1722). That helper knows only the six cardinals; any other name returns the North point (300 on Y). Unity draws the circuit base at the same surface point (`EnergySpireManager.cs:219-224`).
- **[verified]** `circuit_type` and `qubit_count` are stored only; no logic reads them.
- **[verified]** Emission (summary; full rules in `03-sources-mining.md`): on each 10 s pulse whose time is past the interval (`SYSTEM-server/src/lib.rs:5257-5268`), `process_circuit_emission` (`SYSTEM-server/src/lib.rs:1717-1815`) counts sources in the same world within `CIRCUIT_CHECK_RADIUS` of the circuit point and tops them up:

  $$
  m = \max(0,\ S - k)
  $$

  where $S$ is `sources_per_emission` (8), $k$ is the number of `wave_packet_source` rows with the same `world_coords` whose `position` is closer than 30 units to the circuit point (`SYSTEM-server/src/lib.rs:1725-1730`), and $m$ is how many new sources are spawned (`saturating_sub`, 1733). Each new source has primary frequency from the circuit's direction (Green N/S, Red E/W, Blue Forward/Back; `SYSTEM-server/src/lib.rs:1758`, `5571-5589`). After the call, `last_emission_time` is set to now even when $m = 0$ (`SYSTEM-server/src/lib.rs:5262-5266`).
- **[untested]** `CLAUDE.md` describes WorldCircuit as "optional, not currently used". The code uses it: it is the only source of new wave packet sources in normal play.

### 2.5 **[legacy]** Energy spire (`energy_spire`)

The `energy_spire` table (`SYSTEM-server/src/lib.rs:540-554`) is marked deprecated in favour of distribution sphere + quantum tunnel (542). No code reads or writes it. The reducer `create_energy_spire` does NOT write to it (section 3.6).

---

## 3. Setup reducers and helpers

None of these reducers check the caller's identity; any connected client may call them. None of them check for existing rows, so calling one twice for the same world creates duplicate spheres, tunnels or circuits with new ids. None of them check that a `world` row exists for the coords.

### 3.1 **[verified]** `__init__`

- `#[spacetimedb::reducer(init)]`, `SYSTEM-server/src/lib.rs:6337-6354`. Runs once on first publish, and again after a `--delete-data` publish.
- Calls, in order, with `?` (any error aborts init): `spawn_all_26_spires(ctx, 0, 0, 0)` (6342), `spawn_6_cardinal_circuits(ctx, 0, 0, 0)` (6345), `start_game_loop(ctx)` (6349).
- Result on a fresh database: 26 spheres, 26 tunnels, 6 circuits on genesis; game loop at 10 Hz. Log lines "[Init] Created 26 energy spires", "[Init] Created 6 cardinal circuits", "[Init] Started game loop at 10Hz" (`.claude/current-session-status.md:251-253`).

### 3.2 **[verified]** `spawn_all_26_spires(world_x, world_y, world_z)`

- `SYSTEM-server/src/lib.rs:4636-4740`. Reducer; in practice called only by `__init__` for (0,0,0).
- For each of the 26 directions, in table order (`SYSTEM-server/src/lib.rs:4655-4687`): insert one distribution sphere at radius 310 (2.1) and one quantum tunnel (2.3) with the listed color.
- Always returns `Ok`. Logs "Created 26 spires (spheres at R+10, tunnels at R+20)" (4738).

### 3.3 **[verified]** `spawn_6_cardinal_circuits(world_x, world_y, world_z)`

- `SYSTEM-server/src/lib.rs:4573-4632`. Reducer; in practice called only by `__init__` for (0,0,0).
- For each of North, South, East, West, Forward, Back: if NO distribution sphere exists with the same `world_coords` and `cardinal_direction` (full scan, 4599-4601), log a warning and skip; otherwise insert the default circuit (2.4).
- Always returns `Ok`. The final log says "Created 6 circuits" even when some were skipped (4630).
- Order dependency: it must run after the spheres exist. `__init__` respects that.

### 3.4 **[untested]** `spawn_spires_for_world(ctx, world_coords)` (helper)

- `SYSTEM-server/src/lib.rs:6171-6244`. Plain function; only caller is `check_and_spawn_world` (6322), which nothing calls.
- Same 26 names, base points and colors as `spawn_all_26_spires` (6178-6210). Same initial sphere and tunnel values.
- Difference: it stores the base point itself, `sphere_position = (x, y, z)` (6213, 6220), so spheres sit ON the surface at radius 300, not at 310. Looks wrong: a copy that drifted from `spawn_all_26_spires`; packet legs and Unity sphere rendering assume the +10 height (`SPHERE_PACKET_HEIGHT`, `SYSTEM-server/src/lib.rs:27`; `EnergySpireManager.cs:271` draws at the stored position).

### 3.5 **[untested]** `spawn_circuits_for_world(ctx, world_coords)` (helper)

- `SYSTEM-server/src/lib.rs:6246-6265`. Plain function; only caller is `check_and_spawn_world` (6325).
- Inserts the six default cardinal circuits (2.4) WITHOUT the sphere-exists check that `spawn_6_cardinal_circuits` does. Always returns `Ok`.

### 3.6 **[legacy]** `create_energy_spire(world_x, world_y, world_z, pos_x, pos_y, pos_z, direction)`

- `SYSTEM-server/src/lib.rs:4393-4425`. Comment: "TESTING: Create energy spire for testing".
- Inserts ONE distribution sphere at the exact given position with the given direction string, `sphere_radius` 40, empty buffer. It creates no tunnel and no `energy_spire` row. No validation of the direction name or position.
- No client or doc calls it (inventory 3.5). Superseded by `spawn_all_26_spires`.

### 3.7 **[legacy]** `spawn_main_spires(world_x, world_y, world_z)`

- `SYSTEM-server/src/lib.rs:4471-4523`. CLI only per docs (inventory 3.5).
- For North, South, East, West, Forward, Back: inserts a distribution sphere at `get_cardinal_position(direction)`, i.e. ON the surface at radius 300 (no +10), and a tunnel with `get_tunnel_color(direction)` and the usual initial values.
- Superseded by `spawn_all_26_spires`. Running both for one world gives two spheres and two tunnels per cardinal.

### 3.8 **[untested]** `spawn_circuit_at_spire(world_x, world_y, world_z, cardinal_direction, circuit_type, qubit_count, sources_per_emission, emission_interval_ms)`

- `SYSTEM-server/src/lib.rs:4525-4571`. CLI only per docs.
- Returns `Err("No distribution sphere at {dir} on world (x,y,z). Spawn spires first.")` if no sphere matches (`world_coords`, `cardinal_direction`) (4543-4551).
- Otherwise inserts a circuit with the given parameters and `last_emission_time` 0. No validation of the values (an interval of 0 would emit on every 10 s pulse; 0 sources would never emit).
- Looks wrong: a circuit at an edge or vertex direction passes the sphere check but emits from the North pole, because `get_cardinal_position` only knows the six cardinals (`SYSTEM-server/src/lib.rs:4442`), and its primary frequency falls back per `get_direction_frequency` (`SYSTEM-server/src/lib.rs:5571-5589`).

### 3.9 **[verified]** `debug_test_tunnel_charging(cardinal_direction)`

- `SYSTEM-server/src/lib.rs:2214-2251`. Debug; listed here because it addresses spires by direction. Behavior belongs to file 04.
- Looks up the sphere and tunnel for the direction on genesis (0,0,0) only (2221-2234); errors "Sphere not found for direction" / "Tunnel not found for direction" otherwise. Adds 1.0 charge (capped at 100) and moves "Inactive" to "Charging".

---

## 4. Client side of spire placement (Unity)

- **[untested]** `EnergySpireManager` (`SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs`) receives sphere, tunnel and circuit rows through `SpacetimeDBEventBridge` (`SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs:269-277`) and places:
  - spheres at the server `sphere_position` as-is (`EnergySpireManager.cs:269-271`);
  - tunnels at its own copy of the base point + 20 along the normal (`EnergySpireManager.cs:324-326`);
  - circuits at its own copy of the base point (`EnergySpireManager.cs:219-220`);
  - each object rotated so local up = outward normal (`EnergySpireManager.cs:224`, `274`, `329`).
- **[untested]** Tunnel color names map to Unity colors Red/Green/Blue/Yellow/Cyan/Magenta/White via serialized fields; anything else is gray (`EnergySpireManager.cs:34-42`, `495-510`). Emission brightness scales with charge divided by 100 (`EnergySpireManager.cs:312`).
- **[untested]** Placement uses only local positions; `EnergySpireManager` has no `world_coords` filter of its own. Whether rows from other worlds reach it depends on subscriptions (open question in notes).
- **[untested]** The older `SYSTEM-client-3d/Assets/Scripts/Circuits/` path uses different heights (sphere 45, ring 67.5; `CircuitConstants.cs:58`, `64`). See `00-overview.md` 4.4.

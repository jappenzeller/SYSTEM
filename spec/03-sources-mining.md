# 03 — Wave Packet Sources and Mining

Scope: how wave packet sources are created (circuit emission and debug spawns), how they move and dissipate, the six frequencies and their colors, and mining v2 (sessions, extraction, capture, claim) on the server and in the headless bot.
Inventory storage and transfers are in file 04. The automaton FSM as a whole is in file 07.

## 1. Data types and tables

### 1.1 `WavePacketSample` and `WavePacketSignature`

- **[verified]** `WavePacketSample { frequency: f32, amplitude: f32, phase: f32, count: u32 }` is the unit of every composition: sources, crystals, extractions, inventories, transfers (`SYSTEM-server/src/lib.rs:673-679`).
- **[verified]** All server spawn paths write `amplitude = 1.0` and `phase = 0.0` for the six base frequencies (e.g. `SYSTEM-server/src/lib.rs:5659-5673`, `SYSTEM-server/src/lib.rs:2374-2379`). The one exception is the legacy `emit_wave_packet_source` (section 2.4).
- **[legacy]** `WavePacketSignature { frequency, amplitude, phase }` and its `to_color_string()` exist but nothing calls them (`SYSTEM-server/src/lib.rs:642-671`).
- **[legacy]** `CrystalType { Red, Green, Blue }` (`SYSTEM-server/src/lib.rs:682-687`) is only used by `player_crystal`, which mining v2 ignores (section 5.8).

### **[verified]** 1.2 Table `wave_packet_source` (public)

`SYSTEM-server/src/lib.rs:693-713`.

| Field | Type | Meaning |
|---|---|---|
| `source_id` | u64, PK, auto_inc | Source id. Clients and old docs call it "orb". |
| `world_coords` | WorldCoords | World the source lives on. All debug spawns hard-code (0,0,0). |
| `position` | DbVector3 | World-local position. For a moving source this is the position at the start of the current state, not the live position. |
| `velocity` | DbVector3 | Tangent velocity while moving, radial velocity while rising, zero otherwise. |
| `destination` | DbVector3 | Target point on the surface at height 0. |
| `state` | u8 | 0 MOVING_H, 1 ARRIVED_H0, 2 RISING, 3 STATIONARY (`SYSTEM-server/src/lib.rs:51-54`). |
| `state_start_timestamp` | u64 | Microseconds since epoch when the current state began. |
| `wave_packet_composition` | Vec<WavePacketSample> | Packets per frequency. |
| `total_wave_packets` | u32 | Total packets. Deletion is driven by this field, not by the composition sum. |
| `creation_time` | u64 ms | Spawn time. |
| `lifetime_ms` | u32 | Set (600 000 emitted, 300 000 legacy, 3 600 000 debug) but unused: time-based expiry is commented out (`SYSTEM-server/src/lib.rs:1969-1987`, `SYSTEM-server/src/lib.rs:5273-5274`). |
| `last_dissipation` | u64 ms | Time of last successful dissipation. |
| `active_miner_count` | u32 | Number of active sessions on this source. Informational only; nothing reads it for a rule. |
| `last_depletion` | u64 ms | Time of last extraction. Written, never read. |

- **[verified]** All row changes are done as delete + insert of the same `source_id` inside one reducer (e.g. `SYSTEM-server/src/lib.rs:5767-5768`).

### **[verified]** 1.3 Table `mining_session` (public)

`SYSTEM-server/src/lib.rs:756-771`.

| Field | Meaning |
|---|---|
| `session_id` (PK, auto_inc) | Session id. |
| `player_identity` | Owner identity (not player_id). |
| `source_id` | Source being mined. |
| `crystal_composition` | Crystal supplied by the client at start. Acts as a frequency filter. |
| `circuit_id` | Always 0 ("for future use"). |
| `started_at`, `last_extraction` | ms since epoch. |
| `extraction_multiplier` | Always 1.0, never read. |
| `total_extracted` | Running sum of extracted packets. |
| `is_active` | False after stop, depletion, cleanup or disconnect. |

- **[broken]** Rows are never deleted. Every path that ends a session sets `is_active = false` via delete + insert (`SYSTEM-server/src/lib.rs:3081-3082`, `SYSTEM-server/src/lib.rs:3250-3251`, `SYSTEM-server/src/lib.rs:3298-3299`, `SYSTEM-server/src/lib.rs:1602-1603`). The table grows forever.

### **[verified]** 1.4 Table `wave_packet_extraction` (public)

`SYSTEM-server/src/lib.rs:727-741`. One row per extraction "bundle" in flight from a source to a player.

| Field | Meaning |
|---|---|
| `extraction_id` (PK, auto_inc) | Row id. |
| `player_id` | Owner (player_id, not identity). |
| `source_type` | Always `"orb"`. |
| `source_id` | Source it came from. |
| `packet_id` | Key used by capture (see 5.3). Not a unique index; capture scans the table. |
| `composition`, `total_count` | What was extracted. |
| `departure_time`, `expected_arrival` | ms since epoch; arrival = departure + 3000. |

### 1.5 Table `player_crystal` (public) and `ExtractionRequest`

- **[legacy]** `player_crystal { player_id PK, crystal_type, slot_count (1 free / 2 paid), chosen_at }` (`SYSTEM-server/src/lib.rs:716-724`). Written by `choose_crystal` (`SYSTEM-server/src/lib.rs:1451-1487`, rejects a second crystal, `slot_count = 1`) and `debug_give_crystal` (`SYSTEM-server/src/lib.rs:2014-2055`, replaces any existing crystal). Neither client calls `choose_crystal`. Mining v2 does not read this table.
- **[verified]** `ExtractionRequest { frequency: f32, count: u32 }` is the argument type of `extract_packets_v2` (`SYSTEM-server/src/lib.rs:748-752`).

## 2. Source creation

### 2.1 Circuits that emit

- **[verified]** `__init__` creates the 6 cardinal circuits on world (0,0,0) via `spawn_6_cardinal_circuits` (`SYSTEM-server/src/lib.rs:6345`).
- **[verified]** Each cardinal circuit: `circuit_type = "Basic"`, `qubit_count = 1`, `sources_per_emission = 8`, `emission_interval_ms = 10000`, `last_emission_time = 0` (`SYSTEM-server/src/lib.rs:4609-4621`). A circuit is skipped if no distribution sphere with the same direction exists on that world (`SYSTEM-server/src/lib.rs:4598-4607`).
- **[untested]** `spawn_circuits_for_world` creates the same 6 circuits for new worlds, without the sphere check (`SYSTEM-server/src/lib.rs:6247-6265`).
- **[untested]** `spawn_circuit_at_spire` creates one circuit with caller-chosen values, after checking the sphere exists (`SYSTEM-server/src/lib.rs:4528-4571`).

### 2.2 Emission cadence

- **[verified]** Emission runs inside `ten_second_pulse`, which `game_loop` calls when `tick_count % 100 == 0` (`SYSTEM-server/src/lib.rs:4839-4840`). For each circuit where now ≥ `last_emission_time + emission_interval_ms`, it calls `process_circuit_emission` and then sets `last_emission_time = now`, even if nothing was spawned (`SYSTEM-server/src/lib.rs:5256-5268`).
- **[verified]** Because the pulse period (~10 s) equals the interval (10 s), a pulse that comes a few ms early skips the circuit. The real cadence is 10 s or 20 s per circuit. Inferred from code.
- **[legacy]** The old `tick` reducer has the same emission loop (`SYSTEM-server/src/lib.rs:1691-1702`) but nothing calls `tick`.

Verification note: the February run log shows a transfer of "128 packets in 2 frequencies" (`.claude/current-session-status.md:285`). Two-frequency compositions come only from circuit emission, so that run mined emitted sources. Emission and source movement are tagged verified on that basis.

### 2.3 `process_circuit_emission` (`SYSTEM-server/src/lib.rs:1717-1815`)

- **[verified]** Circuit position is `get_cardinal_position(cardinal_direction)` at radius 300 (`SYSTEM-server/src/lib.rs:1722`, `SYSTEM-server/src/lib.rs:4433-4444`). North (0,300,0), South (0,−300,0), East (300,0,0), West (−300,0,0), Forward (0,0,300), Back (0,0,−300).
- **[untested]** Any other direction falls back to North (`SYSTEM-server/src/lib.rs:4442`). Looks wrong: an edge or vertex circuit made by `spawn_circuit_at_spire` would emit at the North pole.
- **[verified]** Top-up rule. The circuit counts sources on the same world whose `position` is within `CIRCUIT_CHECK_RADIUS = 30` of the circuit position (`SYSTEM-server/src/lib.rs:46`, `SYSTEM-server/src/lib.rs:1725-1730`). It spawns only the shortfall (`SYSTEM-server/src/lib.rs:1733-1737`):

  $$
  n_{\text{new}} = \max(0,\ S - n_{\text{near}})
  $$

  where $S$ is `sources_per_emission` (8) and $n_{\text{near}}$ is the count of sources within 30 units.
- **[verified]** Looks wrong: sources come to rest 20-30 units away (chord) and 1 unit up, so a source near the 30-unit edge can fall just outside the radius and cause an extra spawn.
- **[verified]** RNG seed (`SYSTEM-server/src/lib.rs:1740-1746`), using wrapping multiplication and XOR:

  $$
  \text{seed} = (t_{\mu s} \cdot \texttt{0x9E3779B97F4A7C15}) \oplus (c \cdot \texttt{0x517CC1B727220A95}) \oplus (N \cdot \texttt{0x85EBCA77C2B2AE63})
  $$

  where $t_{\mu s}$ is the reducer timestamp in microseconds, $c$ the `circuit_id`, and $N$ the total number of source rows before this emission.

Per new source (`SYSTEM-server/src/lib.rs:1760-1809`):

1. **[verified]** Surface normal of the circuit:

   $$
   \hat n = \frac{\vec c}{\lVert \vec c \rVert}
   $$

   where $\vec c$ is the circuit position.
2. **[verified]** Pick a direction index $k$ uniformly in $\{0,\dots,7\}$ and build the base tangent with `get_tangent_direction` (`SYSTEM-server/src/lib.rs:5500-5522`):

   $$
   \vec a = \begin{cases} (0,1,0) & |\hat n_y| < 0.9 \\ (1,0,0) & \text{otherwise} \end{cases}
   \qquad
   \hat t_1 = \frac{\hat n \times \vec a}{\lVert \hat n \times \vec a \rVert}
   \qquad
   \hat t_2 = \hat n \times \hat t_1
   $$

   $$
   \theta_k = k\,\frac{\pi}{4}
   \qquad
   \hat d_0 = \operatorname{normalize}\!\left(\hat t_1 \cos\theta_k + \hat t_2 \sin\theta_k\right)
   $$

   where $\vec a$ is a helper axis not parallel to $\hat n$, $\hat t_1, \hat t_2$ span the tangent plane, and $\hat d_0$ is one of 8 directions 45° apart.
3. **[verified]** Add a random angle $\delta$ uniform in $[-0.196, 0.196)$ rad (`DIRECTION_VARIANCE`, about ±11.25°, `SYSTEM-server/src/lib.rs:48`) and rotate around $\hat n$ with `rotate_around_normal` (Rodrigues, then normalized; `SYSTEM-server/src/lib.rs:5525-5538`):

   $$
   \hat d = \operatorname{normalize}\!\left(\hat d_0 \cos\delta + (\hat n \times \hat d_0)\sin\delta + \hat n\,(\hat n\cdot\hat d_0)(1-\cos\delta)\right)
   $$

   where $\hat d$ is the travel direction.
4. **[verified]** Travel distance $D$ uniform in $[20, 30)$ (`SOURCE_TRAVEL_MIN`, `SOURCE_TRAVEL_MAX`, `SYSTEM-server/src/lib.rs:36-38`).
5. **[verified]** Spawn point and destination. `travel_on_sphere_surface` steps along the tangent and projects back to the start radius (`SYSTEM-server/src/lib.rs:5542-5568`). Its `cos_a`/`sin_a` locals are unused.

   $$
   \vec p_0 = \hat n\,(R + h_0)
   \qquad
   \vec q = \lVert \vec p_0 \rVert \,\frac{\vec p_0 + D\,\hat d}{\lVert \vec p_0 + D\,\hat d \rVert}
   $$

   where $R = 300$ is `WORLD_RADIUS`, $h_0 = 0$ is `SOURCE_HEIGHT_0`, $\vec p_0$ the spawn position (the circuit point itself), and $\vec q$ the destination. The arc to $\vec q$ is $\arctan(D/R)$ radians, slightly less than $D/R$.
6. **[verified]** Colors. Primary frequency comes from the circuit direction; secondary from the closest of the 26 lattice directions to the travel direction $\hat d$ (a tangent vector, not a position) (`SYSTEM-server/src/lib.rs:1758`, `SYSTEM-server/src/lib.rs:1777-1778`, `SYSTEM-server/src/lib.rs:5592-5645`). With ±11.25° variance the closest direction is always the base direction of $k$. The 8 tangent directions at a cardinal circuit are 4 cardinals and 4 edges, never a vertex. Resulting secondary colors:

   | Circuit (primary) | Secondary from 4 cardinal directions | Secondary from 4 edge directions |
   |---|---|---|
   | North/South (Green) | East/West → Red (2), Forward/Back → Blue (2) | Magenta (4) |
   | East/West (Red) | North/South → Green, Forward/Back → Blue | Cyan |
   | Forward/Back (Blue) | North/South → Green, East/West → Red | Yellow |

7. **[verified]** Packet count $T$ is an integer uniform in $[80, 119]$ (`rng.gen_range(80..120)`, `SYSTEM-server/src/lib.rs:1781`). `create_mixed_composition` splits it 80/20 (`SYSTEM-server/src/lib.rs:5648-5677`):

   $$
   n_p = \lfloor 0.8\,T \rfloor
   \qquad
   n_s = T - n_p
   $$

   where $n_p$ is the primary count and $n_s$ the secondary count. Each becomes one sample (amplitude 1.0, phase 0.0); a zero count is omitted. Primary and secondary are always different frequencies for cardinal circuits, so emitted sources have exactly 2 samples.
8. **[verified]** Row values: `position = p0`, `velocity = d̂ · 6`, `destination = q`, `state = MOVING_H`, `state_start_timestamp = now µs`, `total_wave_packets = T`, `lifetime_ms = 600000`, `last_dissipation = last_depletion = now ms`, `active_miner_count = 0` (`SYSTEM-server/src/lib.rs:1785-1805`).

### 2.4 `emit_wave_packet_source` (`SYSTEM-server/src/lib.rs:1818-1887`)

- **[legacy]** Public reducer with no caller. Inserts a STATIONARY source at a given position with random velocity, 1-3 samples, frequency uniform in [0,1) (not one of the six base radian frequencies), amplitude in [0.5,1), random phase, count 5-19 each, `lifetime_ms = 300000`. Its frequencies would never match a crystal (tolerance 0.01 rad, section 5.2) except by chance.

### 2.5 Direction → frequency map

- **[verified]** `get_direction_frequency` (`SYSTEM-server/src/lib.rs:5571-5589`): North/South → Green, East/West → Red, Forward/Back → Blue; XY edges (NorthEast, NorthWest, SouthEast, SouthWest) → Yellow; YZ edges (North/South + Forward/Back) → Cyan; XZ edges (East/West + Forward/Back) → Magenta; vertices and unknown names → Red.
- **[verified]** This matches `get_tunnel_color` (`SYSTEM-server/src/lib.rs:4447-4465`) for cardinals and edges. Vertices differ: tunnel color "White", frequency Red. No emission path reaches a vertex today.

## 3. Source movement FSM

`process_source_movement` runs every `game_loop` tick (10 Hz) on every source (`SYSTEM-server/src/lib.rs:4831`, `SYSTEM-server/src/lib.rs:5689-5701`). The server writes a row only on a state change. Clients interpolate between changes.

### **[verified]** 3.1 States and constants

| Constant | Value | Line |
|---|---|---|
| `SOURCE_MOVE_SPEED` | 6.0 u/s | `SYSTEM-server/src/lib.rs:34` |
| `SOURCE_TRAVEL_MIN` / `MAX` | 20 / 30 u | `SYSTEM-server/src/lib.rs:36-38` |
| `SOURCE_HEIGHT_0` / `SOURCE_HEIGHT_1` | 0 / 1 u above surface | `SYSTEM-server/src/lib.rs:40-42` |
| `SOURCE_RISE_SPEED` | 2.0 u/s | `SYSTEM-server/src/lib.rs:44` |
| `WORLD_RADIUS` | 300 | `SYSTEM-server/src/lib.rs:14` |

| State | Value | Behavior |
|---|---|---|
| MOVING_H | 0 | Rotate around world center along a great circle. |
| ARRIVED_H0 | 1 | Lasts one tick. Next tick switches to RISING. |
| RISING | 2 | Move outward along the normal. |
| STATIONARY | 3 | No movement. Debug spawns start here. |

- **[verified]** Unknown state values are ignored (`SYSTEM-server/src/lib.rs:5698`).
- **[verified]** No state gates mining. A moving source can be mined (section 5.1).

### 3.2 MOVING_H — `process_horizontal_movement` (`SYSTEM-server/src/lib.rs:5721-5771`)

- **[verified]** Elapsed time since the state began:

  $$
  \Delta t = \frac{t_{\text{now},\mu s} - t_{\text{state},\mu s}}{10^6}
  $$

  where $t_{\text{state},\mu s}$ is `state_start_timestamp` (saturating subtraction).
- **[verified]** Rotation angle and axis:

  $$
  \omega = \frac{\lVert \vec v \rVert}{R}
  \qquad
  \alpha = \omega\,\Delta t
  \qquad
  \hat k = \operatorname{normalize}\!\left(\hat p \times \hat v\right)
  $$

  where $\vec v$ is `velocity`, $\hat p$ and $\hat v$ are the normalized stored `position` and `velocity`, $\omega$ the angular speed, $\alpha$ the angle turned so far, and $\hat k$ the rotation axis.
- **[verified]** Current position by `rotate_vector`, Rodrigues' formula without normalization (`SYSTEM-server/src/lib.rs:5705-5717`):

  $$
  \vec p(t) = \vec p\cos\alpha + (\hat k \times \vec p)\sin\alpha + \hat k\,(\hat k\cdot\vec p)(1-\cos\alpha)
  $$

  where $\vec p$ is the stored start `position`. Since $\hat k \perp \vec p$, the last term is zero and the point moves toward $\hat v$.
- **[verified]** Arrival test (`SYSTEM-server/src/lib.rs:5743-5756`):

  $$
  \lVert \vec p(t) - \vec q \rVert < 6 \times 0.2 = 1.2
  $$

  where $\vec q$ is `destination`. On arrival: `position = destination`, `velocity = 0`, `state = ARRIVED_H0`, `state_start_timestamp = now` (`SYSTEM-server/src/lib.rs:5758-5768`).
- **[verified]** Travel time is about $R\arctan(D/R)/6$ seconds, so roughly 3.3 to 5 s for $D$ in [20, 30].
- **[untested]** Looks wrong: there is no overshoot clamp. At 10 Hz the step is 0.6 u, inside the 1.2 u window. If ticks were delayed by more than about 0.4 s, a source could pass the window and orbit forever.
- **[verified]** A debug log fires every 100 calls via a `static mut` counter (`SYSTEM-server/src/lib.rs:5747-5754`).

### 3.3 ARRIVED_H0 — `start_rising` (`SYSTEM-server/src/lib.rs:5774-5786`)

- **[verified]** Sets `state = RISING`, `state_start_timestamp = now`, and `velocity = n̂ · 2` (radial). Position is unchanged.

### 3.4 RISING — `process_vertical_movement` (`SYSTEM-server/src/lib.rs:5790-5815`)

- **[verified]** Height:

  $$
  h_s = \lVert \vec p \rVert - R
  \qquad
  h(t) = h_s + 2\,\Delta t
  $$

  where $\vec p$ is the stored position (radius 300 after arrival, so $h_s = 0$) and $\Delta t$ the time since RISING began.
- **[verified]** When $h(t) \ge 1$: the position snaps to

  $$
  \mathbf{p} = \hat{\mathbf{n}}\,(R + 1)
  $$

  where $\mathbf{p}$ is the new source position, $\hat{\mathbf{n}}$ is the unit surface normal at the source, and $R$ is the world radius (300). Then `velocity = 0`, `state = STATIONARY`, `state_start_timestamp = now`. The rise takes about 0.5 s plus tick quantization.
- **[verified]** Final resting radius of an emitted source is 301.

### 3.5 Client-side constants that must match

- **[untested]** Unity `CircuitConstants`: `WORLD_RADIUS = 300`, `SOURCE_MOVE_SPEED = 6`, `SOURCE_RISE_SPEED = 2`, `SOURCE_HEIGHT_FINAL = 1` (`SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:17`, `SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:91-103`). `ServerDrivenMovement` duplicates the state values and speeds (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:17-29`) and uses the same rotation math (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:175-198`).
- **[untested]** Looks wrong: the Unity client starts its timer at local `Time.time` when it receives the row (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:56`, `SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:97`). It ignores `state_start_timestamp`, so a client that joins mid-move replays the move from the start.
- **[verified]** The headless bot does no interpolation. It uses the stored `position`, which for a moving source is the spawn point (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:81`).

## 4. Dissipation — `process_orb_dissipation` (`SYSTEM-server/src/lib.rs:1889-1967`)

- **[untested]** Runs once per `ten_second_pulse` (`SYSTEM-server/src/lib.rs:5271`). It ran during the February runs but no result depended on it.
- **[untested]** Constants: `DISSIPATION_INTERVAL_MS = 10000`, `DISSIPATION_RATE = 1`, `DISSIPATION_PROBABILITY = 0.5` (`SYSTEM-server/src/lib.rs:1898-1900`).
- **[untested]** Eligible sources: `total_wave_packets > 0` and now ≥ `last_dissipation + 10000` (`SYSTEM-server/src/lib.rs:1902-1908`). All states qualify, including moving sources and sources being mined.
- **[untested]** Per-source seed:

  $$
  \text{seed} = t_{ns} \oplus (s \cdot \texttt{0x517CC1B727220A95})
  $$

  where $t_{ns}$ is the reducer timestamp in nanoseconds (microsecond resolution times 1000) and $s$ the `source_id`.
- **[untested]** Roll $u$ uniform in [0,1). If $u \ge 0.5$, nothing is written and `last_dissipation` is not updated, so the source is eligible again at the next pulse (`SYSTEM-server/src/lib.rs:1921-1926`).
- **[untested]** If the roll passes: `total_wave_packets` drops by 1 (saturating), `last_dissipation = now`, and one random non-empty sample drops by 1. If the total reaches 0, all sample counts are zeroed (`SYSTEM-server/src/lib.rs:1929-1952`).
- **[untested]** Expected loss per source:

  $$
  \mathbb{E}[\text{loss per pulse}] \le 0.5 \text{ packets}
  $$

  The bound is not reached when a successful dissipation is followed by a pulse that arrives slightly under 10 000 ms later and is skipped.
- **[untested]** Deletion: when the total reaches 0 the row is deleted and not re-inserted (`SYSTEM-server/src/lib.rs:1954-1963`).
- **[broken]** Deleting a source here (or in `clear_all_sources`) does not touch mining sessions. Sessions on it stay `is_active = true`; their next `extract_packets_v2` fails with "Orb no longer exists" (`SYSTEM-server/src/lib.rs:2974-2977`). A bot in that case stays in CollectPackets until the 300 s state timeout (section 6.4).
- **[untested]** Time-based expiry by `lifetime_ms` is disabled on purpose ("sources should only be deleted when depleted", `SYSTEM-server/src/lib.rs:1969`).

## 5. Frequencies and colors

### **[verified]** 5.1 Base frequencies (server)

Radians on the unit circle (`SYSTEM-server/src/lib.rs:61-76`):

| Name | Constant | Value (rad) | Exact |
|---|---|---|---|
| Red | `FREQ_RED` | 0.0 | 0 |
| Yellow | `FREQ_YELLOW` | 1.047 | π/3 |
| Green | `FREQ_GREEN` | 2.094 | 2π/3 |
| Cyan | `FREQ_CYAN` | 3.142 | π |
| Blue | `FREQ_BLUE` | 4.189 | 4π/3 |
| Magenta | `FREQ_MAGENTA` | 5.236 | 5π/3 |

- **[verified]** The server stores the 3-decimal values. The bot's crystal uses exact multiples of π (`SYSTEM-headless-client/src/Mining/MiningController.cs:209-222`). The largest difference (Cyan) is about 0.0004 rad, inside both match tolerances below.
- **[verified]** The server has no normalized (0-1) form. Unity `FrequencyConstants` keeps the same radian constants and converts to normalized only for color lookup (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/FrequencyConstants.cs:12-37`).
- **[untested]** `spawn_test_orb` takes a frequency index 0-5 and maps it to these constants; any other index is an error (`SYSTEM-server/src/lib.rs:2357-2365`).

### **[verified]** 5.2 Frequency matching tolerances

| Where | Rule | Line |
|---|---|---|
| Crystal vs requested frequency (extract) | $\lvert f_c - f_r\rvert < 0.01$ | `SYSTEM-server/src/lib.rs:2986-2987` |
| Source sample vs requested frequency (extract and deduct) | $\lvert f_s - f_r\rvert < 0.001$ | `SYSTEM-server/src/lib.rs:3002-3003`, `SYSTEM-server/src/lib.rs:3047` |
| Inventory merge (capture, claim, debug add) | $\operatorname{round}(100 f_a) = \operatorname{round}(100 f_b)$ | `SYSTEM-server/src/lib.rs:3164-3169`, `SYSTEM-server/src/lib.rs:6002-6007`, `SYSTEM-server/src/lib.rs:3668-3673` |

- **[verified]** In these rules $f_c$ is a crystal sample frequency, $f_r$ a requested frequency, $f_s$ a source sample frequency, and $f_a, f_b$ the two frequencies being merged.
- **[verified]** Extraction records store the requested frequency $f_r$ (the client's value), with the source's amplitude and phase (`SYSTEM-server/src/lib.rs:3008-3013`). So bot inventories hold π-exact values while emitted sources hold 3-decimal values.

### **[untested]** 5.3 Frequency → color mapping (must match)

| Mapping | Red | Yellow | Green | Cyan | Blue | Magenta | Line |
|---|---|---|---|---|---|---|---|
| Server `to_color_string` (unused) | f < 0.5 | < 1.5 | < 2.5 | < 3.5 | < 4.5 | else | `SYSTEM-server/src/lib.rs:654-670` |
| Bot `GetFrequencyName` (logs) | < 0.5 | < 1.3 | < 2.5 | < 3.5 | < 4.5 | else | `SYSTEM-headless-client/src/Sensing/SourceDetector.cs:220-232`, `SYSTEM-headless-client/src/Mining/MiningController.cs:302-310` |
| Unity `FrequencyConstants.GetColorForFrequency` | f/2π < 0.1 (f < 0.628) | < 0.25 (1.571) | < 0.4 (2.513) | < 0.55 (3.456) | < 0.75 (4.712) | else | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/FrequencyConstants.cs:42-53` |
| Unity `WavePacketSettings.GetColorForFrequency` | \|f\| < 0.05 | \|f−1.047\| < 0.1 | \|f−2.094\| < 0.1 | \|f−3.142\| < 0.1 | \|f−4.189\| < 0.1 | \|f−5.236\| < 0.1 | `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/WavePacketSettings.cs:85-110` |
| Unity `StorageDeviceManager` | ±0.5 of each constant, else white | | | | | | `SYSTEM-client-3d/Assets/Scripts/Game/StorageDeviceManager.cs:358-372` |

- **[untested]** All mappings agree on the six base values. They disagree only for off-grid frequencies. For example 1.4 rad is Yellow on the server and in Unity `FrequencyConstants`, Green in the bot, and gray in `WavePacketSettings`.
- **[untested]** Looks wrong: `WavePacketSettings` treats any value below 1.0 as normalized (0-1). A radian value between 0.05 and 1.0 is checked against 1/6, 1/3 … and may get the wrong color (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/WavePacketSettings.cs:91-98`).
- **[verified]** Unity colors are pure RGB primaries/secondaries: Red (1,0,0), Yellow (1,1,0), Green (0,1,0), Cyan (0,1,1), Blue (0,0,1), Magenta (1,0,1) (`SYSTEM-client-3d/Assets/Scripts/Game/StorageDeviceManager.cs:27-32`, Unity `Color.*` in `FrequencyConstants.cs:47-52`).

## 6. Mining v2 (server)

Flow: `start_mining_v2` → every ≥2 s `extract_packets_v2` → an extraction row "flies" for 3 s → client calls `capture_extracted_packet_v2` → inventory. `stop_mining_v2` ends the session. In-flight extractions survive the stop.

### 6.1 `start_mining_v2(source_id, crystal_composition)` (`SYSTEM-server/src/lib.rs:2847-2919`)

- **[verified]** Rejects if the caller already has an active session on THIS source: "You are already mining this orb" (`SYSTEM-server/src/lib.rs:2860-2867`).
- **[verified]** Source must exist ("Orb not found") and have `total_wave_packets > 0` ("Orb has no packets remaining") (`SYSTEM-server/src/lib.rs:2870-2878`).
- **[verified]** Crystal must be non-empty ("Must provide at least one crystal") (`SYSTEM-server/src/lib.rs:2886-2888`).
- **[verified]** Inserts the session: `started_at = last_extraction = now ms`, `extraction_multiplier = 1.0`, `circuit_id = 0`, `total_extracted = 0`, `is_active = true` (`SYSTEM-server/src/lib.rs:2891-2904`).
- **[verified]** Increments the source's `active_miner_count` (`SYSTEM-server/src/lib.rs:2907-2912`).
- **[verified]** Not checked: player row exists, distance from player to source, source `state`, source world vs player world, `player_crystal`, crystal sample counts or frequencies. A player may hold several active sessions on different sources at once.
- **[verified]** Mining range is enforced only by clients: bot `SourceDetector.MINING_RANGE = 20` (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:18`), Unity `MiningManager.maxMiningRange = 20` (`SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:23`). They agree with each other; the server has no constant to match.

### 6.2 `extract_packets_v2(session_id, requested_frequencies)` (`SYSTEM-server/src/lib.rs:2932-3121`)

Validation, in order:

- **[verified]** Session exists ("Session not found"), belongs to caller ("Session does not belong to you"), and `is_active` ("Session is not active") (`SYSTEM-server/src/lib.rs:2944-2957`).
- **[verified]** Cooldown 2000 ms since `last_extraction` (`SYSTEM-server/src/lib.rs:2965-2971`). Error text includes the remaining ms. Since `last_extraction` starts at `started_at`, the first extraction is allowed 2 s after start.

  $$
  t_{\text{now}} - t_{\text{last}} \ge 2000
  $$

  where both are ms since epoch.
- **[verified]** Source must still exist ("Orb no longer exists") (`SYSTEM-server/src/lib.rs:2974-2977`). The session is left active.

Per request entry (`SYSTEM-server/src/lib.rs:2983-3036`):

- **[verified]** Skip if no crystal sample matches within 0.01 rad.
- **[legacy]** An efficiency is computed but only logged, never applied (`SYSTEM-server/src/lib.rs:2997`):

  $$
  r = \min(0.1\,c,\ 1)
  $$

  where $c$ is the matching crystal sample's `count`.
- **[verified]** Find the first source sample within 0.001 rad. If its count ≥ requested, take the requested count. If it has fewer but > 0, take all of it (partial). If 0 or not found, skip.
- **[verified]** If nothing was taken: Err "Cannot fulfill extraction request - no matching frequencies available" (`SYSTEM-server/src/lib.rs:3038-3040`).
- **[verified]** No cap on requested counts. The bot asks for 1 per frequency; Unity asks for each crystal sample's `count` (`SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:294-300`).
- **[untested]** Looks wrong: duplicate request entries for the same frequency are each checked against the unmodified source snapshot. The deduction then saturates at 0, but the player is credited with the full sum. Two requests of 5 against a sample of 5 give the player 10 packets and remove 5.

Writes:

- **[verified]** Deduct from the matching source samples (saturating) and from `total_wave_packets`; set `last_depletion = now` (`SYSTEM-server/src/lib.rs:3043-3058`).
- **[verified]** Session: `last_extraction = now`, `total_extracted += taken` (`SYSTEM-server/src/lib.rs:3065-3067`).
- **[verified]** Depletion: if `total_wave_packets` reaches 0, the source row is deleted and THIS session is set inactive (`SYSTEM-server/src/lib.rs:3070-3074`). Other players' sessions on the same source stay active (see the broken-tagged note in section 4). `active_miner_count` is not decremented (the row is gone anyway).
- **[verified]** Player must exist, else Err, which rolls back the whole reducer (`SYSTEM-server/src/lib.rs:3085-3088`).
- **[verified]** Inserts one `wave_packet_extraction` row (`SYSTEM-server/src/lib.rs:3091-3107`): `source_type = "orb"`, flight time fixed at 3000 ms (not distance-based; `PACKET_SPEED` is not used here), and

  $$
  \text{packet\_id} = (\text{session\_id} \ll 32)\ \lor\ (t_{\text{now,ms}} \wedge \texttt{0xFFFFFFFF})
  $$

  where $\ll$ is a left bit shift, $\lor$ bitwise OR, and $\wedge$ bitwise AND. The cooldown guarantees one extraction per session per 2 s, so ids are unique per session in practice.

### 6.3 `capture_extracted_packet_v2(packet_id)` (`SYSTEM-server/src/lib.rs:3133-3216`)

- **[verified]** Finds the extraction by `packet_id` with a full scan ("Extraction record not found"), requires the caller's player ("Player not found") and ownership ("This packet doesn't belong to you") (`SYSTEM-server/src/lib.rs:3141-3154`).
- **[verified]** No check of `expected_arrival`. A client may capture immediately. The 3 s flight is purely visual and client-timed.
- **[verified]** Existing inventory: merge by `round(100·f)`, add `total_count`, then reject if the new total > 300: "Inventory full (max 300 packets)" (`SYSTEM-server/src/lib.rs:3161-3193`). The Err rolls back, so the extraction row stays.
- **[untested]** No inventory row: creates one from the extraction with no capacity check (`SYSTEM-server/src/lib.rs:3197-3208`).
- **[verified]** On success the extraction row is deleted (`SYSTEM-server/src/lib.rs:3210`).
- **[broken]** A failed capture (inventory full) leaves the extraction row forever. The only cleanup, `cleanup_old_extractions`, is called only by the dead `tick` (section 8). The bot drops it from tracking after a failure (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:152-155`).

### 6.4 `stop_mining_v2(session_id)` (`SYSTEM-server/src/lib.rs:3227-3275`)

- **[untested]** Session must exist and belong to the caller. Sets `is_active = false` and decrements the source's `active_miner_count` (saturating) if the source still exists.
- **[untested]** Pending extractions are kept on purpose; the client captures them later (`SYSTEM-server/src/lib.rs:3253-3255`).
- **[untested]** Looks wrong: no `is_active` check, so stopping an already-stopped session decrements `active_miner_count` again.
- **[untested]** The bot calls it when inventory reaches 90 % or when switching sources (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:298`, `SYSTEM-headless-client/src/Mining/MiningController.cs:118-119`). The February logs do not show that branch firing.

### 6.5 `cleanup_my_mining_sessions()` (`SYSTEM-server/src/lib.rs:3280-3313`)

- **[untested]** Sets every active session of the caller inactive and decrements each source's `active_miner_count`. Called by Unity on startup (`SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:211`). The bot does not call it.
- **[untested]** Disconnect does the same cleanup inside `__identity_disconnected__` (`SYSTEM-server/src/lib.rs:1581-1604`). See file 01.

### 6.6 `claim_mining_session_packets(session_id)` (`SYSTEM-server/src/lib.rs:5952-6038`)

Headless fallback added in February 2026.

- **[untested]** Session must exist ("Mining session not found") and belong to the caller. Active or inactive both allowed. Player must exist.
- **[untested]** Claims ALL `wave_packet_extraction` rows of the player, from any session, whether in flight or not (`SYSTEM-server/src/lib.rs:5973-5976`). No rows: Ok, no-op.
- **[untested]** Merges by `round(100·f)` into the inventory, creating one if missing, and deletes each row (`SYSTEM-server/src/lib.rs:5986-6032`).
- **[untested]** Looks wrong: no 300-packet capacity check at all.
- **[untested]** The bot calls it only from `MiningSession.OnDelete` (`SYSTEM-headless-client/src/Mining/MiningController.cs:396-414`). The server never deletes `mining_session` rows (section 1.3), so this path probably never fires.

### **[verified]** 6.7 Rates and limits summary

| Item | Value | Line |
|---|---|---|
| Extraction cooldown | 2000 ms per session | `SYSTEM-server/src/lib.rs:2965` |
| Flight time | 3000 ms fixed | `SYSTEM-server/src/lib.rs:3093` |
| Inventory cap (capture, debug add) | 300 | `SYSTEM-server/src/lib.rs:3186`, `SYSTEM-server/src/lib.rs:3690` |
| Mining range | 20 u, client-side only | `SYSTEM-headless-client/src/Sensing/SourceDetector.cs:18` |
| Bot packets per extraction | 1 per crystal frequency, up to 6 | `SYSTEM-headless-client/src/Mining/MiningController.cs:284-286` |

## 7. Mining v2 (headless bot)

The bot's per-frame loop calls `SourceDetector.Update` then `MiningController.Update` (`SYSTEM-headless-client/src/HeadlessClient.cs:126-129`).

### 7.1 Detection — `SourceDetector`

- **[verified]** Scans every 1.0 s (`SCAN_INTERVAL`, `SYSTEM-headless-client/src/Sensing/SourceDetector.cs:19`). Keeps every source whose stored `position` is within 20 units (Euclidean) of the bot (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:69-119`).
- **[verified]** No filter on `world_coords` or `state`. Moving sources count at their spawn point.
- **[verified]** Insert events add in-range sources immediately; update events refresh cached rows; delete events remove them (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:236-272`).
- **[verified]** The automaton picks the richest source in range by `total_wave_packets` (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:204-218`, `SYSTEM-headless-client/src/Sensing/SourceDetector.cs:149-167`).

### 7.2 Start and the OnInsert confirmation fix

- **[verified]** `StartMiningWithDefaultCrystal` sends six samples (0, π/3, 2π/3, π, 4π/3, 5π/3), amplitude 1, phase 0, count 10 each (`SYSTEM-headless-client/src/Mining/MiningController.cs:209-222`).
- **[verified]** If already mining another source, `StartMining` sends `stop_mining_v2` and then `start_mining_v2` without waiting (`SYSTEM-headless-client/src/Mining/MiningController.cs:110-129`).
- **[verified]** "Is mining" is always read from the server table: any row with own identity and `is_active` (`SYSTEM-headless-client/src/Mining/MiningController.cs:42-60`).
- **[verified]** Fix (February 2026, `.claude/current-session-status.md:320-331`). `TickStartMining` used to miss sessions that started and ended between ticks. Now `AutomatonAgent` subscribes to `MiningSession.OnInsert` (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:62-75`). An insert with own identity and the target source sets a confirmed flag (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:80-116`). `TickStartMining` checks that flag first, then `IsMining`, and sends the start only once per state entry via `MiningStartRequested`. After 5 s with no confirmation it returns to FindOrb (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:240-288`). Flags reset on entering StartMining (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:517-523`). Cross-ref files 07 and 90.

### 7.3 Extraction and capture

- **[verified]** Extraction timer: every 2.0 s (`EXTRACTION_INTERVAL`) while a session is active, request 1 packet of each crystal frequency (`SYSTEM-headless-client/src/Mining/MiningController.cs:25`, `SYSTEM-headless-client/src/Mining/MiningController.cs:258-290`). The timer resets when the session insert arrives (`SYSTEM-headless-client/src/Mining/MiningController.cs:374-375`). A cooldown failure is only logged; the next try is 2 s later.
- **[verified]** `ExtractionTracker` tracks own extraction rows (matched by `player_id`) until `expected_arrival`, read as server ms and compared with local UTC (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:82-111`). Clock skew between bot and server shifts the capture time.
- **[verified]** When due, it calls `capture_extracted_packet_v2` (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:61-80`, `SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:122-138`). It keeps the entry until the reducer result or row delete. On Committed it fires `OnPacketCaptured`; on Failed it drops the entry with no retry (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:140-157`).
- **[verified]** Until the result arrives, `Update` calls capture again every frame. Repeat calls fail with "Extraction record not found". Harmless, but noisy.

### 7.4 Collect and stop

- **[verified]** CollectPackets ends when inventory ≥ 90 % of 300 (270): the bot stops mining and goes to FindStorage (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:290-301`, `SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs:31`, `SYSTEM-headless-client/src/Inventory/InventoryTracker.cs:12`).
- **[verified]** When the session goes inactive (source depleted by extraction), the bot waits for in-flight packets to reach zero, then goes to FindStorage if inventory > 0, else FindOrb (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:303-327`).
- **[legacy]** `MaxPacketsInFlight = 5` is checked but the branch does nothing (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:330-333`).
- **[broken]** If the source disappears by dissipation or `clear_all_sources`, the session stays active, `IsMining` stays true, and the bot sits in CollectPackets until the 300 s state timeout sends it to FindOrb (`SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs:87`, `SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:533-544`).

## 8. Legacy mining and cleanup

- **[legacy]** `tick` (`SYSTEM-server/src/lib.rs:1674-1715`) is not called by anything. It held emission, dissipation and `cleanup_old_extractions`. `game_loop` took over emission and dissipation but not the extraction cleanup.
- **[legacy]** `cleanup_old_extractions` (`SYSTEM-server/src/lib.rs:1989-2007`) deletes extraction rows when now > `expected_arrival + 10000` ms (13 s after departure). Reached only from `tick`.
- **[legacy]** `emit_wave_packet_source` (section 2.4), `WavePacketSignature::to_color_string` (1.1), `get_circuit_surface_position` (`SYSTEM-server/src/lib.rs:5680-5682`, no callers), `choose_crystal` / `player_crystal` (1.5).
- **[legacy]** No v1 mining reducers remain: there is no `start_mining`, `extract_wave_packet` or `stop_mining` in `lib.rs`. Unity's `WavePacketMiningSystem.cs.bak` is a backup and ignored.

## 9. Debug and test reducers

| Tag | Reducer | Behavior |
|---|---|---|
| **[untested]** | `spawn_test_orb(x, y, z, frequency: u8, packet_count)` | One STATIONARY source at the given point, single frequency by index 0-5 (else Err), world (0,0,0), lifetime 1 h. No zero-count check. `SYSTEM-server/src/lib.rs:2345-2408` |
| **[untested]** | `spawn_mixed_orb(x, y, z, red, green, blue)` | STATIONARY source with up to 3 samples; Err if all zero. `SYSTEM-server/src/lib.rs:2419-2500` |
| **[untested]** | `spawn_full_spectrum_orb(x, y, z, r, y, g, c, b, m)` | STATIONARY source with up to 6 samples; Err if all zero. `SYSTEM-server/src/lib.rs:2514-2626` |
| **[verified]** | `spawn_debug_orbs(player_name, orb_count, height_from_surface, r, y, g, c, b, m)` | Up to 6 samples, Err if all zero. Used to seed the 3-bot run (`.claude/current-session-status.md:382`). Details below. `SYSTEM-server/src/lib.rs:2645-2835` |
| **[untested]** | `set_orb_packets(source_id, new_count)` | Sets `total_wave_packets` and the FIRST sample's count to `new_count`; other samples unchanged, so the sum can disagree with the total. `SYSTEM-server/src/lib.rs:3360-3388` |
| **[untested]** | `clear_all_sources()` | Deletes every source row; sessions not touched. `SYSTEM-server/src/lib.rs:3322-3336` |
| **[untested]** | `list_active_mining()` | Logs active sessions and every source's packets and miner count. `SYSTEM-server/src/lib.rs:3393-3428` |
| **[untested]** | `debug_mining_status()` | Logs all sessions (active or not) with player names, plus total sources and packets. `SYSTEM-server/src/lib.rs:2058-2087` |
| **[untested]** | `debug_list_extractions()` | Logs every extraction row with time in flight and ETA. `SYSTEM-server/src/lib.rs:2092-2121` |
| **[untested]** | `debug_add_test_packets(r, y, g, c, b, m)` | Adds packets to the caller's inventory with the 300 cap on existing inventories only (new inventory uncapped). `SYSTEM-server/src/lib.rs:3592-3717` |
| **[untested]** | `debug_give_crystal(crystal_type)` | Replaces the caller's `player_crystal`. `SYSTEM-server/src/lib.rs:2014-2055` |

`spawn_debug_orbs` placement (`SYSTEM-server/src/lib.rs:2741-2808`), world (0,0,0), STATIONARY, lifetime 1 h, every source gets the same composition:

- **[verified]** Near a player (name given; Err if not found). For orb $i$ of $N$:

  $$
  \phi_i = \frac{2\pi i}{N}
  \qquad
  \vec u = \vec o + 20\,(\hat t_1\cos\phi_i + \hat t_2\sin\phi_i)
  \qquad
  \vec p_i = (R + h)\,\frac{\vec u}{\lVert \vec u \rVert}
  $$

  where $\vec o$ is the player's position, $\hat t_1, \hat t_2$ the tangent basis built as in section 2.3 step 2 from $\hat o$ (with $\hat t_1 = \vec a \times \hat o$, the opposite sign of the emission basis), $h$ is `height_from_surface`, and $\vec p_i$ the spawn point.
- **[verified]** Random mode (empty name):

  $$
  \theta_i = \frac{2\pi i}{N}
  \qquad
  \varphi_i = \pi \cdot \operatorname{frac}(0.618033988749895\, i)
  \qquad
  \vec p_i = (R + h)\,(\sin\varphi_i\cos\theta_i,\ \cos\varphi_i,\ \sin\varphi_i\sin\theta_i)
  $$

  where $\operatorname{frac}$ is the fractional part, $\theta_i$ the azimuth and $\varphi_i$ the polar angle from +Y. Orb 0 always lands on the north pole.

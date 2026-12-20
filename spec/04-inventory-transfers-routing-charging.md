# Inventory, transfers, routing and tunnel charging

Scope: the player packet inventory, storage devices, the packet-transfer pipeline that moves packets from a player to a storage device through distribution spheres, the sphere routing table, and how transfers charge quantum tunnels. Tunnel activation, decay and world travel are in `05-tunnels-travel-growth.md`. Mining (how packets enter the inventory) is in `03-sources-mining.md`.

## 1. Constants

| Tag | Name | Value | Where | Meaning |
|---|---|---|---|---|
| **[verified]** | `PACKET_SPEED` | 5.0 units/s | `SYSTEM-server/src/lib.rs:19` | Speed used for every transfer leg time. Unity `TransferManager.packetTravelSpeed = 5f` matches (`SYSTEM-client-3d/Assets/Scripts/Game/TransferManager.cs:27`). |
| **[untested]** | `MINING_PACKET_HEIGHT` | 1.0 | `SYSTEM-server/src/lib.rs:23` | Defined but never read by the server. Unity copy: `SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:78`. |
| **[verified]** | `OBJECT_PACKET_HEIGHT` | 1.0 | `SYSTEM-server/src/lib.rs:25` | Height of a packet at a player or storage device. Unity: `CircuitConstants.cs:109`. |
| **[verified]** | `SPHERE_PACKET_HEIGHT` | 10.0 | `SYSTEM-server/src/lib.rs:27` | Height of a packet travelling between spheres. Unity: `CircuitConstants.cs:115`. |
| **[untested]** | `MAX_NEIGHBOR_DISTANCE` | 250.0 | `SYSTEM-server/src/lib.rs:84` | Two spheres closer than this are direct neighbours in the routing graph. |
| **[verified]** | Inventory cap | 300 packets | `SYSTEM-server/src/lib.rs:495,505,3186` | Max `total_count` of a player inventory (not enforced everywhere, see 2.3). |
| **[verified]** | Storage capacity | 1000 per frequency | `SYSTEM-server/src/lib.rs:4379` | `capacity_per_frequency` set on creation. Comment says 6000 total (6 frequencies). |
| **[verified]** | Batch limits | 5 per frequency, 30 per batch | `SYSTEM-server/src/lib.rs:3722-3723` | See 4.3. |
| **[verified]** | Tunnel charge step | +1.0 per transfer arrival, cap 100.0 | `SYSTEM-server/src/lib.rs:4951,5010` | See section 7. |

## 2. Player inventory

### 2.1 Table `player_inventory` (`SYSTEM-server/src/lib.rs:496-507`)

| Tag | Field | Type | Notes |
|---|---|---|---|
| **[verified]** | `player_id` | u64, primary key | One row per player. Not auto-inc; equals `Player.player_id`. |
| **[verified]** | `inventory_composition` | `Vec<WavePacketSample>` | One entry per frequency (merged on add, see 2.2). Entries with count 0 are removed on deduct (`lib.rs:3480`). |
| **[verified]** | `total_count` | u32 | Running sum, kept separately from the composition. Updated incrementally by every writer; never recomputed from the composition. |
| **[verified]** | `last_updated` | Timestamp | Set by every writer. |

`WavePacketSample` is `{frequency: f32, amplitude: f32, phase: f32, count: u32}` (`lib.rs:673-679`).

- **[verified]** `create_player` does not create an inventory. The row is created lazily by the first `capture_extracted_packet_v2` (`lib.rs:3197-3208`) or `claim_mining_session_packets` (`lib.rs:5986-5994`), or by `ensure_player_inventory` / `initialize_player_inventory`.
- **[verified]** Every update is delete-old-row then insert-new-row (e.g. `lib.rs:3490-3491`).

### 2.2 Frequency matching

Three different "same frequency" tests exist in the code. They are not equivalent.

- **[verified]** Inventory and storage-capacity code (deduct, merge on capture/claim/debug add, `initiate_transfer` checks) compare rounded integers (`lib.rs:3457-3462`, `3164-3169`, `6002-6007`, `3816-3820`, `3837-3841`):

  $$
  \operatorname{round}(100 f_a) = \operatorname{round}(100 f_b)
  $$

  where $f_a$ and $f_b$ are the two `frequency` values.

- **[verified]** `add_to_buffer` (`lib.rs:5478-5492`), used for sphere `transit_buffer` and storage `stored_composition`, uses an absolute tolerance:

  $$
  |f_a - f_b| < 0.01
  $$

  If a match is found, counts are added; otherwise the incoming sample (with its amplitude and phase) is appended.

- **[untested]** `merge_sphere_transfers` (`lib.rs:5166-5175`) matches by exact `f32` bit pattern (`to_bits`). Merged samples get `amplitude = 1.0` and `phase = 0.0` (`lib.rs:5181-5186`).

Canonical frequencies are `FREQ_RED..FREQ_MAGENTA` = 0.0, 1.047, 2.094, 3.142, 4.189, 5.236 (`lib.rs:61-76`).

### 2.3 Capacity rule (300)

- **[verified]** `capture_extracted_packet_v2` merges first, then rejects if the new total exceeds 300 (`lib.rs:3182-3188`). The reducer returns `Err`, so the whole call rolls back and the extraction row stays.
- **[verified]** `claim_mining_session_packets` has NO capacity check (`lib.rs:5998-6032`). Looks wrong: claim can push `total_count` past 300.
- **[untested]** `debug_add_test_packets` checks the cap only when the inventory already exists (`lib.rs:3689-3692`); the create branch has no check (`lib.rs:3701-3712`).
- **[untested]** `add_test_inventory` rejects a requested total over 300 (`lib.rs:4265-4267`).

### 2.4 Inventory reducers

- **[untested]** `initialize_player_inventory()` (`lib.rs:3531-3558`). Caller must have a `Player` row. Errors `"Inventory already initialized"` if a row exists. Inserts an empty inventory. No client calls it (CLI only).
- **[untested]** `ensure_player_inventory()` (`lib.rs:3563-3588`). Same as above but returns `Ok` if the row exists. Called only by Unity as a UI fallback (comment at `lib.rs:3562`).
- **[untested]** `debug_add_test_packets(red, yellow, green, cyan, blue, magenta)` (`lib.rs:3591-3717`). Builds samples with canonical frequencies, amplitude 1.0, phase 0.0, skipping zero counts. Merges into the caller's inventory (round-100 matching) or creates it.
- **[untested]** `add_test_inventory(player_id, red, yellow, green, cyan, blue, magenta)` (`lib.rs:4250-4352`). REPLACES the target inventory (no merge). Takes any `player_id`, does not check the caller or that the player exists. Debug only.
- **[verified]** Deduction helper `deduct_composition_from_inventory` (`lib.rs:3446-3494`): for each requested sample, find the matching entry; error `"Insufficient inventory..."` if its count is too low, `"Frequency ... not found in inventory"` if no entry; subtract from the entry and from `total_count`; drop zero entries.
- **[legacy]** `get_inventory_composition` (`lib.rs:3436-3443`) is never called.

## 3. Storage devices

### 3.1 Table `storage_device` (`SYSTEM-server/src/lib.rs:595-608`)

| Tag | Field | Notes |
|---|---|---|
| **[verified]** | `device_id` | u64, primary key, auto-inc. |
| **[verified]** | `owner_player_id` | Owner `player_id`. Only the owner can transfer into it (4.2). |
| **[verified]** | `world_coords` | Copied from the owner's `current_world` at creation. |
| **[verified]** | `position` | Taken verbatim from the reducer arguments. |
| **[verified]** | `device_name` | Free text, no validation. |
| **[verified]** | `capacity_per_frequency` | Always 1000 on creation. |
| **[verified]** | `stored_composition` | Starts empty. Filled by `add_to_buffer` on final delivery. Nothing ever removes packets from it. |
| **[verified]** | `created_at` | Timestamp. |

### 3.2 Reducers

- **[verified]** `create_storage_device(x, y, z, device_name)` (`lib.rs:4356-4391`).
  - Caller must have a `Player` row.
  - Limit: one device per player, across all worlds. Any existing row with `owner_player_id == player_id` gives `"You already have a storage device. Only 1 allowed per player."` (`lib.rs:4366-4371`).
  - No range check against the player's position, no check that the point is on the sphere surface, no name check.
  - `world_coords` is the player's current world (`lib.rs:4376`).
  - The bot calls this with its own position (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:362-364`).
- **[untested]** `debug_create_storage_device(player_id, x, y, z, device_name)` (`lib.rs:4742-4776`). Any caller, any existing `player_id`. Skips the one-per-player limit.
- **[untested]** `clear_all_storage_devices()` (`lib.rs:3340-3355`). Deletes every device. Does not touch in-flight transfers. Looks wrong: a transfer still heading to a deleted device makes the game loop fail every tick (see 4.10).

## 4. Transfer pipeline (current)

The current pipeline is driven by `current_leg_type` and runs entirely inside `game_loop` (`lib.rs:4806-4852`). Clients only call `initiate_transfer`.

### 4.1 Table `packet_transfer` (`SYSTEM-server/src/lib.rs:612-636`)

| Tag | Field | Use in the current pipeline |
|---|---|---|
| **[verified]** | `transfer_id` | u64, primary key, auto-inc. |
| **[verified]** | `player_id` | Set to the sender. Comment marks it deprecated. Only the legacy pipeline reads it. |
| **[verified]** | `composition` | The batch's samples. |
| **[verified]** | `packet_count` | Sum of `composition` counts. |
| **[verified]** | `route_waypoints` | Player position, then each route sphere position, then storage position. Written once, never read by the server. For clients. |
| **[verified]** | `route_spire_ids` | Ordered `sphere_id` list. Always at least one entry. |
| **[verified]** | `destination_device_id` | Same as `destination_object_id`. Marked deprecated. |
| **[verified]** | `initiated_at` | Creation time. |
| **[verified]** | `completed` | `true` once delivered. Completed rows are never deleted. |
| **[verified]** | `current_leg` | Index into `route_spire_ids` of the sphere the packet is at or heading to (see 4.4). |
| **[verified]** | `leg_start_time` | Set at each departure. Not changed on arrival. |
| **[verified]** | `state` | Deprecated legacy field. Written `"PlayerPulse"` at creation and `"Completed"` on delivery. Not read by the current pipeline. |
| **[verified]** | `source_object_type` / `source_object_id` | Always `"Player"` / sender `player_id` today. |
| **[verified]** | `destination_object_type` / `destination_object_id` | Always `"StorageDevice"` / device id today. |
| **[verified]** | `current_leg_type` | Pipeline state, see 4.4. |
| **[verified]** | `predicted_arrival_time` | Arrival time of the current leg. `UNIX_EPOCH` when not travelling. |

### 4.2 `initiate_transfer(composition, destination_device_id)` (`SYSTEM-server/src/lib.rs:3774-3922`)

- **[verified]** Splits `composition` into batches first (`lib.rs:3783`, see 4.3).
- **[verified]** Caller must have a `Player` row, else `"Player not found"` (`lib.rs:3787-3790`).
- **[verified]** Device must exist, else `"Storage device not found"` (`lib.rs:3793-3796`).
- **[verified]** Device must be owned by the caller, else `"Not your storage device"` (`lib.rs:3799-3801`).
- **[verified]** No distance check between player and device. No check that they are on the same world.
- For each batch, in order:
  - **[verified]** Re-reads the inventory (so it sees earlier batches' deductions). Missing inventory gives `"Player inventory not found"`. Each batch sample must match an inventory entry with enough count (`lib.rs:3810-3832`).
  - **[verified]** Storage capacity: for each frequency, current stored count plus batch count must not exceed `capacity_per_frequency` (`lib.rs:3835-3847`). Looks wrong: it reads the device row fetched once before the loop and ignores earlier batches of the same call and packets already in flight, so capacity can be exceeded.
  - **[verified]** Source sphere = nearest sphere to the player's stored `position` on the player's `current_world`. Destination sphere = nearest sphere to the device position on the device's `world_coords` (`lib.rs:3850-3851`). See 6.4.
  - **[verified]** If both are the same sphere, `route_spire_ids = [that sphere]` (`lib.rs:3857-3860`). This is the only case the February bot runs exercised.
  - **[untested]** Otherwise `route_spire_ids = get_sphere_route(player.current_world, from, to)` and one waypoint per route sphere, from the routing table or a DB fallback (`lib.rs:3863-3880`).
  - **[verified]** Deducts the batch from the inventory immediately (`lib.rs:3887`). The packets leave the inventory at initiation, not at departure.
  - **[verified]** Inserts one `packet_transfer` row (`lib.rs:3890-3911`): `current_leg = 0`, `current_leg_type = "PendingAtObject"`, `predicted_arrival_time = UNIX_EPOCH`, `state = "PlayerPulse"` (`lib.rs:3902`), `source_object_type = "Player"`, `destination_object_type = "StorageDevice"`, `completed = false`.
- **[verified]** Any `Err` in any batch rolls back the whole call, including earlier batches' deductions and rows (standard reducer transaction).
- **[verified]** An empty composition, or samples with count 0, produce no rows and return `Ok`.

### 4.3 Batching: `create_transfer_batches` (`SYSTEM-server/src/lib.rs:3721-3769`)

- **[verified]** Greedy, in input order. For each sample it keeps adding to the current batch:

  $$
  a = \min\big(\max(5 - b_f,\ 0),\ r,\ 30 - B\big)
  $$

  where $a$ is the amount added now, $b_f$ the count of this frequency already in the current batch (keyed by $\operatorname{round}(100 f)$), $r$ the remaining count of this sample, and $B$ the current batch total.
- **[verified]** When $a = 0$ the current batch is closed and a new empty one started.
- **[verified]** One input sample becomes several output samples (one per batch), each keeping the input amplitude and phase.
- **[verified]** Packing is poor: a sample is fully processed before the next, so batches mix frequencies only at the boundary between samples. A single frequency with $N$ packets gives

  $$
  n = \left\lceil \frac{N}{5} \right\rceil
  $$

  batches, where $n$ is the number of transfer rows. The 30-total limit can only bind when 6 frequencies share a batch.
- **[verified]** Consequence: each batch is a separate transfer row, departs separately (one per 2 s per player, 4.5) and charges the tunnel separately (+1 each, section 7). The February run moved 128 packets in 2 frequencies and left the North tunnel at 26% (`.claude/current-session-status.md:284-297`), consistent with about 26 batches.

### 4.4 Leg state machine

`current_leg_type` values and who moves a transfer between them:

| Tag | From | To | Done by | When |
|---|---|---|---|---|
| **[verified]** | (new) | `PendingAtObject` | `initiate_transfer` | On call. |
| **[verified]** | `PendingAtObject` | `ObjectToSphere` | `depart_object_to_sphere` | 2 s pulse. |
| **[verified]** | `ObjectToSphere` | `ArrivedAtSphere` | `process_object_to_sphere_arrival` | Any tick with now ≥ predicted arrival. |
| **[untested]** | `ArrivedAtSphere` (not last sphere) | `SphereToSphere` | `depart_sphere_to_sphere` (after optional merge) | 10 s pulse. |
| **[untested]** | `SphereToSphere` | `ArrivedAtSphere` | `process_sphere_to_sphere_arrival` | Any tick with now ≥ predicted arrival. |
| **[verified]** | `ArrivedAtSphere` (last sphere) | `SphereToObject` | `depart_sphere_to_object` | 2 s pulse. |
| **[verified]** | `SphereToObject` | `Completed` | `process_sphere_to_object_arrival` | Any tick with now ≥ predicted arrival. |

`current_leg` meaning:

- **[verified]** It stays 0 through `PendingAtObject`, `ObjectToSphere` and the first `ArrivedAtSphere`. The first sphere is `route_spire_ids[0]`.
- **[untested]** `depart_sphere_to_sphere` increments it, so during `SphereToSphere` and the following `ArrivedAtSphere` it is the index of the sphere the packet is heading to / sitting at.
- **[verified]** `depart_sphere_to_object` increments it once more, so after delivery it equals the route length.
- **[verified]** "At last sphere" test: `current_leg + 1 >= route_spire_ids.len()` (`lib.rs:5136`). "More hops" test: `current_leg + 1 < len` (`lib.rs:5231`).

### 4.5 Departures

Pulse cadence (`lib.rs:4833-4844`): `two_second_pulse` when `tick_count % 20 == 0`, `ten_second_pulse` when `tick_count % 100 == 0`. Both run after arrivals in the same tick, and on a tick divisible by 100 the 2 s pulse runs before the 10 s pulse. A transfer that arrives on a pulse tick can depart on that same tick.

- **[verified]** `two_second_pulse` (`lib.rs:5093-5148`), part 1: for each non-completed `PendingAtObject` transfer, call `depart_object_to_sphere`. At most ONE departure per source object per pulse, keyed by `(source_object_type, source_object_id)` (`lib.rs:5100-5124`). A failed departure is logged and skipped; the transfer stays pending and is retried next pulse.
- **[verified]** `two_second_pulse`, part 2: for each `ArrivedAtSphere` transfer at its last sphere, call `depart_sphere_to_object`. No per-source limit. Errors are logged and skipped (`lib.rs:5129-5145`).
- **[verified]** `depart_object_to_sphere` (`lib.rs:5280-5317`): source position = CURRENT position of the source object from `get_object_position` (not the stored waypoint); target = `route_spire_ids[0]` position from the DB. Sets `leg_start_time = now`, `current_leg_type = "ObjectToSphere"`, predicted arrival (4.7). Does not change `current_leg`.
- **[verified]** `depart_sphere_to_object` (`lib.rs:5320-5359`): start sphere index is `current_leg - 1` (saturating at 0) (`lib.rs:5324`), end = current destination object position. Increments `current_leg`, sets `"SphereToObject"` and predicted arrival.
  - Looks wrong: for routes longer than one sphere the packet sits at `route_spire_ids[current_leg]`, so the travel time is computed from the second-to-last sphere. Only timing is affected, not delivery. One-sphere routes are correct because the index saturates to 0.
- **[untested]** `ten_second_pulse` (`lib.rs:5211-5277`): groups `ArrivedAtSphere` transfers that have more hops by `(route_spire_ids[current_leg], route_spire_ids[current_leg+1])`. A group of one departs as-is; a larger group is merged first (`merge_sphere_transfers`) and the merged row departs. Errors propagate with `?` and abort the tick. The same pulse also runs circuit emission and source dissipation (see `03-sources-mining.md`).
- **[untested]** `depart_sphere_to_sphere` (`lib.rs:5362-5406`): from `route_spire_ids[current_leg]` to `route_spire_ids[current_leg+1]`, both from the DB. Increments `current_leg`, sets `"SphereToSphere"` and predicted arrival.
- **[untested]** `merge_sphere_transfers` (`lib.rs:5152-5207`): the first transfer in the group is the primary and keeps its id, route, source and destination. Compositions of all are summed (exact-bit frequency key, amplitude reset to 1.0, phase to 0.0); `packet_count` = sum. Non-primary rows are deleted.
  - Looks wrong: the group key is only (current sphere, next sphere). Transfers to different storage devices, or with different later hops, get merged into the primary and delivered to the primary's device. Packets can be delivered to another player's storage.

### 4.6 Arrivals

`process_packet_transfers` (`lib.rs:4889-4923`) runs every tick (100 ms). It skips completed rows and rows whose `predicted_arrival_time` is in the future, then dispatches on `current_leg_type`. `PendingAtObject` and `ArrivedAtSphere` are skipped. Unknown types are logged.

- **[verified]** `process_object_to_sphere_arrival` (`lib.rs:4926-4977`): sphere = `route_spire_ids[0]` (no bounds check). `add_to_buffer` into the sphere's `transit_buffer`; `packets_routed += packet_count`; `last_packet_time = now`. Charges the tunnel (section 7). Sets `ArrivedAtSphere` and resets `predicted_arrival_time` to `UNIX_EPOCH`. Missing sphere returns `Err`.
- **[untested]** `process_sphere_to_sphere_arrival` (`lib.rs:4980-5036`): same body for sphere `route_spire_ids[current_leg]`, with a bounds check that returns `Err` (`lib.rs:4984-4986`). About 50 of its 55 lines duplicate the handler above.
- **[verified]** `process_sphere_to_object_arrival` (`lib.rs:5039-5085`), destination `"StorageDevice"`: `add_to_buffer` into `stored_composition`. No capacity check at delivery. Missing device returns `Err`.
- **[untested]** Destination `"Player"`: TODO stub, only logs a warning (`lib.rs:5059-5062`). The transfer is still marked completed, so the packets are lost.
- **[untested]** Destination `"Miner"`: TODO stub, logs a warning (`lib.rs:5063-5066`). Same loss.
- **[verified]** Any other destination type returns `Err` (`lib.rs:5067-5069`).
- **[verified]** On delivery the row is kept with `completed = true`, `state = "Completed"`, `current_leg_type = "Completed"` (`lib.rs:5073-5079`).
- **[verified]** `transit_buffer` is only ever added to. Nothing drains it. It is a lifetime tally, not a real buffer, and the same packets are still carried in the transfer row. Looks wrong given the "waiting for next pulse" comment at `lib.rs:571`.

### 4.7 Timing math (`SYSTEM-server/src/lib.rs:5413-5450`)

- **[verified]** Leg distance is straight-line between the two stored positions (`calculate_distance`, `lib.rs:5413-5418`):

  $$
  d = \sqrt{(x_2 - x_1)^2 + (y_2 - y_1)^2 + (z_2 - z_1)^2}
  $$

  where $(x_1, y_1, z_1)$ is the leg start position and $(x_2, y_2, z_2)$ the leg end position (object position or `sphere_position`).

- **[verified]** Vertical allowance by leg type (`lib.rs:5424-5442`):

  $$
  h =
  \begin{cases}
  H_s - H_o = 9 & \text{ObjectToSphere or SphereToObject} \\
  0 & \text{SphereToSphere or unknown}
  \end{cases}
  $$

  where $H_s$ = `SPHERE_PACKET_HEIGHT` = 10 and $H_o$ = `OBJECT_PACKET_HEIGHT` = 1.

- **[verified]** Leg time, rounded UP to whole seconds (`lib.rs:5446-5449`):

  $$
  t = \left\lceil \frac{d + h}{v} \right\rceil
  $$

  where $t$ is in seconds and $v$ = `PACKET_SPEED` = 5.

- **[verified]** Predicted arrival:

  $$
  T_{\text{arr}} = T_{\text{now}} + t
  $$

  where $T_{\text{now}}$ is the departing pulse's `ctx.timestamp`.

- **[verified]** Note: `sphere_position` already sits 10 units above the surface (`lib.rs:4690,4700-4705`) and the player position is 1 above it, so the height difference is counted twice (once inside $d$, once as $h$). This is how the code works; the client animates with the same constants.
- **[verified]** Positions come from the DB at departure time (`get_object_position`, `lib.rs:5453-5475`): `"Player"` gives the player's current `position`; `"StorageDevice"` the device `position`; `"Miner"` returns `Err` (TODO at `lib.rs:5470`); anything else `Err`.
- **[untested]** If the source player has no `Player` row at departure (logged out), departure fails every 2 s pulse and the transfer stays `PendingAtObject` forever. Its packets were already deducted.

### 4.8 Packet heights

The server stores no packet height. Heights only matter for timing (4.7) and for client animation. The client must use:

$$
\mathbf{q} = \mathbf{p} + H\,\hat{\mathbf{n}}
$$

where $\mathbf{q}$ is the packet position, $\mathbf{p}$ the surface point, $\hat{\mathbf{n}}$ the unit surface normal (position normalised from the world centre), and $H$ one of $H_m = 1$ (mining), $H_o = 1$ (object), $H_s = 10$ (sphere).

- **[verified]** Unity uses $H_o \to H_s$ for ObjectToSphere, $H_s \to H_o$ for SphereToObject and constant $H_s$ for SphereToSphere (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/PacketMovementFactory.cs:92-93,121-122,184`; `SYSTEM-client-3d/Assets/Scripts/Game/TransferManager.cs:387-394`).

### 4.9 Error handling inside the game loop

- **[untested]** Arrival handlers and the 10 s pulse use `?` (`lib.rs:4908-4910`, `5246`, `5251-5252`). One failing transfer makes `game_loop` return `Err`. The whole tick rolls back, including the tick-counter increment, so the same transfer fails again on every tick. Looks wrong: one bad row (e.g. device deleted while a `SphereToObject` packet is in flight) freezes the entire game loop, including source movement and emission.
- **[verified]** The 2 s pulse logs and skips errors instead (`lib.rs:5115-5118`, `5139-5141`).

### 4.10 Other observed gaps

- **[verified]** Completed transfer rows are never deleted. The table grows without bound.
- **[untested]** Cross-world transfer: if the device is on another world (created before travel), the destination sphere is on that world but the route is computed in the player's world table; `get_route` finds no path and returns only the source sphere. Packets are then delivered to the other world's device from this world's sphere.
- **[verified]** Unity and the bot both call `initiate_transfer`; nothing else creates transfer rows. The source type is always `"Player"`; storage-to-storage and miner transfers are not implemented.

## 5. Legacy pipeline

- **[legacy]** An older pipeline is driven by the `state` string: `"PlayerPulse"` then `"InTransit"` then `"Completed"`. It consists of three client-callable reducers that nothing calls any more (no client call sites; not called by `game_loop`):
  - `tick_player_transfers()` (`lib.rs:4023-4107`): every `PlayerPulse` transfer older than 2 s goes straight into the first sphere's buffer, charges its tunnel, sets `current_leg = 1` and `state = "InTransit"`.
  - `world_sphere_pulse(world_x, world_y, world_z)` (`lib.rs:4112-4248`): moves `InTransit` transfers of players on that world one sphere further, or delivers to storage at the end.
  - `complete_transfer(transfer_id)` (`lib.rs:3926-4018`): replays the whole route at once and delivers.
- **[legacy]** `tick()` (`lib.rs:1673-1715`) is the old manual tick. It does not touch transfers.
- **[legacy]** `initiate_transfer` still writes `state = "PlayerPulse"` (`lib.rs:3902`). If anyone called `tick_player_transfers` today it would also process current-pipeline rows and double-charge and double-move them.
- **[legacy]** The legacy copies of the charge block only move `Inactive` to `Charging` when charge reaches 100 (`lib.rs:3968`, `4082`, `4217`). See 7.3.
- **[legacy]** `complete_transfer` errors if a route sphere has no tunnel (`lib.rs:3957-3961`); the others skip silently.

## 6. Routing

### 6.1 Graph and table

- **[untested]** `RoutingTable` (`lib.rs:91-97`) holds `next_hop[from][to]` and sphere positions.
- **[untested]** Edges (`lib.rs:118-141`): two spheres are direct neighbours when

  $$
  \lVert \mathbf{s}_i - \mathbf{s}_j \rVert < D_{\max}
  $$

  where $\mathbf{s}_i, \mathbf{s}_j$ are `sphere_position` values and $D_{\max}$ = `MAX_NEIGHBOR_DISTANCE` = 250 (strict less-than). Edge weight is that distance.
- **[untested]** With spheres at radius $r = 310$ (surface 300 plus height 10), the chord between two spheres at angle $\theta$ is

  $$
  d = 2 r \sin\frac{\theta}{2}
  $$

  where $d$ is the straight-line distance. That gives cardinal–edge $\theta = 45^\circ$, $d \approx 237.3$ (linked); edge–vertex $\theta \approx 35.26^\circ$, $d \approx 187.8$ (linked); cardinal–vertex $\theta \approx 54.74^\circ$, $d \approx 285.0$ (not linked); two edges sharing a cardinal $\theta = 60^\circ$, $d = 310$ (not linked). So each cardinal has 4 neighbours, each edge 4 (2 cardinal, 2 vertex), each vertex 3.
- **[untested]** Floyd-Warshall over all pairs (`lib.rs:144-162`), strict improvement only, so ties keep the first path found in sphere iteration order. `next_hop[i][i] = i`; unreachable pairs keep the sentinel 0 (`lib.rs:137`), which assumes no sphere has id 0 (auto-inc starts at 1).

### 6.2 Lookups

- **[untested]** `get_route(from, to)` (`lib.rs:214-266`): returns `[from]` if equal. Otherwise follows `next_hop` up to 30 times, appending each hop, stopping at `to`. A missing entry, a 0 sentinel or a self-loop stops early and returns the partial route. The result always includes `from`, and includes `to` when a path exists.
- **[untested]** `get_sphere_route(ctx, world_coords, from, to)` (`lib.rs:298-301`) and `get_sphere_position_from_table` (`lib.rs:304-307`) both go through `get_or_init_routing_table`.

### 6.3 `ROUTING_TABLE` lifetime (`SYSTEM-server/src/lib.rs:88`, `276-294`)

- **[untested]** A single process-wide `static OnceLock`, NOT keyed by world. It is built on the first call, from the spheres of the `world_coords` passed in that first call (`lib.rs:281`), and never rebuilt while the module instance lives.
- **[untested]** Looks wrong with more than one world: after it is built for world A, routes for world B use A's table. B's sphere ids are not in it, so `get_route` returns only the source sphere and positions fall back to the DB. It is also stale if spheres are added or recreated without a module reload.
- **[untested]** It is only touched when source and destination spheres differ, so the bot runs (same sphere) never built it.

### 6.4 Choosing source and destination spheres

- **[verified]** `find_nearest_spire(world_coords, position)` (`lib.rs:3497-3523`): scans all `distribution_sphere` rows of that world and returns the one with the smallest straight-line distance (strict `<`, so the first scanned wins a tie). Error if the world has no spheres.
- **[verified]** Source sphere uses the player's stored `position` and `current_world`; destination sphere uses the device's `position` and `world_coords` (`lib.rs:3850-3851`).
- **[verified]** Shell-1 worlds have no spheres (see `05-tunnels-travel-growth.md`), so `initiate_transfer` fails there with `"No distribution spheres found on world ..."`.

## 7. Tunnel charging

### 7.1 Where it happens now

- **[verified]** In `process_object_to_sphere_arrival` (`lib.rs:4946-4963`). Exercised by the February bot runs (North tunnel 0% to 100%).
- **[untested]** In `process_sphere_to_sphere_arrival` (`lib.rs:5005-5022`). Same code; only reached on multi-sphere routes.
- **[verified]** In `debug_test_tunnel_charging(cardinal_direction)` (`lib.rs:2215-2251`). Always world (0,0,0). Errors if the sphere or tunnel for that direction does not exist. Missing from both autogen copies.
- **[verified]** NOT on `SphereToObject` delivery: the last sphere is charged when the packet arrives at it, not when it leaves.

### 7.2 Rule

- **[verified]** Tunnel lookup: the first `quantum_tunnel` row with the same `world_coords` AND the same `cardinal_direction` string as the sphere (`lib.rs:4946-4949`). No tunnel means no charge and no error.
- **[verified]** Charge, once per transfer arrival (not per packet):

  $$
  c' = \min(c + 1,\ 100)
  $$

  where $c$ is the tunnel's `ring_charge` before and $c'$ after. A merged bundle charges once.
- **[verified]** Status: if `tunnel_status == "Inactive"` it becomes `"Charging"` on any arrival (`lib.rs:4954-4956`, `5013-5015`). `Charging` and `Active` keep their status. The step to `Active` only happens through `activate_tunnel` (see `05-tunnels-travel-growth.md`).
- **[verified]** Sphere stats are updated in the same handler: `packets_routed += packet_count`, `last_packet_time = now`.
- **[verified]** Rows are updated by delete then insert of the tunnel and sphere.

### 7.3 Inconsistency

- **[legacy]** The three legacy copies (`lib.rs:3968`, `4082`, `4217`) only move `Inactive` to `Charging` when $c' \ge 100$. The two current copies and the debug reducer move on any charge. Commit `62bae4e` added the current copies; the legacy ones were left as they were.

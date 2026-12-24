# Slice 5 part 1: activation, new worlds, travel, cross-world transfers, network fee — report

Prompt: `.claude/prompts/2026-12-24-slice5-server-bots.md`. Design: `design/slice-5-tunnels-worlds-travel.md`. Run 2026-12-24 (UTC 13:20–14:05).

## Result

- Checks 1–7: **all pass**.
- Tests: **38 of 38 pass** (12 new or rewritten for slice 5).
- Pushed: yes (see Commits).

## Step 1: the 2.19 migration rule and the table choice

I tested this on a throwaway database (`migtest`), which I deleted afterwards. The module had one table, `t {id, a}`.

| Change to `t` | Result |
|---|---|
| Append `#[default(5)] pub b: u32` | Accepted. Plan: "Created column in table t + b: U32 (default: U32(5))", with the warning "All clients will be disconnected due to breaking schema changes". The existing row read `b = 5`. |
| Append `pub c: Vec<u32>` with no default | Refused: "Adding a column c to table t requires a default value annotation … Aborting publish due to required manual migration." |
| Append `#[default(Vec::new())] pub c: Vec<u32>` | Doesn't compile: "destructor of `Vec<u32>` cannot be evaluated at compile-time". Defaults must be constants. |

**Rule:** 2.19 auto-migration can add a column to an existing table only at the end, and only with a constant `#[default(..)]`. Even then, it disconnects every client. A `Vec` column can't be added. This is recorded in `CLAUDE.md`.

**Choice:** transfers now need the world of every waypoint (a `Vec<u32>`), so they moved to a new table, **`network_transfer`**, with **`network_transfer_step`**. The slice 4 `transfer` and `transfer_step` tables are kept unchanged and unused, both empty. `advance_transfer` stays only as the old schedule's reducer and removes any stray row. No other table needed a new column, because `player.world`, `storage_device.world_id` and the tunnel link fields already existed.

## What was built

**Server:**

| File | Contents |
|---|---|
| `transfer_rules.rs` | **`network_fee`**, the one absorption rule (struct `Fee`): need = ⌊(100 − charge) × 5⌋ (with a 1e-3 guard so 4.4 needs 478, not 477), absorbed = min(matching, need), new charge = charge + absorbed / 5 (exactly 100 when the need is met). Matching is by `same_mode`; `None` (white) matches nothing. **`route`**: Dijkstra over (world, sphere) nodes. Edges are same-world spheres closer than 250 (cost = leg time at 5 u/s) and linked tunnel pairs (`TUNNEL_CROSSING_MS` 5000). **`arrival_offsets_ms`** now takes waypoints with worlds; a cross-world leg takes 5000 ms. The old 0.2-per-packet `charge_for`/`apply_charge` were removed; `network_fee` replaces them. Constants: `FEE_PACKETS_PER_POINT` 5, `TUNNEL_CROSSING_MS` 5000, plus the slice 4 constants. |
| `world_rules.rs` (new, pure) | `neighbor_coords`, `opposite`, `is_cardinal`, `travel_anchor` (unit × 301), `in_travel_range`, and `arrival_pose` (the anchor moved 6 along the fixed tangent `tangent_basis(n).0`, rotation facing away). Constants: `TRAVEL_RANGE` 10, `ARRIVAL_OFFSET` 6, `PLAYER_RADIUS` 301. |
| `world.rs` | `seed_world(coords)`: the one idempotent seed for any world (world row named "Genesis" or "World (x,y,z)", 26 spires, 26 tunnels, 6 circuits). `seed_genesis` = `seed_world(GENESIS)` + `activate_full_tunnels`. `activate_tunnel(spire_id)`: for a cardinal tunnel at 100 that isn't Active, sets it Active with `formed_at`, seeds the neighbor, and links both ways. Also `Direction::from_signs` and `opposite`. |
| `transfers.rs` | The new tables. `TransferKind` {Storage, Charge}. `send_to_storage` routes across worlds. `charge_tunnel(spire_id)`. `advance_network_transfer`: the fee at every sphere via `absorb_at` (activation when 100 is reached), shrinking the destination's reservation by the absorbed packets, and ending the transfer if emptied. Then delivery (Storage) or returning leftovers (Charge). |
| `travel.rs` (new) | `travel(spire_id)`. |
| `mining.rs` | `end_session_of(who, reason)`, used by disconnect and travel. |

**Bots:**

| File | Contents |
|---|---|
| `BotWorld.cs` (new) | Current world, tunnel anchor, tunnel color. |
| `Storer.cs` | Sends only if the device has room (1000 per color), otherwise walks to the nearest non-full tunnel of its color on its world and calls `charge_tunnel`. Logs routes with waypoint worlds, the fee per sphere, deliveries and returns, activations and new worlds. `--StorageNear`. |
| `Miner.cs` | Sources filtered to the bot's world. On a world change the walker teleports to the new row position, and `HoldPosition` stops position sends while a travel is in flight, so the old position can't overwrite the arrival. The `--TestTravel` sequence. |
| `SphereWalker.Teleport`, `Program.cs` | Subscribes to `network_transfer`; position sends respect `HoldPosition`. |

## Differences from the design

- **Transfers in a new table:** `network_transfer` replaces `transfer` (see step 1). It has the added fields `kind`, `device_id: Option<u64>` and `waypoint_worlds`.
- **Charge transfer shape:** it is one transfer with waypoints [player, sphere, player]. The return leg's end is the player's position at send time; leftovers land in the inventory wherever the player is. While it's up, the packets count in `reserved_packets`, so the inventory cap holds.
- **A full tunnel can't be charged:** `charge_tunnel` refuses a full tunnel ("already full") and a white one. The design didn't say; this avoids a pointless round trip.
- **Arrival tangent:** the design said "toward the world's center of play (any fixed tangent direction is fine)". I used the tangent from `geom::tangent_basis`, so for the South tunnel the arrival is at +6 on z.
- **Bot test flags:** `--StorageNear=<Direction>` is new, to arrange check 4 honestly (below). `--TestTravel` also places storage at home first and tries the two travels that must fail.

## Check 1: publish without wipe

The migration plan had only two lines: "Created user table: network_transfer (public)" and "Created user table: network_transfer_step (private)". It said "Updated database"; there was no wipe and the old tables were unchanged.

| Table | Before | Right after the publish |
|---|---|---|
| player | 7 | 7 |
| world | 1 | 4 (activation on the first connection, check 2) |
| spire / tunnel | 26 / 26 | 104 / 104 |
| source | 48 | 48 |
| circuit | 6 | 24 |
| crystal / inventory / storage_device | 7 / 7 / 7 | 7 / 7 / 7 |
| transfer / network_transfer | 0 / — | 0 / 0 |

## Check 2: first connection opens three worlds

```
13:40:55.411 seed: created 6 circuits, 0 schedule rows (world 2)
13:40:55.411 seed: created 1 world, 26 spires, 26 tunnels for World (0,1,0) (world_id 2)
13:40:55.411 activate: North(1) on Genesis is Active, linked to World (0,1,0) (South(28) linked back)
13:40:55.411 … World (-1,0,0) (world_id 3) … activate: West(4) on Genesis is Active, linked to World (-1,0,0) (East(55) linked back)
13:40:55.411 … World (0,0,-1) (world_id 4) … activate: Back(6) on Genesis is Active, linked to World (0,0,-1) (Forward(83) linked back)
```

Tunnels: North(1), West(4) and Back(6) are at 100, Active, linked to 2, 3 and 4. On the new worlds, South(28)@w2, East(55)@w3 and Forward(83)@w4 are at 100, Active, linked to 1. All six share the same `formed_at`.

20 s after activation, each of worlds 1–4 had 26 spires, 6 circuits and 48 sources (8 per circuit). The shared emission schedule covers the new circuits.

## Check 3: unit tests

`cargo test --target x86_64-pc-windows-msvc`: `test result: ok. 38 passed; 0 failed`.

Slice 5 tests:

- `fee_takes_matching_only`: Green 300 + Red 20 at a Green tunnel at 0 → 300 absorbed, Red continues, charge 60. Other colors take nothing. Inside and outside the tolerance.
- `fee_is_limited_by_need_and_caps_at_100`: at 90, 80 → 50 absorbed and 30 continue, charge 100. At 4.4, it needs 478. A full tunnel takes nothing. At 16, 80 → charge 32.
- `fee_white_takes_nothing_and_can_empty_a_transfer`.
- `cross_world_path_uses_the_link`: East(1) → NorthEast(1) → North(1) ⇒ South(2) → SouthEast(2) → East(2), with exactly one crossing.
- `cross_world_no_path_without_a_link`.
- `crossing_leg_takes_the_crossing_time`.
- `neighbor_and_opposite_for_cardinals`: all six, including out-and-back returning home.
- `travel_range_boundary`: 9.99 in range, 10.05 out.
- `arrival_is_six_from_the_anchor_at_player_radius`: all six cardinals, radius 301, 6.0 from the anchor.

`leg_times_at_5_per_second` was updated for waypoints with worlds. The other 27 tests are unchanged and pass.

## Check 4: a transfer through a non-full matching tunnel

**How it was arranged:** new bot **Bot7** (Blue) ran with `--StorageNear=Forward`, which places its device under the Forward spire. A route always ends at the sphere nearest the device, so its sends pass Forward, a Blue tunnel. Forward was at 76 after Bot3's charge, so it needed 120.

```
13:55:48.129 storage: Bot7 placed device 9 on world 1 at (0.1, -15.5, 300.6)
13:55:48.142 transfer: Bot7 sent Blue 300 as transfer 6 to device 9, route Forward(5)@w1, arrives in 7264 ms; inventory now 0
13:55:51.775 transfer 6: at Forward(5)@w1 (+1 ms), fee Blue 120 absorbed; tunnel 76.0 → 100.0 (Charging); Blue 180 continues
13:55:51.775 activate: Forward(5) on Genesis is Active, linked to World (0,0,1) (Back(136) linked back)
13:55:55.406 transfer 6: delivered Blue 180 to device 9 (+0 ms); device holds Blue 180 (0 reserved)
```

Bot7's log of device 9:

- At send: holds 0, reserved 300.
- After the Forward step: reserved **180**, matching the 120 absorbed.
- After delivery: holds **180**, reserved 0.

The composition was Blue 300 before Forward and Blue 180 after it. Forward reached 100 and activated.

The transfer-used-up case also happened live, in charges: three charge transfers were used up entirely (Bot1, Bot3 and Bot2's first; check 5).

## Check 5: `charge_tunnel` from bots with full devices

The bot devices were full at 900, so every bot charged a tunnel instead of sending.

```
13:46:11.806 charge: Bot1 sent Green 300 up to South(2)@w1 (charge 4.4) as transfer 1, back in 4378 ms
13:46:13.996 transfer 1: at South(2)@w1 (+1 ms), fee Green 300 absorbed; tunnel 4.4 → 64.4 (Charging); nothing continues
13:46:13.996 transfer 1: used up at South(2)@w1
13:46:39.555 charge: Bot4 sent Green 300 up to South(2)@w1 (charge 64.4) as transfer 4, back in 4546 ms
13:46:41.830 transfer 4: at South(2)@w1 (+1 ms), fee Green 178 absorbed; tunnel 64.4 → 100.0 (Charging); Green 122 continues
13:46:41.830 seed: created 1 world, 26 spires, 26 tunnels for World (0,-1,0) (world_id 5)
13:46:41.830 activate: South(2) on Genesis is Active, linked to World (0,-1,0) (North(105) linked back)
13:46:44.102 charge: transfer 4 returned Green 122 to Bot4 (+0 ms); inventory 122 + 1 reserved
```

The "+1 reserved" is one of Bot4's mining flights still in the air.

The other charges:

- Bot3: Blue 300 to Forward, 16 → 76, all absorbed.
- Bot2: Red 300 to East, 0 → 60, all absorbed.
- Bot2 again at 13:56:30: Red 300 to East at 60. The fee took 200, East reached 100 and **opened World (1,0,0)** (West(160) linked back), and 100 Red were returned.

## Check 6: travel

New bot **Bot6** (Green) ran with `--TestTravel`. It joined near North, placed device 8 on genesis, then:

```
13:44:41.557 ERROR: travel: Stand within 10 of the point under the North tunnel (24.9 away)
13:44:41.558 ERROR: travel: The South tunnel is not open (Charging, charge 4.4)
13:44:43.460 travel: Bot6 went through North(1) from Genesis to World (0,1,0), arriving near South at (0.0, -300.9, 6.0)
```

Bot6's log:

- Before travel it was 5.9 from the point under North(1), with no session and inventory 0.
- After: "Arrived on World (0,1,0) at (0.0, -300.9, 6.0), radius 301.0; nearest tunnel South(28)@w2 6.0 from its anchor, 100.0 Active linked 1. Session: none. Inventory 0 + 0 reserved / 300."
- It then mined source 1320 on world 2. Every source it chose had `WorldId` 2.

Bot6 had no session when it traveled, because it walked straight to the tunnel. Ending a session on travel goes through `end_session_of`, the same helper disconnect uses, but it wasn't exercised live.

## Check 7: cross-world transfer, full timeline

Bot6 filled up on World (0,1,0) and sent to its home device 8 on genesis.

| Waypoint | World | Planned arrival (UTC) | Step fired | Event |
|---|---|---|---|---|
| 0, start (Bot6) | 2 | 13:54:56.376 | — | `send_to_storage`: Green 300, route South(28)@w2 → North(1)@w1, arrives in 13848 ms; inventory now 0. Device 8: reserved 300. |
| 1, South(28) sphere | 2 | +3.49 s | 13:54:59.865 (+1 ms) | Fee 0 (tunnel 100, Active). |
| 2, North(1) sphere | 1 | +5.00 s (crossing) | 13:55:04.865 (+1 ms) | Fee 0 (tunnel 100, Active). |
| 3, device 8 | 1 | +5.36 s | 13:55:10.225 (+1 ms) | Delivered Green 300; the device holds Green 300 with 0 reserved; the row is deleted. |

`waypoint_worlds` was `[2, 2, 1, 1]`. The crossing leg (waypoint 1 → 2) took exactly `TUNNEL_CROSSING_MS`. Fees were charged only where tunnels weren't full; both tunnels on this route were full, so nothing was taken.

## The run

Seven bots ran from 13:44:39 to 14:00 UTC (16 minutes):

| Bot | Setup |
|---|---|
| Bot1, Bot4, Bot5 | Green, devices full |
| Bot2 | Red, device full |
| Bot3 | Blue, device full |
| Bot6 | Green, new, `--TestTravel` |
| Bot7 | Blue, new, `--StorageNear=Forward` |

| Event | Count |
|---|---|
| Sends to storage | 2 (Bot6 across worlds, Bot7 through Forward), both delivered |
| `charge_tunnel` calls | 5 (3 used up, 2 with leftovers returned) |
| Activations | 6 (North, West, Back on the first connection; then South, Forward, East) |
| Worlds | 7: Genesis, (0,1,0), (−1,0,0), (0,0,−1), (0,−1,0), (0,0,1), (1,0,0) |
| Travel | 1 success, 2 refusals (both as intended) |
| Rejected sends or charges | 0 |
| Network transfers left over | 0 |

**Stuck states:**

- Once South and Forward were full, every genesis Green and Blue tunnel was full. Bot1, Bot3, Bot4 and Bot5 log "Device full and no non-full … tunnel on Genesis; idling".
- Bot2 would idle the same way once East and West are full.

The bots don't travel by themselves to find work; only `--TestTravel` travels. Their devices hold 900, and their color's tunnels on genesis are all open. **For the architect:** the next loop step is either bots travelling to a world with non-full tunnels (each new world has 5 non-full cardinals), or edge tunnels (which need the secondary colors), or a withdrawal path.

## For the client prompt

- **Current world:** `Player.World` (`WorldCoords` x, y, z) on the local player row. Look up `World.ByCoords.Filter((x, y, z))` to get the `WorldId`. On travel the row updates with the new `World`, `Position` and `Rotation` in a single update.
- **Which rows belong to the current world:**
  - `Spire.WorldId`, and `Tunnel` through its `SpireId` → `Spire`.
  - `Circuit.WorldId`, `Source.WorldId`, `StorageDevice.WorldId`.
  - Other players: `Player.World`.
  - Mining sessions and flights: through their source's `WorldId`.
- **Subscribe to everything** (design decision 4). Rebuild world objects from the cache when the local `World` changes; no resubscribe is needed.
- **After travel the client must not send its pre-travel position.** The bots hold position sends while a travel is pending and teleport the walker when the row's world changes. The client should do the same: freeze `UpdatePosition` from the `Travel` call until the player row update arrives, then place the capsule at the row position.
- **Transfers:**
  - Use `NetworkTransfer`; the old `Transfer` table stays empty.
  - Fields: `Kind` (`Storage` or `Charge`), `DeviceId` (`ulong?`), `Composition`, `Route` (spire ids), `Waypoints`, `WaypointWorlds`, `ArrivalTimes`, `NextWaypoint`.
  - Waypoint i is at `Waypoints[i]` on world `WaypointWorlds[i]`, reached at `ArrivalTimes[i]`.
  - A leg with the same world at both ends is a straight line. A leg whose worlds differ is a **tunnel crossing**, 5 s. Draw it as the packet entering the ring (radius 320 above the sphere) on the first world, and leaving the linked ring on the second.
  - Draw only the legs on the world being viewed.
  - The composition shrinks at spheres (the fee). For Charge transfers the last waypoint is the player's send position.
- **Tunnels:**
  - `Tunnel.Status` is `Active`; `ConnectedWorldId` is the linked world id; `FormedAt` is set.
  - The linked tunnel on the other world is the opposite direction (North ↔ South, East ↔ West, Forward ↔ Back).
  - Only cardinals activate. Six genesis tunnels are Active now.
- **Reducers:**
  - `Travel(uint spireId)` and `ChargeTunnel(uint spireId)`: stand within 10 of `normalize(spherePosition) × 301`. The F and C keys from the design map to these.
  - Errors are readable: "Stand within 10 … (24.9 away)", "The South tunnel is not open (Charging, charge 4.4)", "already full", "White tunnels can't be charged yet", "no packets of the … tunnel's color".
  - `SendToStorage` can now fail with "no route to your storage device".
- **Constants mirrored on the client:** travel range 10, anchor radius 301, ring radius 320, crossing 5000 ms.

## State left behind

- **Worlds (7):**
  - 1 Genesis (0,0,0)
  - 2 (0,1,0), 3 (−1,0,0), 4 (0,0,−1)
  - 5 (0,−1,0), 6 (0,0,1), 7 (1,0,0)
  - In total: 182 spires, 182 tunnels, 42 circuits, about 336 sources.
- **Tunnels:**
  - All six genesis cardinals are at 100 and Active: North → 2, South → 5, East → 7, West → 3, Forward → 6, Back → 4.
  - Each new world's opposite tunnel is at 100, Active and linked to 1: South(28)@2, North(105)@5, West(160)@7, East(55)@3, Back(136)@6, Forward(83)@4.
  - Every other tunnel is at 0 and Inactive.
- **Storage devices (all on genesis, none reserved):**
  - Bots 1–5: 900 each (Green, Red, Blue, Green, Green).
  - 6 `superstringman`: Blue 80.
  - 7 `superstringmanweb`: Green 22.
  - 8 Bot6: Green 300.
  - 9 Bot7: Blue 180.
- **Inventories:** Bot1 300, Bot2 203, Bot3 300, Bot4 300, Bot5 300, Bot6 152, Bot7 125, `superstringman` 0, `superstringmanweb` 0. Nothing is reserved and there are no transfers.
- **Where players are:**
  - All on genesis except **Bot6 on World (0,1,0)**.
  - `superstringman` is at Forward and `superstringmanweb` at South (both offline).
  - All offline.
- **Processes:** all seven bots stopped by task id. SpacetimeDB is still running. `bot6.token` and `bot7.token` are new and gitignored.

## Commits

- `dc51154` Slice 5 part 1: activation, new worlds, travel and cross-world transfers on the server, pushed: `b73d793..dc51154  main -> main`.
- The report is in its own commit after it.

`.vscode/settings.json` was not staged. Unity imported the new client bindings by itself (their `.meta` files are in the commit), and its console shows 0 errors.

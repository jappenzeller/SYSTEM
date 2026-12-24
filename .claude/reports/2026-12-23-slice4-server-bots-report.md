# Slice 4 part 1: storage, transfers, routing and charging on the server; bot loop — report

Prompt: `.claude/prompts/2026-12-23-slice4-server-bots.md`. Design: `design/slice-4-transfers-charging.md`. Run 2026-12-23 22:00 to 2026-12-24 07:00 local (EST). The machine slept from about 22:25 to 06:37, which split the bot runs.

## Result

- Checks 1–7: **all pass**.
- Tests: **31 of 31 pass** (11 new in `transfer_rules`).
- Pushed: yes (see Commits).

## What was built

| File | Lines | Contents |
|---|---|---|
| `server/src/transfer_rules.rs` | 316 | Pure, with host tests. Constants: `CHARGE_PER_PACKET` 0.2, `CHARGE_MAX` 100, `TRANSFER_SPEED` 5, `NEIGHBOR_DISTANCE` 250, `SPHERE_DWELL_MS` 0, `DEVICE_CAPACITY_PER_COLOR` 1000. Functions: `neighbors`, `nearest`, `shortest_path` (Dijkstra over straight-line leg lengths), `arrival_offsets_ms`, `charge_for`, `apply_charge`, `count_of`, `subtract`, `fits_capacity`. |
| `server/src/transfers.rs` | 331 | Tables `storage_device` (public; `owner` unique, `world_id` indexed), `transfer` (public; `owner` indexed) and `transfer_step` (private, one-shot, scheduled to `advance_transfer`). Reducers `place_storage`, `send_to_storage(composition)` and `advance_transfer`. |
| `server/src/world.rs` | +15 | `Direction::tunnel_frequency()`: the tunnel color as a hue angle, `None` for white. |
| `server/src/lib.rs` | +4 | Registers the modules. |
| `bots/Storer.cs` | 172 | The store step of the loop (below). |
| `bots/Miner.cs`, `BotConfig.cs`, `Program.cs` | small | When the inventory is full, `Miner` hands off to `Storer`. Adds the flags `--TestFarStorage` and `--TestPlaceTwice`, and subscribes to `storage_device` and `transfer`. |

Server behavior, as designed:

- **Send:** `send_to_storage` normalizes the composition and checks it against the inventory (`subtract`, same-mode) and against the device's capacity counting landed and reserved packets (`fits_capacity`). Any failure returns `Err` with nothing changed. On success it builds the route from the world's `spire` rows: the sphere nearest the player, the sphere nearest the device, and the shortest path between. It then sets the waypoints and arrival times, takes the composition out of the inventory, adds it to the device's `reserved`, and inserts the transfer and its first `transfer_step`.
- **Steps:** `advance_transfer` checks that the scheduler called it. At a sphere it charges that tunnel with matching packets and schedules the next step. At the device it moves the packets from `reserved` into `composition` and deletes the transfer. A missing transfer is logged and skipped, and a malformed one is logged and deleted. It never returns `Err`.

## Differences from the design

- **Second bot test flag:** I added `--TestPlaceTwice` (after placing, call `place_storage` again) to show check 2 from a bot. The CLI can't show it, because its identity has no player row.
- **`--TestFarStorage`:** before each send, the bot walks to the nearest other *cardinal* spire's area, not just any other spire. From North that's an equator cardinal, which gives a 3-sphere route through an edge sphere.
- **Retries:** a failed send is retried every 30 s. With a full device the bot keeps retrying and doesn't mine, which is the stuck state described in the loop section.
- **Capped tunnels:** when a matching tunnel is already at 100, the step still logs "tunnel 100.0 → 100.0 (Charging)". It counts as charged because matching packets arrived, but the value can't rise.

## Check 1: publish without wipe

The migration plan created only `storage_device`, `transfer` and `transfer_step` (private, "Calls reducer: advance_transfer"). It said "Updated database"; there was no wipe. A second publish had nothing to change.

| Table | Before | After |
|---|---|---|
| player | 7 | 7 |
| world | 1 | 1 |
| spire | 26 | 26 |
| tunnel | 26 | 26 |
| source | 48 | 48 |
| circuit | 6 | 6 |
| crystal | 7 | 7 |
| inventory | 7 | 7 |
| storage_device / transfer | — | 0 / 0 |

Before the publish, no tunnel had any charge.

## Check 2: `place_storage` once

```
22:09:33 [Bot1] Inventory full (300); no storage device, calling place_storage.
22:09:33 [Bot1] Storage device 1 placed at (18.8, 300.4, 1.5), nearest spire North(1).
22:09:33 [Bot1] TestPlaceTwice: calling place_storage again, expecting "already have a storage device".
22:09:33 [Bot1] place_storage failed: You already have a storage device
```

The device's position is Bot1's player position at that moment.

## Checks 3 and 4: Bot1's first transfer, full timeline

Bot1: Green, full at 300, 21 units from the North sphere.

Server log (UTC):

```
03:09:33.854 storage: Bot1 placed device 1 at (18.8, 300.4, 1.5)
03:09:33.870 ERROR: place_storage: You already have a storage device
03:09:33.873 transfer: Bot1 sent Green 300 as transfer 1 to device 1, route North(1), arrives in 8472 ms; inventory now 0
03:09:38.111 transfer 1: at North(1) (+2 ms), tunnel 0.0 → 60.0 (Charging)
03:09:42.347 transfer 1: delivered Green 300 to device 1 (+1 ms); device holds Green 300 (0 reserved)
```

Transfer row while in flight:

| Field | Value |
|---|---|
| `route` | `[1]` (North) |
| `next_waypoint` | 2 |
| `arrival_times` | start 03:09:33.873261, North 03:09:38.109261, device 03:09:42.345261 |

Step timing: planned arrival at North 03:09:38.109, fired 03:09:38.111 (+2 ms). Planned delivery 03:09:42.345, fired 03:09:42.347 (+1 ms).

Device and inventory:

- At send, the inventory went from 300 to 0, and the device went to `reserved` 300 with nothing landed.
- After delivery the device held 300 Green with 0 reserved. The `transfer` and `transfer_step` tables were both empty.

North tunnel: 0 Inactive before, **60.0 Charging** after.

**Non-matching case**, with Bot5's Green packets on the `--TestFarStorage` route:

```
03:10:42.790 transfer: Bot5 sent Green 300 as transfer 5 to device 5, route Forward(5) → NorthForward(11) → North(1), arrives in 102554 ms; inventory now 0
03:10:46.397 transfer 5: at Forward(5) (+1 ms), no matching packets; tunnel stays 0.0 (Inactive)
03:11:33.851 transfer 5: at NorthForward(11) (+2 ms), no matching packets; tunnel stays 0.0 (Inactive)
03:12:21.303 transfer 5: at North(1) (+1 ms), tunnel 100.0 → 100.0 (Charging)
03:12:25.346 transfer 5: delivered Green 300 to device 5 (+2 ms); device holds Green 300 (0 reserved)
```

Forward is a Blue tunnel and NorthForward is Cyan. 300 Green passed through both, and both stayed at 0 and Inactive.

## Check 5: multi-sphere route

Bot5 ran with `--TestFarStorage` and its device at North. It walked 413 units to the Forward area and sent from there.

- The route was **Forward → NorthForward → North**: 3 spheres, two legs of about 237 units. That is the shortest path, since a cardinal links only to edges and NorthForward is the edge shared by Forward and North.
- There were 5 waypoints, and delivery was 102.6 s after sending.
- Charges: Forward (Blue) and NorthForward (Cyan) got nothing from the Green packets. North (Green) matched but was already capped at 100 by Bot1 and Bot4.
- The unit tests `charge_matching_only` and `path_north_to_east_goes_through_the_edge` cover matching charge on multi-sphere routes, which a capped tunnel can't show live.

## Check 6: capacity 1000 per color

This happened naturally. After three 300-packet sends each device held 900. The fourth full inventory was refused:

```
11:56:24.442 ERROR: send_to_storage: Can't send: storage would hold 1200 Blue (landed + reserved + sent), over 1000
11:56:29.443 ERROR: send_to_storage: Can't send: storage would hold 1200 Red (landed + reserved + sent), over 1000
```

Bot3's log:

```
06:57:24 [Bot3] Sending the whole inventory to device 3: Blue 300.
06:57:24 [Bot3] send_to_storage(Blue 300) failed: Can't send: storage would hold 1200 Blue (landed + reserved + sent), over 1000. Retrying in 30 s.
```

Nothing changed after the rejection:

- Device 3 still held Blue 900 with nothing reserved.
- Bot3's inventory was still 300 + 0.
- No transfer row was created.

By the time the bots were stopped there had been 9 rejections: Blue 4, Red 4, Green 1. The unit test `device_capacity_counts_landed_reserved_and_new` covers the boundary: 600 landed + 300 reserved + 100 fits, and +101 fails.

## Check 7: `cargo test`

`cargo test --target x86_64-pc-windows-msvc`: `test result: ok. 31 passed; 0 failed`.

New tests:

- `neighbor_degrees_at_310`: cardinal 4, edge 4, vertex 3. Also checks the links are symmetric, and that cardinals and vertices link only to edges.
- `path_same_sphere`, `path_to_neighbor`, `path_north_to_east_goes_through_the_edge`, `path_across_the_sphere` (North to South: 5 spheres, every step a neighbor).
- `nearest_sphere`.
- `leg_times_at_5_per_second`, including dwell after intermediate waypoints only.
- `charge_matching_only` (Green 300 gives +60, Red 20 gives +4 against Red, other colors 0, white 0, inside and outside the 0.01 tolerance) and `charge_caps_at_100`.
- `subtract_covers_or_fails`, `device_capacity_counts_landed_reserved_and_new`.

The 20 earlier tests still pass.

## Loop with five bots

| Bot | Color | Device near | Route |
|---|---|---|---|
| Bot1 | Green | North | North |
| Bot2 | Red | West | West |
| Bot3 | Blue | Back | Back |
| Bot4 | Green | North | North |
| Bot5 | Green, `--TestFarStorage` | North | Forward → NorthForward → North |

**Run 1:** 22:09:33 to 22:22:45 local (03:09–03:22 UTC), 13 minutes.

- 10 sends and 10 deliveries; every bot sent twice.
- Steps fired 1–3 ms after their planned times.
- The machine then slept. Bot5's second transfer (10) was in flight past Forward. On wake (11:37:35 UTC) its NorthForward, North and delivery steps fired in order, about 8.2 hours late, and it was delivered intact. On wake the server also dropped all five bots ("WebSocket closed (1001): idle timeout").

**Run 2:** 06:38 to 06:58 local.

- 5 more sends and deliveries, bringing every device to 900.
- Then the capacity rejections of check 6.

Totals: **15 sends, 15 deliveries, 9 rejections.** No transfer was stuck, and the `transfer` and `transfer_step` tables were empty at the end.

Tunnel charges:

| Tunnel | Color | Charge | Status | How |
|---|---|---|---|---|
| North (1) | Green | 100 | Charging | +60 from Bot1, then capped by Bot4 |
| West (4) | Red | 100 | Charging | 60 after Bot2's first send |
| Back (6) | Blue | 100 | Charging | 60 after Bot3's first send |
| Forward (5) | Blue | 0 | Inactive | Green packets only |
| NorthForward (11) | Cyan | 0 | Inactive | Green packets only |
| All others | | 0 | Inactive | |

Stuck state: once its device holds 900 of a color, a single-color bot can never send another full inventory. It sits at 300 retrying every 30 s and stops mining. That's expected with deposits only and no withdrawal. **Note for the architect:** with these numbers a bot's loop ends after three sends.

Pace observation: one full bot inventory moves its own cardinal tunnel to 60. The three primary-color cardinals near the bots reached 100 within two sends.

## For the client prompt

- **Tables:**
  - `StorageDevice`: `DeviceId`, `Owner`, `WorldId`, `Position` (Vec3, radius 301), `Composition` and `Reserved` (`List<WaveSample>`), `CapacityPerColor`, `CreatedAt`.
  - `Transfer`: `TransferId`, `Owner`, `DeviceId`, `WorldId`, `Composition`, `Route` (`List<uint>` spire ids), `Waypoints` (`List<Vec3>`), `ArrivalTimes` (`List<Timestamp>`), `NextWaypoint`.
- **Reducers:** `PlaceStorage()` and `SendToStorage(List<WaveSample> composition)`. Pass the inventory's `Composition` to send everything.
- **Animating a transfer:** waypoint i is reached at `ArrivalTimes[i]`; `ArrivalTimes[0]` is the send time. For time t, find i with `ArrivalTimes[i] ≤ t < ArrivalTimes[i+1]` and interpolate linearly between `Waypoints[i]` and `Waypoints[i+1]`. Legs are straight lines at 5 u/s with no dwell. Rows only update when a sphere is reached (`NextWaypoint` +1), so drive the motion from the times, not from updates. The row is deleted on delivery.
- **Matching colors:** tunnel color = spire class and axes. Cardinal X is Red (0), Y Green (2π/3), Z Blue (4π/3). Edge XY is Yellow (π/3), YZ Cyan (π), XZ Magenta (5π/3). Vertex is White (no charging). The server-side function is `Direction::tunnel_frequency`. The client already has the same colors for the rings, so use `FrequencyInfo.SameMode` against them.
- Ring brightness already follows `Tunnel.Charge`, and status changes to `Charging` on the first matching charge.

## State left behind

- **Storage devices:** 1 (Bot1) Green 900, 2 (Bot2) Red 900, 3 (Bot3) Blue 900, 4 (Bot4) Green 900, 5 (Bot5) Green 900. All have reserved 0.
- **Inventories:** Bot1 300, Bot2 300, Bot3 300, Bot4 288, Bot5 176, superstringman 80, superstringmanweb 22. Nothing is reserved and no mining sessions remain.
- **Tunnels:** North, West and Back at 100 Charging; all others 0 Inactive.
- **Processes:** all bots stopped by task id. SpacetimeDB is still running.

Implication for the client checks: the bot devices are full, and North, West and Back are already at 100. To see a ring brighten, Jim's transfers need to charge a tunnel that isn't full (South for Green, East for Red, Forward for Blue).

## Commits

- `1c3222b` Slice 4 part 1: storage, transfers and tunnel charging on the server, pushed: `9ab9794..1c3222b  main -> main`.
- The report is in its own commit after it.

`.vscode/settings.json` was not staged.

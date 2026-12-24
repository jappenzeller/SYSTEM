# Slice 5b part 1: packet paths, pulses and streams on the server — report

Date: 2026-12-24
Prompt: `.claude/prompts/2026-12-24-slice5b-server-bots.md`
Design: `design/slice-5b-packet-movement.md`

## Result

- **Checks 1–6:** all pass.
- **Tests:** 43 of 43 pass (7 new).
- **Pushed:** yes (see Commits).

## Differences from the design and the prompt

- **The stream schedule is a self-rescheduling one-shot, not a repeating interval.** 2.19's `ScheduleAt::Interval` starts at insertion time and can't be aligned to a wall-clock grid. So `stream_pulse` holds one `ScheduleAt::Time` row at the next 2 s grid instant; `pulse_streams` re-inserts the next one while any stream exists. When the last stream ends, no row is left and there are no idle ticks. A stream start inserts a row if none exists. The emission time used for the timeline is the grid instant (`now` floored to 2 s), so a few ms of scheduler lateness never pushes a sender's departure to the next pulse.
- **A charge stream also stops when its tunnel is full** at a pulse (the rest returns), not only when there's no route. Without this, a stream at a full tunnel would keep sending packets up only to bring them all back.
- **Outbound packets count against the 300 inventory cap:** a stream's packets move into `inventory.reserved_packets` at start. This keeps a cancel or stop always able to return them. A Storage emission releases its batch from that count; a Charge transfer keeps it until its leftovers return.
- **Fees in send order:** the first step to run for a node arrival handles every transfer arriving at that node at that instant, sorted by transfer id. The other steps detect that they're stale (their scheduled time is before the transfer's next arrival) and do nothing. No schema change was needed. A log line "node X: N transfers arrive together (ids…)" records each such group.
- **Bots send what fits** (per color: 1000 − landed − reserved) instead of the whole inventory, and charge only when nothing fits. Before, a device with room for 100 would push the bot straight into charging.
- **Test setup by SQL (check 6 only):** I set World (0,1,0)'s North tunnel (spire 27) to charge 99.2 with `UPDATE tunnel SET charge = 99.2 WHERE spire_id = 27`, so a 5-packet batch would leave leftovers. That made it reach 100 and activate, which created **World (0,2,0)** (id 8).
- **Transfer ids jumped** from 91 to 4096 at the bots' restart. That's SpacetimeDB's auto-increment allocating a new block after the publish; it's harmless.

## Check 1: migration

Publish without `--delete-data`. The plan created only two tables:

- `outbound_stream` (public): owner (primary key), kind, device_id, spire_id, remaining, total_packets, transfers_emitted, created_at
- `stream_pulse` (private, scheduled → `pulse_streams`)

A second publish showed an empty plan. Row counts before → after:

| Table | Before | After |
|---|---|---|
| player | 9 | 9 |
| world | 7 | 7 |
| spire | 182 | 182 |
| tunnel | 182 | 182 |
| circuit | 42 | 42 |
| source | 336 | 336 |
| inventory | 9 | 9 |
| crystal | 9 | 9 |
| storage_device | 9 | 9 |
| network_transfer | 0 | 0 |

## Check 2: tests

`cargo test --target x86_64-pc-windows-msvc`: **43 passed, 0 failed.** New:

- `packet_path::tests::leg_lengths_per_kind`: rise + arc (9 + 310·π/2), arc, arc + drop, straight up (9 → 1800 ms), crossing fixed 5000
- `packet_path::tests::leg_kinds`
- `packet_path::tests::snapping_on_just_after_just_before`: exactly on, 1 ms after and 1 ms before, for both pulses
- `packet_path::tests::full_timeline_with_waits_and_a_crossing`: waits at two nodes, a crossing, and departures recovered from arrivals − `leg_ms`
- `packet_path::tests::charge_timeline_up_and_back`
- `packet_path::tests::stream_of_13_in_two_colors_is_5_5_3`: Green 8 + Blue 5 → [G5], [G3 B2], [B3]; Red first when present
- `transfer_rules::tests::arc_weights_pick_the_same_routes_as_straight_legs`: all 676 pairs on a world have the same number of spheres as the straight-line route; the standard cases are identical

Removed: `arrival_offsets_ms`, `SPHERE_DWELL_MS` and their two tests, all replaced by `packet_path`.

## Check 3: a bot streams its inventory to storage

**Bot6** (on World (0,1,0), device 8 on genesis): 148 Green, **30 transfers** (29 × 5 + 3), one per 2 s pulse from 16:29:26 to 16:30:24. Route: North(27)@w2 → NorthEast(33) → East(29) → SouthEast(35) → South(28)@w2 ⇒ crossing ⇒ North(1)@w1 → device. Device 8 went 300 → **448** = 300 + 148 − 0 (every tunnel was full or a non-matching color, so there were no fees). Reserved returned 148 → 0.

**Bot7** also streamed a full 300: **60 transfers** of 5, emitted 16:34:58 → 16:36:56 (2 minutes), route Forward(5) → device. Device 9 reached Blue 505 with 0 reserved at 16:37:07.

Two full timelines. Planned values are from the emission log line; actual values are the step reducers' timestamps. Times are 16:mm:ss.

**Transfer 4114** (Bot6 #11, Green 5):

| Waypoint | Planned departure | Planned arrival | Actual step | Late |
|---|---|---|---|---|
| emit (player, w2) | — | 29:46.000 | 29:46.002 | — |
| North(27)@w2 | 29:46.000 (2 s pulse) | 29:49.016 | 29:49.017 | +1 ms |
| NorthEast(33)@w2 | 29:50.000 (10 s pulse; waited 0.98 s) | 30:38.695 | 30:38.697 | +2 ms |
| East(29)@w2 | 30:40.000 (10 s; waited 1.3 s) | 31:28.695 | 31:28.697 | +2 ms |
| SouthEast(35)@w2 | 31:30.000 (10 s) | 32:18.695 | 32:18.697 | +2 ms |
| South(28)@w2 | 32:20.000 (10 s) | 33:08.695 | 33:08.698 | +3 ms |
| North(1)@w1 (crossing) | 33:10.000 (10 s; 5 s crossing) | 33:15.000 | 33:15.002 | +2 ms |
| device 8 | 33:16.000 (2 s pulse; waited 1 s) | 33:22.925 | 33:22.927 | +1 ms |

**Transfer 4133** (Bot6 #30, the last batch, Green 3): emitted at 30:24.000 and departed at once. Arrived North(27) at 30:27.016 (+3 ms), waited to the 10 s pulse 30:30.000. Then NorthEast at 31:18.695 (+3), East 32:08.695 (+1), SouthEast 32:58.695 (+2), South(28) 33:48.695 (+2). It departed at 33:50.000, crossed to North(1)@w1 at 33:55.000 (+2), departed on the 2 s pulse 33:56.000, and was delivered at 34:02.925 (+1). The device then held 433 with 15 reserved.

Each arc leg of 45° at 310 is 243.5 units = 48 695 ms; the first leg (9 up plus a short arc) is 3016 ms; the last leg (a short arc plus 9 down) is 6925 ms.

## Check 4: pooling

**Setup:** Bot1, Bot4 and Bot5 were all standing at genesis **South**, each with 300 Green and a device near **North** with room for 100. Started together, each streams 100 on the same 2 s pulses along the same route: South(2) → SouthEast(9) → East(3) → NorthEast(7) → North(1) → device. Bot3 (at Forward, device near Back) streamed 100 Blue at the same time along Forward(5) → NorthForward(11) → North(1) → NorthBack(12) → Back(6). Its route shares North(1) with the Green bots and leaves it toward a different next node.

**Same node, same next node, same instant, several owners.** From the in-flight snapshot and the server log:

- South(2)@w1 at 16:27:30.000 → SouthEast(9): Bot1 #12, #16, #20, #24; Bot4 #13, #17, #21, #25; Bot5 #14, #18, #22, #26 (12 transfers)
- South(2) at 16:27:40.000 → SouthEast(9): 15 transfers from all three bots (#28–#46)
- SouthEast(9) at 16:28:20.000 → East(3): the same 12 as the first group
- Server log at the node arrival: `node SouthEast(9)@w1: 12 transfers arrive together (12, 13, 14, 16, 17, 18, 20, 21, 22, 24, 25, 26); fees in send order`

**Different next nodes from a shared node.** At North(1)@w1, Bot3's transfers leave toward **NorthBack(12)** (at 16:28:10, :20, :30, :40, :50, after arriving at x8.695). The Green bots' transfers leave North(1) toward their **devices**, on 2 s pulses about two minutes later. In this arrangement they don't leave North(1) at the *same* instant: the routes reach North after different numbers of arcs, so their arrivals fall in different 10 s windows.

A same-instant split would need two routes that share a leg and then diverge, with streams started together. No bot device was free for that: devices 1, 3, 4 and 5 were full after this run. It's left for a later run; the client can still show splits wherever pooled transfers' next waypoints differ.

**Whole run (16:27–16:39):** 647 node departures. 81 of them were shared by more than one transfer, carrying 569 transfers; 25 of those had more than one owner. There were 66 same-instant node-arrival groups, each handled in send order.

## Check 5: cancel_stream

Bot7 (`--StoreNow --TestCancelAfter=10`) started streaming 160 Blue to device 9 at 16:28:58. It emitted 4097–4101 (5 × 5), and at 16:29:09 called `cancel_stream`:

```
stream: Bot7 cancelled after 5 transfers (25 of 160 sent); Blue 135 returned to the inventory
```

- The device's reservation for the 135 was released at once: reserved was 25 at the next delivery.
- The five emitted transfers still completed:
  - 4097 delivered at 16:29:11.005 (device 185, 20 reserved)
  - …
  - 4101 at 16:29:19.004 (device **205, 0 reserved**)
- The inventory got the 135 back. Bot7 then mined to 300 and streamed those 300 (check 3).

## Check 6: charge stream

Bot6 (`--StoreNow --TestChargeFirst`) walked 602 units to World (0,1,0)'s North tunnel (spire 27, set to 99.2; see Differences) and started a charge stream of 152 Green at 16:29:15.

```
16:29:16.002 emitted transfer 4102 (#1, Green 5), route North(27)@w2; emit 16.000; dep 16.000 → North(27)@w2 19.016; dep 20.000 → player 23.016
16:29:19.019 transfer 4102: at North(27)@w2 (+3 ms), fee Green 4 absorbed; tunnel 99.2 → 100.0 (Charging); Green 1 continues
16:29:19.019 activate: North(27) on World (0,1,0) is Active, linked to World (0,2,0) (South(184) linked back)
16:29:20.002 stream: Bot6 stopped (North tunnel full) after 2 transfers (10 of 152 sent); Green 142 returned to the inventory
16:29:21.018 transfer 4103: at North(27)@w2 (+2 ms), fee 0; tunnel 100.0 (Active)
16:29:23.018 charge: transfer 4102 returned Green 1 to Bot6 (+2 ms); inventory 143 + 5 reserved
16:29:25.018 charge: transfer 4103 returned Green 5 to Bot6 (+2 ms); inventory 148 + 0 reserved
```

The first batch was taxed at the node: 4 were absorbed and the tunnel went from 99.2 to 100. The leftover 1 left the node on the next 2 s pulse (20.000) and landed at 23.016. The second batch arrived at a full tunnel and all 5 came back. At the next pulse the stream saw the full tunnel, stopped, and returned the remaining 142.

## Run summary (about 12 minutes, 16:27–16:39)

- **Streams:** 8 started. 6 finished (Bot1, Bot3, Bot4 and Bot5 with 100 each; Bot6 148; Bot7 300). Bot7's first was cancelled; Bot6's charge stream stopped because the tunnel was full.
- **Transfers emitted:** 177 (Bot1 20, Bot3 20, Bot4 20, Bot5 20, Bot6 32, Bot7 65). All delivered or returned; nothing is in flight at the end.
- **Pooled departures:** 81 node departures carried more than one transfer (569 transfers); 25 of them had more than one owner.
- **Fees:** 1 absorption (Green 4 at North(27)@w2). Every other tunnel on these routes was full or a non-matching color.
- **Activations:** 1. North(27)@World (0,1,0) → **World (0,2,0)** created (8 worlds now).
- **Stuck states (for the architect):**
  - Bot1, Bot3, Bot4 and Bot5 are stuck. Their devices are now at 1000 and every genesis tunnel of their colors is full, so after refilling to 300 they log "Device full and no non-full … tunnel on Genesis; idling."
  - Storage can't be emptied yet (no shipping out; the design leaves storage as a sender for a later pass).
  - Bots don't travel to find work on other worlds.

## For the client prompt

- **Rebuilding the motion from a row.** Waypoint i is `Waypoints[i]` on world `WaypointWorlds[i]`, reached at `ArrivalTimes[i]`. For leg i (waypoint i → i+1):
  - departure `d = ArrivalTimes[i+1] − leg_ms(i)`
  - between `ArrivalTimes[i]` and `d`, the packet **waits** at waypoint i: at the node, or at the sender for leg 0, which is waiting at the player for its 2 s pulse
  - between `d` and `ArrivalTimes[i+1]` it **moves** along the leg
  - Positions along a leg at fraction s of its length:
    - same world: rise from `a` to radius 310 along a's direction (length `|r_a − 310|`); then the great-circle arc at 310 from dir(a) to dir(b) (length `310·θ`); then drop to `b` (length `|r_b − 310|`). Constant speed 5 u/s over the whole length, so each part takes its share of the time.
    - crossing (worlds differ): fixed 5000 ms, no geometry. The design draws the halo at the node, so the client chooses how to show the jump; the packet is at the node on the departing world at `d` and at the linked node on the arriving world at `ArrivalTimes[i+1]`.
- **The leg-time function to mirror:** `packet_path::leg_ms(from_world, a, to_world, b)` = 5000 if the worlds differ, else `round((|‖a‖ − 310| + 310·angle(a, b) + |‖b‖ − 310|) / 5 × 1000)`. `angle` = `atan2(|â × b̂|, â·b̂)`. Use float math; departures recovered this way match the server to the ms (`departure_ms` in the tests).
- **Grouping pooled transfers:** group the rows that are currently in a leg (between departure and arrival, not waiting) by (`Route[i−1]` or the start, departure ms, the next waypoint: `Route[i]`, or for the last leg the device or the player). Same key = one combined disc carrying every member's composition. Members of a group always share the same positions, since the same leg and the same departure give the same path. Where the next waypoints differ at a node, the groups differ (a split). Waiting transfers at a node can be drawn as one disc per node.
- **Composition:** a row's `Composition` shrinks at nodes (fees). Use the current row value.
- **Stream fields for the HUD:** `OutboundStream` (owner = local identity): `Kind`, `DeviceId` or `SpireId`, `Remaining` (outbound composition; the count is the "outbound" number), `TotalPackets`, `TransfersEmitted`, `CreatedAt`. The row is deleted when the stream ends. Reducers: `SendToStorage(composition)` and `ChargeTunnel(spireId)` start a stream (they fail with "You are already sending (cancel the stream first)" if one exists); `CancelStream()` cancels. While a stream runs, the inventory's `ReservedPackets` includes the outbound packets.
- **Constants:** node radius 310, speed 5, crossing 5000, pulses 2000 / 10000, 5 packets per pulse (`server/src/packet_path.rs`).

## Bots

- `Storer`:
  - streams what fits in the device, or charges when nothing fits
  - waits while its stream exists or any of its transfers is in flight (`Busy`), and `Miner` doesn't mine meanwhile
  - logs stream start and end, each emitted transfer with its planned arrival times, node fees, deliveries and returns
- New flags: `--StoreNow`, `--TestChargeFirst`, `--TestCancelAfter=<s>`.
- A first run showed bots mining mid-stream: each Storage emission shrinks the inventory's reserved count, so the "full" test stopped holding them. Fixed with the `Busy` check, and the bots were restarted.

## State left behind

- **Worlds:** 8. World (0,2,0) is new (id 8), linked from North(27)@World (0,1,0), with South(184) linked back.
- **Devices:**
  - 1, 3, 4, 5 at 1000 (Green, Blue, Green, Green)
  - 2: Red 900
  - 6: Blue 90 (Jim)
  - 7: Green 22 (Jim web)
  - 8: Green 448 (Bot6)
  - 9: Blue 505 (Bot7)
  - All with 0 reserved.
- **Inventories:** Bot1, 3, 4 and 5 are at 300; Bot2 203, Bot6 152, Bot7 62; Jim's players 0. Nothing reserved.
- **Streams and transfers:** no streams, no transfers, no pending `stream_pulse` row.
- **Players:** Bot6 is on World (0,1,0) near its North; the other bots are on genesis. All offline.
- **Processes:** all six bots stopped by task id. SpacetimeDB is still running. The Unity editor is open; it imported the new bindings with 0 errors.
- **Logs** (scratchpad, not committed): the bot logs `bot*-run2.log`, `server-5b.log`, `nt-snapshot1.json`, `pooling.py`, `runsummary.py`.

## Commits

- `6c9e411` Slice 5b part 1: packet paths, pulses and streams on the server. Push: `a0c96d1..6c9e411  main -> main`.
- Report: this file, in its own commit (hash in chat).

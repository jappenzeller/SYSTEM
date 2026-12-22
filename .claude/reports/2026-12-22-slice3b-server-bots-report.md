# Report: slice 3b, part 1 — mining on the server, mining bots

Date: 2026-12-22
Prompt: `.claude/prompts/2026-12-22-slice3b-server-bots.md`
Design: `design/slice-3b-mining.md`

## Summary

- Checks 1–8: **all pass.**
- Unit tests: 20 of 20 pass (8 new).
- Commit `d4cd37c` (code) pushed. Report committed separately.

## What was built

### Server

- **`server/src/mining_rules.rs`** (new, pure, no SpacetimeDB dependency). Holds the constants in one place: `EXTRACTION_INTERVAL_MS = 2000`, `PACKETS_PER_CRYSTAL_PER_TICK = 1`, `FLIGHT_TIME_MS = 3000`, `MINING_RANGE = 20`, `INVENTORY_CAP = 300`. Functions:
  - `take_packets(crystals, source, free)` returns the taken and remaining compositions.
  - `has_match`.
  - `free_capacity`, `reserve` and `land` handle capacity.
  - `in_range` does the range check.
- **`server/src/geom.rs`**: new `sub`, and `live_position(from, to, started_us, ends_us, now_us)`, which is the 3a live-position formula over microseconds. `sources::live_position` now calls it, so the range check and the source position share one formula.
- **`server/src/mining.rs`** (new).
  - Tables: `crystal`, `inventory`, `mining_session` (`miner` unique, `source_id` indexed) and `packet_flight` (`owner` indexed).
  - Private schedules: `extraction_tick` (repeating 2 s, `session_id` indexed) and `flight_arrival` (one-shot).
  - Reducers: `choose_starting_crystal`, `start_mining`, `stop_mining`, and the scheduled `extract_packets` and `land_flight`.
  - `end_session` is the only way a session ends. `delete_source` is the only way the module deletes a source.
  - `check_source` holds the shared start and tick checks, in this order: source exists, same world, live position in range, crystal match.
- **`server/src/sources.rs`**: dissipation now deletes through `mining::delete_source`.
- **`server/src/lib.rs`**: registers the modules, and `client_disconnected` calls `mining::on_disconnect`.

### Bots

- **`bots/Miner.cs`** (new) runs the mining behavior:
  - Chooses the starting crystal if the bot has none.
  - Walks at 10 u/s to the nearest resting source with a sample of its color.
  - Calls `start_mining` within 15 and stays put while the session exists.
  - Logs session start and end. The client can't see the server's end reason, so the bot infers one: source gone, out of range, inventory full, or no matching packets.
  - When a session ends it picks the next source. It idles when total + reserved reaches 300.
  - Logs each flight departure and each arrival with the inventory total.
- **`BotConfig.cs`**:
  - `CrystalColor`. When empty it defaults by bot name: Bot1 Green, Bot2 Red, Bot3 Blue, others Green.
  - `TestWalkAway`: 6 s into each session, walk away from the source until the server ends the session.
  - `TestCrystalChecks`: three calls in order — 0.5, the bot's color, then its color again.
- **`SphereWalker.cs`**: new `StepToward` and `StepAway`.
- **`Frequencies.cs`**: new `Parse`.
- **`Program.cs`**: subscribes to Crystal, Inventory, MiningSession and PacketFlight, and runs `Miner.Update` in place of the random walk.

### Docs

- **`CLAUDE.md`**: adds the mining model (server-driven, reservation, constants in `mining_rules.rs`) and the two single-path helpers. Also adds the bot `CrystalColor` defaults and test flags, the build-once / `--no-build` advice, and `mining_rules.rs` in the list of pure modules.

## Differences from the design

1. **The rate is "per held crystal color".** The design says 1 packet per crystal color per tick. Two crystals of the same mode count once (`take_packets` skips a crystal whose mode was already used). Only one crystal per player exists today, so this doesn't change behavior yet.
2. **Reaching 300 ends the session immediately.** When an extraction leaves free capacity at 0, that same tick ends the session ("inventory full") instead of waiting for the next tick. Check 6 shows it.
3. **The range check is straight-line distance** from the stored player position to the source's live position. The design says "distance". 3D distance was chosen because the source rests 1 unit above the surface.
4. **A mined-out source** is deleted through `delete_source` in the tick that took its last packet. That ends its sessions with the reason "source N deleted (mined out)".
5. **Orphan tick rows.** An `extraction_tick` row whose session is missing deletes itself and logs a warning. That shouldn't happen, because `end_session` deletes ticks first, and it never did in these runs.
6. **The `TestCrystalChecks` bot flag was added** to run check 2. The CLI identity has no player row, so it can't call `choose_starting_crystal` past the "join first" check.

## Migration plan (check 1)

```
Database Migration Plan
▸ Created user table: crystal (public)
▸ Created user table: extraction_tick (private)
▸ Created user table: flight_arrival (private)
▸ Created user table: inventory (public)
▸ Created user table: mining_session (public)
▸ Created user table: packet_flight (public)
Updated database with name: system
```

The plan has no changes or removals to existing tables. Row counts:

| table | before (23:24:06) | after (23:24:13) |
|---|---|---|
| player | 5 | 5 |
| world | 1 | 1 |
| spire | 26 | 26 |
| tunnel | 26 | 26 |
| circuit | 6 | 6 |
| source | 48 | 48 |

Sources didn't change between the two counts (no emission or full dissipation in those 7 s).

## Checks

### Check 2 — choose_starting_crystal: **pass**

Bot1 ran with `--TestCrystalChecks=true`. Bot log:

```
18:25:41 [Bot1] choose_starting_crystal(f=0.500) failed: Frequency 0.5 is not one of the six base colors
18:25:41 [Bot1] choose_starting_crystal(Green) committed.
18:25:41 [Bot1] choose_starting_crystal(Green) failed: You already have a starting crystal
```

Server log, in the same order:

```
23:25:41.868663Z ERROR: choose_starting_crystal: Frequency 0.5 is not one of the six base colors
23:25:41.869022Z  INFO: mining: Bot1 chose a Green crystal
23:25:41.868697Z ERROR: choose_starting_crystal: You already have a starting crystal
```

The crystal row stores the exact base value, and the empty inventory row exists:

```
 crystal_id | owner     | frequency | created_at
 1          | 0xc20094… | 2.0943952 | 2026-12-22T23:25:41.868693+00:00
```

Bot2 (Red) and Bot3 (Blue) later chose their crystals the normal way: one call each, committed.

### Check 3 — Bot1 mines Green: **pass**

The session row:

```
 session_id | miner     | source_id | started_at                       | packets_extracted
 1          | 0xc20094… | 420       | 2026-12-22T23:26:14.508583+00:00 | 15
```

Session 1 timeline from the server log. Ticks come every 2.000 s from the start, and each flight lands 3.00 s after it departs:

```
23:26:14.508744 start_mining   session 1 of Bot1 started on source 420
23:26:16.510078 extract        took Green 1 from source 420 (flight 1), inventory 0 + 1 reserved
23:26:18.511761 extract        took Green 1 (flight 2), inventory 0 + 2 reserved
23:26:19.511100 land           flight 1 landed Green 1, inventory 1 + 1 reserved
23:26:20.510186 extract        took Green 1 (flight 3), inventory 1 + 2 reserved
23:26:21.513950 land           flight 2 landed Green 1, inventory 2 + 1 reserved
23:26:22.510486 extract        (flight 4), inventory 2 + 2
23:26:23.511772 land           flight 3, inventory 3 + 1
23:26:24.510246 extract        (flight 5)        23:26:25.511532 land flight 4
23:26:26.511281 extract        (flight 6)        23:26:27.512276 land flight 5
23:26:28.510922 extract        (flight 7)        23:26:29.512752 land flight 6
23:26:30.510954 extract        (flight 8)        23:26:31.513025 land flight 7
...
```

The inventory gains only Green: its composition is a single sample, `frequency = 2.0943952, count = 14`.

**The source loses exactly what was extracted.** Source 420 was pure Green, so dissipation also takes Green from it. The sampling below (source total, the source's `last_dissipation`, and the session's `packets_extracted`) shows that between dissipation ticks each extraction removes exactly one packet:

```
18:26:33 src total=31 lastdiss=92483 session [[1, 9]]
18:26:34 src total=30 lastdiss=92483 session [[1, 10]]
18:26:36 src total=29 lastdiss=92483 session [[1, 11]]
18:26:38 src total=28 lastdiss=92483 session [[1, 12]]
18:26:40 src total=27 lastdiss=92483 session [[1, 13]]   ← 31 → 27 while extracted 9 → 13
18:26:42 src total=25 lastdiss=2484  session [[1, 14]]   ← dissipation tick: −1 dissipated, −1 extracted
18:26:45 src total=24 lastdiss=2484  session [[1, 15]]
```

### Check 4 — walk away: **pass**

Bot1 ran with `--TestWalkAway=true`.

```
23:27:33.015 start_mining  session 4 of Bot1 started on source 405
23:27:35.017 extract       (flight 31), inventory 30 + 1 reserved
23:27:37.017 extract       (flight 32), inventory 30 + 2 reserved
23:27:38.018 land          flight 31, inventory 31 + 1
23:27:39.017 extract       (flight 33), inventory 31 + 2 reserved
23:27:40.018 land          flight 32, inventory 32 + 1
23:27:41.016 extract       session 4 of Bot1 on source 405 ended after 3 packets: source 405 out of range (34.0 > 20)
23:27:42.019 land          flight 33 landed Green 1 for Bot1, inventory 33 + 0 reserved   ← in the air, still lands
```

Bot side:

```
18:27:41 [Bot1] Session 4 on source 405 ended: out of range (34.9). Inventory 32 + 1 reserved / 300.
18:27:42 [Bot1] Arrival +1: inventory 33 + 0 reserved (Green 33).
```

The bot walks 10 u/s and starts at 15 from the source. So within one 2 s tick it goes from inside the range to about 34 away, and the first tick after it crosses 20 ends the session. The same thing happened with session 3 on source 444, which ended at 34.8.

### Check 5 — source deleted while mining: **pass**

```
23:26:57.420           (owner SQL) DELETE FROM source WHERE source_id = 420
23:26:58.511092 INFO   extract_packets: session 1 of Bot1 on source 420 ended after 21 packets: source 420 not found
23:26:58.726995 INFO   start_mining: session 2 of Bot1 started on source 405
23:26:59.512121 INFO   land_flight: flight 21 landed Green 1 for Bot1, inventory 21 + 0 reserved
```

The session ended at the first tick after the delete, 1.09 s later. There were no ERROR or WARN lines. Flight 21, already in the air, still landed. The bot moved on:

```
18:26:58 [Bot1] Session 1 on source 420 ended: source gone. Inventory 20 + 1 reserved / 300.
18:26:58 [Bot1] Walking to source 405 (Green 20), 16.9 away.
18:26:58 [Bot1] Session 2 started on source 405.
```

### Check 6 — cap 300: **pass**

Bot1 mined to full in about 9 minutes, with Bot3 (Blue) mining alongside. The poller sampled the inventory tables every 5 s (106 samples). Each entry is total + reserved = sum:

```
18:28:15 Bot1  40+2=42  | Bot2 0+0=0 | Bot3   0+0=0
18:29:16 Bot1  71+1=72  | Bot2 7+0=7 | Bot3  14+1=15
18:30:17 Bot1 101+2=103 | …          | Bot3  45+1=46
18:31:19 Bot1 131+1=132 |            | Bot3  74+2=76
18:32:20 Bot1 161+2=163 |            | Bot3 104+1=105
18:33:21 Bot1 192+2=194 |            | Bot3 135+1=136
18:34:22 Bot1 221+2=223 |            | Bot3 163+2=165
18:35:24 Bot1 251+1=252 |            | Bot3 194+1=195
18:36:25 Bot1 282+1=283 |            | Bot3 223+2=225
18:36:55 Bot1 296+1=297
18:37:01 Bot1 298+2=300
18:37:11 Bot1 300+0=300
max total+reserved over all samples: Bot1 300, Bot2 7, Bot3 248
```

The end, from the server log:

```
23:37:00.072319 extract  session 18 took Green 1 from source 458 (flight 549), inventory 298 + 2 reserved
23:37:00.072341 extract  session 18 of Bot1 on source 458 ended after 9 packets: inventory full
23:37:01.074650 land     flight 547 landed, inventory 299 + 1 reserved
23:37:03.075317 land     flight 549 landed, inventory 300 + 0 reserved
```

The bot then idled: `Inventory full (298 + 2 reserved / 300); idling.` The unit test `reservation_never_exceeds_cap` covers the same rule across 50 ticks with flights landing late.

### Check 7 — disconnect mid-session: **pass**

Bot2 (Red) was mining source 441 with flight 68 in the air, and I hard-killed it (`taskkill /F`, process 82124).

```
23:28:51.440           Bot2 inventory reserved = 1; packet_flight 68 arrives_at 23:28:52.963
23:28:51.944           killed (local clock; the server saw the disconnect at 51.892)
23:28:51.892487 INFO   client_disconnected: session 9 of Bot2 on source 441 ended after 7 packets: miner disconnected
23:28:52.965622 INFO   land_flight: flight 68 landed Red 1 for Bot2, inventory 7 + 0 reserved
```

Afterwards, only Bot1's session 8 and Bot3's session 10 remained, with their tick rows 8 and 10. Session 9 and its `extraction_tick` row were gone. Bot2's inventory went to total 7 (was 6 + 1 reserved) with 0 reserved, Red only, and Bot2 had no flights left.

A graceful stop of Bot1 earlier did the same thing: at 23:27:12.031 the disconnect ended session 2, and flight 27 landed at 23:27:13.73 with reserved dropping to 0.

### Check 8 — `cargo test`: **pass**

```
test geom::tests::arc_length_matches_travel ... ok
test geom::tests::emission_directions_are_tangent_and_45_degrees_apart ... ok
test geom::tests::emission_secondary_colors_per_circuit ... ok
test geom::tests::interpolation_endpoints_and_radius ... ok
test mining_rules::tests::arrival_moves_reserved_into_total ... ok
test mining_rules::tests::range_boundary_with_live_position ... ok
test mining_rules::tests::reservation_never_exceeds_cap ... ok
test mining_rules::tests::take_capped_by_free_capacity ... ok
test mining_rules::tests::take_last_packet_empties_sample_and_source ... ok
test mining_rules::tests::take_matching_color ... ok
test mining_rules::tests::take_non_matching_is_empty ... ok
test mining_rules::tests::take_two_crystals_and_same_mode_counts_once ... ok
test wave::tests::base_frequencies_are_exact_multiples_of_pi_over_3 ... ok
test wave::tests::dissipation_removes_exactly_one ... ok
test wave::tests::dissipation_reports_empty_at_zero ... ok
test wave::tests::emission_composition_is_80_20 ... ok
test wave::tests::matching_across_zero ... ok
test wave::tests::normalize_merge_keeps_first_amplitude_and_phase ... ok
test wave::tests::normalize_merges_drops_and_sorts ... ok
test wave::tests::wrap_into_range ... ok
test result: ok. 20 passed; 0 failed
```

What the new tests cover:

| Test | Covers |
|---|---|
| `take_matching_color` | A Green crystal takes 1 Green; the remainder is correct and the totals are conserved. |
| `take_non_matching_is_empty` | Blue on a Green + Red source takes nothing; also checks `has_match`. |
| `take_two_crystals_and_same_mode_counts_once` | Two colors give 2 packets; a near-Green crystal counts as Green. |
| `take_capped_by_free_capacity` | Free capacity of 1 caps the take at 1; 0 takes nothing. |
| `take_last_packet_empties_sample_and_source` | Taking the last packet leaves an empty source; an empty source gives an empty take. |
| `reservation_never_exceeds_cap` | 50 ticks with flights landing two ticks late: total + reserved ≤ 300, ending at (300, 0); `reserve` clamps. |
| `arrival_moves_reserved_into_total` | Landing moves packets from reserved into the total. |
| `range_boundary_with_live_position` | A resting source: 20 is in range, 20.01 is not. A moving source halfway through (15 of 30 units of arc) is measured at its live position. |

### Errors

From the publish to the end of the checks, the server log has no ERROR or WARN lines other than the two expected `choose_starting_crystal` rejections in check 2.

## For the client prompt

- **New bindings:** under `client/Assets/Scripts/module_bindings/`, tables `Crystal`, `Inventory`, `MiningSession`, `PacketFlight` and reducers `ChooseStartingCrystal(float)`, `StartMining(ulong)`, `StopMining()`. The `.meta` files don't exist yet, because Unity hasn't imported them. The client prompt should let the editor import them and commit the `.meta` files.
- **Subscribe** to `Crystal`, `Inventory`, `MiningSession` and `PacketFlight`. All four are public. `ExtractionTick` and `FlightArrival` are private, so clients don't receive their rows.
- **The player's crystal:** `conn.Db.Crystal.Owner.Filter(identity)`. If there is none, show the six-color panel and call `ChooseStartingCrystal(baseFrequency)` with the exact `k·π/3` value.
- **Inventory:** `conn.Db.Inventory.Owner.Find(identity)` gives `Composition` (per-color counts), `TotalPackets` and `ReservedPackets` (the HUD's "incoming"). The cap is 300.
- **Sessions:** `conn.Db.MiningSession.Miner.Find(identity)`. The row exists exactly while the player mines; the beam is drawn from the miner's position to the source's live position (3a formula). Remote players' sessions come through the same table.
- **Flights:** each `PacketFlight` row has `FromPosition` (the source's live position at departure), `DepartedAt`, `ArrivesAt` (DepartedAt + 3 s), `Owner` and `Composition`. Draw it at `lerp(FromPosition, owner's current position, (now − DepartedAt) / (ArrivesAt − DepartedAt))`. The row is deleted when it lands, which is also when the inventory row updates.
- **Mining key (E):** pick the nearest source within 20 (straight line to its live position) that has a sample `SameMode` with a held crystal, and call `StartMining(id)`. If a session exists, call `StopMining()`. The server re-checks everything; a failed start comes back as `Status.Failed(reason)` on `OnStartMining`.
- **Deletes:** sessions, flights and mined-out sources are all deleted rows, and the check 9 sync test applies to all three.
- **Rate:** one crystal gives 0.5 packets/s, so a full inventory takes about 10 minutes.

## State left behind

- The SpacetimeDB server is still running (background task `byylb54sd`). All bots and the poller are stopped.
- Inventories (total + reserved):

  | Bot | Crystal | Inventory | Full? |
  |---|---|---|---|
  | Bot1 | Green | 300 + 0 | yes |
  | Bot2 | Red | 7 + 0 | no |
  | Bot3 | Blue | 252 + 0 | no |

  Bot1 will idle until slice 4 adds transfers.
- No `mining_session` or `packet_flight` rows are left.
- `superstringman` and `superstringmanweb` have no crystal yet, so the client's crystal panel will show for them.
- About 48 sources, plus 18 sessions created and ended during the checks (ids 1–18) and 549 flights.

## Commits

- `d4cd37c` "Slice 3b part 1: mining on the server and bots" contains `server/`, `bots/`, the regenerated bot and client bindings, `CLAUDE.md`, `design/slice-3b-mining.md` and the prompt. `.vscode/settings.json` was left unstaged.
  ```
  857fe8c..d4cd37c  main -> main
  ```
- This report is committed separately.

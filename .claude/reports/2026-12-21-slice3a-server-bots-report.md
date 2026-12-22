# Report: slice 3a, part 1 — sources on the server, bots

Date: 2026-12-21 (UTC timestamps below are 2026-12-22)
Prompt: `.claude/prompts/2026-12-21-slice3a-server-bots.md`
Design: `design/slice-3a-sources.md`

**Result: checks 1–7 passed, and all 12 unit tests passed. Committed `36969cb` and pushed.**

## 2.19 scheduling facts and how they're used

Sources: the `spacetimedb` 2.19.0 crate source (`src/lib.rs` doc comments around the `table` and `reducer` macros, and `src/rng.rs`) and the 2.19 `rust-server.mdc` guide.

- **Declaring a schedule.** You write `#[spacetimedb::table(accessor = x, scheduled(reducer_fn))]`. The struct needs `scheduled_id: u64` (with `#[primary_key] #[auto_inc]`) and `scheduled_at: ScheduleAt`. Extra fields are allowed and are passed to the reducer, which takes `(ctx, row)`.
- **One-shot:** `ScheduleAt::Time(timestamp)`. The row runs once and is deleted afterwards.
- **Repeating:** `ScheduleAt::Interval(TimeDuration)`. The row stays and fires every interval. The first firing is one interval after the insert.
- **Scheduling from a reducer** is just an insert into the schedule table. A time in the past fires immediately.
- **Protection.** Scheduled reducers are private: clients can't call them, except the database owner. To reject the owner as well, check `ctx.sender() == ctx.database_identity()`. I added that check to all three scheduled reducers (`from_scheduler`).
- **RNG:** `ctx.rng()` returns `&StdbRng`, which implements rand 0.8's `RngCore` for `&StdbRng`. Use `let mut rng = ctx.rng(); rng.gen_range(..)`. In edition 2024, `gen` is a reserved word, so it has to be written `rng.r#gen::<f32>()`.
- **Timestamps:** `Timestamp + TimeDuration`, `Timestamp::duration_since(earlier) -> Option<Duration>`, `Timestamp::UNIX_EPOCH`, and `TimeDuration: From<Duration>`.

**How these are used:**

| Table | Type | Reducer | Use |
|---|---|---|---|
| `source_transition` | one-shot, with extra field `source_id` | `advance_source` | inserted when a source enters Moving or Rising, at `state_ends_at` |
| `emission_schedule` | repeating, 10 s | `emit_sources` | |
| `dissipation_schedule` | repeating, 10 s | `dissipate_sources` | |

- All three schedule tables are private.
- Each scheduled reducer returns `()` and logs and skips a bad item. `emit_for_circuit` returns `Result`, and the loop logs errors and continues.

## Differences from the design and spec

1. **Travel distance is the arc length.** The design says "destination 20–30 units away … 6 units/s of arc". The old server stepped along the tangent and projected back, which gives an arc of 300·atan(D/300), about 19.96–29.90.
   - I rotate the start point by D/300 rad instead, so the arc is exactly D in [20, 30) and Moving lasts exactly D/6 s.
   - Check 3 confirms it: one source had arc 21.545 and Moving lasted 3.591 s.
2. **Emission slack of 1 s.** A circuit counts as due when `elapsed + 1 s ≥ interval`. In the old server, a 10 s tick that arrived a few ms early skipped the circuit (spec §2.2, real cadence 10 or 20 s). The slack fixes that. Every emission tick in the log is on the 10 s cadence.
3. **Each state starts at the previous state's end time**, not at the reducer's run time. So a late transition, for example after a republish, doesn't shift the timeline the clients compute from.
4. **Dissipation is one roll per source per 10 s tick**, without the old per-source `last_dissipation + 10 s` eligibility check. The design says "every 10 s, each source with packets: 50% chance". `last_dissipation` is written on every lost packet.
5. **Circuits are seeded with `last_emission = UNIX_EPOCH`,** so they're due at the first emission tick, 10 s after the schedule row is created.
6. **Live position formula:** the direction is slerped between the endpoints' directions and the radius is interpolated linearly. This covers Moving (radius 300 throughout) and Rising (same direction, radius 300 → 301) with one formula: `geom::state_position`.
7. **Pure modules use plain types** (`wave::Sample`, `[f32; 3]`), and the server converts to and from `WaveSample` and `Vec3`. That keeps `wave.rs` and `geom.rs` free of any SpacetimeDB dependency, as the prompt asks.

## Migration plan (check 1)

The first publish used `spacetime publish system --server local --module-path server --yes`, without `--delete-data`. The plan was:

```
▸ Created user table: circuit (public)          spire_id PK; index world_id
▸ Created user table: dissipation_schedule (private)   Schedule: Calls reducer: dissipate_sources
▸ Created user table: emission_schedule (private)      Schedule: Calls reducer: emit_sources
▸ Created user table: source (public)           source_id PK auto-inc; indexes world_id, circuit_spire_id
    composition: Array<(frequency: F32, amplitude: F32, phase: F32, count: U32)>
    state: (moving: () | rising: () | resting: ())
    state_ends_at: (some: Timestamp | none: ())
▸ Created user table: source_transition (private)
Updated database with name: system, identity: c200325476e80b2aaf885ddd5cab80c45c310a2be059f20b3499aec433d89191
```

It contains nothing else: no change to `player`, `world`, `spire` or `tunnel`.

**Row counts:** after the publish, `player=5 world=1 spire=26 tunnel=26`, the same as in the slice 2 report. **Gap:** my count query before the publish printed only the table separator lines, not the numbers. The previous module doesn't write these tables, and the counts after are the known 5/1/26/26.

**Check 1: PASS.**

## Check 2: seeding — PASS

The first connection after the publish (00:15:15) logged:

```
INFO: client_connected src\sources.rs:218: seed: created 6 circuits, 2 schedule rows (world 1)
```

```
circuit: spire_id 1..6 (North, South, East, West, Forward, Back), world_id 1, sources_per_emission 8, emission_interval_ms 10000
emission_schedule:    1 | (Interval = +10.000000)
dissipation_schedule: 1 | (Interval = +10.000000)
```

After three more connections: `circuit=6 emission_schedule=1 dissipation_schedule=1`, and still only one `seed: created` line in the log.

## Check 3: emission and movement — PASS

The first emission tick (00:15:25.652), 10 s after the seed:

```
emit_sources: circuit 1 (North) had 0 live, emitted 8   ... circuits 2–6 the same
```

Validated over all 48 sources (`analyze.py full`):

- **Counts:** 48 sources, 8 per circuit, all Resting.
- **Resting position:** arc from the circuit point is min 20.362 and max 29.951. Radius is min 301.0000 and max 301.0000.
- **Composition:** every source has exactly 2 samples, all amplitude 1 and phase 0, and the primary is the circuit's color:

  | Circuit | Primary | Secondaries |
  |---|---|---|
  | North (1) | Green | Blue, Magenta, Red |
  | South (2) | Green | Blue, Magenta, Red |
  | East (3) | Red | Blue, Cyan, Green |
  | West (4) | Red | Blue, Cyan, Green |
  | Forward (5) | Blue | Yellow, Red, Green |
  | Back (6) | Blue | Yellow, Red, Green |

  This matches spec §2.3's table.
- **Primary share:** 0.790–0.816. At emission the share is floor(0.8T)/T, between 0.79 and 0.80. Values just above 0.80 come from dissipation that has already run, for example 64/80 → 64/79 = 0.810.

**State timeline for one source.** I deleted two of circuit 1's sources as the owner, then polled every ~0.5 s:

```
00:16:15.346 deleted sources 1, 2
00:16:15.652 emit_sources: circuit 1 (North) had 6 live, emitted 2
00:16:15.897 #49:Moving  #50:Moving
00:16:19.324 #49:Rising  #50:Moving
00:16:19.821 #49:Resting #50:Rising
00:16:20.315 #49:Resting #50:Resting
```

Source 49's server timestamps:

- Created and Moving at 00:16:15.651.
- Moving lasted 3.591 s, which is the arc 21.545 / 6.
- Rising lasted 0.5 s.
- Resting from 00:16:19.742, at radius 301.0.
- Composition `[Green 67, Magenta 16]`, that is T = 84 split 67/17, with one Magenta packet already dissipated by the time of the query.

## Check 4: limits and dissipation over 3.3 minutes — PASS

Every sample showed 48 sources, 8 per circuit, all Resting:

| Time (UTC) | Total packets |
|---|---|
| 00:16:51 | 4718 |
| 00:17:09 | 4672 |
| 00:17:27 | 4630 |
| 00:17:45 | 4591 |
| 00:18:04 | 4564 |
| 00:18:22 | 4516 |
| 00:18:40 | 4463 |
| 00:18:58 | 4412 |
| 00:19:16 | 4377 |
| 00:19:34 | 4355 |
| 00:19:53 | 4314 |
| 00:20:11 | 4269 |

- No circuit went above 8.
- Packets fell by 449 in 200 s, about 22 per 10 s tick: 48 sources × 0.5 = 24 expected.
- Per-tick log, for example `dissipate_sources: 24 packets lost, 0 sources deleted`, with values from 14 to 26.

## Check 5: republish mid-move — PASS

- At 00:20:41 I deleted 3 of East's sources. The 00:20:45.652 tick logged `circuit 3 (East) had 5 live, emitted 3`.
- At 00:20:46.065, sources #51, #52 and #53 were Moving, and I republished the unchanged module without `--delete-data`. The plan was empty, "Updated database" printed at 00:20:47.4, and the server log shows `planned auto-migration ... from a1ffe0b0… to a1ffe0b0…`.
- After the republish:
  - The moving sources finished: #53 Resting from 00:20:49.768, #51 from 00:20:50.456, #52 from 00:20:50.653, all at radius 301.0000. Their one-shot transition rows survived the publish and fired.
  - Dissipation kept firing at 00:20:55 and 00:21:05.
  - Emission kept firing: after I deleted one of Forward's sources, the 00:21:25.651 tick logged `circuit 5 (Forward) had 7 live, emitted 1`.

## Check 6: `cargo test` — PASS

Command: `cd server; cargo test --target x86_64-pc-windows-msvc`

```
test geom::tests::arc_length_matches_travel ... ok
test geom::tests::interpolation_endpoints_and_radius ... ok
test geom::tests::emission_directions_are_tangent_and_45_degrees_apart ... ok
test geom::tests::emission_secondary_colors_per_circuit ... ok
test wave::tests::base_frequencies_are_exact_multiples_of_pi_over_3 ... ok
test wave::tests::wrap_into_range ... ok
test wave::tests::matching_across_zero ... ok
test wave::tests::normalize_merges_drops_and_sorts ... ok
test wave::tests::normalize_merge_keeps_first_amplitude_and_phase ... ok
test wave::tests::emission_composition_is_80_20 ... ok
test wave::tests::dissipation_removes_exactly_one ... ok
test wave::tests::dissipation_reports_empty_at_zero ... ok
test result: ok. 12 passed; 0 failed
```

What they cover:

- **Wrap:** results stay in [0, 2π).
- **Matching across 0 and 2π:** 6.28 vs 0.0, 2π−0.005 vs 0.004, a pair 0.012 apart doesn't match, and the old 1.047 matches π/3.
- **Normalize:** merges same-mode samples (and keeps the first sample's amplitude and phase), drops zero counts, and sorts.
- **Interpolation:** hits both endpoints, clamps outside [0, 1], stays at radius 300 throughout a move, and Rising passes through radius 300.5 at the midpoint.
- **Arc length:** equals the travel distance.
- **Emission directions:** tangent, unit length, 45° apart.
- **Emission colors,** for each of the 6 circuits × 8 slots × 3 variance values: the secondary color is allowed and never a vertex, there are 4 edge slots, and the composition is 80/20 with 2 samples.
- **Dissipation:** removes exactly one packet, and reports empty at 0.

**The first run had one failing test.** It assumed the wrong sample index after sorting: Red (0) comes before Green. The function was right; I fixed the test.

## Check 7: bot — PASS

```
[Bot1] World: 1 world(s), 26 spires, 26 tunnels. Nearest spire: NorthEastForward (spire 19, 54.7 units).
[Bot1] Circuits 6; sources 48 (Moving 0, Rising 0, Resting 48); packets 3986; nearest resting #18 at 152.5 units: Red 83, Blue 17.
[Bot1] Circuits 6; sources 48 (Moving 0, Rising 0, Resting 48); packets 3958; nearest resting #40 at 213.9 units: Yellow 12, Blue 58.
```

- Built once with `dotnet build -c Release` (0 warnings, 0 errors) and started with `--no-build`. Bot1 is stopped (task `brm6nkpyl`).
- New `bots/Frequencies.cs` mirrors the server's base frequencies and the single 0.01 rad circular tolerance.

## For the client prompt

**Types** (namespace `SpacetimeDB.Types`):

- `Circuit { SpireId, WorldId, SourcesPerEmission, EmissionIntervalMs, LastEmission }`. The circuit sits at its spire's `Unit(direction) * 300`. Its primary color is Green (N/S), Red (E/W) or Blue (Forward/Back).
- `Source`:
  - `SourceId` (ulong), `WorldId`, `CircuitSpireId`, `Composition` (`List<WaveSample>`), `TotalPackets`, `State` (`SourceState.Moving`/`Rising`/`Resting`).
  - `FromPosition`, `ToPosition` (Vec3, world-local).
  - `StateStartedAt` (Timestamp), `StateEndsAt` (`Timestamp?`, null when Resting), `CreatedAt`, `LastDissipation`.
- `WaveSample { Frequency (radians, [0, 2π)), Amplitude, Phase, Count }`.
- The client also gets generated types for the private schedule tables (`SourceTransition`, `EmissionSchedule`, `DissipationSchedule`). Their tables aren't subscribable, so ignore them.

**Subscribing:** add `.AddQuery(q => q.From.Circuit()).AddQuery(q => q.From.Source())`.

**Live position** (the same formula as `server/src/geom.rs::state_position`):

1. `s = clamp01((now − StateStartedAt) / (StateEndsAt − StateStartedAt))`. Use `FromPosition` if `StateEndsAt` is null (Resting).
2. Directions: `ua = normalize(From)`, `ub = normalize(To)`. The direction is the slerp of `ua` and `ub` at `s`.
3. The radius is `lerp(|From|, |To|, s)`.
4. Position = direction × radius.

**Timestamps:** `SpacetimeDB.Timestamp` is microseconds since the Unix epoch (`MicrosecondsSinceUnixEpoch`). Compare against the local clock, `DateTimeOffset.UtcNow` in µs. On localhost that's fine; with a remote server, clock skew shifts the animation.

**Frequency rules for the client:** the same base values (exact k·π/3), the same wrap, and tolerance 0.01 rad. Use `bots/Frequencies.cs` as a reference.

**Constants:** move speed 6 u/s of arc, travel 20–30, rise 2 u/s to height 1 (radius 301), at most 8 sources per circuit and 48 on genesis.

**New sources appear only to refill a circuit.** At ~0.5 packets per source per 10 s, a source lasts 30–40 minutes. To watch movement during a check, the owner can delete a source (`spacetime sql system "DELETE FROM source WHERE source_id = N"`), and the next tick (≤ 10 s) emits a replacement.

## Notes

- **Test interference:** for checks 3 and 5 I deleted 6 source rows by SQL as the owner (ids 1, 2, 20, 21, 24, 37) to trigger refills. Sources are transient; the circuits refilled them.
- **`CLAUDE.md`:** added the host test command, the scheduling model (no global loop; one-shot vs repeating; never `Err` for one bad item), and the wave sample rules (hue angle, exact k·π/3, one `same_mode` with tolerance 0.01, one `normalize`).
- **Unity:** the open editor picked up the regenerated client bindings by itself after I touched it through MCP. It created their `.meta` files (committed) and shows 0 compile errors.
- **Running:** SpacetimeDB is still running (task `byylb54sd`), and the sources keep running on their schedules.

## Commits and push

- `36969cb` Slice 3a part 1: wave packet sources on the server. It contains:
  - `server/src/` (new `wave.rs`, `geom.rs`, `sources.rs`; `lib.rs` and `world.rs` changed)
  - `bots/Program.cs` and `bots/Frequencies.cs`
  - the regenerated `bots/module_bindings/` and `client/Assets/Scripts/module_bindings/` (with `.meta` files)
  - `CLAUDE.md`, `design/slice-3a-sources.md` and the prompt

  ```
  To github.com:jappenzeller/SYSTEM.git
     93475a5..36969cb  main -> main
  ```

- The report commit follows: this file only.

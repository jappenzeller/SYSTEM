# Slice 3a: wave packet sources — design

Date: 2026-12-21. Status: decisions settled; acceptance check waiting on Jim.

Reference: `spec/03-sources-mining.md` §1–5, `spec/90-fixes-and-pitfalls.md` (§2, §3, §9.6, §9.8).

## Goal

Circuits at the six cardinal spires emit wave packet sources. Sources travel out along the surface, rise, and rest. They slowly lose packets and are deleted when empty; circuits top them back up. Bots see them. The client draws them moving and resting. No mining yet (slice 3b).

## Decisions (Jim, 2026-12-21)

1. Slice 3 is split: 3a sources, 3b mining.
2. **Event-scheduled server.** No global 10 Hz loop. Movement end times are computed when a state starts, and a one-shot scheduled row fires the next state change. Emission and dissipation run on their own repeating schedules. Each scheduled job handles its own failures.
3. **Full wave sample kept:** frequency, amplitude, phase, count. These are the base for later color mixing and more colors. The game is about mining and mixing colors.
4. **Three movement states:** Moving, Rising, Resting.

## Wave samples (the base for mixing)

- `WaveSample { frequency: f32, amplitude: f32, phase: f32, count: u32 }`.
- **Frequency is an angle in radians on the color wheel**, kept in [0, 2π). The six base colors are exact multiples of π/3: Red 0, Yellow π/3, Green 2π/3, Cyan π, Blue 4π/3, Magenta 5π/3. A new color is just another angle, so more colors and mixing need no schema change.
- Base values are written as the exact f32 of k·π/3 (the old server used 3-decimal values, the old bot used exact π; they differed by up to 0.0004).
- **One matching rule, one place:** two samples are the same mode when their frequencies are within `FREQ_TOLERANCE = 0.01` rad, measured as the shortest distance around the circle (so 6.28 and 0.0 match). Every comparison in every slice uses this helper. No other tolerance exists.
- **Composition** = `Vec<WaveSample>`, kept normalized by one helper: same-mode samples merged, zero counts removed, sorted by frequency.
- **Merge rule for now:** same mode → counts add; the existing sample's amplitude and phase are kept. This is a placeholder until color mixing is designed. It lives in the one helper so it can change in one place.
- Emitted samples use amplitude 1.0, phase 0.0.

## Server

### Tables

`circuit` (public): one row per emitting spire.

| Field | Type | Notes |
|---|---|---|
| `spire_id` | u32 | primary key; the cardinal spire it sits under |
| `world_id` | u32 | indexed |
| `sources_per_emission` | u32 | 8 |
| `emission_interval_ms` | u32 | 10 000 |
| `last_emission` | Timestamp | |

The circuit's position (surface point of its spire's direction, radius 300) and primary frequency (Green N/S, Red E/W, Blue Forward/Back) are derived, not stored.

`source` (public):

| Field | Type | Notes |
|---|---|---|
| `source_id` | u64 | primary key, auto-inc |
| `world_id` | u32 | indexed |
| `circuit_spire_id` | u32 | indexed; the circuit that emitted it |
| `composition` | Vec<WaveSample> | normalized |
| `total_packets` | u32 | equals the sum of counts (kept in sync by the helper) |
| `state` | SourceState | Moving, Rising, Resting |
| `from_position` | Vec3 | world-local, start of the current state |
| `to_position` | Vec3 | end of the current state (equals `from_position` when Resting) |
| `state_started_at` | Timestamp | |
| `state_ends_at` | Option<Timestamp> | None when Resting |
| `created_at` | Timestamp | |
| `last_dissipation` | Timestamp | for the client's dissipation effect |

Clients compute the live position from these fields; the server writes the row only on state changes and packet changes.

### Movement

- **Moving:** along the great circle from the circuit point (radius 300) to a destination 20–30 units away, at 6 units/s of arc. `state_ends_at = start + arc_length / 6`.
- **Rising:** straight out from radius 300 to 301 at 2 units/s (0.5 s).
- **Resting:** at radius 301 until deleted.
- Emission rules as in spec §2.3: 8 tangent directions 45° apart, ±11.25° random variance, travel 20–30, packets 80–119 split 80/20 primary/secondary, secondary color from the lattice direction closest to the travel direction. Use the module RNG (`ctx.rng()`).
- Live position for a moving source at time t, with s the fraction of the state elapsed (clamped to [0, 1]): spherical interpolation between the two endpoints, normalized to the state's radius. Same formula on server (for unit tests), bots and client.

### Scheduling

- `source_transition` (scheduled, one-shot): `{ id, source_id, scheduled_at }`. Inserted when a source enters Moving or Rising, at `state_ends_at`. Its reducer advances the source to the next state and schedules the following one. If the source is gone, it does nothing.
- `emission_schedule` (scheduled, repeating every 10 s) → `emit_sources`.
- `dissipation_schedule` (scheduled, repeating every 10 s) → `dissipate_sources`.
- Scheduled reducers are private (2.x). Each loops over its items and logs and skips a bad item instead of returning an error, so one bad row never blocks the rest.
- The idempotent seed function (from slice 2) also creates the 6 circuits for genesis and the two repeating schedule rows if they're missing.

### Emission

Every 10 s, for each circuit whose interval has passed: count its live sources (`circuit_spire_id` = this circuit, `total_packets > 0`) and emit only the shortfall up to 8. Counting by origin replaces the old 30-unit radius check, which could miscount a source resting near the edge and spawn an extra one.

### Dissipation

Every 10 s, each source with packets: 50% chance to lose 1 packet from a random non-empty sample, updating `last_dissipation`. At 0 packets the source is deleted. Expected loss is 0.5 packets per source per 10 s, so a fresh source lasts roughly 30–40 minutes unmined.

### Persistence

Sources, circuits and schedule rows persist across publishes. Live sources are bounded: at most 8 per circuit, 48 on genesis.

### Tests

Pure functions (frequency wrap and matching, composition normalize and merge, great-circle interpolation, arc length, emission direction and composition, dissipation step) get Rust unit tests that run with `cargo test` on the host.

## Bots

- Subscribe to `circuit` and `source`.
- Every 10 s, log: circuit count, source count by state, total packets, and the nearest resting source with its composition (color names and counts).
- No mining.

## Client and visuals

### Copy from the legacy assets (with `.meta`)

- `Shaders/WavePacketDisc.shader` (and `WavePacketDisc_Opaque.shader` if the prefab uses it).
- `Prefabs/WavePacketSource_Prefab.prefab` and the assets it references, minus any missing scripts.
- `Prefabs/WorldCircuit.prefab` and its references.
- `Resources/WavePacketSettings_Source.asset` only if its script type can be recreated simply; otherwise read its values and rewrite.

### Rewrite

- `FrequencyInfo` (C#): the same constants, wrap, tolerance and hue mapping as the server. Display color of a composition = hue average weighted by count (a placeholder until mixing is designed).
- `SourceRegistry`: one object per source; position computed every frame from the state fields and the server timestamps; color from the composition; size from `total_packets`.
- `CircuitView`: the WorldCircuit visual at each circuit's surface point.
- Local clock is used to evaluate server timestamps. On localhost that's fine; note the risk for remote servers.

## Acceptance check

1. Publish without wiping. Only new tables (circuit, source, the three schedule tables). Players, world, spires and tunnels unchanged.
2. Seeding adds 6 circuits (the cardinals) and the two repeating schedules, once. More connections change nothing.
3. Within about 20 s, each circuit has 8 sources. Each one moves out 20–30 units along the surface, rises, and rests at radius 301. Each has exactly 2 samples, about 80/20, primary color matching its circuit, amplitude 1, phase 0.
4. Over a few minutes no circuit goes above 8 live sources, and total packets fall slowly.
5. Republish mid-run without wiping: schedules keep firing, sources keep their state, and moving sources finish their moves.
6. `cargo test` passes for the pure functions, including deletion at 0 packets and wrap-around matching.
7. A bot logs the counts and a nearest source.
8. Editor and WebGL: sources visible, colored by composition, moving out and settling; circuits visible at the six cardinal points.

## Open questions

- Visual size of sources: old values to be read from the prefab and settings asset.
- Dissipation pace (0.5 packets per 10 s) is the old value. Faster or slower is a later game-balance call.

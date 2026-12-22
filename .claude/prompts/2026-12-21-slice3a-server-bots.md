# Prompt: slice 3a, part 1 — sources on the server, bots

Date: 2026-12-21
Design: `design/slice-3a-sources.md` (source of truth)
Spec: `spec/03-sources-mining.md` §1–5 for the old emission math
Report to: `.claude/reports/2026-12-21-slice3a-server-bots-report.md`

## Scope

Server: wave samples, circuits, sources, the three schedules, emission, movement, dissipation, seeding. Unit tests. Bots: subscribe and log. Acceptance checks 1–7. The client is a separate prompt; don't touch `client/` except regenerated bindings.

## Rules

- All earlier rules: check every API against SpacetimeDB 2.19.0; primary-key updates only; **never `--delete-data`**; if a publish can't auto-migrate, stop and report.
- Existing rows (5 players, 1 world, 26 spires, 26 tunnels) must survive.
- **No global game loop.** Follow the design's scheduling model. Scheduled reducers must not return `Err` because of one bad item; log and skip it.
- Put the pure math (frequency wrap and matching, composition normalize/merge, great-circle interpolation and arc length, emission direction and composition, dissipation step) in modules with no SpacetimeDB dependency, so `cargo test` runs them on the host. Find the right way to run host tests with the wasm toolchain pinned (e.g. an explicit host `--target`) and document it in `CLAUDE.md`.
- Build bots once, start each with `--no-build`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **2.19 scheduling.** Confirm in the 2.19 docs and crate source how to declare a scheduled table (one-shot at a timestamp, and repeating interval), how scheduled reducers are protected (private in 2.x), and how to schedule a row from inside a reducer. Record it.

2. **Server code** per the design:
   - `WaveSample` type and the wave helpers (exact k·π/3 base frequencies, `FREQ_TOLERANCE = 0.01` circular match, normalize/merge).
   - `SourceState` enum; `circuit` and `source` tables; `source_transition`, `emission_schedule`, `dissipation_schedule`.
   - Emission (top-up by origin to 8), movement (Moving → Rising → Resting with computed end times), dissipation, deletion at 0.
   - Extend the idempotent seed: 6 circuits for the genesis cardinal spires and the two repeating schedule rows, created only if missing.

3. **Unit tests**, at least: wrap and matching across 0/2π; normalize merges same-mode samples and drops zeros; interpolation endpoints and radius; arc length; emission composition is 80/20 with the right primary and secondary for each circuit direction; dissipation removes exactly one packet from a non-empty sample and reports empty at 0. `cargo test` must pass.

4. **Publish** to `system` on `local` without `--delete-data`. **Check 1:** migration plan shows only new tables; record row counts of `player`, `world`, `spire`, `tunnel` before and after (5, 1, 26, 26).

5. **Bindings** (`scripts/generate-bindings.ps1`). **Bots:** subscribe to `circuit` and `source`; every 10 s log circuit count, sources by state, total packets, and the nearest resting source with its composition as color names and counts.

6. **Check 2.** After the first connection: 6 circuits (spire ids of the 6 cardinals), the emission and dissipation schedule rows present, once each. Connect a few more times: no change.

7. **Check 3.** Watch for about 30 s (SQL polling every few seconds and the module log):
   - each circuit reaches 8 sources;
   - sources go Moving → Rising → Resting; resting sources are at radius 301 (within 0.01) and 20–30 units of arc from their circuit point;
   - every new source has exactly 2 samples, primary ≈ 80% with the circuit's color, amplitude 1, phase 0.

8. **Check 4.** Over at least 3 minutes: no circuit above 8 live sources; total packets across all sources trend down (record the series).

9. **Check 5.** While some sources are Moving (right after an emission), republish the unchanged module without `--delete-data`. Then confirm: the schedules keep firing (new emissions and dissipations in the log), and sources that were Moving reach Resting.

10. **Check 6.** `cargo test` output (already run in step 3; include it).

11. **Check 7.** Start Bot1. It logs the counts and a nearest source. Stop it.

12. **Docs.** Update `CLAUDE.md`: the scheduling model (no global loop), the wave sample rules (one tolerance helper, frequency = hue angle), and how to run host unit tests.

13. **Commit and push** if checks 1–7 pass: `server/`, `bots/`, regenerated `client/Assets/Scripts/module_bindings/` (`.g.cs` and any `.meta` Unity has made), `CLAUDE.md`, `design/slice-3a-sources.md`, this prompt. Not `.vscode/settings.json`. Subject: `Slice 3a part 1: wave packet sources on the server`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-21-slice3a-server-bots-report.md` with: the 2.19 scheduling facts and how they're used; differences from the design; the migration plan; the output for checks 1–7 (trimmed; include the packet-total series for check 4 and the state timeline for one source in check 3); test list and results; anything the client prompt needs (types, fields, how to compute live position, timestamps format); commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, tests passed yes/no, pushed yes/no.

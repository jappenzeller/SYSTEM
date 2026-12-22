# Prompt: slice 3b, part 1 — mining on the server, mining bots

Date: 2026-12-22
Design: `design/slice-3b-mining.md` (source of truth)
Earlier: `design/slice-3a-sources.md`, `.claude/reports/2026-12-21-slice3a-server-bots-report.md` (scheduling facts, wave helpers, live position)
Report to: `.claude/reports/2026-12-22-slice3b-server-bots-report.md`

## Scope

Server: crystals, inventory, sessions, scheduled extraction, packet flights and arrivals, the session-ending helper, the shared source-deletion helper. Unit tests. Bots that choose a crystal and mine. Acceptance checks 1–8. The client is a separate prompt; don't touch `client/` except regenerated bindings.

## Rules

- All earlier rules: check APIs against 2.19.0; primary-key updates only; **never `--delete-data`**; stop if a publish can't auto-migrate; existing rows must survive.
- Follow the 3a scheduling model. Scheduled reducers check they're called by the scheduler, never return `Err` for one bad item, and log and skip instead.
- **One** helper ends a session (deletes its schedule row, then the session). **One** helper deletes a source, and it ends every session on that source. Route the existing 3a dissipation deletion through it.
- All composition changes go through the existing wave helpers (normalize, same-mode). No new tolerance.
- Pure logic (packets taken per tick, capacity reservation, range check with the 3a live-position function) goes in SpacetimeDB-free modules with host unit tests.
- Build bots once, start with `--no-build`. When you delete rows by hand for a check, do it as the owner with `spacetime sql`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Server code** per the design: `crystal`, `inventory`, `mining_session` (unique `miner`), `packet_flight`; private schedules `extraction_tick` (repeating 2 s per session) and `flight_arrival` (one-shot); reducers `choose_starting_crystal`, `start_mining`, `stop_mining`; extraction and arrival; `client_disconnected` ends the caller's session.
   - Rate, flight time, range (20) and cap (300) as constants in one place.
   - Positions: the player's stored position vs the source's live position (3a formula) at the reducer's timestamp.

2. **Unit tests**, at least: packets taken for a crystal set vs a composition (matching, non-matching, capped by free capacity, empty result); reservation keeps total + reserved ≤ 300 across many ticks; arrival moves reserved into total; range check true at 20 and false just beyond. `cargo test --target x86_64-pc-windows-msvc` passes.

3. **Publish** without `--delete-data`. **Check 1:** migration plan shows only new tables; row counts of `player`, `world`, `spire`, `tunnel`, `circuit`, `source` before and after (source count may change by normal emission and dissipation; note it).

4. **Bindings** (`scripts/generate-bindings.ps1`). **Bots** per the design: `CrystalColor` config with defaults Bot1 Green, Bot2 Red, Bot3 Blue; choose the crystal if missing; walk to the nearest resting source with a matching color; `start_mining` within 15; wait while the session exists; pick the next source when it ends; idle when full. `--TestWalkAway=true` flag. Logs as in the design.

5. **Check 2.** From the CLI or a bot: `choose_starting_crystal` succeeds once; a second call fails; a non-base frequency (e.g. 0.5) fails; an inventory row exists afterwards.

6. **Check 3.** Run Bot1 (Green). Record: the session row; flights every 2 s (departure and arrival times); arrivals 3 s later; inventory gains only Green; for one source, its Green count before and after equals the packets extracted from it.

7. **Check 4.** Restart Bot1 with `--TestWalkAway=true`. Record the extraction tick that ends the session (distance > 20) and that flights already in the air still land.

8. **Check 5.** While Bot1 mines, delete its source with owner SQL. The session ends at the next tick at the latest; no error lines; the bot moves on.

9. **Check 6.** Let a bot mine until full, or bring it close by mining with Bot2 and Bot3 too (don't add any reducer that edits inventories). Record total + reserved over time (never above 300) and the session ending at 300. If reaching 300 takes too long, show the cap with a unit test plus the live series as far as it got, and say so.

10. **Check 7.** While a bot mines with flights in the air, kill the bot process. The session and its `extraction_tick` row are deleted; the in-flight packets still land (inventory total rises after the kill, reserved drops to 0).

11. **Check 8.** Include the `cargo test` output.

12. **Docs.** `CLAUDE.md`: mining model (server-driven, reservation, the two single-path helpers), and the bot `CrystalColor` defaults.

13. **Commit and push** if checks 1–8 pass: `server/`, `bots/`, regenerated client bindings (with any `.meta`), `CLAUDE.md`, `design/slice-3b-mining.md`, this prompt. Not `.vscode/settings.json`. Subject: `Slice 3b part 1: mining on the server and bots`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-22-slice3b-server-bots-report.md` with: differences from the design; the migration plan; output for checks 1–8 (trimmed; include one session's timeline of extractions and arrivals, and the capacity series); test list and results; anything the client prompt needs (types, which tables to subscribe, how to draw flights, how to find a player's crystal and inventory); state left behind (which bots have which inventory totals); commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, tests passed yes/no, pushed yes/no.

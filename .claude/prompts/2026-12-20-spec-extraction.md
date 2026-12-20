# Prompt: extract a spec from the old code

Date: 2026-12-20
Output: `spec/` at the repo root
Report to: `.claude/reports/2026-12-20-spec-extraction-report.md`

## Background

SYSTEM is being rebuilt from scratch in this repo:
- a new Rust server module on SpacetimeDB 2.x;
- new headless bots on the 2.x C# SDK;
- a new Unity 6.7 LTS client.

The old code, tagged `pre-upgrade-baseline`, will not be kept. It is the reference for what the game does. This prompt turns it into a written spec that the new code is built against, one vertical slice at a time.

The biggest risk of the rebuild is losing fixes and rules that only exist in the old code. The spec is how they carry over.

## Rules

- Read-only on all existing files. The only files you create are under `spec/` and the report.
- Do not commit.
- The source of truth is the code, not the docs. Read `.claude/*.md` and `CLAUDE.md` only to find fixes, bugs and intent. Where a doc disagrees with the code, follow the code and list the conflict under "Open questions".
- Ignore every backup file (`*.backup`, `*.bak`, `lib.rs.before_*`, `lib.rs.original`, `lib.rs.working_backup`) and the uncompiled `math.rs` and `create_storage_device_enhanced.rs`.
- Describe what exists. Do not propose a new design. Where the old behavior looks wrong, say so in one line and move on.
- Cite every rule with `file:line`.
- Use `.claude/inventory-2026-12-20.md` as a map. It already lists tables, reducers, the `game_loop` call graph, duplicated logic and known bugs.

## Writing style

- Short sentences, one idea each. Plain developer wording.
- Write all math as LaTeX display blocks (`$$ ... $$`) with each symbol defined in words next to it. No formulas in inline code or plain text.
- Tables are fine for fields, constants and reducer lists.

## Sources

- Server: `SYSTEM-server/src/lib.rs`.
- Bots: `SYSTEM-headless-client/src/` (mainly `Automaton/`, `Mining/`, `Auth/`, `World/`, `Inventory/`, `Chat/`).
- Unity client: only for (a) constants or rules that must match the server, such as packet heights, frequency-to-color mapping, world radius, spire positions; and (b) the client side of the login and world-travel flows. Skip rendering and UI details.

## Status tags

Mark every rule, reducer and flow with one tag:
- **[verified]**: shown working in the February 2026 runs (see `.claude/current-session-status.md`).
- **[untested]**: implemented but never run end to end.
- **[legacy]**: dead or replaced, e.g. the old transfer pipeline (`tick`, `tick_player_transfers`, `world_sphere_pulse`, `complete_transfer`).
- **[broken]**: known not to work, e.g. world growth past the first 7 worlds.

## Files to write

1. `spec/00-overview.md`
   - The world model: coordinates, world radius, the 26-spire FCC layout with positions.
   - All tables. For each: fields and types, primary key, indexes, unique constraints, public or private.
   - All shared constants with values.
   - The `game_loop` schedule: tick rate and what runs at each cadence.

2. `spec/01-auth-session-player.md`
   - Account registration, login, session restore, logout, disconnect.
   - Player creation, position updates, `LoggedOutPlayer` save and restore.
   - The client login state flow, briefly.

3. `spec/02-world-spires.md`
   - World rows and how they are created (`init_worlds`, `__init__`).
   - Spires, distribution spheres, quantum tunnels, circuits: what gets created, where, with which colors and directions.

4. `spec/03-sources-mining.md`
   - Wave packet sources: emission from circuits, composition, the movement FSM (moving, arrived, rising), dissipation.
   - Frequencies and their values.
   - Mining v2: session start, extraction, capture, stop, claim. Ranges, rates, validation.

5. `spec/04-inventory-transfers-routing-charging.md`
   - Inventory: capacity, composition merging.
   - The current transfer pipeline only: legs, leg types, timings, batching rules, the departure and arrival pulses.
   - Routing: how the routing table is built, the neighbor distance threshold, how a route is chosen.
   - Tunnel charging: where it happens now, the increment, the cap, the status transitions. Note the Inactive→Charging inconsistency between the legacy and current copies.

6. `spec/05-tunnels-travel-growth.md`
   - `activate_tunnel`, `process_tunnel_decay`, `check_and_spawn_world`, `travel_to_world`.
   - The client-side travel flow from the inventory's trace.
   - Why world growth is blocked, step by step.

7. `spec/06-chat-qai.md`
   - Broadcast and player chat tables, expiry, proximity rule.
   - QAI command handling, briefly. Skip Twitch, Discord and Bedrock internals; list them as integrations only.

8. `spec/07-bot-automaton.md`
   - The automaton FSM: states, transitions, triggers, timeouts, config values.
   - How a bot finds sources, decides when to transfer, picks storage.
   - Launch arguments and token files.

9. `spec/90-fixes-and-pitfalls.md`
   - Every fix found in code comments, commit messages (`git log` up to `pre-upgrade-baseline`) and `.claude` docs that the rebuild must not lose. For each: the symptom, the cause, the fix, `file:line` or commit.
   - Must include at least: tunnel charging moved into the arrival handlers (`62bae4e`); the mining-start race fixed by waiting for `MiningSession.OnInsert`; `game_loop` auto-start in `__init__`; the orb→source rename; WebGL issues that came from server data (if any).
   - Known bugs not to reproduce: world growth deadlock, `travel_to_world` with no tunnel check, `FromWorld == ToWorld` in the travel event, expired sessions never cleaned up, delete+insert used where a primary-key update would do.

10. `spec/README.md`
    - One line per file, and the status-tag legend.

## Report

Write `.claude/reports/2026-12-20-spec-extraction-report.md` with:
- The files written, with line counts.
- The count of rules per status tag.
- Open questions: doc/code conflicts and anything you could not determine from the code.
- Anything in the code that fits none of the files above.

In chat, give a 3-line summary only: files written, number of open questions, anything that blocked you.

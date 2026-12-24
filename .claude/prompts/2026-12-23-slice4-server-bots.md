# Prompt: slice 4, part 1 — storage, transfers, routing, charging on the server; bot loop

Date: 2026-12-23
Design: `design/slice-4-transfers-charging.md` (source of truth)
Earlier: `design/slice-3b-mining.md`, `.claude/reports/2026-12-22-slice3b-server-bots-report.md` (scheduling, reservation, helpers)
Report to: `.claude/reports/2026-12-23-slice4-server-bots-report.md`

## Scope

Server: storage devices, transfers planned up front, per-transfer routing, step events, color-matched charging. Unit tests. Bots run mine → store → mine. Acceptance checks 1–7. The client is a separate prompt; don't touch `client/` except regenerated bindings.

Goal (Jim): get the basic play loop working for bots; details come later. Don't gold-plate.

## Rules

- All earlier rules: check APIs against 2.19.0; primary-key updates only; **never `--delete-data`**; stop if a publish can't auto-migrate; existing rows survive.
- Same scheduling model as 3a/3b: scheduled reducers check they're called by the scheduler, never return `Err` for one bad item.
- All composition changes through the existing wave helpers; matching through `same_mode` only. White (vertex) tunnels never charge.
- No cached routing table. Build the neighbor graph from the world's `spire` rows per transfer.
- Pure logic (neighbor graph, shortest path, leg times, charge for a composition vs a tunnel color, device capacity with reservations) in SpacetimeDB-free modules with host unit tests. Constants (0.2 per packet, cap 100, 5 u/s, 250 neighbor distance, dwell 0, 1000 per color) in one place.
- Build bots once, start with `--no-build`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Server code** per the design: `storage_device`, `transfer`, private `transfer_step`; reducers `place_storage`, `send_to_storage`; route building; step handling with charging and delivery.

2. **Unit tests**, at least: neighbor degrees at radius 310 (cardinal 4, edge 4, vertex 3); shortest path same-sphere, neighbor, and a cross-sphere case; leg times from waypoints at 5 u/s; charge per tunnel color (matching only, white zero, cap 100); device capacity with landed + reserved + new. `cargo test --target x86_64-pc-windows-msvc` passes.

3. **Publish** without `--delete-data`. **Check 1:** migration plan shows only new tables; row counts before and after (sources may move by normal emission/dissipation).

4. **Bindings**, then **bots:** when the inventory is full (total = 300, reserved 0), place storage if none (at the bot's position), send the whole inventory, go back to mining. `--TestFarStorage=true` per the design. Logs as in the design.

5. **Check 2.** `place_storage` works once (bot log); a second call fails.

6. **Checks 3 and 4.** Bot1 (Green, full, near North): record the send, the route, each step's planned and actual time, the inventory drop at send, the device's reserved then landed values, the transfer row gone after delivery, and the North tunnel's charge before and after (expect +60, status Charging). For the non-matching case: show a transfer whose route passes a sphere of another color and that sphere's tunnel charge unchanged (use another bot's color or the far-storage route; say which).

7. **Check 5.** A bot with `--TestFarStorage=true`: route through two or more spheres along the shortest path; per-sphere charge only from matching packets.

8. **Check 6.** A send that would exceed 1000 for a color fails with no changes. If no bot naturally reaches that, demonstrate with a unit test plus one live rejection you can trigger honestly (e.g. a bot sending more than it holds also fails); don't add reducers that edit storage or inventories.

9. **Check 7.** Include `cargo test` output.

10. Let the five bots run the loop for a while (at least 10 minutes) and record: sends, deliveries, tunnel charges per tunnel. Note any stuck state.

11. **Docs.** `CLAUDE.md`: transfer model, charging rule (matching color, white none), constants location, bot loop and test flag.

12. **Commit and push** if checks 1–7 pass: `server/`, `bots/`, regenerated client bindings (with any `.meta`), `CLAUDE.md`, `design/slice-4-transfers-charging.md`, this prompt. Not `.vscode/settings.json`. Subject: `Slice 4 part 1: storage, transfers and tunnel charging on the server`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-23-slice4-server-bots-report.md` with: differences from the design; migration plan; output for checks 1–7 (trimmed; one transfer's full timeline); test list and results; the 10-minute loop summary with tunnel charges; anything the client prompt needs (types, how to animate transfers from `waypoints`/`arrival_times`, which tunnel color matches what); state left behind (inventories, devices, tunnel charges); commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, tests passed yes/no, pushed yes/no.

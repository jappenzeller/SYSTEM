# Prompt: slice 5, part 1 — activation, new worlds, travel, cross-world transfers, network fee (server and bots)

Date: 2026-12-24
Design: `design/slice-5-tunnels-worlds-travel.md` (source of truth)
Earlier: `design/slice-4-transfers-charging.md`, `.claude/reports/2026-12-23-slice4-server-bots-report.md`
Report to: `.claude/reports/2026-12-24-slice5-server-bots-report.md`

## Scope

Server: `network_fee` (absorption at every sphere a transfer reaches), `charge_tunnel`, automatic activation of cardinal tunnels at 100, world creation and two-way linking (including the tunnels already at 100), `travel`, cross-world routing. Unit tests. Bots: the full loop and `--TestTravel`. Acceptance checks 1–7. The client is a separate prompt; don't touch `client/` except regenerated bindings.

## Rules

- All earlier rules: check APIs against 2.19.0; primary-key updates only; **never `--delete-data`**; stop if a publish can't auto-migrate; existing rows survive.
- Same scheduling model as before; scheduled reducers check the scheduler and never return `Err` for one bad item.
- **One** `network_fee` function, in the pure transfer rules module. Every absorption (pass-through and `charge_tunnel`) goes through it. Matching through `same_mode` only; white matches nothing.
- **One** world-seed function for any coords (generalize the genesis seed). Idempotent.
- If adding a column to an existing table isn't supported by 2.19 auto-migration, add a new table instead (e.g. for transfers, which is empty between transfers), keep the old one untouched, and say so. Find out first; record the rule.
- Pure logic (fee, cross-world graph and shortest path, neighbor coords for a direction, opposite direction, travel range) in SpacetimeDB-free modules with host tests. Constants (5 packets per point, `TUNNEL_CROSSING_MS` 5000, travel range 10, arrival offset 6) in one place.
- Build bots once, start with `--no-build`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **2.19 migration rule.** Can auto-migration add a column to an existing table (with a default)? Record the answer with evidence and choose the table approach accordingly.

2. **Server code** per the design:
   - `network_fee`; apply it at every sphere arrival, shrinking the transfer and the device's `reserved` consistently; end an emptied transfer.
   - `charge_tunnel(spire_id)` with the range check and the return leg for leftovers.
   - Activation in the step that reaches 100 (cardinal only); generalized seed; link both ways (opposite tunnel on the new world set to 100, Active, linked back).
   - The idempotent seed path activates cardinal tunnels at 100 that aren't Active.
   - `travel(spire_id)`; travel ends mining sessions through the existing helper.
   - Cross-world routing and the per-waypoint world in transfers.

3. **Unit tests**, at least: `network_fee` (matching only, need-limited, white zero, cap 100, emptied); neighbor coords and opposite direction for the six cardinals; cross-world shortest path over a linked pair; no-path case; travel range at 10 and just beyond. `cargo test --target x86_64-pc-windows-msvc` passes.

4. **Publish** without `--delete-data`. **Check 1:** migration plan; row counts before and after.

5. **Check 2.** After the first connection: North, West, Back Active and linked; worlds (0,1,0), (−1,0,0), (0,0,−1) exist with 26 spires, 26 tunnels, 6 circuits each; each new world's opposite tunnel Active, charge 100, linked back. Within ~30 s the new worlds have sources (8 per circuit).

6. **Bindings**, then **bots** per the design: loop (mine → send to storage if room, else walk to the nearest non-full tunnel of its color and `charge_tunnel`); `--TestTravel`. Logs as in the design.

7. **Check 3.** Include `cargo test` output.

8. **Check 4.** A transfer passing a non-full matching tunnel: record the composition before and after, the absorbed packets, the tunnel charge change, the device's `reserved` and landed values. If no natural route passes a non-full matching tunnel, arrange one honestly (e.g. a bot placing storage so its route crosses a non-full tunnel of its color) and say how.

9. **Check 5.** A bot with full storage uses `charge_tunnel` on a non-full tunnel of its color: absorbed packets, leftovers back in its inventory. If that brings a cardinal tunnel to 100, record the new world opening. (South at 4.4 and Forward at 16 are candidates; East is a Red one at 0.)

10. **Check 6.** A bot with `--TestTravel` travels through North to (0,1,0): arrival position near the linked South tunnel (radius 301, about 6 from the point under the ring), session ended if any, inventory intact. Also show a failed travel from too far and through a non-Active tunnel.

11. **Check 7.** That bot mines on (0,1,0) and sends to its home device on genesis: the route crosses the tunnel (show the waypoints with their worlds), delivery arrives, fees only at non-full matching tunnels.

12. Run the bots for at least 10 minutes. Record activations, worlds created, travel, sends, charges. Note stuck states.

13. **Docs.** `CLAUDE.md`: network fee (one function, purpose: tax on automatic transport, incentive for future transport contracts), direct charging, activation and world creation, travel, cross-world routing, the migration rule you found.

14. **Commit and push** if checks 1–7 pass: `server/`, `bots/`, regenerated client bindings (with any `.meta`), `CLAUDE.md`, `design/slice-5-tunnels-worlds-travel.md`, this prompt. Not `.vscode/settings.json`. Subject: `Slice 5 part 1: activation, new worlds, travel and cross-world transfers on the server`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-slice5-server-bots-report.md` with: the migration finding and the table choice; differences from the design; migration plan; output for checks 1–7 (trimmed; one cross-world transfer's full timeline with worlds per waypoint); test list and results; the 10-minute run summary; anything the client prompt needs (how to tell the current world, which rows belong to it, how travel shows up, how to draw crossing legs, linked-tunnel fields); state left behind (worlds, tunnel charges and links, devices, inventories, where each player is); commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, tests passed yes/no, pushed yes/no.

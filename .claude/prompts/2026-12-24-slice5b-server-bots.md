# Prompt: slice 5b, part 1 — packet movement on the server: path timing, pulses, streams; bots

Date: 2026-12-24
Design: `design/slice-5b-packet-movement.md` (source of truth)
Earlier: `design/slice-5-tunnels-worlds-travel.md`, `.claude/reports/2026-12-24-slice5-server-bots-report.md`, `.claude/reports/2026-12-24-slice5-client-report.md` ("Notes for the next iteration")
Report to: `.claude/reports/2026-12-24-slice5b-server-bots-report.md`

## Scope

Server: leg times from the rise / arc / drop path at 5 u/s; arc-based route weights; pulse snapping (2 s from senders and from the last node to the end, 10 s node to node including crossings); streams (`send_to_storage` and `charge_tunnel` start a stream; 5 packets per 2 s pulse; `cancel_stream`). Unit tests. Bots use streams; a pooling test. Acceptance checks 1–6. The client is a separate prompt; don't touch `client/` except regenerated bindings.

## Rules

- All earlier rules: check APIs against 2.19.0; primary-key updates only; **never `--delete-data`**; stop if a publish can't auto-migrate; existing rows survive. Remember the 2.19 rule: columns can only be appended with a constant default (and it disconnects clients); list columns can't be added. Prefer new tables.
- `network_transfer` keeps its meaning: `Waypoints`, `WaypointWorlds`, `ArrivalTimes` (arrival at each waypoint). Departures are implied: arrival of the next waypoint minus that leg's time. Don't add departure columns.
- Each transfer stays its own row. Pooling is not stored and not merged.
- Fees at a node: in send order (transfer id) for transfers arriving there; still through `network_fee` only.
- Pure logic (leg geometry: rise + arc, arc, arc + drop, crossing; pulse snapping per leg kind; full timeline; stream emission of up to 5 in a fixed color order; arc-based route weights) in SpacetimeDB-free modules with host tests. Constants (pulse 2000 / 10000 ms, node radius 310, speed 5, stream rate 5, crossing 5000) in one place.
- Build bots once, start with `--no-build`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Pure timing module:** leg lengths per the design (vertical difference in radius plus `310 × angle` for arcs; crossing fixed); pulse snapping on the Unix-epoch ms clock (`next multiple of P at or after t`); full timeline builder: sender departure at the next 2 s pulse ≥ emission time; node→node and crossings depart at the next 10 s pulse ≥ arrival; last node → end departs at the next 2 s pulse ≥ arrival. Route weights use the same leg lengths.

2. **Streams:** new table `outbound_stream` (owner primary key; kind Storage or Charge; target device or spire; remaining composition; created time) and one repeating 2 s schedule aligned to the 2 s grid that drives all streams. `send_to_storage` and `charge_tunnel` create the stream (packets leave the inventory at once; for storage, reserve the whole amount at the device; one stream per player, refuse a second). Each pulse: emit up to 5 packets in a fixed color order as one network transfer from the player's current position and world, with a route computed then; no route → stop the stream, return the rest, release the reservation. `cancel_stream()` does the same on request. Charge returns: leftovers go down to the player's position at emission time, departing the node on the next 2 s pulse.

3. **Unit tests**, at least: each leg kind's length; snapping (exactly on a pulse, just after, just before); a full timeline with waits at two nodes and a crossing; stream emission sequence for 13 packets of two colors (5, 5, 3); arc weights pick the same routes as before for the standard cases. `cargo test --target x86_64-pc-windows-msvc` passes.

4. **Publish** without `--delete-data`. **Check 1:** migration plan (new tables only); row counts before and after.

5. **Bindings**, then **bots:** use streams. When the inventory is full: start a stream to storage if it has room, else walk to the nearest non-full tunnel of its color and start a charge stream; wait until the stream ends before the next action. Logs: stream start, each emitted transfer (id, count, route, planned times), deliveries, fees, stream end.

6. **Check 2.** `cargo test` output.

7. **Check 3.** One bot streams 300 (or whatever it holds) to its storage: about 60 transfers of 5, one per 2 s pulse; for two of them show the full timeline (emission, sender departure on the 2 s grid, node arrival, wait, departure on the right grid, delivery) with planned vs actual step times; device total at the end equals sent minus fees; reserved back to 0.

8. **Check 4 (pooling).** Arrange two bots whose routes share a node and the next node (e.g. both with storage placed so their routes pass the same two nodes, or both charging the same far tunnel). Show transfers of both owners departing that node at the same instant toward the same next node, and, where their routes differ, departing toward different nodes. Say how you arranged it.

9. **Check 5.** `cancel_stream` mid-stream: the rest returns to the inventory, the device reservation is released, transfers already emitted still complete.

10. **Check 6.** A charge stream: each emitted transfer is taxed at the node; leftovers return on the next 2 s pulse.

11. Let the bots run for at least 10 minutes; record streams, transfers, pooled departures (count of node departures shared by more than one transfer), fees, activations. Note stuck states.

12. **Docs.** `CLAUDE.md`: path shape, pulse rule, pooling (derived, never merged), streams, the constants' location.

13. **Commit and push** if checks 1–6 pass: `server/`, `bots/`, regenerated client bindings (with any `.meta`), `CLAUDE.md`, `design/slice-5b-packet-movement.md`, this prompt. Not `.vscode/settings.json`. Subject: `Slice 5b part 1: packet paths, pulses and streams on the server`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-slice5b-server-bots-report.md` with: differences from the design; migration plan; output for checks 1–6 (trimmed; two full transfer timelines and the pooling evidence); tests; the run summary; anything the client prompt needs (how to rebuild the rise / arc / wait / arc / drop motion from a row, the leg-time function to mirror, how to group pooled transfers, stream fields for the HUD); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, tests passed yes/no, pushed yes/no.

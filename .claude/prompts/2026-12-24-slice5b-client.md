# Prompt: slice 5b, part 2 — packet movement in the client

Date: 2026-12-24
Design: `design/slice-5b-packet-movement.md` (Visuals section)
Part 1 report: `.claude/reports/2026-12-24-slice5b-server-bots-report.md` ("For the client prompt": motion from a row, `leg_ms` to mirror, grouping, stream fields)
Report to: `.claude/reports/2026-12-24-slice5b-client-report.md`

## Background

Transfers now follow rise / arc at radius 310 / drop at 5 u/s, wait at nodes for 2 s or 10 s pulses, and players send as streams (5 packets per 2 s pulse) with `CancelStream`. Pooling is derived: transfers in the same leg with the same departure move together. Mining flights are unchanged (direct line). The editor is open on `client/` with Unity MCP.

This is a movement pass. Visual polish (glowing Tron-style disc streams) is a later discussion; keep the look simple and readable.

## Rules

- Same as earlier client prompts: MCP in the open editor; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- **Editor check only. No WebGL build** (Jim, 2026-12-24: WebGL only for larger changes such as shaders, packages, Unity versions or browser-specific code; this pass has none).
- Mirror `leg_ms` exactly as the part 1 report gives it (float math, same rounding); one C# function, unit-testable without Unity if practical. Don't mirror the pulse rule; derive departures from `ArrivalTimes[i+1] − leg_ms(i)`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Refresh** via MCP; console 0 errors.

2. **`PacketPath` (C#):** `LegMs(fromWorld, a, toWorld, b)` and `PositionOnLeg(a, b, s)` for same-world legs (rise to 310 along a's direction, great-circle arc at 310, drop to b; constant speed, each part its share). Pure static functions.

3. **TransferRegistry:** for each `NetworkTransfer` on the current world:
   - find the current leg from `ArrivalTimes`; before its departure the packet waits at waypoint i (at the node, or at the sender for leg 0); after it, it moves with `PositionOnLeg`.
   - crossing legs (worlds differ): on the departing world, the packet shrinks into the node's halo over the first part of the crossing; on the arriving world it grows out of the linked node's halo over the last part. Hidden in between.
   - **grouping:** transfers that are in the same moving leg with the same departure ms and the same next waypoint draw as **one** disc with the combined composition (rings per color), positioned once. Transfers waiting at the same node draw as one disc at that node. Groups split naturally where next waypoints differ.
   - orient discs so they read from the player camera (face the camera or lie flat to the surface on arcs and face along the path on vertical legs; pick what reads best and say why). Size about 1.5× the current 0.5 scale; record the value.

4. **Halo rings:** move each tunnel ring to node height (the sphere position, radius 310) as a halo around the node: node visual radius 3, ring radius 6. Charge brightness and the Active pulse as now. Remove the 320 constant from client code.

5. **Streams in the HUD:** an "Outbound N" line from `OutboundStream` (owner = local identity) with its kind and target; X calls `CancelStream`. T and C now start streams (show the server's error, e.g. already sending). Add X to the hint.

6. **Scene:** update `SceneBuilder`; run via MCP; console 0 errors.

7. **Check (editor), interactive.**
   - SpacetimeDB running. Start two or three bots so pooled streams exist: e.g. Bot2 (Red, device 2 has 100 room) and Bot6/Bot7 if they have room (part 1 report "State left behind"); say which you started and why.
   - Ask Jim to press Play as `superstringman` (on World (0,0,1), Blue crystal, device 6 on genesis). Have him mine some Blue and press T: his packets stream out 5 per 2 s, rise, arc along the node network, wait at nodes, cross to genesis.
   - Also have him watch a node where bot streams pass (genesis), to see pooled discs and waits.
   - Ask him to press X during a stream once.
   - Capture MCP screenshots: a stream rising and arcing, a node with packets waiting, a pooled disc, a halo ring. Save as `.claude/reports/img/2026-12-24-slice5b-*.png`.
   - Ask Jim to confirm by eye: path shape (up, arc, down), waits at nodes, pooled discs, halos at node height and visible from the player camera, cancel works.

8. **Clean up.** Stop anything you started except SpacetimeDB.

9. **Commit and push** if Jim confirms: `client/` (tracked parts), screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 5b part 2: packet paths, waits, pooling and halos in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-slice5b-client-report.md` with: script list with line counts; how motion, waits, crossings and grouping are computed; any mismatch found between client and server times; disc orientation and size choices; what Jim confirmed; screenshot links; notes for the visuals discussion (what the streams look like now, what would make them read as glowing Tron-style disc streams); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, any timing mismatch, pushed yes/no.

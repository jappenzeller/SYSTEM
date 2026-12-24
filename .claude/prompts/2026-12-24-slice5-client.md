# Prompt: slice 5, part 2 — worlds, travel, charging and cross-world transfers in the client

Date: 2026-12-24
Design: `design/slice-5-tunnels-worlds-travel.md` (Clients section; acceptance item 8)
Part 1 report: `.claude/reports/2026-12-24-slice5-server-bots-report.md` ("For the client prompt", "State left behind")
Report to: `.claude/reports/2026-12-24-slice5-client-report.md`

## Background

There are now 7 worlds. All six genesis cardinal tunnels are Active and linked to a neighbor world. Transfers moved to `NetworkTransfer` (with `WaypointWorlds`, `Kind`); the old `Transfer` table stays empty. New reducers: `Travel(spireId)`, `ChargeTunnel(spireId)`. Jim's players: `superstringman` (editor, Blue crystal, 0 inventory, device 6 with Blue 80, standing at Forward on genesis) and `superstringmanweb` (browser, Green, 0 inventory, at South). Bot6 is on World (0,1,0). The editor is open on `client/` with Unity MCP.

The next iteration after this one (Jim) is work on transfer packet movement. Keep the transfer drawing here simple and correct; polish comes next.

## Rules

- Same as earlier client prompts: MCP in the open editor, no batch mode while it's open; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- Subscribe to everything (design decision 4) in `Bootstrap`, in one place. Registries draw only rows of the local player's current world.
- No client-side travel prediction: the world switches when the local player row's `World` changes.
- After calling `Travel`, stop sending `UpdatePosition` until the player row update with the new world arrives, then place the capsule at the row position (part 1 report explains why).
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Refresh** via MCP; console 0 errors (bindings `.meta` are already committed).

2. **Current world:** one small component (or field on `Bootstrap`/`PlayerRegistry`) that resolves the local player's `World` coords to a `WorldId` (`World.ByCoords`) and raises a `WorldChanged` event.

3. **Filter every registry by the current world** and rebuild on `WorldChanged` from the client cache: spires/tunnels (`Spire.WorldId`), circuits, sources, storage devices, other players (`Player.World`), mining beams and flights (through their source), transfers (only legs on this world). Replace the hard-coded "genesis only" filters.

4. **Bootstrap:** subscribe to `NetworkTransfer`; stop using `Transfer`.

5. **Transfers:** update `TransferRegistry` to `NetworkTransfer`: interpolate `Waypoints` by `ArrivalTimes`; draw only legs whose both ends are on the current world; for a crossing leg (worlds differ), show the packet rising into the ring (sphere position direction × 320) on the departing world for the first half and coming out of the linked ring on the arriving world for the second half, whichever is the current world. Composition shrinks at spheres (use the row's current composition).

6. **Tunnels:** Active linked rings look distinct (full brightness and a slow pulse). The HUD tunnel line adds the linked world's coords for Active tunnels. HUD shows the current world's name and coords.

7. **Keys:** F calls `Travel(spireId)` for the nearest tunnel when within 10 of its anchor (`normalize(SpherePosition) × 301`); C calls `ChargeTunnel(spireId)` likewise. Server errors shown via `HudMessage`. Add both to the hint.

8. **Scene:** update `SceneBuilder`; run via MCP; console 0 errors.

9. **Check 8, editor, interactive.**
   - SpacetimeDB running. Optionally start Bot6 (on World (0,1,0)) so a remote player is visible there.
   - Ask Jim to press Play as `superstringman` (at Forward on genesis), stand under the Forward tunnel (Active, linked to World (0,0,1)) and press F. Expect: the scene rebuilds as World (0,0,1) (its spires, circuits, sources; no genesis objects), he stands near the Back tunnel there, HUD shows the new world.
   - Ask him to mine a bit there (his crystal is Blue; Forward/Back circuits emit Blue), then press F under the Back tunnel to return to genesis.
   - Charging: ask him to stand under a non-full Blue tunnel he can reach on World (0,0,1) (e.g. that world's Forward, at 0) and press C after mining some Blue. Expect: packets go up to the sphere, the tunnel charge rises by absorbed/5, leftovers (if any) come back.
   - Cross-world transfer: from World (0,0,1), press T to send to his device on genesis; watch the packet go up to the sphere, into the Back ring, and (after he travels back or from the HUD/SQL) delivered on genesis.
   - Capture MCP screenshots: World (0,0,1) after arrival, an Active ring, a crossing packet if possible. Save as `.claude/reports/img/2026-12-24-slice5-*.png`.
   - Confirm SQL for each step (player world, tunnel charge, transfer waypoints and worlds, device contents).
   - Ask Jim to confirm each part by eye.

10. **Check 8, WebGL, interactive.** Stop Play Mode. Build WebGL in the open editor via MCP; serve on 8080. Ask Jim to travel as `superstringmanweb` from South (Active, linked to World (0,−1,0)) and back; one charge or one send.

11. **Clean up.** Stop anything you started except SpacetimeDB.

12. **Commit and push** if Jim confirms both: `client/` (tracked parts), screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 5 part 2: worlds, travel and cross-world transfers in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-slice5-client-report.md` with: script list with line counts; how world filtering and rebuild work; what Jim confirmed for each part; SQL evidence; screenshot links; WebGL build time and size; anything that didn't match the design; notes for the next iteration (transfer packet movement): what looks wrong or crude today; state left behind; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

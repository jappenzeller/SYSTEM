# Prompt: slice 4, part 2 — storage and transfers in the client

Date: 2026-12-24
Design: `design/slice-4-transfers-charging.md` (client and visuals; acceptance item 8)
Part 1 report: `.claude/reports/2026-12-23-slice4-server-bots-report.md` ("For the client prompt", "State left behind")
Report to: `.claude/reports/2026-12-24-slice4-client-report.md`

## Background

The server has storage devices and transfers planned up front (route, `Waypoints`, `ArrivalTimes`; deleted on delivery). Each sphere a transfer reaches charges its tunnel with matching packets only; white tunnels never charge. Bot devices are full (900 each) and North, West and Back tunnels are at 100. Jim's players: `superstringman` (editor) has a Blue crystal and 80 Blue; `superstringmanweb` (browser) has Green and 22 Green; neither has a storage device. The editor is open on `client/` with Unity MCP.

## Rules

- Same as earlier client prompts: MCP in the open editor, no batch mode while it's open; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- Callbacks attached on `ConnectionBuilt` (existing pattern). Frequency checks through `FrequencyInfo.SameMode` only.
- Transfer motion is driven by `ArrivalTimes` and the clock, not by row updates.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Refresh** via MCP; bindings `.meta` created; console 0 errors.

2. **Bootstrap:** subscribe to `StorageDevice` and `Transfer`.

3. **StorageRegistry:** one visual per device on the genesis world at `Position`, up along the normal: a simple code-built shape (a short cylinder or box, about 2 units), tinted by the color with the most packets (`FrequencyInfo` hue), with a world-space or billboard label showing total landed and "+reserved". Updates on row changes. Remote players' devices shown too.

4. **TransferRegistry:** one small disc per `Transfer` row (reuse the 3a disc mesh at a small size), colored by composition, positioned by interpolating `Waypoints` with `ArrivalTimes` (part 1 report formula). Removed on delete.

5. **Keys and messages:** P places storage (`PlaceStorage`) if the local player has none; T sends the whole inventory (`SendToStorage(inventory.Composition)`). Show the server's error text on failure (e.g. no device, capacity). Add both keys to the on-screen hint.

6. **HUD:** add the local device's contents (per color and total, +reserved) and the nearest tunnel's color, status and charge (`Charge` and `Status` from `Tunnel`, color from `DirectionInfo`).

7. **Scene:** update `SceneBuilder`; run via MCP; console 0 errors.

8. **Check 8, editor, interactive.**
   - SpacetimeDB running. No bots are needed (their devices are full); start none unless useful.
   - Ask Jim to press Play as `superstringman` and walk toward the **Forward** spire area (Blue tunnel, charge 0) — or, if that's too far, any sphere whose tunnel is Blue and not full. Press P to place storage near there, then T to send his 80 Blue.
   - Expect: inventory to 0 at once; device shows +80 reserved; a disc travels from him up to the nearest sphere, then down to the device; device shows 80 landed; the Forward ring brightens (charge 0 → 16, status Charging); HUD values match.
   - Capture MCP screenshots: the transfer in flight, the device with its label, the brighter ring. Save as `.claude/reports/img/2026-12-24-slice4-*.png`. If the disc moves too fast to capture, say so.
   - Confirm the SQL side: transfer row present during flight and gone after; tunnel charge.
   - Ask Jim to confirm by eye.

9. **Check 8, WebGL, interactive.** Ask Jim to stop Play Mode. Build WebGL in the open editor via MCP; serve on 8080. Ask Jim to repeat in Chrome as `superstringmanweb`: P near any sphere, T with his 22 Green; watch the transfer and the device update. (Near North the tunnel is already 100, so the ring won't change there; South is the Green tunnel that isn't full, if he wants to see a ring change.)

10. **Clean up.** Stop anything you started except SpacetimeDB.

11. **Commit and push** if Jim confirms both: `client/` (tracked parts, binding `.meta`), screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 4 part 2: storage and transfers in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-slice4-client-report.md` with: script list with line counts; what Jim confirmed; SQL evidence (transfer lifecycle, tunnel charge before/after); screenshot links; WebGL build time and size; anything that didn't match the design; state left behind (devices, inventories, tunnel charges); commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

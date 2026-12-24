# Prompt: slice 3b, part 2 — mining in the client

Date: 2026-12-22
Design: `design/slice-3b-mining.md` (client and visuals; acceptance item 9)
Part 1 report: `.claude/reports/2026-12-22-slice3b-server-bots-report.md` ("For the client prompt")
Report to: `.claude/reports/2026-12-22-slice3b-client-report.md`

## Background

The server now has crystals, inventories, mining sessions and packet flights. Extraction is server-driven: clients only call `ChooseStartingCrystal`, `StartMining`, `StopMining` and draw what happens. Bindings are generated (no `.meta` yet). Jim's players `superstringman` (editor) and `superstringmanweb` (browser) have no crystal yet. The editor is open on `client/` with Unity MCP.

## Rules

- Same as earlier client prompts: MCP in the open editor, no batch mode while it's open; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- Frequency checks use `FrequencyInfo.SameMode` only. Source live position uses the existing `SourceRegistry` formula; don't write a second one.
- Every registry attaches insert/update/delete callbacks on `ConnectionBuilt`, before the first message (the existing pattern). No manual `Iter()` loading path that runs before callbacks are attached.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Refresh** via MCP so Unity imports the new bindings and makes their `.meta` files. Console 0 errors.

2. **Bootstrap:** subscribe to `Crystal`, `Inventory`, `MiningSession`, `PacketFlight`.

3. **CrystalPanel:** shown when the local player exists, the join panel is hidden, and the player has no crystal. Six buttons (the base colors, using `FrequencyInfo` hue colors) call `ChooseStartingCrystal` with the exact base value. Show the server's error text on failure. Cursor stays free while it shows (same rule as the join panel).

4. **MiningController** (local player): E starts mining the nearest source within 20 (straight line to its live position) that has a sample matching a held crystal; E again stops. Show a short message when nothing is in range or the server rejects the start (`OnStartMining` failed reason).

5. **MiningBeams:** for every `MiningSession` row (local and remote), a thin line from the miner's capsule to the source's live position, in the color of the miner's crystal. Removed when the row is deleted.

6. **FlightRegistry:** for every `PacketFlight` row, a small disc (reuse the 3a disc mesh and material at a small size; or copy `Prefabs/WavePacketExtracted_Prefab.prefab` with its references if it adds something) placed at `lerp(FromPosition, owner's current capsule position, progress)` with progress from `DepartedAt`/`ArrivesAt`. Removed when the row is deleted.

7. **InventoryHud:** per-color counts (names and swatches), total / 300, reserved as "incoming". Updates on inventory changes.

8. **Scene:** update `SceneBuilder`; run it via MCP; console 0 errors.

9. **Check 9, editor, interactive.**
   - Make sure SpacetimeDB runs. Start Bot2 (Red, 7 packets) and Bot3 (Blue, 252) so remote beams and flights show. (Bot1 is full and would only idle.)
   - Ask Jim to press Play, choose a crystal (Green suggested; North sources are nearby), walk to a matching source, press E, watch the beam, flights and HUD, then press E to stop.
   - Capture MCP screenshots: Jim mining (beam and a flight in the air), the HUD, a remote bot's beam if visible. Save as `.claude/reports/img/2026-12-22-slice3b-*.png`.
   - **Sync tests, while Jim watches:**
     a. A session and a flight disappear on screen when they end (stop mining, flight landing).
     b. Owner SQL: delete the source Jim is mining. The source, the beam and (after landing) the flights disappear; his session ends.
     c. **Pre-existing row:** ask Jim to stop Play Mode. Pick a resting source near his position that existed before he connects. Ask him to press Play again and look at it. Delete it with owner SQL. It must disappear on screen. Confirm through MCP that no GameObject for that source id remains.
   - Ask Jim to confirm each of a, b, c by eye.

10. **Check 9, WebGL, interactive.** Ask Jim to stop Play Mode. Build WebGL in the open editor via MCP; serve on 8080. Ask Jim to repeat in Chrome as `superstringmanweb`: choose a crystal, mine, see beam, flights, HUD; stop. One sync test (b) in the browser.

11. **Clean up.** Stop bots and the static server. Leave SpacetimeDB running. Report each player's inventory total afterwards.

12. **Commit and push** if Jim confirms the editor and WebGL checks: `client/` (tracked parts, binding `.meta` files), screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 3b part 2: mining in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-22-slice3b-client-report.md` with: script list with line counts; assets copied (if any); what Jim confirmed for each part of check 9 including a, b, c; the MCP check that no ghost object remained; screenshot links; WebGL build time and size; anything that didn't match the design; inventories afterwards; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

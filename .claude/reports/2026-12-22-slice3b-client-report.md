# Slice 3b part 2: mining in the client — report

Prompt: `.claude/prompts/2026-12-22-slice3b-client.md`. Work ran from 2026-12-22 to 2026-12-24 UTC (the machine slept overnight in between).

## Result

- Editor check 9: **pass**. Jim confirmed by eye: crystal choice, beam, flights, HUD, stop, and sync tests a, b and c.
- WebGL check 9: **pass**. Jim confirmed in Chrome as `superstringmanweb`: crystal choice, mining, stop, restart, and sync test b.
- Pushed: yes (see Commits).

## Scripts

New, in `client/Assets/Scripts/`:

| Script | Lines | What it does |
|---|---|---|
| `CrystalPanel.cs` | 92 | Shows the six base-color buttons when the local player exists and has no crystal. Each calls `ChooseStartingCrystal` with the exact `FrequencyInfo` base value. Shows the server's error text on failure. Keeps the cursor free while shown. |
| `MiningController.cs` | 110 | E stops the local session if there is one. Otherwise it picks the nearest source within 20 (straight line from the capsule to `SourceRegistry.LivePosition`) with a sample matching a held crystal (`FrequencyInfo.SameMode`) and calls `StartMining`. A 3 s message appears for "No X source within 20." and for `OnStartMining` failures. |
| `MiningBeams.cs` | 106 | One `LineRenderer` per `MiningSession` row, local and remote, from the miner's capsule to the source's live position. Colored with the miner's crystal hue, width 0.12. Removed on row delete. |
| `FlightRegistry.cs` | 102 | One small disc per `PacketFlight` row (the 3a disc mesh and material, scale 0.35). Placed at `lerp(FromPosition, owner's capsule, progress)`, with progress from `DepartedAt`/`ArrivesAt`. Removed on row delete. |
| `InventoryHud.cs` | 108 | Top right. Shows "Crystal: X", one swatch and count per color, and "total / 300   +R incoming". Rebuilds on inventory or crystal changes. Hidden until an inventory row exists. |

Changed:

| File | Lines | Change |
|---|---|---|
| `Bootstrap.cs` | 138 | Subscribes to `crystal`, `inventory`, `mining_session` and `packet_flight`. |
| `PlayerRegistry.cs` | 125 | Adds `LocalController` and `CapsuleOf(Identity)`. |
| `LocalPlayerController.cs` | 140 | Adds `CursorLockAllowed`. While it is false the cursor stays unlocked (used by the crystal panel). |
| `Editor/SceneBuilder.cs` | 472 | Adds the `MiningBeam` material (URP Unlit), the "Mining Beams" and "Flights" objects, the Crystal Panel, the Mining Message, the Mining Hint ("E: mine the nearest matching source / stop") and the Inventory HUD. |

Registries attach their insert, update and delete callbacks on `ConnectionBuilt`, before the first message. There are no mutable statics or singletons.

Assets copied from legacy: none. Flights reuse the 3a disc mesh and material rather than copying `WavePacketExtracted_Prefab`.

The bindings `.meta` files (14) that Unity created on import are committed.

## Check 9, editor

Setup:

- SpacetimeDB was running.
- The prompt's Bot2 (Red) and Bot3 (Blue) had both filled to 300 by the time the check ran, and were idling. While the machine slept from about 19:21 on Dec 22 to 16:08 on Dec 23, both had disconnected ("WebSocket closed (1001): idle timeout") and exited with code 0.
- To get a remote beam, I started new Green bots: first Bot4, then Bot5 after Bot4 filled to 300. Both are new player rows created by `join`. `bot4.token` and `bot5.token` are gitignored (`*.token`).

What happened:

- Jim joined as `superstringman` and chose **Blue**. His first session (34, on source 960) ended by itself after 6 packets with "source 960 has no packets matching your crystals". That is the designed re-check working, not a fault.
- He then walked to the Back circuit (spire 6) and mined source 981. Session 38 ran with one extraction every 2 s and each landing 3 s later. While he was mining, the HUD read `Crystal: Blue`, `Blue 77`, `77 / 300   +1 incoming`.
- Remote: Bot5's green beam and its flights were visible at the North pole (Beam 37).

Sync tests:

- **a. Session and flight removal.** Pass. Ending a session removed its beam, and landed flights removed their discs. This was seen during b, and in the web stop/restart.
- **b. Owner SQL delete of the mined source.** Pass. At 02:18:21 I deleted source 981, and the same tick ended session 38 with "source 981 not found" after 24 packets. Through MCP: `Source 981` and `Beam 38` were gone, and the two flights in the air landed. The HUD went to `Blue 80`, `80 / 300` with no "incoming". Jim confirmed: "it stopped, so looks like it vanished properly".
- **c. A source from before connecting.** Pass. I stopped and restarted Play Mode through MCP, so the sources came from the initial subscription. Source 984, the nearest one (resting, 110 packets), was deleted at 02:20:07. MCP check: 0 `Source 984` objects remained, and the scene went from 47 sources to 46. Jim confirmed: "yes".

Console: 0 errors after Play Mode. The only warnings are the Unity AI auth token refresh and the VS UDP port, both unrelated.

Screenshots:

- [Player view: blue beam with a flight in the air](img/2026-12-22-slice3b-player-view.png)
- [Side view of the blue beam](img/2026-12-22-slice3b-beam-side.png)
- [Remote Bot5's green beam with flights at the North pole](img/2026-12-22-slice3b-remote-beam.png)

The HUD is a screen-space overlay, so a camera render doesn't include it. I read its text through MCP instead (quoted above).

## Check 9, WebGL

- Build: `SYSTEM/Build/Web (WebGL)` in the open editor. It succeeded in 256.8 s with 0 errors and 0 warnings, and `client/Builds/Web` is 54 MB (`Web.wasm` 44.8 MB, `Web.data` 10.7 MB). It was served on port 8080, where `.wasm` is served as `application/wasm`.
- `superstringmanweb` chose **Green** at 02:30:11. Session 44 on source 1002 ran for 11 packets, then stopped by E ("stopped by the player"). Session 45 restarted it on source 1002.
- Sync test b: at 02:31:01 I deleted source 1002. At 02:31:02 session 45 ended with "source 1002 not found", and both flights in the air landed (22 + 0 reserved). Jim confirmed: "it all vanished and HUD shows 22".

## Differences from the design and prompt

- The prompt's bots were full. Bot2 (Red) and Bot3 (Blue) had reached 300 and only idle, so they gave no remote beams. New Green bots Bot4 and Bot5 were used instead, which adds two player rows.
- Disconnect during sleep: an idle WebSocket timeout disconnected the bots. Their sessions ended through `on_disconnect`, as designed.
- Jim's first Blue session ended after 6 packets. Source 960's Blue had already been drained by dissipation and by his own mining. This is designed, but it's easy to run into: with the dissipation rule noted in 3a, sources lose their secondary color quickly, so a non-primary crystal finds few matching packets. **Note for the architect**; nothing was changed.
- The HUD isn't in the screenshots (overlay canvas). Its text was read through MCP.
- The "Releasing render texture that is set as Camera.targetTexture" error came from one of my screenshot commands, a throwaway MCP camera. It is not game code, and the file was still written.

## Inventories afterwards

| Player | Crystal | Total | Reserved |
|---|---|---|---|
| Bot1 | Green | 300 | 0 |
| Bot2 | Red | 300 | 0 |
| Bot3 | Blue | 300 | 0 |
| Bot4 | Green | 300 | 0 |
| Bot5 | Green | 300 | 0 |
| superstringman | Blue | 80 | 0 |
| superstringmanweb | Green | 22 | 0 |

There are no mining sessions left.

## Clean up

Bot5 and the static server were stopped by task id; Bot4 had been stopped earlier. SpacetimeDB is still running.

## Commits

- `511d275` Slice 3b part 2: mining in the client, pushed: `ec12d1e..511d275  main -> main`.
- The report is in its own commit after it (see git log).

`.vscode/settings.json` was not staged.

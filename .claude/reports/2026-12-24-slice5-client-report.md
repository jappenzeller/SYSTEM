# Slice 5 part 2: worlds, travel and cross-world transfers in the client — report

Date: 2026-12-24
Prompt: `.claude/prompts/2026-12-24-slice5-client.md`
Design: `design/slice-5-tunnels-worlds-travel.md` (Clients; acceptance item 8)

## Result

- **Editor check 8: pass.** Jim travelled genesis ↔ World (0,0,1), mined Blue there, sent across worlds to his genesis device, and charged World (0,0,1)'s Forward tunnel.
- **WebGL check 8: pass, as accepted by Jim.** He travelled genesis ↔ World (0,−1,0) three times. **No send or charge happened in the browser**: the server log has no `send_to_storage` or `charge_tunnel` call from `superstringmanweb`, and device 7 is unchanged. Jim decided to mark it done; send and charge run the same code as in the editor.
- **Pushed:** yes (see Commits).

## Scripts (line counts)

New:

| Script | Lines | Role |
|---|---|---|
| `CurrentWorld.cs` | 83 | Local player's `World` coords → `WorldId` via `World.ByCoords`; `WorldChanged` event; `IsCurrent(...)`; world labels |
| `TravelController.cs` | 108 | F → `Travel`, C → `ChargeTunnel` for the nearest spire on the current world within 10 of its anchor; server errors on `HudMessage` |

Changed:

| Script | Lines | Change |
|---|---|---|
| `TransferRegistry.cs` | 157 | Rewritten for `NetworkTransfer` (see Transfers) |
| `SpireRegistry.cs` | 176 | Current world only, rebuild on change; Active linked rings fully bright, pulse (color toward white, scale up to 1.15, 2.5 s period) |
| `CircuitView.cs` | 84 | Current world only, rebuild on change |
| `SourceRegistry.cs` | 158 | Current world only, rebuild on change |
| `StorageRegistry.cs` | 149 | Current world only, rebuild on change; now also syncs on `SubscriptionReady` |
| `PlayerRegistry.cs` | 146 | Remote capsules shown only on the current world; local row's world change → `ArriveAt` the row pose, camera snap |
| `LocalPlayerController.cs` | 173 | Travel hold: no movement and no `UpdatePosition` from the `Travel` call until arrival (5 s safety timeout; cleared on failure) |
| `MiningBeams.cs` | 108 | Hidden unless the source is on the current world |
| `FlightRegistry.cs` | 119 | Hidden unless the owner (and the source, if it still exists) is on the current world |
| `MiningController.cs` | 100 | E picks only sources on the current world |
| `InventoryHud.cs` | 182 | Nearest tunnel on the current world; Active tunnels add "Linked to <world>" on a second line |
| `StatusLabel.cs` | 27 | Second line: `World: <name and coords>` |
| `Bootstrap.cs` | 142 | Subscribes to `NetworkTransfer` instead of `Transfer`; all tables, all worlds, one place |
| `CameraFollow.cs` | 57 | `Snap()` so the camera jumps after travel instead of sweeping through the planet |
| `Editor/SceneBuilder.cs` | 520 | `CurrentWorld` on Bootstrap, wired into every registry, HUD and controller; `TravelController`; hint adds F and C; status label 100 high; tunnel HUD line two lines high |

## How world filtering and rebuild work

- `CurrentWorld` (on the Bootstrap object) resolves on `SubscriptionReady`, on every `World` insert, and on the local player's row insert or update. It's genesis (0,0,0) until the local player has a row. It raises `WorldChanged` only when the resolved `WorldId` actually changes.
- Each world-specific registry filters inserts and updates with `currentWorld.IsCurrent(row.WorldId)` and has a `Rebuild()` on `WorldChanged`. `Rebuild()` destroys all its objects and re-creates them from the client cache (`...WorldId.Filter(id)`). There's no resubscribe. If the world isn't resolved yet, `SyncAll` does nothing, and the later `WorldChanged` fills it in.
- Players: `Player.World` is compared by coords, and `PlayerRegistry` re-syncs every capsule on `WorldChanged`.
- Beams and flights are per-frame visibility checks through their source and owner, so nothing needs rebuilding.
- Travel: `TravelController` calls `LocalController.BeginHold()` and then `Travel(spireId)`. While holding, the controller neither moves nor sends. When the local row arrives with a different `World`, `PlayerRegistry` calls `ArriveAt(row pose)` (which ends the hold) and `CameraFollow.Snap()`. A failed travel ends the hold in the reducer callback. There's no client-side prediction.

## Transfers

- One disc per `NetworkTransfer` row. Position comes from `Waypoints`, `WaypointWorlds`, `ArrivalTimes` and the clock (`TransferRegistry.TryPositionAt`).
- A same-world leg is a straight line at constant speed, drawn only on that world.
- A crossing leg (worlds differ):
  - first half: from the sphere up to `normalize(sphere) × 320`, on the departing world
  - second half: from the arriving world's ring down to its sphere
  - Whichever half belongs to the current world is drawn; otherwise the disc is hidden.
- On a row update (a sphere reached, fee taken), the disc mesh is refilled from the row's current composition. Delete removes it.

## What Jim confirmed, and SQL / log evidence

**Editor (`superstringman`, Blue):**

1. **HUD.** First run: the tunnel line was one line high and cut off "Active to World (0,0,1)". I gave it two lines, with the link on its own line. The status line showed "World (0,0,1) (0, 0, 1)", repeating the coords, because seeded worlds are named `World (x,y,z)`. It now shows the coords only when the name doesn't contain them, so "Genesis (0, 0, 0)" but just "World (0,0,1)". Both fixes were recompiled and the scene rebuilt before the next run.
2. **Travel**, confirmed by Jim: "i can travel back and forth".
   - 15:55:46 Forward(5) Genesis → World (0,0,1), arriving near Back at (6.0, 0.0, −300.9)
   - 15:55:54 Back(136) World (0,0,1) → Genesis, arriving near Forward at (−6.0, 0.0, 300.9)
   - 15:56:01 Forward(5) → World (0,0,1) again
   - On World (0,0,1) the scene had 52 spire objects (26 spheres and 26 rings), 6 circuits, 47 sources and 0 storage devices. That's correct: his device is on genesis.
3. **Cross-world send**, confirmed by Jim pressing T. Transfer 9, Blue 7:
   - route `[136, 5]`, waypoint worlds `[6, 6, 1, 1]`
   - arrival times 15:58:08.22 → 15:58:15.45 → 15:58:20.45 → 15:58:24.92
   - fee 0 at Back(136)@w6 and Forward(5)@w1 (both full)
   - delivered at 15:58:24.93; device 6 holds Blue 89 (later 90 after transfer 10, Blue 1). Transfers 8 and 10 were his other small sends.
4. **Charge**, confirmed by Jim: "charging worked". Transfer 11 sent Blue 30 up to Forward(135)@w6 at 16:01:15. All 30 were absorbed and the tunnel went from 0.0 to **6.0, Charging** (SQL: `135 | 6 | charging`). Nothing came back.

**WebGL (`superstringmanweb`, Green):**

- Travel: 16:06:25 South(2) → World (0,−1,0); 16:06:39 North(105) → Genesis; 16:07:22 South(2) → World (0,−1,0).
- No send or charge reached the server, so the inventory stayed 0. Probably T was pressed with an empty inventory: the client answers "Nothing to send." locally and never calls the server. Jim accepted the check as done.

## Screenshots

- [World (0,0,1), player view](img/2026-12-24-slice5-world001-player-view.png): the local capsule mining Blue (beam) next to the Back circuit; cyan Bloch grid; World (0,0,1) sources.
- [Active ring](img/2026-12-24-slice5-active-ring.png): Back(136) on World (0,0,1), full-brightness blue ring above its sphere.
- [World (0,0,1) overview](img/2026-12-24-slice5-world001-overview.png).
- I didn't get a crossing packet. The rising half lasts 2.5 s and was over by the time I could capture after Jim pressed T.

## WebGL build

- 214 s, 0 errors, 0 warnings, 53.4 MB, built in the open editor via MCP. Served on 8080 and stopped afterwards.

## Did not match the design or the prompt

- The design says HUD "for the nearest tunnel: status, charge, linked world". The linked world is shown only for Active tunnels, since only they have a `ConnectedWorldId`.
- The world label rule (coords only when the name lacks them) is a client display choice, made after Jim flagged the repeated coords.
- The prompt suggested the HUD show the current world. It's in the top-left status line, not the inventory panel.
- No bot was started, so no remote player was seen on another world. Filtering of remote players is in code but wasn't checked by eye.

## Notes for the next iteration (transfer packet movement)

What looks crude or wrong today:

- **Straight chords.** Same-world legs are straight lines between spheres at radius 310. Long hops (up to 250) cut visibly below the arc of the sphere network; a slerp at constant radius would follow the network.
- **The crossing is a vertical jump.** The packet goes straight up 10 units from the sphere to the ring point, then vanishes. Nothing is drawn in between, and from the other world it simply appears at the ring. A fade, a flash at the ring, or a visible "into the tunnel" effect would read better. Each half is 2.5 s for only 10 units, so it creeps compared with same-world legs at 5 u/s.
- **Speed is uneven.** Same-world legs move at 5 u/s; the crossing at 4 u/s for 10 units out of 5 s; the player-to-sphere legs are short.
- **No dwell or fee feedback.** At a sphere the composition just changes size when the row updates (the fee). There's no pulse or "absorbed N" effect, and nothing at the ring that gained charge.
- **The disc is a flat wave-packet disc** facing the outward normal, scaled 0.5. It's barely visible from the player camera at a distance, and edge-on on vertical legs.
- **Charge transfers** go up to the sphere and come straight back. When everything is absorbed the disc disappears at the sphere, which reads fine.
- **Old flights after travel:** packets in the air when a player travels still land server-side, but are hidden on the new world (their source is on the old one). Fine, but invisible.
- **The 5 s crossing** is server time (`TUNNEL_CROSSING_MS`); the client mirrors it only through `ArrivalTimes`, so no client constant needs changing if it moves.

## State left behind

- **Worlds:** 7, unchanged.
- **Tunnels:** Forward(135)@World (0,0,1) is now 6.0, Charging. Everything else is as part 1 left it.
- **Devices:** device 6 (`superstringman`) Blue 90; device 7 (`superstringmanweb`) Green 22.
- **Players:** `superstringman` on World (0,0,1) near Forward(135), offline, inventory 0. `superstringmanweb` on World (0,−1,0) near North(105), offline, inventory 0.
- **No transfers in flight.**
- **Processes:** the static server (task `bfsl9i390`) is stopped; no bots were started; SpacetimeDB is still running. The editor is open, not in Play Mode, with Unity MCP connected.
- **Files:** the untracked `design/slice-5b-packet-movement.md` was there before; I didn't create it, so it's not committed. `.vscode/settings.json` is not staged.

## Commits

- `6b07135` Slice 5 part 2: worlds, travel and cross-world transfers in the client. Push: `dfe9ec9..6b07135  main -> main`.
- Report: this file, in its own commit (hash in chat).

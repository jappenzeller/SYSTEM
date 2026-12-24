# Slice 4 part 2: storage and transfers in the client — report

Prompt: `.claude/prompts/2026-12-24-slice4-client.md`. Design: `design/slice-4-transfers-charging.md` (acceptance item 8). Run 2026-12-24.

## Result

- Editor check 8: **pass**. Jim confirmed: "i sent it, it worked".
- WebGL check 8: **pass**. Jim confirmed: "worked in the browser too".
- Pushed: yes (see Commits).

## Scripts

New, in `client/Assets/Scripts/`:

| Script | Lines | What it does |
|---|---|---|
| `StorageRegistry.cs` | 144 | One visual per `storage_device` row on genesis, for any owner. It's a code-built cylinder 2 units tall (scale 1.4, 1, 1.4) standing on the surface at `Position`. It is tinted with the `FrequencyInfo` hue of the landed color with the most packets: reserved if nothing has landed, grey if empty. Above it is a billboard `TextMesh` label reading "landed" or "landed  +reserved". Updated on insert and update, removed on delete. |
| `TransferRegistry.cs` | 117 | One small disc (3a disc mesh and material, scale 0.5) per `transfer` row, for any owner. `PositionAt(waypoints, times, now)` interpolates linearly between `Waypoints[i]` and `Waypoints[i+1]` while `ArrivalTimes[i] ≤ now < ArrivalTimes[i+1]`. It is driven every frame by the clock and ignores row updates. Removed on delete (delivery). |
| `StorageController.cs` | 80 | P calls `PlaceStorage` (or says "You already have a storage device"). T calls `SendToStorage(inventory.Composition)` (or says "Nothing to send"). Server failures show the server's text, and successes show "Storage placed." or "Sent N packets to storage." |
| `HudMessage.cs` | 30 | The shared bottom message line with a 3 s timeout. `MiningController` and `StorageController` both use it, so one can't clear the other's message early. |

Changed:

| File | Lines | Change |
|---|---|---|
| `Bootstrap.cs` | 140 | Subscribes to `StorageDevice` and `Transfer`. |
| `InventoryHud.cs` | 177 | Two new lines. Storage: "Storage: Blue 80 / 80 stored [+N in transit]", or "Storage: none (P to place)". Tunnel: the nearest sphere's tunnel as "Tunnel Forward (Blue): 16 / 100, Charging", with the color from `DirectionInfo`, refreshed every 0.25 s and on tunnel updates. |
| `MiningController.cs` | 99 | Uses `HudMessage` instead of its own text and timer. |
| `Editor/SceneBuilder.cs` | 499 | Adds the `StorageDevice` material (URP Lit), the "Storage" and "Transfers" objects, `HudMessage` and `StorageController` on the canvas, the hint "E: mine … P: place storage T: send inventory to storage", and the HUD Storage and Tunnel lines. |

Callbacks are attached on `ConnectionBuilt`. There are no mutable statics or singletons. No assets were copied from legacy; the transfer disc reuses the 3a disc.

Step 1: after the refresh, Unity had already imported the slice 4 bindings, so their `.meta` files existed (committed in part 1). The console showed 0 errors. After `SYSTEM/Build World Scene` the root objects include **Storage** and **Transfers**. The console showed 0 errors; the one warning is the old VS UDP port warning.

## Check 8, editor

Jim played `superstringman` (Blue crystal, 80 Blue) and walked from Back to the Forward area. Forward is a Blue tunnel and was at 0 and Inactive before. He pressed P, then T.

Server log (UTC):

```
12:33:55.746 storage: superstringman placed device 6 at (-9.1, -18.0, 300.3)
12:41:09.178 transfer: superstringman sent Blue 80 as transfer 16 to device 6, route Forward(5), arrives in 10245 ms; inventory now 0
12:41:14.949 transfer 16: at Forward(5) (+3 ms), tunnel 0.0 → 16.0 (Charging)
12:41:19.426 transfer 16: delivered Blue 80 to device 6 (+2 ms); device holds Blue 80 (0 reserved)
```

After delivery:

- The `transfer` table was empty.
- Tunnel 5 (Forward) was at 16, Charging.
- Device 6 held Blue 80 with nothing reserved.

Client state read through MCP:

- `Storage/Storage 6` exists and its label reads `80`.
- HUD: `Crystal: Blue`, `0 / 300`, `Storage: Blue 80 / 80 stored`, `Tunnel Forward (Blue): 16 / 100, Charging`.

Screenshots:

- [Device and its label, seen from the player camera's direction](img/2026-12-24-slice4-device.png)
- [Forward sphere and ring at charge 16](img/2026-12-24-slice4-forward-ring.png)
- [Player view at Forward: ring, sphere, device and player](img/2026-12-24-slice4-player-view.png)

**The transfer in flight was not captured.** The trip takes 10 s (5.8 s up to the sphere, 4.5 s down), and Jim told me after it had landed. I can only take a screenshot when he messages me, so the window was missed. The disc's motion was confirmed by eye only.

## Check 8, WebGL

- Build: `SYSTEM/Build/Web (WebGL)` in the open editor succeeded in **207.6 s** with 0 errors and 0 warnings. `client/Builds/Web` is **54 MB**. It was served on port 8080.
- Jim played `superstringmanweb` (Green, 22 Green) at the South spire. South is the Green tunnel, at 0 and Inactive before.

```
13:11:51.604 storage: superstringmanweb placed device 7 at (-3.2, -300.5, -16.4)
13:11:54.488 transfer: superstringmanweb sent Green 22 as transfer 17 to device 7, route South(2), arrives in 8512 ms; inventory now 0
13:11:59.156 transfer 17: at South(2) (+1 ms), tunnel 0.0 → 4.4 (Charging)
13:12:03.002 transfer 17: delivered Green 22 to device 7 (+2 ms); device holds Green 22 (0 reserved)
```

## Differences from the design and prompt

- **Shared message line:** I added `HudMessage` so the mining and storage keys share one line without clearing each other's messages. `MiningController` now uses it, a small refactor.
- **Label orientation:** the device label is a world-space `TextMesh` that turns to face the main camera. Other cameras, like my side screenshot camera, see it mirrored. I checked that it reads correctly from the player's view.
- **Ring brightness at low charge:** a ring at charge 16 (or 4.4) is only a little brighter than at 0, because brightness starts at a 30% minimum. The HUD charge line makes the change easy to see. That's a tuning question, not changed.
- **Long walk:** Jim had to walk about 940 units to reach the only non-full Blue tunnel. Expected, given the state part 1 left.

## State left behind

- **Storage devices:**
  - Bots (1–5): Green 900, Red 900, Blue 900, Green 900, Green 900.
  - 6 (`superstringman`): Blue 80.
  - 7 (`superstringmanweb`): Green 22.
  - None has anything reserved.
- **Inventories:** Bot1 300, Bot2 300, Bot3 300, Bot4 288, Bot5 176, `superstringman` 0, `superstringmanweb` 0.
- **Tunnels:** North 100, West 100 and Back 100, all Charging; Forward 16 Charging; South 4.4 Charging; all others 0 Inactive.
- **Transfers:** none.
- **Processes:** the static server was stopped. No bots were started. SpacetimeDB is still running.

## Commits

- `0961703` Slice 4 part 2: storage and transfers in the client, pushed: `a7449bf..0961703  main -> main`.
- The report is in its own commit after it.

`.vscode/settings.json` was not staged.

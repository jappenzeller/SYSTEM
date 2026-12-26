# M1a part 2: client, plus bot fixes — report

Date: 2026-12-26
Prompt: `.claude/prompts/2026-12-26-m1a-client.md`. Design: `design/m1a-living-world.md` §9.
No server changes. No data wiped.

## Summary

- **Checks:** all pass, except 9.2's **B** cancel. Jim asked to skip it, so it is untested live.
- **Collapse with occupants:** pass. Jim stood on World 8 (0,2,0) through the warning, the isolation countdown and the collapse. He was moved to Genesis and his inventory went from 45 to 33 Blue.
- **World 8:** re-formed afterwards by device ships, with 48 sources again.
- **Tuning:** set back to the defaults at 13:58:03 UTC.

## What changed, and where the tunables live

### Client (`client/Assets/Scripts`)

| Area | Change | Tunables |
|---|---|---|
| `LivingRules.cs` (new) | Pure mirrors: tuning reads (`tuning` row id 0, defaults when absent: threshold 60, w3 0, penalty 0.25), `TakeEfficiency`, `ExpectedCharge`. Expected charge: growth takes own color only, maintenance takes any non-complement; best efficiency first; 5 packets per point; capped at the deficit. Fees on the way are not counted. | consts mirror `living_rules::Tuning::default()` |
| `FrequencyInfo.Efficiency` | Mirror of `wave::efficiency`: w1(1+cosΔ)/2 + w3(1+cos3Δ)/2, with the same snapping as the server. | — |
| `DirectionInfo.Frequency` | The tunnel's frequency by direction; null for white tunnels. | — |
| `SpireRegistry` | An Active link below `tuning.keeper_threshold` pulses toward a warning color. A third of the tint stays at the pulse's low point. `IsWarning(spire)` exposes the state; `LastFlashSpire`, `LastFlashAt` and `FlashCount` are for checks. | `GlowSettings`: `haloWarningColor`, `haloWarningPeriod`, `haloWarningAmount` |
| `InventoryHud` | Tunnel line: status and charge; "below N, decaying" in orange under the threshold; linked world; then two lines, `C: +x pts (n from inventory)` and `V: +y pts (m from device)`. New device stream line: `Shipping N of M to <tunnel>, B cancels`. | — |
| `WorldStatusHud.cs` (new) | Top-center banner on an Isolated world: `ISOLATED: no path to Genesis. Collapse in mm:ss`, counting down to `collapse_at`. On a collapse of the world you're on, or one you left in the last 10 s: a message, then a second one with the packets lost. | `leftWorldGraceSeconds` |
| `SkyModel`, `LatticeSkyView`, `LatticeSky.shader` | New states: Isolated (3, a pulsing warning ring) and Collapsed (4, a grey ring broken into 7 uneven pieces). A world with a `world_state` row takes these whatever its link. Brightness is baked into the color and the pulse rate rides in `.a`, so there are **no new uniforms or arrays** (the pulse uses the built-in `_Time`). Both stay below 0.75, so neither blooms. | `SkySettings`: `isolatedColor`, `isolatedIntensity` (0.7), `isolatedPulseHz`, `collapsedColor`, `collapsedIntensity` (0.3) |
| `StorageController` | **V**: ships from the device to the tunnel under the player (within 10 of its anchor). An Active link gets every stored packet with efficiency above 0; any other tunnel gets its own color only. **B**: `cancel_device_stream`. Reducer results go to the HUD message. | — |
| `TravelController` | `NearestSpire` is now a public static helper, shared with V. | — |
| `TransferRegistry` | A transfer with a `device_id` ends at the device, so a device's Charge transfer goes there and back. | — |
| `Bootstrap` | Subscribes to `device_stream`, `world_state` and `tuning`. | — |
| `IsExternalInit.cs` (new) | Polyfill. The generated `DeviceTarget` binding (from part 1) is a C# record, and Unity's profile lacks `IsExternalInit`, so the client didn't compile until this was added. | — |
| `SceneBuilder` | Wires the new fields; adds the banner and the device stream line; HUD panel 360 → 430 wide; tunnel line up to 4 lines; hint line adds `V: ship from storage  B: cancel ship`. Scene rebuilt, console 0 errors. | — |

**WebGL:** not built. The sky shader gained two branches but no uniforms or arrays (step 10).

### Bots (`bots/`)

1. **Crystal from the server** (`Miner`): the bot mines with the crystals in its `crystal` rows and passes the first to `Storer.Crystal`. `--CrystalColor` (or the name default) is used only for `choose_starting_crystal`.
2. **Keeper target rule** (`Miner.KeeperStep`, `PickLink`, `LogSkip`):
   - The keeper considers Active links on its world below `keeper_threshold` with a deficit of at least `MinDeficit`.
   - It picks the best charge points per packet for what it holds (the best harmonic efficiency among its colors, with `tuning.harmonic_w3`). Ties go to the lowest charge, and the current target wins ties.
   - It tries the inventory first (walk and `charge_tunnel`; the server takes only non-complements), then storage (only packets with efficiency above 0).
   - Each time it passes over the lowest link, it logs one `Keeper: skipping …` line.
   - The device-full ship path for keepers now orders Active links first, then efficiency, then charge.
3. **Minimum deficit** (`BotConfig.MinDeficit`, default 10 points): keeper targets, `Storer.ShipFromStorage` and the spawn's charge-walk target all skip tunnels with a deficit below 10.

## Bot fixes: log evidence

**Crystal (Bot10, run without `--CrystalColor`):**
```
08:00:12 [Bot10] Crystal (server): Red; mining with it, not the config's Green.
08:00:12 [Bot10] Walking to source 42504 (Red 6), 16.7 away.
08:00:17 [Bot10] Arrival +1: inventory 291 + 1 reserved (Red 291).
```
Over 58 min: 15 sessions, 0 `start_mining` failures. Part 1 saw 48 failures in 10 min.

**Keeper picks the efficient link (Bot3, Blue):**
```
08:09:55 [Bot3] Keeper: skipping South(2)@w1 at 68.8 (best efficiency 0.25 from inventory) for Forward(5)@w1 at 77.8 (efficiency 1.00).
08:50:56 [Bot3] Keeper: skipping West(4)@w1 at 50.6 (best efficiency 0.25 from device 3) for Back(6)@w1 at 52.3 (efficiency 1.00).
08:55:26 [Bot3] Keeper: skipping East(3)@w1 at 32.8 (best efficiency 0.25 from device 3) for Forward(5)@w1 at 35.2 (efficiency 1.00).
```
Bot logs show local time (UTC−5). There were 13 skip lines in all: Bot3 5, Bot9 3, QAI 3, Bot8 2.

**Minimum deficit:**
- The bots logged 28 `Shipping from device` lines. The highest tunnel charge at a ship was 88.0 (deficit 12).
- Part 1's 99.7-charge top-ups (Red 9 to North) didn't recur.
- 12 keeper walk-charges, all to links below the threshold.

## Editor checks with Jim

### 9.1 Warning (pass)

- `set_tuning` raised `keeper_threshold` to 80 at 13:09:54 UTC. North (75.1), South (68.8) and Forward (77.8) were then below it.
- `IsWarning`: North true, others false at the time.
- Jim saw North flashing orange. Screenshot: `img/2026-12-26-m1a-warning-halo.png`.
- The first screenshot caught the pulse low and looked plain green, which is why a minimum tint was added.
- Threshold restored to 60 with the fast tuning at 13:44:43, and to the defaults at 13:58:03.

### 9.2 Ship from storage (pass, B not tested)

- Jim pressed **V** under Genesis Back (Blue, 93.9). Device 6 (Blue 328) started a device stream at 13:18:08: 7 transfers of up to 50.
- Route: from the device at Forward over the pole to Back and back again: Forward → NorthForward → North → NorthBack → Back → … → Forward.
- Fees were taken on the way (North and Forward were below 100).
- At 13:21:48 the first transfer charged Back 93.0 → 100; the others took 0. The leftover returned, and the device ended at Blue 271.
- Jim saw the packet reach the node, charge, and return. The HUD showed `Storage: empty, 0 stored +326 in transit`.
- His screenshot showed the C/V line cut off at the right. Fixed by splitting it onto two lines.
- **B:** Jim asked to skip it. The code path is `cancel_device_stream(device_id)`, gated on a `device_stream` row; untested live.
- **Jim's design feedback, for the architect:**
  - As gameplay, shipping from storage has no point for a player right now. Standing under the tunnel defeats "from a distance", the round trip took about 7 minutes, and the keepers already maintain links.
  - Options to consider: ship to a link picked from a list (the server already allows any distance), or a reason for players to maintain links.

### 9.3 Collapse with occupants (pass)

**Setup:**
1. World 8 (0,2,0) had gone Isolated overnight at 11:45:11 UTC, when its link decayed with no keeper. Collapse was due at 23:45.
2. Bot8 shipped Green 540 from device 10 to World 2 North (27).
3. At 13:28:28 UTC: "activate: North(27) on World (0,1,0) is Active, linked to World (0,2,0)". `world_state` was cleared, and Jim saw World 8's sky ring change from pulsing orange to normal.
4. Jim traveled Genesis North → World 2 (13:27:14) and walked to World 2 North.
5. Keepers: QAI, Bot8 and Bot9 (Green), Bot2 (Red) and Bot3 (Blue), plus Bot10 as a spawn.
6. Jim traveled to World 8.

**Fast tuning at 13:44:43 UTC:** decay 600/h Active, isolation 180 s, threshold 60. Other values default.

**Timeline (UTC):**

| Time | Event |
|---|---|
| 13:44:50 | Link 27↔184 at 97.3. Genesis links 93.8–97.9. |
| 13:48:23 | Link at 57.3, below 60. Jim: "it's flashing orange". |
| 13:54:12 | Server: `World (0,2,0) lost its path to Genesis; Isolated, collapses in 180 s`. The client banner read `ISOLATED: no path to Genesis. Collapse in 02:35` at the screenshot. |
| 13:57:12 | Server: `collapse: World (0,2,0): 0 streams and 0 transfers ended (0 packets lost to the penalty); 0 devices moved to Genesis (0 lost); 1 players moved (12 lost from inventories); refunds 0 accepted, 0 overflow lost; 48 sources deleted; 0 links broken`. |
| 13:57:12 | Jim on Genesis, inventory 45 → 33 Blue. Jim: "everything worked perfectly" (message, move, no jump back). |
| 13:58:03 | Default tuning restored. |

**Counts:**
- 1 player moved, 12 packets lost (25 % of 45, rounded).
- 48 sources deleted.
- 0 streams, transfers or devices on the world.
- 0 links broken at collapse: the only link had already broken by decay.

**Genesis held:**
- All six links stayed Active throughout. The lowest was East at **22.8** (13:56:29), then West at 34.5.
- At 600/h the keepers were stretched: Blue and Red stock is small.

**Re-form:**
- Bot5 shipped Green 540 to World 2 North. Fees on the way left it at 99.00.
- Bot6 shipped 20 more.
- 14:08:28: `activate: North(27) … linked to World (0,2,0)` and `world: World (0,2,0) re-formed; Active again (emission resumes)`.
- A minute later World 8 had 48 sources. The client's sky entry for (0,2,0) went from Collapsed to Unlinked (seen from Genesis).

### 9.4 Sky (pass)

- **Isolated:** Jim saw World 8 pulsing orange from World 2 before the re-form.
- **Collapsed:** the client model gave (0,2,0) the state Collapsed after the collapse.
- **Dead ring screenshot** (`img/2026-12-26-m1a-dead-ring.png`): seen from Genesis, World 8 sits exactly behind World 2's disc (same axis) and is hidden. The screenshot camera was placed off-axis at (2700, 4500, 0).
- **Note:** a player on Genesis can't see a collapsed World 8. Players on World 2, or off-axis worlds, can.

### 9.5 Bots (pass)

See the log evidence above.

### 7 Fee cue (pass)

The client's existing trigger (a composition shrinking at a node) fires for the new fee. After a Play restart: 6 halo flashes in about 100 s on Genesis, the last at South (2). The server log shows fees there at the same times:
```
14:03:49 transfer 9734: at South(2)@w1, fee (rate 0.01): Green 1 taken; tunnel 99.67 → 99.87
14:04:13 transfer 9746: at South(2)@w1, fee (rate 0.01): Green 1 taken; tunnel 99.70 → 99.90
```
No change was needed.

## Screenshots

- `.claude/reports/img/2026-12-26-m1a-warning-halo.png`: North halo tinted toward the warning color.
- `.claude/reports/img/2026-12-26-m1a-isolation-countdown.png`: Jim's view on World 8 with the banner (collapse in 02:35) and South at 0, Inactive.
- `.claude/reports/img/2026-12-26-m1a-dead-ring.png`: World 8 as a broken grey ring.
- `.claude/reports/img/2026-12-26-m1a-after-collapse.png`: Jim's view on Genesis right after the collapse.
- **Device ship:** Jim's two screenshots in chat (HUD at V time and in transit). I took no separate device-ship screenshot.

## Notes for the architect

1. **Storage ships as gameplay** (Jim, above).
2. **Fees eat re-forms:** a 540-packet growth ship lost enough to fees to stop at 99.00. Growth ships need about 5–10 % on top, or growth could be exempt from fees.
3. **The fast test strains Blue and Red:** at 600/h, East fell to 22.8 before its keepers caught up. Green dominates the device stock (about 5000 vs 1800 Red and 1300 Blue).
4. **Collapsed worlds behind a nearer world are hidden in the sky** (World 8 behind World 2 from Genesis).
5. **Natural isolation:** the World 2–World 8 link broke overnight with nobody keeping it. Keepers only watch their own world, so off-Genesis links decay unless someone stands there.

## State left behind

- **SpacetimeDB:** running (task `bil0iy0rx`). `tuning` = defaults (set 13:58:03 UTC). `world_state` empty.
- **Links at 14:10 UTC:**

  | Link | Charge |
  |---|---|
  | Genesis North 1 ↔ 28 | 75.0 |
  | Genesis South 2 ↔ 105 | 99.1 |
  | Genesis East 3 ↔ 160 | 98.9 |
  | Genesis West 4 ↔ 55 | 99.2 |
  | Genesis Forward 5 ↔ 136 | 98.2 |
  | Genesis Back 6 ↔ 83 | 70.8 |
  | W2 North 27 ↔ W8 South 184 | 99.8 |

  World 6 Forward (135): 9.7, Charging.
- **Bots:** all stopped except **QAI**, restarted on the new build with `--Keeper=true` (task `bw56cy23r`, log `…/scratchpad/m1a2/qai.log`).
- **Unity:** Play Mode stopped. Scene rebuilt by `SceneBuilder`; console 0 errors.
- **Jim:** `superstringman` on Genesis with 33 Blue; device 6 holds Blue 271.
- **Git:**
  - `.vscode/settings.json` still modified, not committed.
  - Left staged and uncommitted, because the prompt doesn't list them: the architect's `design/m1a-living-world.md` change, and the new `design/m2-cloud-test.md`, `design/visuals-3-player-probe.md` and their prompts.

## Commits

- Code: `730c4ad` "M1a part 2: client for decay, collapse, storage ships; bot fixes". Push: `9f09167..730c4ad  main -> main`.
- Report: this file, in its own commit.

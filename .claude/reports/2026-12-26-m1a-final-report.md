# M1a final: charge menu, axis-color direction names, send what's needed — report

Date: 2026-12-26
Prompt: `.claude/prompts/2026-12-26-m1a-final.md`. Design: `design/m1a-living-world.md` ("Where you can charge from"), `design/plan.md`.

## Summary

- **Checks:** all pass, except **B** (cancel a device send), which Jim asked to skip again. It is still untested live.
- **Local data:** wiped (planned). The roster rejoined with the same identities and was re-registered; the registrations match the pre-wipe list exactly.
- **Host tests:** 63 pass (59 before, 4 new).

## 1. Direction names

Axes are colors: X = R, Y = G, Z = B. Variants list signed axes in R, G, B order, and labels use the real minus sign (U+2212) everywhere: server logs, error messages, HUD, menu, scene object names and bot logs.

| Old | Signs (x, y, z) | New variant | Label |
|---|---|---|---|
| North | (0, 1, 0) | `PlusG` | +G |
| South | (0, -1, 0) | `MinusG` | −G |
| East | (1, 0, 0) | `PlusR` | +R |
| West | (-1, 0, 0) | `MinusR` | −R |
| Forward | (0, 0, 1) | `PlusB` | +B |
| Back | (0, 0, -1) | `MinusB` | −B |
| NorthEast | (1, 1, 0) | `PlusRPlusG` | +R+G |
| NorthWest | (-1, 1, 0) | `MinusRPlusG` | −R+G |
| SouthEast | (1, -1, 0) | `PlusRMinusG` | +R−G |
| SouthWest | (-1, -1, 0) | `MinusRMinusG` | −R−G |
| NorthForward | (0, 1, 1) | `PlusGPlusB` | +G+B |
| NorthBack | (0, 1, -1) | `PlusGMinusB` | +G−B |
| SouthForward | (0, -1, 1) | `MinusGPlusB` | −G+B |
| SouthBack | (0, -1, -1) | `MinusGMinusB` | −G−B |
| EastForward | (1, 0, 1) | `PlusRPlusB` | +R+B |
| EastBack | (1, 0, -1) | `PlusRMinusB` | +R−B |
| WestForward | (-1, 0, 1) | `MinusRPlusB` | −R+B |
| WestBack | (-1, 0, -1) | `MinusRMinusB` | −R−B |
| NorthEastForward | (1, 1, 1) | `PlusRPlusGPlusB` | +R+G+B |
| NorthEastBack | (1, 1, -1) | `PlusRPlusGMinusB` | +R+G−B |
| NorthWestForward | (-1, 1, 1) | `MinusRPlusGPlusB` | −R+G+B |
| NorthWestBack | (-1, 1, -1) | `MinusRPlusGMinusB` | −R+G−B |
| SouthEastForward | (1, -1, 1) | `PlusRMinusGPlusB` | +R−G+B |
| SouthEastBack | (1, -1, -1) | `PlusRMinusGMinusB` | +R−G−B |
| SouthWestForward | (-1, -1, 1) | `MinusRMinusGPlusB` | −R−G+B |
| SouthWestBack | (-1, -1, -1) | `MinusRMinusGMinusB` | −R−G−B |

**Where:**

| Part | Change |
|---|---|
| Server | `Direction` enum (`world.rs`). `Direction::label()` and `impl Display` replace every `{:?}` print (`living.rs`, `transfers.rs`, `travel.rs`, `world.rs`, `sources.rs`). Comments in `packet_path.rs`, `transfer_rules.rs`, `transfers.rs` and `sources.rs` use the labels. |
| Bindings | Regenerated; only `Types/Direction.g.cs` changed in both copies. |
| Client | `DirectionInfo.Signs` parses the variant name; new `DirectionInfo.Label`. Labels used in the HUD, messages, the menu, and spire, ring and circuit GameObject names (`Sphere +G`). The sky has no text. |
| Bots | `BotWorld.Signs`, `Label`, `ParseDirection` (accepts `PlusB`, `+B`, `-B`, `−B`); `TunnelFrequency` and `IsCardinal` work from the signs. `--StorageNear` takes either form. |
| Docs | `CLAUDE.md`: new "Direction names" bullet and the charging rules. `design/m1a-living-world.md`: "World 6 +B". `design/m2-cloud-test.md`, `design/visuals-3-player-probe.md` and `design/plan.md` had no old names, apart from plan.md's description of the rename itself. "North pole" stays where it's informal. |

## 2. Wipe and post-wipe setup

`spacetime publish system --server local --module-path server --delete-data --yes` at 14:19:46 UTC, required by the enum change. QAI was stopped first: its old bindings couldn't decode the new enum.

**Lost** (row counts just before the wipe):

| Table | Rows |
|---|---|
| player | 13 |
| world | 8 |
| spire | 208 |
| tunnel | 208 |
| source | 384 |
| storage_device | 13 |
| inventory | 13 |
| crystal | 13 |

What that means in practice:
- All seven links and every world except Genesis, including the re-formed World 8.
- All devices with their contents: about 4800 Green, 1170 Red and 840 Blue in total; Jim's device 6 held Blue 271.
- All inventories (Jim: 33 Blue) and crystals.
- Bot10's Red crystal: it rejoined with Green, its default by name.
- The `tuning` row (defaults apply when absent).

**Setup:**
1. `init` made the CLI an admin again: `set_environment(Local)` succeeded.
2. `seed_genesis` created Genesis with 26 spires (`plusG`, `minusG`, …) and all tunnels at 0.
3. QAI and Bot1–Bot10 rejoined with their existing token files and got the same identities (prefixes `c200e6f1b0`, `c20094c51f`, …).
4. `register_bot`: QAI → `Qai`, Bot1–Bot10 → `TestSpawn`. The first pass registered QAI as `TestSpawn` (a script compared a name with a trailing carriage return); it was re-registered as `Qai`.
5. A diff of `bot_account` against the pre-wipe list: identical.

Jim rejoined as `superstringman` (new row, Green crystal).

## 3. Charging rules (server)

**`charge_tunnel(spire_id)`:**
- No range check: the tunnel only has to be on the caller's current world.
- The stream carries `charge_send(inventory, …, fee_rates = [], 5)`, the packets the tunnel would take.
- The travel range check stays for `travel`.

**`send_from_storage(…, Tunnel(spire_id))`:**
- The tunnel must be on the device's own world: "A device can only charge tunnels on its own world (ship to a device there first)".
- The stream carries `charge_send(composition, …, fee_rates, device_stream_per_pulse)`; the rest of `composition` stays in the device.
- Fee rates: the route's nodes before the target whose tunnel is Active below 100 (`fee_rate(first_node, false, …)`). Same world, so no crossing.

**"Send what's needed"** (pure, in `transfer_rules.rs`):
- `batch_survivors(b, rates)`: the worst case for one batch, where each node takes ⌈n × rate⌉ (the upper bound of the stochastic rounding).
- `send_with_margin(need, rates, batch)`: the smallest total whose batches still deliver `need` in the worst case. No fee nodes gives `need` itself; `None` if impossible.
- `charge_send(have, freq, active, charge, w3, fee_rates, batch)`: `need` = what `direct_charge` would absorb from `have`. It then takes `send_with_margin(need)` from the eligible packets (growth: own color; maintenance: efficiency > 0), best first, capped by `have`.

**New tests:**
- `margin_without_fee_nodes_is_the_need`
- `margin_covers_worst_case_fees`: 50 → 49 at 0.01, 50 → 48 at 0.01 + 0.02; smallest total; impossible gives None.
- `charge_send_growth_takes_own_color_with_margin`: own color only; exact deficit with no fee nodes; capped by the source; wrong color gives nothing.
- `charge_send_maintenance_best_first_no_complements`: Green first, then Yellow, no Magenta; 20 + 40 for a 10-point deficit; full, white and complement-only give nothing.

`cargo test --target x86_64-pc-windows-msvc`: **63 passed**. `spacetime build`: no warnings.

## 4. Charge menu (client)

![charge menu](img/2026-12-26-charge-menu.png)

**Opening and closing:**
- **C** opens it with the inventory as source; **V** with the player's device.
- The same key or **Esc** closes it.
- The cursor is free while it's open (`CursorLockAllowed`). `CrystalPanel` now writes that flag only when its own state changes, so the two panels don't fight.

**The list:**
- A header names the source's world: `Tunnels on Genesis (0, 0, 0)`.
- One row per tunnel: swatch, signed label, `charge / 100  status`, and either `+x pts (n packets)` (`LivingRules.ExpectedCharge`) or a disabled reason: full, white, nothing to send, wrong color for growth, complement-only, already sending (X / B cancels).
- A device source adds the note "a device send adds a margin for fees on the way". The client can't see the route, so the margin is shown only as a note.

**Send:**
- Inventory: `charge_tunnel`.
- Device: `send_from_storage` offering every eligible stored packet; the server trims it.
- The HUD's Outbound and device stream lines show running sends.
- **X** and **B** cancel. **B** moved to `StorageController`; C and V moved out of `TravelController` and `StorageController`.

**Device → device:** not offered. There is one device per player, so it can't be tested.

**Fixes from Jim's check:**
- Disabled **Send** buttons were blue; they're grey now.
- The buttons **flickered**: all 26 rows were rebuilt every 0.5 s. Rows are now built once per source and world and updated in place.

The HUD tunnel line shows `C (inventory)` points, plus `V (device)` points only when the device is on the current world. Screenshot: `img/2026-12-26-m1a-final-hud.png`, reading `Tunnel +G (Green): 100 / 100, Active / Linked to World (0,1,0)`.

## 5. Checks

1. **Host tests:** 63 pass.
2. **Labels:**
   - Menu (screenshot): `+G`, `−G`, `+R`, … `−G−B`.
   - HUD: `Tunnel +G (Green)`.
   - Server logs: `+G(1)@w1`, `activate: −G(2) on Genesis is Active, linked to World (0,-1,0) (+G(79) linked back)`.
   - Bot logs: `+B(31)@w2`.
   - Scene objects: `Sphere +G`.
3. **With Jim, editor:**
   - **Inventory charge, no proximity:** Jim charged +G from the menu away from the tunnel. Server: `stream: superstringman started charging +G(1)@w1 (charge 12.8) with Green 20`. +G went 12.8 → 16.8.
   - **Device charge while elsewhere:** `device stream: superstringman started device 1 → −G(2)@w1 with Green 59` (14:51:43), routed +G → +R+G → +R → +R−G → −G while Jim stood elsewhere. With −G needing 500, all 59 were needed.
   - **B cancel:** skipped. A 59-packet stream ends in 2 pulses, so B came too late ("Your device isn't shipping"). Jim chose to skip refilling the device.
   - Jim saw the menu working, and reported the flicker and the button look (both fixed).
   - **Jim's question about the bot store streams:** each bot streams into its own device beside it, up to +G and back down. That reads like "storage sending to the node and back" (see notes).
4. **Not listed / refused:**
   - The menu lists only the source's world (screenshot: Genesis only).
   - Bot3 on Genesis, device 6 on Genesis:
     - `--TestShipTo=31` (World 2's +B): `send_from_storage(device 6, Blue 50) failed: A device can only charge tunnels on its own world (ship to a device there first)`.
     - `--TestChargeOther=31`: `charge_tunnel(+B(31)@w2) failed: That tunnel is on another world`.
   - The first try of the latter hit "You are already sending" (Bot3 was still storing); the retry after its stream ended gave the world refusal.
5. **Growth in one ship (normal tuning):**

| Ship | Offered | Sent | Fee nodes at send | Result |
|---|---|---|---|---|
| Bot1, device 3 → +G (16.4, needs 418) | Green 600 | **418** (182 stayed) | none | 100, Active at 14:54:49, linked to World (0,1,0) |
| Bot2, device 5 → +R (0, needs 500) | Red 600 | **500** | none (device under +R) | 100, Active at 14:56:16, linked to World (1,0,0) |
| Bot4, device 2 → −G (17.0, needs 415) | Green 600 | **424** (415 + 9 margin for +G at 99.83, rate 0.01) | +G | fees on the way: 2 at +G, 7 at +R. −G took exactly 415, reached 100 and activated at 15:00:18, linked to World (0,−1,0) |

All three reached 100 without a second ship. Part 2's re-form stopped at 99.00 and needed one.

WebGL: not built (not needed).

## Notes for the architect

1. **The margin is computed when a send starts.** +R was at 100 then (no fee), but had decayed to 99.67 when Bot4's batches passed, and took 7. That ship still reached 100 because +G took only 2 of its 9-packet margin. A long route past links near 100 could fall a few packets short. Options: a small fixed slack, or count Active links at ≥ 99 as fee nodes.
2. **Storing next to your own device** goes up to the node and back down (Jim saw it as "the storage sending to the node and back"). A direct short hop when sender and device share their nearest node would look more natural.
3. **B (cancel a device send)** is still untested live (Jim skipped it twice). Only a large stream (more than about 200 packets) gives time to press it.
4. **Bot10** lost its Red crystal in the wipe and is Green now. Pass `--CrystalColor=Red` on its next first join if Red is wanted.

## State left behind

- **SpacetimeDB:** running (task `bil0iy0rx`). Environment Local; `tuning` row absent (defaults).
- **Worlds:** Genesis, World (0,1,0), World (1,0,0), World (0,−1,0).
- **Links at 100 when formed:** +G ↔ −G(28), +R ↔ −R(56), −G ↔ +G(79).
- **Bots:** only **QAI**, restarted on the final build with `--Keeper=true` (task `b0c7z4958`). Bot1–Bot10 stopped; their rows and devices remain.
- **Jim:** `superstringman` on Genesis, Green crystal, device 1 on Genesis.
- **Unity:** Play Mode stopped; scene rebuilt by `SceneBuilder`; console 0 errors.
- **Git:**
  - `.vscode/settings.json` still modified, not committed.
  - `design/img/disc-glow-reference-1.png` and `-2.png` left staged: they belong to the visuals-3 prompt's commit list.

## Commits

- Code: `1a5752d` "M1a final: charge menu, axis-color direction names, send what's needed". Push: `8a35e33..1a5752d  main -> main`.
- Report: this file, in its own commit.

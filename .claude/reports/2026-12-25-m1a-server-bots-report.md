# M1a part 1 report: server and bots

Prompt: `.claude/prompts/2026-12-25-m1a-server-bots.md`. Design: `design/m1a-living-world.md`.

**Outcome:** checks 1–6 pass. The keeper run held Genesis: all six links stayed Active for 70 minutes, the lowest at 64.2. The fast collapse run took World 8 (0,2,0) from Isolated to Collapsed and back to Active, re-formed by a device ship. Normal tuning is restored. Code commit `36cb592`, pushed.

## Tables and reducers

New tables only; the publish was local and kept all data.

| Table | Access | Purpose |
|---|---|---|
| `tuning` | public, singleton id 0 | `TuningValues`: decay rates, isolation time, collapse penalty, fee rates, `harmonic_w3`, `device_stream_per_pulse`, `keeper_threshold`. No row means `living_rules::Tuning::default()`. |
| `decay_tick` | private, scheduled (`decay_tunnels`) | One repeating row; each run reschedules itself in 60 s and records `last_at`. |
| `world_state` | public | Only non-Active worlds: `Isolated` (with `isolated_at`, `collapse_at`) or `Collapsed`. No row means Active. |
| `collapse_timer` | private, scheduled (`collapse_due`) | One-shot per isolated world; stale-checked against `collapse_at`. |
| `device_stream` | public | One per device: target (`DeviceTarget::Device` or `Tunnel`), remaining, totals, created_at. |

| Reducer | Gate | Notes |
|---|---|---|
| `set_tuning(values)` | admin and `Local`/`Test` only (`admin::require_admin_in_test_env`) | Validates (`living_rules::validate`). The CLI spells the field `harmonic_w_3`. |
| `send_from_storage(device_id, composition, target)` | `admin::require_may_act` (M0 gate) | Own device only; reserves as player sends do. |
| `cancel_device_stream(device_id)` | ungated, like `cancel_stream` | Returns the rest to the device. |
| `decay_tunnels`, `collapse_due` | scheduled, private | A bad item is logged and skipped. |

## Pure rules and their tests

59 host tests pass (46 before; 13 new or reworked).

| Rule | Function | Tests |
|---|---|---|
| Harmonic efficiency | `wave::efficiency(packet, tunnel, w3)` | `harmonics_pure_distance` (1 / 0.75 / 0.25 / 0, white 0), `harmonics_w3_makes_primaries_resonate` |
| Stochastic rounding | `transfer_rules::stochastic_round` | `stochastic_rounding_has_the_right_mean` |
| Fee rate | `transfer_rules::fee_rate` | `fee_rate_by_position_and_crossing` |
| Network fee | `transfer_rules::network_fee` | `fee_only_on_active_links_below_100`, `fee_best_efficiency_first_and_complements_pass_free`, `fee_stops_when_the_deficit_is_covered` |
| Direct charge | `transfer_rules::direct_charge` | `growth_takes_matching_only`, `growth_is_limited_by_need_and_caps_at_100`, `growth_white_takes_nothing_and_can_empty_a_transfer` (renamed from the old fee tests), `maintenance_charge_takes_any_non_complement` |
| Decay | `living_rules::decay_step` | `decay_by_elapsed_time` |
| Reachability | `living_rules::reachable` | `reachability_from_genesis` |
| Collapse penalty | `living_rules::apply_penalty` (kept = ⌊n × (1 − p)⌋) | `penalty_rounds_to_the_owners_loss` |
| Refund fit | `living_rules::fit_device`, `fit_inventory` | `refunds_are_capped` |
| Tuning defaults | `living_rules::Tuning::default`, `validate` | `defaults_validate` |

## Shared-charge helper

`world::set_charge(ctx, spire_id, charge, status)` is the only writer of a tunnel's charge; it writes the linked partner too (`world::partner_of`). Callers:
- `world::activate_tunnel`: sets 100 on both sides when a link forms.
- `transfers::absorb_at`: every fee and direct charge.
- `living::decay_tunnels`: once per link (the pair is visited once) and per Charging tunnel.
- `world::break_link`: unlinks both sides at 0, Inactive. Callers are `decay_tunnels` at 0 and `living::collapse`.

Seen live: South (2) and its partner (105) both went 29.2 → 100 together. The W2–W8 pair (27/184) decayed and broke together.

## Fee and charging logs

**Check 2, the fee at a link below 100** (transfer 5277, QAI device 13 → South, Green 24):
```
01:22:18 device 13 emitted transfer 5277 (#8, Green 24) → South(2)@w1, route North(1) → NorthEast(7) → East(3) → SouthEast(9) → South(2) → … → North(1)
01:22:23 at North(1)@w1, fee (rate 0.01): Green 1 taken; tunnel 29.99 → 30.19 (Active); Green 23 continues
01:23:18 at NorthEast(7)@w1, fee (rate 0.02): 0 taken; tunnel 0.00 (Inactive)
```
- Rate 0.01 at the first node; a quota of 0.24 (or 0.5 for 50-packet batches) is rounded at random. One packet is +0.2 points (efficiency 1, 5 per point).
- Inactive and non-Active tunnels take nothing.
- Over the keeper run, fees took 176 packets across Genesis's links.
- Complements can't meet between Active primary links (Green, Red and Blue are 120° apart), so "complements pass free" is covered by unit tests only.

**Check 3, direct charging:**
- (a) Growth refuses a wrong color: `send_from_storage(device 1, Green 20)` to World 6 Forward (135, Blue, Charging) failed with "A tunnel that isn't Active takes its own color only."
- (b) Maintenance takes a neighbor color at its efficiency. Transfer 5262 (Green 40 → East, Red, Active):
  ```
  at North(1)@w1, fee (rate 0.01): 0 taken; tunnel 99.73 (Active)
  at East(3)@w1, direct charge: Green 4 taken; tunnel 99.80 → 100.00 (Active); Green 36 continues
  ```
  Transfer 5261: Green 16 → +0.8 (16 × 0.25 / 5). The 36 leftover came back: device 1 went 1000 − 16 − 40 + 36 = 980.
- Player `charge_tunnel` uses the same `direct_charge` (QAI's keeper charges below).

**Check 4, a full device ships to a link** (Bot10, device 12 full at 1000 Red):
```
02:48:05 send_from_storage: Bot10 started device 12 → West(4)@w1 with Red 185
02:48:06–12 emitted transfers 6856–6860 (Red 50, 50, 50, 35), route East(3) → NorthEast(7) → North(1) → NorthWest(8) → West(4) → back
02:48:12 device 12 → West(4)@w1 finished after 4 transfers (185 of 185 sent)
02:51:38 transfer 6856 at West(4)@w1, direct charge: Red 48 taken; tunnel 64.36 → 73.96
02:51:48 transfer 6860 at West(4)@w1, direct charge: Red 35 taken; tunnel 93.16 → 100.00
```
The 2–3 packets missing per transfer went as fees at North (rate 0.02 at a later node). Earlier, device 12 → East (Red 73): "returned Red 5 to device 12".

## Collapse run (check 5)

Run with Jim's OK, without traveling a player there.

- **Setup:** keepers QAI, Bot1, Bot2, Bot3, Bot7 and Bot10 (`--Keeper=true`) raised Genesis's links to about 100 first. Bot6, on World 2, stayed off. Keepers only target links on their own world, so nothing fed the W2–W8 link.
- **Tuning:** `set_tuning`: Active decay 300/h, isolation 120 s, rest default.

| UTC | Event |
|---|---|
| 01:32:07 | `set_tuning` to the fast values. Link 27 ↔ 184 at 27.5. |
| 01:33–01:36 | Link falls 5 points a minute: 17.5, 12.5, 7.5, 2.5. Genesis links fall from about 90 to 75. |
| 01:37:09 | `decay: link South(184)@w8 ↔ North(27)@w2 broke at 0`; `World (0,2,0) lost its path to Genesis; Isolated, collapses in 120 s` |
| 01:39:09 | `collapse: World (0,2,0): 0 streams and 0 transfers ended (0 packets lost to the penalty); 0 devices moved to Genesis (0 lost); 0 players moved (0 lost from inventories); refunds 0 accepted, 0 overflow lost; 48 sources deleted; 0 links broken` |
| 01:41:23 | `set_tuning` back to the defaults (shown in the `tuning` row). |
| 01:41:35 | Bot4 `--TestShipTo=27 --TestShipCount=600`: device 4 → North(27)@w2, Green 600. Route Genesis North → crossing → W2 South → SouthEast → East → NorthEast → North. |
| 01:45:28–38 | Growth charges: 55.2 → … → 92.2 → 100.0 (Green 45, 47, 47, 46, 39 taken) |
| 01:45:38 | `activate: North(27) on World (0,1,0) is Active, linked to World (0,2,0) (South(184) linked back)`; `World (0,2,0) re-formed; Active again (emission resumes)` |
| 01:47:20 | `world_state` empty; World 8 has 48 fresh sources. |

**Counts:**
- moved, refunded and lost were all 0, because nothing stood on World 8. The device and player moves, penalties and refunds have unit tests for their rules only, not a live run.
- 48 sources deleted.
- "0 links broken" is right: the only link had already broken.
- While Collapsed, `emit_for_circuit` skipped World 8 (0 sources there from 01:39 until re-forming).

## Keeper run (check 6)

- **Tuning:** normal (defaults).
- **Bots:** QAI with `--Keeper`; four roster spawns in their normal loop: Bot2 (Red), Bot3 (Blue), Bot5 (Green), Bot10 (Red).
- **Duration:** 70 min, 01:48:42 → 02:58:45 UTC.
- **Bot10 restart:** Bot10 was restarted at about 01:59 with `--CrystalColor=Red` (see the pre-existing bug below).

Genesis link charges (all Active throughout):

| UTC | North 1 (G) | South 2 (G) | East 3 (R) | West 4 (R) | Forward 5 (B) | Back 6 (B) |
|---|---|---|---|---|---|---|
| 01:48:42 | 99.8 | 99.2 | 90.7 | 70.5 | 74.3 | 72.6 |
| 01:58:43 | 99.3 | 97.9 | 90.2 | 70.0 | 73.0 | 71.9 |
| 02:08:43 | 99.3 | 97.9 | 90.1 | 68.3 | 71.4 | 70.5 |
| 02:18:43 | 99.7 | 99.0 | 89.6 | 68.3 | 69.7 | 70.4 |
| 02:28:43 | 99.3 | 99.9 | 88.4 | 67.4 | 68.6 | 68.9 |
| 02:38:44 | 99.7 | 98.9 | 87.1 | 65.7 | 67.0 | 68.5 |
| 02:48:44 | 99.8 | 99.2 | 100.0 | 64.9 | 65.5 | 67.0 |
| 02:58:45 | 99.3 | 97.5 | 98.4 | 100.0 | 64.2 | 99.3 |

Device fill (landed + reserved), start → end:

| Device | Owner | Start | End |
|---|---|---|---|
| 2 | Bot2 | 0 | 994 + 6 |
| 3 | Bot3 | 0 | 916 + 78 |
| 5 | Bot5 | 852 + 147 | 988 + 12 |
| 12 | Bot10 | 0 | 1000 |
| 13 | QAI | 0 | 995 + 5 |
| 4 | Bot4 (idle) | 400 + 53 | 452 |
| 1, 9 | Bot1, Bot7 (idle) | 0 | 0 |
| 6, 7, 8, 10, 11 | not running | 328, 22, 1000, 1000, 1000 | unchanged |

QAI's time split, in-run 10-minute windows (from its log):

| Window end (UTC) | Mining | Storing | Charging | Idle |
|---|---|---|---|---|
| 02:02 | 74 % | 26 % | 0 % | 0 % |
| 02:12 | 70 % | 30 % | 0 % | 0 % |
| 02:22 | 44 % | 56 % | 0 % | 0 % |
| 02:32 | 88 % | 12 % | 0 % | 0 % |
| 02:42 | 56 % | 44 % | 0 % | 0 % |
| 02:52 | 53 % | 47 % | 0 % | 0 % |
| **Average** | **64 %** | **36 %** | **0 %** | **0 %** |

During the earlier fast and refill phase (01:22–01:52), QAI charged 17 %, 5 % and 0 % of its windows, mostly from its device.

**Upkeep, observed versus the design's 900 packets/h:**
- During the run the Genesis links absorbed 485 packets for 85.5 charge points: about **416 packets/h** for 73 points/h. Decay is 6 × 10 = 60 points/h, and the links ended higher than they started.
- Of the 485, fees took 176 and direct charges 309.
- Nearly all of it was charged at efficiency 1, because each spawn fed the links of its own color: 60 points/h × 5 = 300 packets/h is the floor.
- The design's 900/h is QAI alone with one crystal (Green) paying all six links: 2 Green links × 50 + 4 others × 200 at 0.25 = 900. That case wasn't run, because the spawns did the work. It still matches the arithmetic.
- QAI never charged in the run: no link went below the keeper threshold (60), whose lowest point was 64.2.

## Out of balance, for the architect

1. **Unattended decay.** With no bots running, every link lost 70 points in about 7 hours (100 → about 29 from 18:16 to 01:21 UTC). Every link on the local database would break about 10 h after the last keeper stops. The design intends this, but it means a local server can't be left alone overnight without QAI.
2. **The keeper takes the lowest link first, at any efficiency.**
   - In the fast phase, keepers Bot1 and Bot7 shipped their whole devices (980 Green, 1000 Blue) to West (Red) at 0.25, and Bot2 shipped 1000 Red to Forward (Blue). Each wiped out about 1000 packets for about 50 points; the same packets at efficiency 1 would buy 200.
   - Inventory-first keepers also charged the Green link South with Red and Blue (0.25).
   - This follows design §8 (lowest link first), but a "best points per packet among links below the threshold" rule would cost about a quarter as much.
3. **Spawns top up nearly full links with small low-efficiency ships**, e.g. Bot2: Red 9 to North (99.7, efficiency 0.25). These are harmless but noisy; a minimum deficit before shipping would cut them.
4. **Fee level.** Fees took 176 packets in 70 min, about 36 % of the upkeep. That's because every spawn ship crosses 2–4 Active nodes below 100. At rate 0.01–0.02 the per-transfer cost is small (0–2 packets), but most routes pass North.
5. **Bug from before M1a (bots):** `Miner` takes its crystal from the config default (Bot10 defaults to Green), not from the server row (Bot10 holds Red). The bot then targets Green sources and fails `start_mining` (48 times in 10 min). Workaround: pass `--CrystalColor` matching the server. The fix is to take the crystal from the server rows the bot already reads (it logs "Crystal: Red"). Not changed here, because it's outside M1a.

## Notes for the client part

- **Decay:** each link's charge falls continuously, but the stored value only changes once a minute (`decay_tick`). Show the ring brightness by charge and, under the keeper threshold (`tuning.keeper_threshold`), a warning tint.
- **Isolation:** `world_state` rows with `Isolated` carry `collapse_at`. Show a countdown on the world's sky ring and HUD, and on the planet itself for players there.
- **Collapse:** `Collapsed` worlds have no sources and all tunnels at 0, Inactive. The sky ring should look dead (grey, broken). Players and devices on a collapsing world jump to Genesis spawn: handle the player row's world change like travel.
- **Re-form:** the `world_state` row is deleted and sources appear again.
- **Device streams:**
  - `device_stream` rows (owner, target, remaining, emitted).
  - A HUD line for the player's own device ("Shipping N of M to <tunnel>") and a cancel key (`cancel_device_stream`).
  - Charge transfers from a device go there and back; draw the return leg like a charge return.
- **Fees:** the fee step changes the transfer's composition at nodes. The visuals pass's size by count already shows the shrink; a small flash at the node when the fee is greater than 0 would show the tax.
- **Efficiency:** for a direct charge, show the expected points: packets × efficiency / 5.

## State left behind

- **SpacetimeDB:** running (background task `bil0iy0rx`). `tuning` row = the defaults (set explicitly at 01:41:23). `world_state` empty.
- **Links at 02:59 UTC:**

  | Link | Charge |
  |---|---|
  | Genesis North 1 ↔ 28 | 99.1 |
  | Genesis South 2 ↔ 105 | 99.8 |
  | Genesis East 3 ↔ 160 | 98.2 |
  | Genesis West 4 ↔ 55 | 99.8 |
  | Genesis Forward 5 ↔ 136 | 64.1 |
  | Genesis Back 6 ↔ 83 | 99.6 |
  | W2 North 27 ↔ W8 South 184 | 87.7 |

  World 6 Forward (135): 20.9, Charging.
- **Devices:** 1, 2, 3, 9 and 12 were emptied and refilled by the runs. Device 1 is empty: its 980 Green went to West and East at 0.25 in the fast phase.
- **Bots:** all stopped except **QAI, left running with `--Keeper=true`** (background task `bx0qlr1p5`, logging to `…/scratchpad/m1a/qai.log`).
- **Other online:** `superstringman` (the editor's player on World (0,0,1)).
- **Git:** `.vscode/settings.json` is still modified and not committed. Jim's staged change to `design/plan.md` is still staged, not committed.

## State right after publish (step 7)

- **Tables:** only the new tables appeared (`collapse_timer`, `decay_tick`, `device_stream`, `tuning`, `world_state`); no wipe. `decay_tick` was created at 18:16:07 UTC. `tuning` and `world_state` were empty.
- **Links:** all at 100: Genesis 1–6 to worlds 2, 5, 7, 3, 6, 4, with backs 28, 105, 160, 55, 136, 83. W2 North 27 ↔ W8 South 184 at 100.
- **World 6 Forward (135):** 29.6, Charging.
- **World 8:** Active with its sources.

## Commits

- Code: `36cb592` "M1a part 1: decay, collapse, maintenance fee, storage sender". Push: `0f26bbc..36cb592  main -> main`.
- Report: this file, in its own commit.

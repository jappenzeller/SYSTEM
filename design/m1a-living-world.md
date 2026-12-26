# M1a Living world: storage as sender, decay, collapse, maintenance fee — design

Date: 2026-12-25. Status: decisions from Jim (2026-12-25) plus defaults for the rest; Jim may change any default.
Plan: `design/plan.md` (M1a). Runs after M0 is committed.

## Why

Every sink today is finite (a tunnel takes 500 packets, a world opens once), and storage can't send. So energy piles up in storage and the loop stalls. M1a adds an exit from storage and one ongoing sink (decay), and turns the network fee into maintenance paid by traffic.

Energy flow after M1a: sources → mining → inventory/storage → (fee or direct charging) → tunnel charge → decay.

## Decisions (Jim)

- Tunnels decay. Charging tunnels decay too, slowly.
- A fully collapsed link kills the branch beyond it. Players with holdings there get a refund with a penalty.
- Metric: **QAI alone keeps Genesis's links alive.** Players grow the network.
- The fee is never burned: it charges the node's tunnel. Every node takes a small fee, the first one too.
- **Fee charge only maintains** (Active tunnels). Growth to a new world needs direct charging with the matching color.
- **Color harmonics** set the efficiency of fee packets and of off-color direct charging.
- Complements skip the fee at a node (for now).
- Direct charging of an Active tunnel accepts any color at its harmonic efficiency.
- Construction comes after M3; several crystals with a switch cooldown come with it (not needed for M1a, see "QAI").

## 1. Color harmonics

Let $\Delta$ be the circular difference between a packet's hue angle and the tunnel's hue angle, in $[0, \pi]$.

$$
e(\Delta) = w_1\,\frac{1+\cos\Delta}{2} + w_3\,\frac{1+\cos 3\Delta}{2}
$$

where $e$ is the efficiency in $[0,1]$ and $w_1 + w_3 = 1$. Start with $w_3 = 0$ (pure distance: same color 1, neighbor 0.75, two steps 0.25, complement 0). $w_3$ is a tunable; raising it makes the three primaries resonate with each other and the three secondaries with each other.

One pure function in `wave.rs` (or a new `harmonics.rs`), host-tested. White tunnels (vertex) have no hue: efficiency 0 for every color until mixing (M1b).

## 2. Links, charge and decay

**One charge per link.** An Active link is two tunnel rows (one on each world). They hold the **same charge**: every change writes both rows. Either end can feed it; decay applies once. (No schema change.)

**Decay**, per hour, applied on a schedule (one-shot every 60 s, self-rescheduling, like the stream pulse):

| Tunnel state | Default rate | Full to empty |
|---|---|---|
| Active (link) | 10 points/h | 10 h |
| Charging or Inactive with charge > 0 | 1 point/h | 100 h |

**At 0, a link breaks:** both rows become Inactive, charge 0, `connected_world_id` cleared. Re-forming it is growth: direct charging with the matching color to 100, as today.

### The QAI target, in numbers

Upkeep the core needs:

$$
U = p\,N\,\delta
$$

where $U$ is packets per hour, $p = 5$ packets per charge point, $N$ the number of Active links, and $\delta$ the decay rate in points per hour. Genesis has $N = 6$ links. With $\delta = 10$, $U = 300$ packets per hour at efficiency 1. QAI mining one color (say Green) maintains the Green axis at $e = 1$ and the Red and Blue axes at $e = 0.25$, so its real cost is

$$
U_{\text{QAI}} = p\,\delta\left(2 + \frac{4}{0.25}\right) = 5 \cdot 10 \cdot 18 = 900
$$

packets per hour: 2 Green links at full efficiency, 4 others at a quarter. Mining tops out at 1800 per hour. So QAI with one crystal can hold the core at about half its mining time. That's the intended margin; M3 tunes it. (With several crystals later, the cost drops toward 300.)

## 3. The fee: maintenance paid by traffic

At each node a transfer reaches (route spheres; not the start or the end):

1. The node's tunnel must be **Active and below 100**. Otherwise no fee.
2. **Rate:** $a_1$ at the first node, $a$ at each later node, plus $b$ when the transfer has just crossed into another world. Defaults: $a_1 = 0.01$, $a = 0.02$, $b = 0.05$.
3. **Quota:** quota $= n \times$ rate, where $n$ is the packets in the transfer. Rounded stochastically with `ctx.rng()` (so a 5-packet stream pays the right fee on average), never above $n$.
4. **Take** up to the quota, best efficiency first, skipping complements ($e = 0$), and stop when the tunnel's deficit is covered. Each packet adds

$$
\Delta c = \frac{e(\Delta)}{p}
$$

charge points (capped at 100), written to both rows of the link.

Still the one function `network_fee`, now with the rate, quota and harmonics. Fee demand follows decay: when traffic is more than upkeep needs, travel is free.

## 4. Direct charging

`charge_tunnel` stays, with the rule split by the tunnel's state:

- **Charging or Inactive (growth):** matching color only, as today. Reaching 100 activates (cardinal only) and creates or re-forms the neighbor.
- **Active (maintenance):** any color except complements, at $e(\Delta)/p$ points per packet, up to 100. The player picks what to send (or all of the inventory); what isn't needed returns.

### Where you can charge from (Jim, 2026-12-26)

No proximity. A player can charge any tunnel on a world where they stand or have a storage device, picked from a menu. Inventory charges tunnels on the player's current world; a device charges tunnels on its own world. To charge a far world: ship to a device there, then tell that device to charge.

## 5. Storage as a sender

New reducer `send_from_storage(device_id, composition, target)` with target either another storage device **of the same owner** (trade comes in M5) or a tunnel (charge, by the rules above).

- Owner only; the owner can be anywhere (no proximity) for now.
- Large amounts: a device stream emits up to $S_d = 50$ packets per 2 s pulse (players: 5). One device stream per device; cancel like a player stream.
- Same routing, path, pulses and fee as player transfers; the sender waypoint is the device.
- New table `device_stream` (a new table, per the migration rule).

Removes the stall: full storage can feed tunnels, and QAI can stockpile one color and ship it later.

## 6. Isolation and collapse

After any link breaks, the server recomputes which worlds still have a path of Active links to Genesis (BFS; small graph).

- A world with no path becomes **Isolated**, with a countdown (default 12 h; tunable).
- If a path returns before the countdown ends (a link re-forms), it goes back to **Active**.
- At the end of the countdown it **collapses**.

New table `world_state(world_id, state, isolated_at, collapse_at)`. A missing row means Active. Genesis is never Isolated.

### Collapse (one reducer, one place)

- **Storage devices** on the world move to Genesis (spread near the north pole like new players), keeping their contents minus the penalty (default 25 %, per color, rounded down to the owner's loss). Reservations are dropped.
- **Players** on the world are moved to Genesis's arrival point; their inventory loses the same penalty. Mining sessions end.
- **Transfers** whose remaining route touches the world: cancelled; their packets refund with the penalty to the owner's device (capped by capacity; overflow lost) or, with no device, to the inventory (capped; overflow lost). Streams to devices there are stopped and refunded the same way.
- **Sources** on the world are deleted (the delete path from slice 3b).
- **Tunnels** on the world reset to Inactive, charge 0, unlinked; the other ends of its links were already broken.
- The **world row stays** (persistent world): `world_state` = Collapsed. Its coordinates stay taken. Re-forming a link into it later reactivates the same world id: state Active, sources reseeded.
- Log counts of everything moved, refunded and lost.

Isolation and collapse are per world, so a branch dies as a whole: every world cut off by the break gets the same countdown.

## 7. Tuning table

New public singleton `tuning` with the defaults above: decay rates, isolation time, penalty, fee rates $a_1$, $a$, $b$, harmonic weight $w_3$, device stream rate $S_d$. Admin-only `set_tuning`, allowed only when the environment is `Local` or `Test` (production tuning changes go through a publish). This lets tests run fast (for example decay at 600 points/h and isolation at 2 min) without editing world data, and gives M3 one place to change.

## 8. Bots

- **Keeper loop** (QAI, and any spawn with `--Keeper`): on its world, if an Active link is below a threshold (default 60), charge it, from inventory first and then by `send_from_storage`; prefer the lowest link. Otherwise mine, and store when full. When storage is near full, ship to the lowest link even above the threshold.
- Spawns keep their current loop otherwise (mine, store, send), now with `send_from_storage` when the device is full: ship to the nearest Active link below 100, or to a Charging tunnel of their color (growth).
- No travel logic in M1a; QAI stays on Genesis.

## 9. Client (part 2, written after the server report)

- Halo brightness already follows charge; add a decay cue when a link falls below the keeper threshold.
- Isolated worlds: HUD countdown when you're on one; in the sky, isolated worlds pulse a warning color.
- Collapse: a message and the move to Genesis.
- Storage send UI (from the device's panel or a key) and its stream line on the HUD.
- Show the fee taken at a node (the halo flash from visuals pass 1 already does this).

## Migration

New tables only (`device_stream`, `world_state`, `tuning`, schedule tables). Existing Active links already have both ends at 100. World 6 +B (Charging 29.6) starts decaying at 1 point/h. World 8 (0,2,0) hangs off World 2 by one link and will collapse unless someone keeps the (0,1,0)–(0,2,0) link up: expected, and the first live test of collapse.

## Exit check (M1a, from the plan)

- In the test environment, QAI plus 4 test spawns run 24 h unattended; no device stays full for more than an agreed time (default 2 h); Genesis's six links stay Active the whole time.
- Neglected links decay; a fast-tuned run shows isolation, countdown and collapse with the refund and penalty, and a re-formed link reactivating a collapsed world.

## Open (defaults chosen; say if you want them changed)

- Link charge shared by both ends (chosen) vs. each end separate.
- Decay 10/h Active, 1/h Charging; isolation 12 h; penalty 25 %.
- Fee rates 1 % / 2 % / +5 % per world crossing.
- Storage sends to own devices and tunnels only; owner can send from anywhere.
- Device stream 50 packets per pulse.
- Collapsed worlds keep their row and coordinates; re-forming reuses them.

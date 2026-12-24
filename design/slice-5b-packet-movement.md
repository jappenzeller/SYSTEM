# Slice 5b: packet movement — path, pulses, pooling, streams — design

Date: 2026-12-24. Status: settled 2026-12-24 (defaults taken as confirmed; Jim can override before the prompt runs).

Builds on `design/slice-5-tunnels-worlds-travel.md` (network transfers, fee, routing). Vision (Jim): glowing streams of colorful discs, inspired by the discs in Tron. Detailed visuals come later; this pass gets the movement right.

## Decisions (Jim, 2026-12-24)

1. **One path shape for every transfer packet:** straight up from the start to node height (radius 310), along a great-circle arc at node height through each node on the route, then straight down to the end. Mining flights are not affected: they stay a direct line from source to player.
2. **Pulses:** a 2 s pulse and a 10 s pulse on one shared clock (multiples, so they line up). Packets wait at a node until the next outbound pulse.
3. **Pooling:** transfers leaving the same node toward the same next node at the same pulse travel as one combined packet carrying every color group. Where their next nodes differ, the packet splits.
4. **Volume:** players send small amounts as a **stream**: any amount can be sent, but only a few packets leave per pulse. Storage and nodes move large amounts.

## Defaults

- Player stream rate: **5 packets per 2 s pulse** (300 packets take 2 minutes to leave).
- Nodes: no volume limit.
- Storage as a sender (shipping out of storage at a large rate): **later pass**.
- Ring: a **halo around the node at the same height** (310), node radius 3, halo radius 6 (client-only).
- Fee inside a combined packet: transfers are taxed one by one in **send order**.
- One active stream per player; a stream can be cancelled (the rest returns to the inventory).

## Path and timing

A transfer's waypoints stay as now: start, each node on the route, end (worlds per waypoint). The rise and drop points are derived, not stored.

Leg lengths, all at 5 units/s:

- **First leg (start → first node):** rise from the start radius to 310, then the arc at 310 from above the start to the node.
- **Node → node, same world:** the arc at 310.
- **Node → linked node on another world (crossing):** fixed 5000 ms, as now.
- **Last leg (last node → end):** the arc at 310 to above the end, then the drop to the end radius.

$$
\ell_{\text{arc}} = r_n\,\theta
$$

where $r_n = 310$ is node height and $\theta$ is the angle in radians between the two points' directions from the world's center. A vertical part is the difference in radius (9 for players and devices at 301).

Route choice (shortest path) uses these arc-based leg lengths, so the chosen route matches what players see.

### Pulse rule

On one clock (milliseconds since the Unix epoch):

- A packet **leaves its sender** (player) at a 2 s pulse.
- A packet **leaves a node toward another node** (same world or crossing) at the next 10 s pulse at or after it arrived.
- A packet **leaves its last node toward the end** (device, or the player for a charge's return) at the next 2 s pulse at or after it arrived.

The whole timeline is still computed when the transfer is created: for each leg, departure = next pulse of that leg's kind, arrival = departure + leg time. `arrival_times` keeps its meaning (arrival at each waypoint). Clients get each departure as arrival of the next waypoint minus that leg's time, so no pulse rule has to be mirrored on the client; only the leg-time geometry is.

### Pooling

Not stored. A combined packet is the set of transfers with the same world, the same node, the same next node and the same departure time. The server keeps every transfer as its own row with its own sender, destination, composition and fee. This is what avoids the old merge bug (merged rows kept only the first destination).

Fees: at a node, transfers arriving there are taxed one by one in send order (transfer id).

## Streams

- `send_to_storage(composition)` and `charge_tunnel(spire_id)` now start a **stream** instead of one transfer.
- At start: the packets leave the inventory into the stream (shown as "outbound"); for storage, the device's capacity is reserved for the whole amount.
- Every 2 s pulse: the stream emits up to 5 packets (taken from its remaining composition in a fixed color order) as one network transfer from the player's **current** position and world, with a route computed at that moment.
- If no route exists at a pulse (e.g. the player traveled and no Active tunnel path leads to the device), the stream stops and the rest returns to the inventory (and the reservation is released).
- `cancel_stream()`: same as above, on request.
- The stream ends when it is empty.
- Server: one `outbound_stream` row per player (owner primary key), one repeating 2 s schedule driving all streams (aligned to the 2 s grid). New tables only (2.19 can't add list columns).

Effect on charge: each emitted transfer goes up to the node, is taxed, and returns its leftovers down to the player on the next 2 s pulse after arrival.

## Visuals (this pass, minimal)

- Draw each transfer along the rise / arc / wait / arc / drop path from the stored waypoints and times.
- Pooled transfers draw as **one** disc with one ring per color (the existing disc), at the shared position; it splits into separate discs where next nodes differ.
- A packet waiting at a node sits at the node until its departure.
- Halo ring at the node (radius 6 around a node of radius 3), color and charge brightness as now; Active halos pulse.
- HUD: "outbound" count for the local stream; C and T start streams; a key (X) cancels.

## Bots

- Use streams (the bot loop is otherwise unchanged).
- A test with two bots whose routes share a node, to show pooling.

## Acceptance check (draft)

1. Publish without wiping: only new tables; earlier rows unchanged.
2. Unit tests: leg lengths (rise + arc, arc, arc + drop) at 5 u/s; pulse snapping for each leg kind; a full timeline with waits; stream emission of 5 per pulse in color order; arc-based routes.
3. A bot sends 300: 60 transfers of 5 over about 2 minutes; each leaves on a 2 s pulse, waits at the node until a 10 s or 2 s pulse as the rule says, and lands; the device ends with 300 minus fees; reserved returns to 0.
4. Pooling: two bots streaming through a shared node: some of their transfers leave that node at the same instant toward the same next node; where routes differ, they leave toward different nodes.
5. Cancel: the remaining packets return to the inventory and the reservation is released.
6. Charge stream: emitted packets taxed at the node, leftovers returned.
7. Client (editor, then WebGL): streams of discs following rise / arc / wait / arc / drop; pooled packets as one combined disc that splits; halo rings at nodes.

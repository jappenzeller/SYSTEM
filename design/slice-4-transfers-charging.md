# Slice 4: storage, transfers, routing, tunnel charging — design

Date: 2026-12-23. Status: settled 2026-12-23. Goal (Jim): get the basic play loop working for bots, then fill in details.

Reference: `spec/04-inventory-transfers-routing-charging.md`, `spec/90-fixes-and-pitfalls.md` (§4, §9.6, §9.9, §9.13–9.17), `design/slice-3b-mining.md` (inventory, reservation, scheduling).

## Goal

A player places a storage device and sends packets from the inventory to it. Packets travel through the distribution spheres on the way. Each sphere they reach charges its tunnel, but only with packets of the tunnel's color. Bots get their full loop back: mine, store, mine. Tunnel activation and travel are slice 5.

## Decisions (Jim, 2026-12-23)

1. **Whole trip planned up front.** One row per transfer, with the route and every leg's times computed at the start. One scheduled event per sphere arrival (charging) and one at delivery. Deleted on delivery. No batching, no merging, no global pulses.
2. **Only matching colors charge a tunnel.** A packet charges a tunnel only if its frequency is the same mode as the tunnel's color. Other packets pass through without charging.

Proposed and not objected to: routing computed per transfer from that world's spires (no cached table); one storage device per player, placed by the server at the player's position; capacity reserved at send; deposits only (no withdrawal yet); bots run mine → store → mine.

## Tunnel colors as frequencies

| Tunnel class | Color | Frequency (hue angle) |
|---|---|---|
| Cardinal X (East, West) | Red | 0 |
| Edge XY (NorthEast …) | Yellow | π/3 |
| Cardinal Y (North, South) | Green | 2π/3 |
| Edge YZ (NorthForward …) | Cyan | π |
| Cardinal Z (Forward, Back) | Blue | 4π/3 |
| Edge XZ (EastForward …) | Magenta | 5π/3 |
| Vertex (8) | White | none — **white tunnels don't charge yet** (decided with mixing later) |

Matching uses the one wave helper (`same_mode`, 0.01 rad).

What can charge what today: circuits emit Green, Red and Blue as primaries; North/South circuits also emit Red, Blue and Magenta as secondaries, East/West emit Green, Blue and Cyan, Forward/Back emit Green, Red and Yellow. So every edge color exists, but only as a secondary, which dissipation drains first (3a decision). Charging an edge tunnel needs fresh sources or, later, mixing.

## Server

### Tables

`storage_device` (public)

| Field | Type | Notes |
|---|---|---|
| `device_id` | u64 | primary key, auto-inc |
| `owner` | Identity | unique: one per player |
| `world_id` | u32 | indexed |
| `position` | Vec3 | the player's position when placed (radius 301) |
| `composition` | Vec<WaveSample> | normalized, landed packets |
| `reserved` | Vec<WaveSample> | packets in transit to it, normalized |
| `capacity_per_color` | u32 | 1000 |
| `created_at` | Timestamp | |

`transfer` (public)

| Field | Type | Notes |
|---|---|---|
| `transfer_id` | u64 | primary key, auto-inc |
| `owner` | Identity | indexed |
| `device_id` | u64 | destination |
| `world_id` | u32 | |
| `composition` | Vec<WaveSample> | what it carries |
| `route` | Vec<u32> | spire ids, in order (at least one) |
| `waypoints` | Vec<Vec3> | start (player position), each sphere position, the device position |
| `arrival_times` | Vec<Timestamp> | one per waypoint; the first is the start time |
| `next_waypoint` | u32 | index of the next waypoint to be reached |

Schedule (private): `transfer_step` one-shot at the next waypoint's arrival time, with `transfer_id`. Each step schedules the following one.

### Reducers

- `place_storage()`: caller must have a player row and no device. Creates the device at the player's position on the player's world.
- `send_to_storage(composition)`: caller must have a device on the same world. Every sample must be covered by the inventory (same-mode match, enough count). Every color's landed + reserved + sent must stay within 1000 at the device. On success: remove the composition from the inventory immediately, add it to the device's `reserved`, build the route and times, insert the transfer and its first step.

### Route and timing

- Source sphere: nearest spire to the player's position. Destination sphere: nearest spire to the device. If they're the same, the route is that one sphere.
- Otherwise the shortest path through the neighbor graph (spheres within 250 of each other are linked; that gives cardinals 4 neighbors, edges 4, vertices 3), computed per transfer from the world's spire rows. 26 nodes, so it's cheap.
- Legs are straight lines between waypoints at 5 units/s. Sphere positions are already at radius 310; player and device at 301. The old double-counted height allowance is dropped.
- Optional wait at each sphere: `SPHERE_DWELL_MS`, default 0. Constant in one place.

### Steps

- Arriving at a sphere waypoint: charge that sphere's tunnel by 0.2 per packet whose frequency matches the tunnel's color; cap 100; `Inactive` → `Charging` if any charge was added. Then schedule the next step.
- Arriving at the device: move the composition from `reserved` into `composition`, delete the transfer row.
- A step whose transfer or device is missing logs and stops; it never returns `Err` for the batch.

### Charging pace

0.2 per matching packet: a tunnel fills with 500 matching packets. A full bot inventory (300 of one color) adds 60.

### Tests

Pure functions with host unit tests: the neighbor graph (degrees 4/4/3 at radius 310), shortest paths (same sphere, neighbor, across the sphere), leg times, the charge for a composition against each tunnel color, device capacity with reservations.

## Bots

- When the inventory is full (or above a threshold), place storage if none, send the whole inventory, then go back to mining.
- The device is placed where the bot is at that moment, so routes are usually one sphere: the bot charges its nearest spire.
- Test flag `--TestFarStorage=true`: after placing storage, walk to another spire's area before sending, to force a multi-sphere route.
- Log: storage placement, each send with its route, each delivery, and the charge of the tunnels on the route.

## Client and visuals

- **Storage device:** a simple visual at its position (rewrite; the old one was code-built), tinted by its main color, with a small label of its total.
- **Place storage:** a key (P) places the device at the player's position if the player has none.
- **Send:** a key (T) sends the whole inventory to the player's device. A per-color amount panel can come later.
- **Transfer packets:** a small disc moving along the waypoints using `arrival_times`, colored by composition.
- **Tunnels:** the ring brightness already follows the charge. The HUD shows the nearest tunnel's color, status and charge.
- Copy `Prefabs/WavePacketTransfer_Prefab.prefab` only if it adds something over the existing disc.

## Acceptance check

1. Publish without wiping: only new tables; earlier rows unchanged.
2. `place_storage`: once per player, at the player's position; a second call fails.
3. Bot1 (Green, full, near North) places storage and sends 300 Green. Its inventory drops by 300 at once; the device shows 300 reserved; the transfer row has a one-sphere route (North); each step fires on time; on delivery the device holds 300 Green, reserved 0, and the transfer row is gone.
4. Charging: the North tunnel goes from 0 to 60 and Charging. A transfer of another color through a sphere doesn't charge it.
5. Multi-sphere route with `--TestFarStorage`: the route has two or more spheres along the shortest path; each is charged only by its matching packets.
6. Capacity: a send that would put any color over 1000 (landed + reserved) fails with no changes.
7. `cargo test` passes for the new pure functions.
8. Client (editor, then WebGL): place storage, send, watch the packet go through the sphere to the device, the device total update, and the ring brighten.

## Open questions

- White vertex tunnels: no charging until color mixing is designed (Jim, 2026-12-23).
- Pace (0.2 per packet, 5 u/s, no dwell) is a placeholder for the dynamics analysis.

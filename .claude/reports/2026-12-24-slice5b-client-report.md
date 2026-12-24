# Slice 5b part 2: packet movement in the client — report

Date: 2026-12-24
Prompt: `.claude/prompts/2026-12-24-slice5b-client.md`
Design: `design/slice-5b-packet-movement.md` (Visuals)

## Result

- **Editor check: pass.** Jim confirmed the path shape, waits at nodes, pooled discs, halos at node height, the Outbound line and X cancelling. Per the prompt there was no WebGL build.
- **Timing:** no mismatch. The client's `LegMs` reproduces the server on all 480 legs checked: every derived departure lands on the server's 2 s / 10 s grid.
- **Pushed:** yes (see Commits).

## Scripts (line counts)

| Script | Lines | Change |
|---|---|---|
| `PacketPath.cs` | 98 | New. Pure mirror of `server/src/packet_path.rs`: `LegMs`, `PathLength`, `Angle`, `PositionOnLeg`; constants NodeRadius 310, TransferSpeed 5, TunnelCrossingMs 5000. `System.Numerics` only. |
| `TransferRegistry.cs` | 240 | Rewritten: wait/move per transfer, crossings, grouping into combined discs, flat orientation, scale 0.75 |
| `SpireRegistry.cs` | 177 | Halo at the node (sphere position, radius 310): node radius 3, halo radius 6, tube 0.3; charge brightness and Active pulse unchanged |
| `WorldConstants.cs` | 16 | `TunnelRingRadius` (320) removed |
| `InventoryHud.cs` | 199 | "Outbound N of M (to storage d / charging Dir), X cancels" line |
| `StorageController.cs` | 95 | X → `CancelStream`; T message "Streaming N packets to storage."; cancel result message |
| `TravelController.cs` | 108 | C success message "Charging stream started (X cancels)." |
| `Bootstrap.cs` | 143 | Subscribes to `OutboundStream` |
| `Editor/SceneBuilder.cs` | 523 | Outbound HUD line; hint "T: stream inventory to storage  C: charge tunnel  X: cancel stream  F: travel" |

## How it's computed

- **Plan per transfer** (on insert): waypoints, worlds, route, arrival ms, and `LegMs[i]` for every leg from `PacketPath.LegMs`. Updates only refresh the composition (fees); deletes remove it.
- **Each frame,** `now` is UTC ms. Leg i is the last waypoint reached. Its departure is `Arrivals[i+1] − LegMs[i]`; the pulse rule is never mirrored.
  - `now` before the departure: the transfer **waits** at waypoint i: a node, the sender for leg 0, or the end once arrived.
  - otherwise it **moves**, with s = (now − departure) / LegMs[i]:
    - same-world leg: `PositionOnLeg(a, b, s)` gives constant speed over rise, arc and drop, each part getting its share of the length.
    - crossing (worlds differ): on the departing world the disc sits at the node and shrinks from 1 to 0 over the first 20 % of the 5 s. It's hidden in between. On the arriving world it grows from 0 to 1 at the linked node over the last 20 %.
  - Only parts on the current world are drawn.
- **Grouping** uses one key per disc:
  - moving: `move:<from>><to>@<departure ms>`, where from/to are `node:<spire id>`, the sender, or `device:<id>` / `player:<id>`.
  - waiting: `wait:<node>`.
  - All members of a key are at the same position, since the same leg and the same departure give the same path. One disc per key carries the merged composition (same-mode counts summed through `FrequencyInfo.SameMode`). The mesh is refilled only when the merged counts change.
  - Groups split by themselves where next waypoints differ, because the key differs.
  - The disc's GameObject name shows the member count, e.g. `Packet move:node:15>node:5@… ×7`.
- **Sender waits** are keyed per transfer, so different players' discs don't merge on the ground. Emission is on the pulse, so this wait is normally zero.

## Timing check (client vs server)

A small .NET 8 console program compiled `PacketPath.cs` unchanged and ran it on the 80 rows captured in part 1 (`nt-snapshot1.json`). For each of the 480 legs it derived the departure (`arrival[i+1] − LegMs`) and checked it against the server's grid: 2 s for first and last legs, 10 s for node-to-node legs and crossings, and not before the arrival.

Result: **480 legs checked, 0 off the pulse grid.** `LegMs` keeps the server's f32 operation order (`x*x+y*y+z*z`, normalize by 1/length, `atan2(|cross|, dot)`, sum, `/5*1000`) and rounds half away from zero like Rust's `f32::round`.

## Disc orientation and size

- **First try: discs faced the camera** (a billboard), reasoning that a flat disc would be seen edge-on from the low player camera. Jim: "the discs are not horizontal, they should always maintain the same orientation when moving."
- **Now:** discs lie flat, normal = the local outward direction, on the rise, the arc, the drop and while waiting.
- **Scale:** 0.75, 1.5× the old 0.5. A pooled disc is the same size, but its rings grow with the combined count: the mesh raises each ring by count × 0.00625.

## What Jim confirmed

- **Path shape:** discs went up, arced at node height, waited, and came down.
  - From World (0,0,1): 34 Blue streamed EastForward(145) → East → EastBack → Back(136), crossed to genesis, then Forward(5) → device 6. All 7 transfers reached Forward(5) together at 17:53:55 and were delivered at 17:54:01 (device 6: 90 → 124).
  - On genesis: 61 Blue went EastForward(15) → Forward(5) → device 6.
- **Waits and pooled discs:** confirmed by eye ("the rest worked").
- **Halos** at node height, visible from the player camera: confirmed.
- **Cancel:** the first try said "Nothing is streaming". That was a client bug: `Bootstrap` didn't subscribe to `OutboundStream`, so the client never saw the stream, and the Outbound line never appeared. After the fix Jim confirmed the Outbound line shows and X cancels. Server: 18:45:05, `stream: superstringman cancelled after 2 transfers (10 of 85 sent); Blue 75 returned to the inventory`.
- **The fee hit Jim's first streams on World (0,0,1).** Sends from under that world's Forward tunnel (Blue, Charging) were all absorbed at their first node, Forward(135): charge 6.0 → 12.6 → 29.6 by the end. That's correct per the network fee, but it looks like discs vanishing at the first node. A note for the visuals discussion is below.

## Bots started, and why

- **Bot7** (Blue, at genesis Forward, device 9 had room 495) with `--StoreNow`: its stream drops through Forward(5), the node Jim's streams arrive at.
- **Bot2** (Red, at East, device 2 room 100) with `--StoreNow`: streams East → NorthEast → North → NorthWest → West, so a second stream crosses the genesis network with pooled groups.
  - Example: `node West(4)@w1: 5 transfers arrive together (4243, 4245, 4247, 4249, 4251)`.
- Both started while Jim was on genesis and were stopped by task id afterwards.

## Screenshots

- [Player view](img/2026-12-24-slice5b-player-view.png): your stream leaving toward EastForward; discs on the rise and arc above the node.
- [Rise, side view](img/2026-12-24-slice5b-rise-side.png): a disc rising past the node and its halo. This is from the billboard version, before the flat orientation.
- [Node from above](img/2026-12-24-slice5b-node-above.png)
- [Pooled moving disc ×7](img/2026-12-24-slice5b-pooled-moving.png): seven of Jim's transfers EastForward(15) → Forward(5) as one flat disc.
- [Node with waiting packets ×4](img/2026-12-24-slice5b-node-waiting.png): four of Bot2's transfers waiting at East(3).
- [Halo](img/2026-12-24-slice5b-halo.png): Forward's blue halo (radius 6) around its node (radius 3) at node height.

## Notes for the visuals discussion (Tron-style glowing disc streams)

What they look like now:

- Flat vertex-colored discs (the source disc mesh) with an unlit shader and no glow.
- A stream is a dotted line of discs 2 s apart (10 units at 5 u/s on the first leg); after the first node they bunch into one disc per 10 s pulse.
- Pooled discs are the same size as single ones, and only their ring heights show the larger count. A group of 7 looks like one ordinary disc.
- Discs pop in and out: they appear at the sender at emission, a disc swaps for another at merge or split points, and they vanish at delivery or when a fee uses them up. There are no trails, so the path is invisible between discs.

What would make them read as glowing disc streams:

- An emissive or additive material with bloom (URP Volume) on the discs and halos, colored by composition.
- A short trail behind each moving disc (TrailRenderer or a ribbon along the path), so a stream reads as a continuous line, and so do the arcs between nodes.
- Disc size or brightness scaled by packet count, so a pooled disc reads as a bigger packet.
- Small effects at events: a flash on the halo when a fee is absorbed, so packets vanishing into a charging tunnel read as "feeding the tunnel" rather than disappearing; a pulse at merges and splits; a fade on delivery.
- Optionally, a faint line along each active route at node height.
- Halos are now a thin torus; a glowing band would match the discs.

## State left behind

- **Devices:** 2 Red 1000 (full), 6 Blue 218 (+5 in flight at the end), 9 Blue 1000 (full).
- **Tunnels:** Forward(135)@World (0,0,1) at 29.6, Charging (Jim's fees).
- **Players:** Jim's `superstringman` is on genesis. The bots are stopped; Bot2 and Bot7 are on genesis.
- **Processes:** Bot2 and Bot7 stopped by task id; SpacetimeDB is still running; the Unity editor is open.
- **Files:** `.vscode/settings.json` is not staged.

## Commits

- `57a1b3a` Slice 5b part 2: packet paths, waits, pooling and halos in the client. Push: `bc6bb85..57a1b3a  main -> main`.
- Report: this file, in its own commit (hash in chat).

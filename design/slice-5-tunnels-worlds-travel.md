# Slice 5: tunnel activation, new worlds, travel, cross-world transfers — design

Date: 2026-12-24. Status: settled 2026-12-24. Next iteration after this slice (Jim): work on transfer packet movement.

Reference: `spec/05-tunnels-travel-growth.md`, `spec/90-fixes-and-pitfalls.md` (§5, §9.1–9.3, §9.10, §9.27), `design/slice-4-transfers-charging.md`.

## Goal

The basic play loop for bots closes: mine → store or charge → a tunnel fills → it opens a new world → players and bots can travel there → packets can be shipped between worlds. Details (tax tuning, contracts, decay, edge and vertex tunnels) come later.

## Decisions (Jim, 2026-12-24)

1. **Charging costs packets.** A tunnel absorbs the matching packets it uses: 5 packets per charge point, so 500 fill it. A full tunnel absorbs nothing.
2. **Network transfers are taxed by the tunnels they pass.** Matching packets passing a non-full tunnel are absorbed (decision 1). This is the sink, and it is deliberately a cost of automatic network transport: later, players can negotiate cheaper "physical" transport (carrying goods through tunnels themselves) through a transport contract system. The exact tax rule (colors, rates) is expected to change, so it lives in one function.
3. **Transfers work between worlds**, through Active tunnels. Key to the future economy.
4. **Clients and bots subscribe to all worlds** and filter by the player's current world. A cache (e.g. nearby worlds only) comes later; subscription setup stays in one place so that change is local.
5. Proposed and not objected to: a cardinal tunnel activates automatically when it reaches 100 and creates and links the neighbor world both ways; edge and vertex tunnels don't activate yet; travel is server-checked and arrives at the linked tunnel in world-local coordinates; no tunnel decay this slice; one storage device per player across all worlds.

## The network fee (one function)

`network_fee(composition, tunnel_color, tunnel_charge) -> (absorbed, new_charge)`, in the pure transfer rules module:

- matching = packets in `composition` whose frequency is the same mode as the tunnel color (white matches nothing);
- need = (100 − charge) × 5, rounded down;
- absorbed = min(matching, need), taken from the matching samples;
- new charge = charge + absorbed / 5, capped at 100.

Applied at every sphere a transfer reaches, on any world. The transfer's composition shrinks; the destination device's `reserved` is reduced by the same packets. If a transfer is emptied, it ends there (row deleted).

Known consequence for the dynamics analysis: once the tunnels along a route are full, the network carries packets for free, which weakens the incentive for contracts. Later rules (decay, flat tolls) can change that inside this one function.

## Direct charging (a local sink, needed for the bot loop)

Bot storage devices are full (900 per color), and the tunnels next to them are already at 100, so with pass-through charging only, bots would stay stuck. A direct way to charge closes the loop:

- `charge_tunnel(spire_id)`: the player must be on that spire's world, within 10 units of the surface point under it. The player's inventory packets matching the tunnel color go up to the sphere as a normal transfer whose destination is the tunnel itself; at arrival `network_fee` absorbs what the tunnel needs and the rest returns to the player's inventory (one more leg back down).
- Players use it to contribute deliberately; bots use it when their storage is full.

## Activation and new worlds

- In the step that brings a **cardinal** tunnel to 100: set it Active (`formed_at` = now), compute the neighbor coords (axis offset of its direction), create that world if missing, and link both ways: this tunnel's `connected_world_id` = neighbor; on the neighbor, the opposite cardinal tunnel (South for North, etc.) is set to charge 100, Active, connected back.
- World creation reuses the idempotent seed, generalized from genesis to any coords: world row (name from coords, e.g. "World (0,1,0)"), 26 spires (sphere at 310), 26 tunnels, 6 circuits. The existing emission and dissipation schedules cover every circuit, so new worlds start emitting by themselves. Verify that.
- Tunnels already at 100 when this ships (North, West, Back on genesis): the idempotent seed path also activates any cardinal tunnel at 100 that isn't Active, so the first connection after the publish opens worlds (0,1,0), (−1,0,0) and (0,0,−1).
- Edge and vertex tunnels charge but never activate in this slice.

## Travel

- `travel(spire_id)`: the tunnel must be on the caller's current world, Active, and linked; the caller must be within 10 units of the surface point under it (`unit × 301`; the ring itself is at 320, too high to stand near).
- On success: the player's world becomes the linked world, and the position becomes the surface point under the linked tunnel, moved 6 units along the surface toward the world's center of play (any fixed tangent direction is fine) so the player doesn't stand inside it. Rotation faces away from the tunnel.
- Mining sessions end on travel (through the existing helper). In-flight mining packets still land. The inventory travels with the player (that is "physical transport").
- No client-side prediction: clients switch worlds when their player row changes.

## Cross-world routing

- Graph nodes: (world, spire). Edges inside a world: spheres within 250 (as now), cost = leg time at 5 u/s. Edges between worlds: an Active cardinal tunnel to its linked opposite tunnel, cost = `TUNNEL_CROSSING_MS` (5000, constant in one place).
- Route from the sphere nearest the sender to the sphere nearest the destination device, possibly on another world. No path → the send fails with nothing changed.
- The transfer row needs the world of each waypoint. If 2.19 can't add a column to `transfer` by auto-migration, use a new table for transfers (the old one is empty between transfers) and say so. Same for any other column this slice needs.
- Animation: a crossing leg is drawn as the packet entering the ring on one world and leaving the linked ring on the other; clients only draw the waypoints on the world they're viewing.

## Storage

One device per player, on the world where it was placed. Sends from any world route to it if a path exists.

## Clients

- Subscribe to everything (decision 4); draw only rows whose world is the local player's current world: spires, tunnels, circuits, sources, storage devices, other players, transfer legs on this world.
- On world change: rebuild the world-specific objects from the cache (no resubscribe needed).
- Keys: F travels through the Active tunnel you're standing under; C charges the tunnel you're standing under with your matching packets. HUD shows the current world's name and coords, and for the nearest tunnel: status, charge, linked world.
- Linked tunnels look different (ring fully bright, maybe pulsing).

## Bots

- Loop: mine → when full, send to storage if it has room; otherwise walk to the nearest non-full tunnel of its color on its world and `charge_tunnel`; repeat.
- Test flag `--TestTravel=true`: walk to the nearest Active tunnel, travel, mine on the new world, then send to the home device across worlds.
- Log: activations seen, travel, cross-world routes, fee absorbed per sphere.

## Acceptance check

1. Publish without wiping. Earlier rows unchanged. If a new table replaces `transfer`, say so.
2. First connection after the publish: North, West and Back activate; worlds (0,1,0), (−1,0,0), (0,0,−1) exist with 26 spires, 26 tunnels, 6 circuits each; each new world's opposite tunnel is Active and linked back; the new worlds' circuits start emitting.
3. `network_fee` unit tests: matching only, need-limited, white zero, cap 100, empty transfer ends.
4. A transfer through a non-full matching tunnel loses exactly the absorbed packets; the device receives the rest; reserved stays consistent.
5. `charge_tunnel`: a bot with a full device charges a non-full tunnel of its color; leftovers return to its inventory; when a cardinal tunnel reaches 100 this way, its world opens.
6. Travel: a bot travels through North to (0,1,0), arrives near the linked South tunnel there, its session (if any) ended, inventory intact. A travel attempt from too far, or through a non-Active tunnel, fails.
7. Cross-world transfer: the bot on (0,1,0) sends to its home device on genesis; the route crosses the tunnel; delivery arrives; fees applied only at non-full matching tunnels.
8. Client (editor, then WebGL): travel through an Active tunnel and see the new world (its spires, circuits and sources); travel back; charge a tunnel with C; see a cross-world transfer leave this world.

## Open questions

- World naming beyond coords.
- Crossing time (5 s), fee rate (5 packets per point), travel range (10) are placeholders for the dynamics analysis.
- Transport contracts, decay, and edge/vertex activation are later slices.

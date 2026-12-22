# Slice 3b: mining — design

Date: 2026-12-22. Status: decisions settled; acceptance check waiting on Jim.

Reference: `spec/03-sources-mining.md` §6–7, `spec/90-fixes-and-pitfalls.md` (§1 ghost rows, §3, §7, §9.18–9.20), `design/slice-3a-sources.md` (wave samples, scheduling model).

## Goal

A player chooses a starting crystal, walks up to a source, and mines it. The server extracts packets of the crystal's color every 2 s; each packet flies to the player and lands in the inventory. Sessions end cleanly in every case. Bots mine on their own. Transfers out of the inventory are slice 4.

## Decisions (Jim, 2026-12-22)

1. **Crystals are server state.** A player mines only colors they hold a crystal for. For now each player gets one starting crystal of a base color they choose.
2. **Server-driven extraction** on a schedule, with scheduled arrivals that credit the inventory. Clients only start and stop mining and draw what happens.
3. **Range and world checks on the server**, at start and on every extraction.
4. **Inventory** table, cap 300 packets.
5. **Ended sessions are deleted**, provided deletes sync cleanly to clients (see "Deletes and sync").

## Server

### Tables

`crystal` (public)

| Field | Type | Notes |
|---|---|---|
| `crystal_id` | u64 | primary key, auto-inc |
| `owner` | Identity | indexed |
| `frequency` | f32 | hue angle, wrapped; a base color for now |
| `created_at` | Timestamp | |

`inventory` (public)

| Field | Type | Notes |
|---|---|---|
| `owner` | Identity | primary key |
| `composition` | Vec<WaveSample> | normalized |
| `total_packets` | u32 | landed packets |
| `reserved_packets` | u32 | packets in flight to this player |

`mining_session` (public)

| Field | Type | Notes |
|---|---|---|
| `session_id` | u64 | primary key, auto-inc |
| `miner` | Identity | unique: one session per player |
| `source_id` | u64 | indexed |
| `started_at` | Timestamp | |
| `packets_extracted` | u32 | running total |

`packet_flight` (public)

| Field | Type | Notes |
|---|---|---|
| `flight_id` | u64 | primary key, auto-inc |
| `owner` | Identity | indexed |
| `source_id` | u64 | where it came from |
| `composition` | Vec<WaveSample> | what's in it |
| `from_position` | Vec3 | the source's live position at departure |
| `departed_at` | Timestamp | |
| `arrives_at` | Timestamp | departure + 3 s |

Schedule tables (private): `extraction_tick` (repeating every 2 s, one row per session, with `session_id`) and `flight_arrival` (one-shot at `arrives_at`, with `flight_id`). Both reducers check they're called by the scheduler, as in 3a.

### Reducers

- `choose_starting_crystal(frequency)`: the caller must have a player row and no crystal yet; the frequency must be one of the six base colors (same-mode check). Creates the crystal and an empty inventory row if missing. A second call fails.
- `start_mining(source_id)`: checks, in order: player row; at least one crystal; source exists, same world as the player; distance from the player's position to the source's **live** position ≤ 20; the source has a sample matching one of the player's crystals; free capacity (300 − total − reserved) > 0. Ends any current session of the caller first. Creates the session and its `extraction_tick` row.
- `stop_mining()`: ends the caller's session if any. Not an error if there's none.

### Extraction (every 2 s per session)

Re-run the range, world, source and capacity checks. If any fails, end the session with the reason logged. Otherwise, for each crystal the player holds: take 1 packet from the matching sample of the source, capped by free capacity. If nothing was taken, end the session. Otherwise:

- update the source (composition normalized, total reduced);
- reserve the packets in the inventory (`reserved_packets += n`);
- insert a `packet_flight` and its `flight_arrival`;
- if the source is now empty, delete it through the shared source-deletion helper (which ends its sessions).

Rate: 1 packet per held crystal color per 2 s. With one crystal that's 0.5 packets/s, so a full inventory takes 10 minutes. Constant in one place; tuning is later.

### Arrival

Move the flight's packets into the inventory (merge with the one wave helper), `reserved_packets -= n`, delete the flight row. Arrival never fails on capacity, because the room was reserved at extraction. A flight whose owner has disconnected still lands; the inventory is persistent.

### Ending a session

One helper ends a session: delete its `extraction_tick` row, then the session row. Called on stop, a new start, depletion, out of range or world, no matching packets, inventory full, disconnect (`client_disconnected`), and source deletion (the 3a deletion path goes through one helper that ends sessions on that source). In-flight packets are not cancelled.

### Tests

Pure functions with host unit tests: packets taken per tick for a crystal set and a source composition; capacity reservation never lets total + reserved exceed 300; live-position distance check uses the same interpolation as 3a.

## Deletes and sync

The old client showed ghost objects after deletes. The spec found the likely cause: the old client read the initial rows with a manual loop **after** the subscription was applied and registered its row callbacks later, so it had two loading paths. The doc's explanation was never confirmed. Separately, deletes done by SQL instead of a reducer were blamed for ghosts.

The new client already has one path: every registry attaches its insert, update and delete callbacks when the connection is built, before the first message is processed, so initial rows arrive as inserts and later deletes arrive as deletes. SpacetimeDB sends a delete for every row removed from a subscribed table, whatever removed it (reducer, scheduled reducer, or owner SQL).

This slice deletes rows often (sessions, flights, depleted sources), so the acceptance check tests it directly, including rows that existed before the client connected.

## Bots

- Config `CrystalColor` (default by bot name, e.g. Bot1 Green, Bot2 Red, Bot3 Blue). On startup, if the bot has no crystal, call `choose_starting_crystal`.
- Behavior: pick the nearest resting source that has the bot's color; walk to it along the surface at 10 u/s; when within 15, `start_mining`; stay put while the session exists; when the session ends, pick the next source. When the inventory is full, stop and idle (transfers come in slice 4).
- Test flags: `--TestWalkAway=true` (walk away mid-session to test the range end).
- Log: crystal, session start and end with reason, each arrival, inventory total.

Note: bot inventories will fill and stay full until slice 4 adds transfers. That's expected.

## Client and visuals

- **Crystal choice:** after joining, if the player has no crystal, a panel with the six base colors; one click calls `choose_starting_crystal`.
- **Mining input:** a key (E) starts mining the nearest source within 20 that matches a held crystal, or stops the current session.
- **Mining beam:** a thin line from the player to the source while the session exists.
- **Packet flights:** each `packet_flight` drawn as a small wave-packet disc moving from `from_position` toward the owner's live position, arriving at `arrives_at`. Copy `Prefabs/WavePacketExtracted_Prefab.prefab` (and its references) if useful; otherwise reuse the 3a disc mesh at a small size.
- **Inventory HUD:** per-color counts, total / 300, and reserved shown as "incoming".
- Remote players' beams and flights are drawn too.

## Acceptance check

1. Publish without wiping: only new tables. Earlier rows unchanged (players, world, spires, tunnels, circuits, live sources).
2. `choose_starting_crystal`: works once per player; a second call fails; a non-base color fails; an empty inventory row is created.
3. A bot with a Green crystal walks to a North source and mines it: session row appears; a flight every 2 s; each lands 3 s later; the inventory gains only Green; the source loses exactly what was extracted.
4. Range: with `--TestWalkAway`, the session ends once the bot is beyond 20; flights already in the air still land.
5. Source deleted while mining (owner SQL delete): the session ends on the next tick at the latest, no errors in the log.
6. Cap: total + reserved never exceeds 300; reaching 300 ends the session.
7. Disconnect mid-session: the session and its schedule row are deleted; in-flight packets still land in the inventory.
8. `cargo test` passes for the new pure functions.
9. Client (editor, then WebGL): choose a crystal, mine a source with E, see the beam, packets flying in, the HUD counting up, and E again stops it. Sync: a session row, a flight row and a source deleted while the client watches all disappear on screen; and a source that existed before the client connected disappears when deleted.

## Open questions

- Starting crystal color: player's choice among six (as designed) vs assigned. Kept as choice.
- Rate (0.5 packets/s per crystal) and flight time (3 s) are placeholders for the later dynamics analysis.

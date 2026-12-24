# CLAUDE.md

## State of the repo

SYSTEM, a multiplayer wave-packet mining game, is being rebuilt from scratch in this repo.

- The old code is at tag `pre-upgrade-baseline` (`4b47f09`). A read-only checkout of it is at `../SYSTEM-legacy`.
- `spec/` describes what the old game does. It is the reference for each rebuild slice. Start with `spec/README.md`.
- Spec status tags: **[verified]**, **[untested]**, **[legacy]**, **[broken]**. Only verified behavior was seen working, and only with headless bots.
- `spec/90-fixes-and-pitfalls.md` lists fixes to keep and bugs not to copy. Read it before each slice.

## Stack

- SpacetimeDB **2.19.0** exactly: CLI, `spacetimedb` crate (`=2.19.0`) and `SpacetimeDB.ClientSDK` (`[2.19.0]`). Unity SDK by git tag `v2.19.0`.
- `server/`: Rust module. Rust 1.100.1 is pinned in `server/rust-toolchain.toml`.
- `bots/`: C# headless bots (`net8.0`). `bots/module_bindings/` is generated; don't edit it.
- `scripts/`: shared scripts. `client/`: Unity 6000.7.1f1 project (scene built by `Assets/Editor/SceneBuilder.cs`, builds by `Assets/Editor/BuildScript.cs`).

## Commands

- Build: `cd server; spacetime build`
- Unit tests (host): `cd server; cargo test --target x86_64-pc-windows-msvc`. The explicit host target is needed because the pinned toolchain also carries wasm32; the pure modules (`wave.rs`, `geom.rs`, `mining_rules.rs`, `transfer_rules.rs`, `packet_path.rs`) have no SpacetimeDB dependency.
- Publish: `spacetime publish system --server local --module-path server --yes`. **Never** use `--delete-data`: the database keeps its data across publishes.
- Bindings: `powershell -File scripts/generate-bindings.ps1` (after any server schema or reducer change). Writes both `bots/module_bindings/` and `client/Assets/Scripts/module_bindings/`.
- Bots: `cd bots; dotnet run -c Release -- --BotName=Bot1 --TokenFile=bot1.token`. Each bot needs its own token file; `*.token` is gitignored. Build once with `dotnet build -c Release` and start several bots with `--no-build` (parallel builds collide). Starting crystal: `--CrystalColor=<Red|Yellow|Green|Cyan|Blue|Magenta>`; default by name: Bot1 Green, Bot2 Red, Bot3 Blue, others Green. Bot loop: mine (on the bot's current world) until the inventory is full (300, nothing in flight); place a storage device where it stands if it has none; start a stream (`send_to_storage`) of what fits in the device (1000 per color, landed + reserved), or if nothing fits, walk to the nearest non-full tunnel of its color on its world and start a charge stream (`charge_tunnel`); wait until the stream has ended and all its transfers are done; mine again. A failed send or charge is retried after 30 s. Test flags: `--TestDoubleJoin`, `--TestCrystalChecks`, `--TestWalkAway`, `--TestFarStorage` (before each send, walk to the nearest other cardinal spire's area, so the route crosses several spheres), `--TestPlaceTwice` (call `place_storage` again after placing; must fail), `--TestTravel` (place storage at home, try two travels that must fail, travel through the nearest Active tunnel, mine there, send home across worlds), `--StorageNear=<Direction>` (place the device under that spire), `--StoreNow` (run the store step once at start with whatever the inventory holds), `--TestChargeFirst` (the first store step is a charge stream even if the device has room), `--TestCancelAfter=<s>` (cancel the first stream after s seconds).
- Inspect: `spacetime sql system "SELECT * FROM player" --server local`. Player rows are created only by `join`, so the CLI's connection doesn't add one.
- Seeding: automatic. `seed_genesis` (in `server/src/world.rs`) is idempotent and runs from `init`, `client_connected` and `join`, so the first connection after a publish creates the genesis world, 26 spires and 26 tunnels if missing, and activates any cardinal tunnel at 100 that isn't Active. `seed_world(coords)` is the one seed for any world (world row, 26 spires, 26 tunnels, 6 circuits). There is no `seed_world` reducer: SpacetimeDB 2.19 gives a reducer no way to recognize the database owner outside `init`.

## Build order

Build in vertical slices. Each slice goes server first, then bot, then client.

1. Account, login and position
2. World and spires
3. Sources and mining
4. Inventory, transfers, routing and charging
5. Tunnels, travel and growth
6. Chat and QAI

## Working convention

- Prompts arrive as `.claude/prompts/YYYY-MM-DD-<topic>.md`.
- Write the full report to `.claude/reports/YYYY-MM-DD-<topic>-report.md`. Give only a short summary in chat.

## Don't

- Don't treat docs in `../SYSTEM-legacy` (`CLAUDE.md`, `.claude/*.md`) as current guidance. They are often out of date. Use the code there as reference only.
- The research folders (`Documentation/`, `Matlab/`, `Quantum/`, `quantum-minigame-prototype/`, `quantum-phase-analysis/`) are not part of the game build.

## Server rules

- **No global game loop.** Each timed job has its own scheduled table. One-shot rows (`ScheduleAt::Time`) mark state changes whose end time is computed when the state starts (e.g. `source_transition`); repeating rows (`ScheduleAt::Interval`) run periodic jobs (e.g. `emission_schedule`, `dissipation_schedule`). Scheduled reducers are private and must never return `Err` because of one bad item: log it and skip it.
- **Wave samples:** frequency is an angle on the color wheel in [0, 2π); the six base colors are exact `k·π/3` (Red 0, Yellow, Green, Cyan, Blue, Magenta). Two frequencies are the same mode only via `wave::same_mode` (tolerance `FREQ_TOLERANCE = 0.01` rad, circular). Compositions are kept normalized by `wave::normalize`. No other tolerance or merge code anywhere; clients mirror these rules.
- **Mining** (`server/src/mining.rs`, pure rules in `mining_rules.rs`) is server-driven: clients only call `start_mining` / `stop_mining`. Each session has one repeating `extraction_tick` row (2 s) that re-checks range (20, to the source's live position), world, source, crystal match and capacity, then takes 1 packet per held crystal color into a `packet_flight` with a one-shot `flight_arrival` (3 s). Packets are **reserved** in the inventory when they leave the source (`reserved_packets`) and moved into `total_packets` on arrival, so total + reserved never exceeds 300 and an arrival never fails. Constants live in `mining_rules.rs`.
- **Streams (slice 5b):** `send_to_storage(composition)` and `charge_tunnel(spire_id)` start an `outbound_stream` row (one per player, owner primary key; a second is refused). The packets leave the inventory at once into its `reserved_packets` (so the 300 cap still counts them); a Storage stream also reserves the whole amount at the device. One `stream_pulse` one-shot row, rescheduled to the next 2 s grid instant while any stream exists, drives all streams (`pulse_streams`): each emits up to `STREAM_PACKETS_PER_PULSE` (5) packets in normalized color order (`packet_path::stream_batch`) as one network transfer from the player's **current** position and world, routed then. No route (Storage), another world or a full tunnel (Charge) stops the stream and returns the rest; `cancel_stream()` does the same on request. Transfers already emitted complete.
- **Packet paths and pulses (slice 5b, `server/src/packet_path.rs`, all movement constants there):** every transfer goes straight up from its start to node height (310), along great-circle arcs at 310 through each node, then straight down to its end; 5 u/s; a crossing between linked tunnels is fixed 5000 ms. Leg length = |r_a − 310| + 310·θ + |r_b − 310| (`path_length`, `leg_ms`). Pulses on the Unix-epoch ms clock: a packet leaves its sender at the next 2 s pulse, leaves a node toward another node (arc or crossing) at the next 10 s pulse at or after arrival, and leaves its last node toward the end at the next 2 s pulse (`timeline`). `arrival_times` keeps its meaning; a leg's departure = arrival at its end − `leg_ms` (clients mirror `leg_ms` only). Route weights use the same leg times. **Pooling** is derived, never stored or merged: transfers leaving the same node toward the same next node at the same instant travel as one combined packet; every transfer stays its own row. Transfers arriving at a node at the same instant are handled together by the first of their steps to run, in transfer id (send) order; the others' steps are then stale and do nothing.
- **Transfers** (`server/src/transfers.rs`, pure rules in `transfer_rules.rs`): one `storage_device` per player (`place_storage`, at the player's position on their world). Each emitted batch is planned up front as a `network_transfer` row: route = shortest path (by time) through the cross-world graph, built per transfer from the `spire` and `tunnel` rows (never cached): nodes are (world, sphere); spheres of one world within 250 are linked (arc leg time at 5 u/s), and each Active tunnel is linked to the opposite tunnel on its linked world (`TUNNEL_CROSSING_MS`, 5000). From the sphere nearest the player to the sphere nearest the device, possibly on another world; no path when the send starts → it fails with nothing changed. `waypoints`, `waypoint_worlds` and `arrival_times` give the whole trip; a leg between waypoints on different worlds is a tunnel crossing. Device capacity: landed + reserved ≤ 1000 per color. One one-shot `network_transfer_step` is pending per transfer; each step schedules the next. Delivery moves `reserved` into `composition` and deletes the row. The slice 4 `transfer`/`transfer_step` tables are kept unchanged and unused. Constants live in `packet_path.rs` (movement), `transfer_rules.rs` (fee, capacity, neighbors) and `world_rules.rs`.
- **Network fee:** `transfer_rules::network_fee` is the one absorption rule: at every sphere a transfer reaches (any world; same-instant arrivals in transfer id order), the tunnel takes the matching packets it still needs (need = (100 − charge) × 5, `FEE_PACKETS_PER_POINT`), charge += absorbed / 5, capped at 100; `Inactive` → `Charging`. Matching is `same_mode` against the tunnel color (`Direction::tunnel_frequency`); white (vertex) tunnels match nothing. The transfer and its destination's reservation shrink by the absorbed packets; an emptied transfer ends there. Purpose: a tax on automatic network transport and an incentive for future transport contracts; the rule will change, so it lives only in that function.
- **Direct charging:** `charge_tunnel(spire_id)`: the player stands within 10 of the surface point under the tunnel (`unit × 301`) on its world; their matching packets start a Charge stream; each emitted batch goes up as a `Charge` network transfer [player, sphere, player], `network_fee` takes what the tunnel needs, and the rest comes back down to where the player stood at emission, leaving the node on the next 2 s pulse (reserved in `reserved_packets` meanwhile).
- **Activation and worlds:** when a cardinal tunnel reaches 100 (`world::activate_tunnel`, from the fee step or the seed path), it becomes Active (`formed_at`), the neighbor world one step along its axis is seeded if missing (`seed_world`), and both are linked: this tunnel's `connected_world_id` = neighbor; the opposite tunnel on the neighbor = 100, Active, linked back. Edge and vertex tunnels charge but never activate yet. New worlds emit on their own (the shared emission/dissipation schedules cover every circuit).
- **Travel:** `travel(spire_id)`: the tunnel must be on the caller's world, Active and linked; the caller within 10 of the surface point under it. The player row's `world` becomes the linked world and the position the point under the opposite tunnel moved 6 along a fixed tangent (`world_rules::arrival_pose`). The mining session ends (`mining::end_session_of`); the inventory travels with the player. Clients switch worlds when their player row changes; they must not send their old position after travel.
- **Single paths:** `mining::end_session` is the only way a session ends (deletes its `extraction_tick` rows, then the session; flights in the air still land). `mining::delete_source` is the only way the module deletes a source (ends its sessions first); dissipation uses it.
- **2.19 migration rule (tested):** auto-migration can add a column to an existing table only at the end and only with a constant `#[default(..)]` annotation, and that disconnects all clients; without a default the publish is refused ("requires a default value annotation"). A `Vec` column can't have a default (not const). So: add a new table instead of a `Vec` column (slice 5 did this for transfers).
- Rows change only by primary-key update; clients compute moving positions from the stored state fields and timestamps.

## Unity MCP

- Claude Code is connected to the Unity editor through Unity MCP (server `unity-mcp`, user scope). It only works while the editor is open on `client/`. Batch-mode builds need the editor closed.
- All 54 tools are enabled in the editor. Use them for reading (console, project data, assets) and for scene, GameObject, prefab, material and shader work.
- Don't use MCP to change packages (`Unity_PackageManager_ExecuteAction`). Edit `client/Packages/manifest.json` instead, so the change shows in git.
- Write and edit C# scripts as files, not through MCP script tools.
- Don't use the `Unity_AssetGeneration_*` tools unless a prompt asks for it. They may use Jim's Unity AI credits.

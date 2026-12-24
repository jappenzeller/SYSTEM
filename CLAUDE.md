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
- Unit tests (host): `cd server; cargo test --target x86_64-pc-windows-msvc`. The explicit host target is needed because the pinned toolchain also carries wasm32; the pure modules (`wave.rs`, `geom.rs`, `mining_rules.rs`, `transfer_rules.rs`) have no SpacetimeDB dependency.
- Publish: `spacetime publish system --server local --module-path server --yes`. **Never** use `--delete-data`: the database keeps its data across publishes.
- Bindings: `powershell -File scripts/generate-bindings.ps1` (after any server schema or reducer change). Writes both `bots/module_bindings/` and `client/Assets/Scripts/module_bindings/`.
- Bots: `cd bots; dotnet run -c Release -- --BotName=Bot1 --TokenFile=bot1.token`. Each bot needs its own token file; `*.token` is gitignored. Build once with `dotnet build -c Release` and start several bots with `--no-build` (parallel builds collide). Starting crystal: `--CrystalColor=<Red|Yellow|Green|Cyan|Blue|Magenta>`; default by name: Bot1 Green, Bot2 Red, Bot3 Blue, others Green. Bot loop: mine until the inventory is full (300, nothing in flight), place a storage device where it stands if it has none, send the whole inventory to it, mine again; a failed send is retried after 30 s. Test flags: `--TestDoubleJoin`, `--TestCrystalChecks`, `--TestWalkAway`, `--TestFarStorage` (before each send, walk to the nearest other cardinal spire's area, so the route crosses several spheres), `--TestPlaceTwice` (call `place_storage` again after placing; must fail).
- Inspect: `spacetime sql system "SELECT * FROM player" --server local`. Player rows are created only by `join`, so the CLI's connection doesn't add one.
- Seeding: automatic. `seed_genesis` (in `server/src/world.rs`) is idempotent and runs from `init`, `client_connected` and `join`, so the first connection after a publish creates the genesis world, 26 spires and 26 tunnels if missing. There is no `seed_world` reducer: SpacetimeDB 2.19 gives a reducer no way to recognize the database owner outside `init`.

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
- **Transfers** (`server/src/transfers.rs`, pure rules in `transfer_rules.rs`): one `storage_device` per player (`place_storage`, at the player's position). `send_to_storage(composition)` plans the whole trip up front: route = shortest path through the sphere graph (spheres within 250 are linked; built per transfer from the world's `spire` rows, never cached) from the sphere nearest the player to the sphere nearest the device; `waypoints` (start, each sphere, device) and `arrival_times` at 5 u/s, no dwell. The inventory loses the composition at once and the device's `reserved` gains it (landed + reserved ≤ 1000 per color, else the send fails with no changes). One one-shot `transfer_step` is pending per transfer; each step schedules the next. Delivery moves `reserved` into `composition` and deletes the transfer row. Constants live in `transfer_rules.rs`.
- **Charging:** when a transfer reaches a sphere, that tunnel gains 0.2 per packet whose frequency is `same_mode` as the tunnel's color (`Direction::tunnel_frequency`), capped at 100; `Inactive` → `Charging` if anything was added. Other colors pass through without charging. White (vertex) tunnels never charge.
- **Single paths:** `mining::end_session` is the only way a session ends (deletes its `extraction_tick` rows, then the session; flights in the air still land). `mining::delete_source` is the only way the module deletes a source (ends its sessions first); dissipation uses it.
- Rows change only by primary-key update; clients compute moving positions from the stored state fields and timestamps.

## Unity MCP

- Claude Code is connected to the Unity editor through Unity MCP (server `unity-mcp`, user scope). It only works while the editor is open on `client/`. Batch-mode builds need the editor closed.
- All 54 tools are enabled in the editor. Use them for reading (console, project data, assets) and for scene, GameObject, prefab, material and shader work.
- Don't use MCP to change packages (`Unity_PackageManager_ExecuteAction`). Edit `client/Packages/manifest.json` instead, so the change shows in git.
- Write and edit C# scripts as files, not through MCP script tools.
- Don't use the `Unity_AssetGeneration_*` tools unless a prompt asks for it. They may use Jim's Unity AI credits.

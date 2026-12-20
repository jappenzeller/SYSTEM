# 90 — Fixes and pitfalls

Every fix the rebuild must keep, and every known bug it must not copy. Sources are code comments, the git log up to `pre-upgrade-baseline` (`4b47f09`), `CLAUDE.md` and `.claude/*.md`. The code is the source of truth; where a doc disagrees, the conflict is noted.

Each entry gives the symptom, the cause, the fix, and where it lives. Entries are grouped by area.

## 1. Server data model

- **[verified]** Table renamed `wave_packet_orb` to `wave_packet_source` (commit `3794183`). The table is `wave_packet_source`, row type `WavePacketSource`, key `source_id` (`SYSTEM-server/src/lib.rs:693-713`). The bots subscribe to it as `WavePacketSource` (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:47`).
  - Doc conflict: `CLAUDE.md:1186` says "Field names unchanged (still uses `orb_id` for backward compatibility)". That is false. `orb_id` and `wave_packet_orb` have zero hits in `lib.rs`. The "orb" name survives only in reducer names (`spawn_test_orb` `lib.rs:2345`, `spawn_mixed_orb` 2419, `spawn_full_spectrum_orb` 2514, `spawn_debug_orbs` 2645, `set_orb_packets` 3360), the helper `process_orb_dissipation` (1889), log text, and the string value `source_type: "orb"` written into `wave_packet_extraction` (`lib.rs:3098`).
  - Doc conflict: `CLAUDE.md:80` and `CLAUDE.md:391` say to call `clear_all_orbs`. The reducer is `clear_all_sources` (`lib.rs:3322`).
- **[untested]** Unity GameObjects for sources must be named `WavePacketSource_{source_id}`. Symptom before the fix: the mining window could not find a source the player was standing next to. Cause: lookups used `Orb_{id}` after the rename. Fix: commit `3794183`. Creator: `SYSTEM-client-3d/Assets/Scripts/Game/WavePacketSourceManager.cs:231`. Lookups: `SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:879,1179,1234,1308`. Any rebuild that looks objects up by name must use one shared name format.
- **[verified]** Rows are updated by `delete(old)` then `insert(new)`. Clients see the pair as an update (the bots' `OnUpdate` and Unity's `OnUpdate` handlers rely on this). Keep update semantics in the new server (use real primary-key updates; see section 9).
- **[broken]** Pre-existing rows did not get delete events in Unity. Symptom: after clearing sources, sources that existed before the client joined stayed on screen as ghosts; sources that had received an update were removed correctly (`CLAUDE.md:494-512`). Unity loads initial rows by a manual `.Iter()` after the subscription is applied (`SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs:153-165`, 495-536) and registers row callbacks only then (233-249). The doc's explanation (rows read by `.Iter()` are not tracked for `OnDelete`) is not confirmed by code. The rebuild should load initial rows and live changes through one path and test deletes of rows that existed before connect.
- **[untested]** Do not delete rows with SQL `DELETE`; use a reducer (`clear_all_sources`, `lib.rs:3322-3336`; `clear_all_storage_devices`, 3341-3355). Direct SQL bypasses the reducer path and left ghost GameObjects (`CLAUDE.md:391-392`). Debug clears must also leave dependent rows consistent: deleting a storage device with transfers in flight breaks the loop (see 9.6).
- **[untested]** `last_depletion` (set by mining, `lib.rs:3058`) and `last_dissipation` (set by decay, `lib.rs:1931`) are separate fields on purpose. Unity plays the dissipation effect only when `last_dissipation` changed, so it does not fire on mining (`SYSTEM-client-3d/Assets/Scripts/Game/WavePacketSourceManager.cs:108-112`, commit `71caaf0`).
- **[untested]** Packet height constants must match Unity. Server: `lib.rs:21-27` (comment "must match Unity CircuitConstants.cs"). Client: `SYSTEM-client-3d/Assets/Scripts/Circuits/CircuitConstants.cs:78,109,115`. Values:

  $$
  h_{mine} = 1,\quad h_{obj} = 1,\quad h_{sph} = 10
  $$

  where $h_{mine}$ is `MINING_PACKET_HEIGHT`, $h_{obj}$ is `OBJECT_PACKET_HEIGHT` and $h_{sph}$ is `SPHERE_PACKET_HEIGHT`, all in units above the sphere surface. The server uses them in transfer travel time (`lib.rs:5422-5450`), so a mismatch makes client animation and server arrival disagree.
- **[verified]** Mining range is 20 units, enforced by clients only (`SYSTEM-headless-client/src/Sensing/SourceDetector.cs:18`, `SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:23`). Reduced from 30 in commit `6c81fd5`. Doc conflict: `CLAUDE.md:300` says 20; `CLAUDE.md:266` and `CLAUDE.md:704` still say 30. The server has no range check (see 9.12).

## 2. Game loop

- **[verified]** `game_loop` auto-starts on fresh publish. `__init__` calls `spawn_all_26_spires(0,0,0)`, `spawn_6_cardinal_circuits(0,0,0)` and `start_game_loop` (`lib.rs:6338-6354`). Commits `306f150` ("start_game_loop must be called on server startup") and `2280c4c`. The `game_loop_schedule` row persists across normal publishes; only a `--delete-data` publish needs `__init__` again (`.claude/current-session-status.md:245-257`).
- **[verified]** `start_game_loop` refuses to insert a second schedule row (`lib.rs:4856-4870`). Without this guard two loops would run and every cadence would double.
- **[verified]** Cadence is driven by a tick counter row `game_tick_counter` id 0 (`lib.rs:4806-4825`), at 100 ms per tick (`lib.rs:4865`):

  $$
  \text{arrivals: every tick},\quad \text{2 s pulse: } n \bmod 20 = 0,\quad \text{10 s pulse: } n \bmod 100 = 0,\quad \text{decay: } n \bmod 3000 = 0
  $$

  where $n$ is `tick_count` after increment (`lib.rs:4827-4849`).
- **[verified]** In `two_second_pulse`, a failing departure is logged and skipped, not propagated with `?` ("Don't use ? operator - log errors and continue processing other transfers", `lib.rs:5115-5124` and `5138-5142`). Keep this: one bad transfer must not stop all others. The rest of the loop does not follow this rule (see 9.6).
- **[legacy]** `tick` (`lib.rs:1674-1715`) is the pre-`game_loop` manual tick. It is the only caller of `cleanup_expired_sessions` (1687) and `cleanup_old_extractions` (1711). `game_loop` took over emission and dissipation but not these two (see 9.4 and 9.9).
- **[legacy]** Time-based source expiry is disabled. Symptom: sources vanished together. Cause: `lifetime_ms` cleanup deleted them by age. Fix: sources are deleted only when they reach 0 packets (commit `8d5d47b`; commented-out code at `lib.rs:1969-1987`, 1707-1708, 5273-5274). `lifetime_ms` is still written (1799, 1878) but never read.

## 3. Sources and mining

- **[untested]** Per-source RNG in dissipation. Symptom: all sources lost packets on the same tick. Cause: one RNG seed per tick. Fix: the seed mixes in `source_id` (`lib.rs:1913-1919`, commit `8d5d47b`). The 50% roll happens first and a failed roll writes nothing, so no update event fires (1921-1926). It ran inside every February `game_loop`, but no run checked its behavior.
- **[untested]** A source that dissipates to 0 is deleted, not re-inserted with 0 (`lib.rs:1954-1963`, commit `8d5d47b`).

  $$
  P(\text{lose 1 packet per 10 s}) = 0.5
  $$

  where the interval is `DISSIPATION_INTERVAL_MS` = 10000 and the rate is `DISSIPATION_RATE` = 1 (`lib.rs:1898-1900`).
- **[verified]** A source mined to 0 is deleted in the same reducer, and the session is marked inactive (`lib.rs:3069-3079`).
- **[verified]** `stop_mining_v2` must not delete pending `wave_packet_extraction` rows. Symptom: packets already in flight never reached inventory. Cause: the old reducer deleted every extraction for the player. Fix: only mark the session inactive (`lib.rs:3245-3255`, comment at 3253; `.claude/inventory-system-migration-2025-10-13.md:119-139`).
- **[verified]** Capture must add to inventory and delete the extraction row. Symptom: inventory always empty. Cause: Unity destroyed the flying packet without calling `capture_extracted_packet_v2`. Fix: the arrival callback calls the reducer (`.claude/transfer-system-fixes-2025-10-14.md:27-57`). Bot side: `SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:61-80,122-138`; server: `lib.rs:3133-3216`.
- **[verified]** Inventory cap is 300 packets. Capture fails with "Inventory full (max 300 packets)" (`lib.rs:3185-3188`). `debug_add_test_packets` has the same check (3689-3692).
- **[verified]** Extraction cooldown is 2000 ms per session (`lib.rs:2964-2971`):

  $$
  t_{now} - t_{last} \ge 2000\ \text{ms}
  $$

  where $t_{now}$ is the reducer timestamp and $t_{last}$ is the session's `last_extraction`. The bot extracts every 2.0 s (`SYSTEM-headless-client/src/Mining/MiningController.cs:25`). Looks wrong: a client interval equal to the server cooldown can be rejected under jitter.
- **[verified]** Frequency match in extraction: crystal match uses tolerance 0.01 (`lib.rs:2987`); source sample match uses 0.001 (`lib.rs:3003`). The bot's default crystal uses exact multiples of $\pi/3$ (`MiningController.cs:209-222`) while server constants are rounded to 3 decimals (`lib.rs:60-76`); the 0.001 tolerance is what makes them match.
- **[verified]** Server-authoritative mining state in the bot. Symptom: QAI said it was mining after the server ended the session. Cause: cached local session fields. Fix: query `MiningSession` each time (`MiningController.cs:42-49`, commit `bf10b95`).
- **[untested]** Unity `pendingMiningStart` guard against double `StartMiningV2` while the first call is in flight (`SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:50,508,569,577`, commit `71caaf0`). The bot interactive mode has the same guard (`SYSTEM-headless-client/src/HeadlessClient.cs:32,425-429,457,463`).
- **[untested]** Unity calls `cleanup_my_mining_sessions` on startup to clear stale sessions from a previous run (`MiningManager.cs:207-212`; reducer `lib.rs:3280-3313`, commit `71caaf0`).
- **[untested]** Unity extraction requests use the crystal's `Count`, not a hard-coded 1 (`MiningManager.cs:299`, commit `53f49d6`).
- **[untested]** Client source-movement prediction must clamp to `destination`. Symptom: sources flew past their target on screen. Fix: clamp when arc distance reaches the destination (`SYSTEM-client-3d/Assets/Scripts/WavePacket/Movement/ServerDrivenMovement.cs:191-194`, commit `d8cca36`). The server only writes rows on state change (`lib.rs:5756-5770`, 5801-5814), so clients must compute position from `position`, `velocity` and `state_start_timestamp`.

## 4. Transfers and tunnel charging

- **[verified]** Tunnel charging lives in the arrival handlers that `game_loop` actually calls. Symptom: tunnels stayed at 0% while packets were routed. Cause: the charge code was in `tick_player_transfers` and `world_sphere_pulse`, which nothing calls. Fix: commit `62bae4e`; `process_object_to_sphere_arrival` `lib.rs:4945-4963` and `process_sphere_to_sphere_arrival` `lib.rs:5004-5022`. Each arrival does:

  $$
  c' = \min(c + 1,\ 100)
  $$

  where $c$ is the tunnel's `ring_charge` before the arrival and $c'$ after. The tunnel is the one with the same `world_coords` and `cardinal_direction` as the sphere. Status becomes `Charging` if it was `Inactive`. The charge is +1 per arrival, not per packet. Bots took North from 0% to 100% and `activate_tunnel` fired (`.claude/current-session-status.md:334-351`).
- **[verified]** `debug_test_tunnel_charging(direction)` charges one tunnel on world (0,0,0) by +1 (`lib.rs:2216-2251`, commit `62bae4e`).
- **[verified]** Transfer batching. `initiate_transfer` splits a request into batches (`create_transfer_batches`, `lib.rs:3721-3769`; call at 3783):

  $$
  b_f \le 5,\qquad \sum_f b_f \le 30
  $$

  where $b_f$ is the count of frequency $f$ in one batch. Each batch becomes one `packet_transfer` row (`lib.rs:3805-3916`). The bot's 128-packet transfer went through this. Frequencies are keyed by $\mathrm{round}(100 \cdot \text{freq})$ (3735).
- **[verified]** Departure limit: at most one `PendingAtObject` transfer per source object per 2 s pulse (`lib.rs:5098-5126`). This spaces batches out.
- **[untested]** Multi-hop routing (Floyd-Warshall). Symptom: packets passed intermediate spheres without stopping. Fix: commit `ccfa8c3` (2025-12-25) added a precomputed next-hop table (`lib.rs:78-307`) and `initiate_transfer` stores the full sphere route (`lib.rs:3853-3881`). Neighbor rule:

  $$
  d(i,j) < 250
  $$

  where $d(i,j)$ is the straight-line distance between spheres $i$ and $j$ (`MAX_NEIGHBOR_DISTANCE`, `lib.rs:84`). Route Forward(5) → NorthForward(11) → North(1) was checked in Unity in December 2025, not in the February bot runs; those runs stored to a device near the bot, which likely used a single sphere (the route is built only when the two nearest spheres differ, 3857-3881).
- **[verified]** Transfers are server-timed. Travel time per leg (`lib.rs:5422-5450`):

  $$
  t = \left\lceil \frac{d + v}{5} \right\rceil \ \text{s}
  $$

  where $d$ is the straight-line leg distance, $v$ is the vertical change (9 for Object↔Sphere legs, 0 for Sphere↔Sphere) and 5 is `PACKET_SPEED` in units per second (`lib.rs:19`).
- **[verified]** Storage limit: one storage device per player (`lib.rs:4365-4371`). `capacity_per_frequency` is 1000 (4379).
- **[verified]** `initiate_transfer` checks ownership: the destination device must belong to the caller (`lib.rs:3798-3801`).
- **[legacy]** Old pipeline driven by `state` strings (`PlayerPulse`, `InTransit`, `Completed`): `complete_transfer` (`lib.rs:3927`), `tick_player_transfers` (4024), `world_sphere_pulse` (4113). Not called by `game_loop` or any client. The deprecated `PacketTransfer` fields `player_id`, `destination_device_id` and `state` are still written (`lib.rs:618-628`, 3892-3902).

## 5. Tunnels and travel

- **[verified]** `activate_tunnel` requires charge ≥ 100 and status `Charging` (`lib.rs:6066-6073`). It connects only if the adjacent world row already exists (6083-6100). Bots connected (0,0,0) → (0,1,0).
- **[verified]** The bot activates any tunnel it sees at ≥ 100 and `Charging` from `AssessWorld` (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:484-492`).
- **[untested]** Tunnel decay every 5 minutes (`lib.rs:6116-6169`): `Charging` loses 0.5, `Active` loses 1.0, `Active` below 50 drops to `Charging`, 0 drops to `Inactive` and clears the connection. Genesis (0,0,0) tunnels are exempt (6126-6129), so the February runs never exercised decay.
- **[untested]** Unity travel ordering (new, never compiled): set `GameData.CurrentWorldCoords` before `WorldManager` initializes; `WorldManager.Start()` reloads the world if it differs ("context handshake", `.claude/current-session-status.md:67-71`); `LoadWorld` creates the surface before spawning players, then replays join events. See `.claude/inventory-2026-12-20.md` section 5.4.
  - Doc conflict: `.claude/current-session-status.md:95-96` says travel goes through `SceneTransitionManager.TransitionToWorld()` and a scene load. In code both scene names are `"WorldScene"` (`SYSTEM-client-3d/Assets/Scripts/Game/SceneTransitionManager.cs:19,22`), so no scene load happens; `WorldManager.OnWorldTransitionStartedEvent` calls `LoadWorld` directly (`SYSTEM-client-3d/Assets/Scripts/Game/WorldManager.cs:270-282`).

## 6. Auth, session, player

- **[verified]** Login migrates a player row to the caller's new identity when the account already has a player under another identity (`lib.rs:963-986`). Added so headless clients can reconnect with new identities.
- **[untested]** `create_player` restores, in order: a `logged_out_player` row for the same identity (`lib.rs:1217-1246`); an active player of the same account, re-keyed to the new identity (1257-1279); a `logged_out_player` row for the same account, restored under the new identity (1281-1313). Only then does it create a new player at the north pole of (0,0,0).
- **[untested]** Position persistence. `__identity_disconnected__` copies world, position and rotation into `logged_out_player` and deletes the player row (`lib.rs:1539-1578`). `create_player` restores them (1232-1234, 1299-1301). Clients must send positions: every 0.1 s (`SYSTEM-client-3d/Assets/Scripts/Game/PlayerController.cs:90,589`; `SYSTEM-headless-client/src/World/WorldManager.cs:68,501,566`). `CLAUDE.md:937-948`.
- **[untested]** Disconnect cleanup: `__identity_disconnected__` also marks the caller's active mining sessions inactive and decrements each source's `active_miner_count` (`lib.rs:1581-1604`). Without it, sources keep phantom miners. `CLAUDE.md:932-935`.
- **[untested]** Unity must set `GameData.PlayerIdentity` on connect. Symptom: "PlayerIdentity has no value" everywhere in the transfer UI. Fix: `SYSTEM-client-3d/Assets/Scripts/Game/GameManager.cs:606-610` (commit `cf718a1`).
- **[untested]** `ensure_player_inventory` creates an empty inventory if missing and is a no-op otherwise (`lib.rs:3560-3588`, commit `cf718a1`). Only called by Unity as a fallback when the transfer window finds no inventory (`SYSTEM-client-3d/Assets/Scripts/Game/TransferWindow.cs:259-266`). Inventory is otherwise created on first capture (`lib.rs:3197-3208`) or claim (5986-5994).
- **[untested]** Login state ordering in Unity: `GameData.Username` must be set before session creation (`CLAUDE.md` "Login and Scene Transition Flow (CRITICAL)"). Client-only.

## 7. Bots (automaton)

- **[verified]** Mining-start race. Symptom: 3 bots looped `StartMining → FindOrb`. Cause: the state acted only when `TimeInState < 0.5`, which the 0.5 s tick often missed, and it relied on `IsMining`, which is false once a short session has ended. Fix: subscribe to `MiningSession.OnInsert` and confirm when a row for our identity and target source appears (`SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:28-31,72,80-116`); check that flag first (249-257); request mining once per state entry with `MiningStartRequested` (270-277); time out after 5 s only if never confirmed (278-287). Flags reset on entry to `StartMining` (517-523) and in `ResetForNewState` (`SYSTEM-headless-client/src/Automaton/AutomatonState.cs:160-173`). `AutomatonRunner.Enable()` calls `Initialize()` (`SYSTEM-headless-client/src/Automaton/AutomatonRunner.cs:79`). `.claude/current-session-status.md:318-332`. Uncommitted until `4b47f09`.
- **[verified]** Storage creation by the automaton. Symptom: no storage, so the loop never transferred. Fix: after 5 s in `FindStorage` with nothing within 100 units, call `create_storage_device` at the bot's position, once (`AutomatonAgent.cs:356-372`, commit `9dc3113`).
- **[verified]** `StorageCreationAttempted` flag prevents repeat creation calls within one `FindStorage` entry (`AutomatonState.cs:155-158`, reset at 171; commit `9dc3113`).
- **[verified]** `TickTransfer` timing bug. Symptom: the bot never left `Transfer`. Cause: it only acted when `TimeInState < 0.5`, and with a 0.5 s tick (`SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs:82`) the first tick could come later. Fix: act on the first tick, call `initiate_transfer` once, then transition (`AutomatonAgent.cs:404-437`, commit `9dc3113`).
- **[verified]** Per-bot identity: each bot needs its own token file (`--Storage:TokenFilePath=.token-botN`, `.claude/current-session-status.md:360-362`). Commit `4b47f09` added the token files to `.gitignore`.

## 8. Client constants and WebGL

- **[untested]** None of the WebGL fixes in `CLAUDE.md` involved server data. All are client-only: template variables (`CLAUDE.md` "WebGL Template Variables Not Replacing"), shader null and magenta spires (`CLAUDE.md:786`, commits `7a3e284`, `e702d12`), development console, `BuildConfiguration` async load (`CLAUDE.md:555`). The closest to server data:
  - The spire shader crash was triggered when `quantum_tunnel` rows arrived (`QuantumTunnelInsertedEvent`, commit `e702d12`), but the fix was client material creation.
  - Connection target: WebGL uses module `system-test` on maincloud, the editor `system` on localhost, chosen by runtime platform (`CLAUDE.md:669`). A leftover `Assets/StreamingAssets/build-config.json` points the editor at the wrong server (`CLAUDE.md:745`). This picks the database, not its contents.
- **[untested]** Frequencies are radians on the server: 0, 1.047, 2.094, 3.142, 4.189, 5.236 (`lib.rs:60-76`). Doc conflict: `CLAUDE.md:299` lists them as fractions 0, 1/6, 1/3, 1/2, 2/3, 5/6.

## 9. Known bugs not to reproduce

1. **[broken]** World growth deadlock. `init_worlds` makes 7 world rows (`lib.rs:1493-1532`), but only (0,0,0) gets spires and circuits (`lib.rs:6342-6346`). `activate_tunnel` sets `connected_to_world` only if the neighbor exists (6092-6098). `check_and_spawn_world` creates a world only when an active tunnel already points at it (6286-6302), which `activate_tunnel` never sets for a missing world, and it returns early for existing worlds (6281-6284), so the six neighbors never get spires. Nothing calls it. `.claude/inventory-2026-12-20.md` section 3.7.
2. **[broken]** `travel_to_world` has no tunnel or proximity check. It only checks that the target world exists (`lib.rs:1408-1417`), then moves the caller to that world's north pole (1419-1436). Any client can go to any existing world.
3. **[broken]** `FromWorld == ToWorld` in `WorldTransitionStartedEvent`. `TunnelTravelTrigger.TryTravel` overwrites `GameData` (`SYSTEM-client-3d/Assets/Scripts/Game/TunnelTravelTrigger.cs:193`) before it reads `FromWorld` from it (198). Only logs read `FromWorld` today.
4. **[broken]** Expired sessions are never cleaned up. `cleanup_expired_sessions` (`lib.rs:1120-1149`) is called only from the dead `tick` (`lib.rs:1687`). `restore_session` deactivates an expired session only when someone tries to use it (1036-1048). `__identity_disconnected__` does not deactivate sessions either (only the uncalled `disconnect`, 1645-1658, does).
5. **[legacy]** Delete + insert instead of a primary-key update, everywhere. `lib.rs` has 80 `.delete(` calls, 117 `.insert(` calls and 0 `.update(` calls. Examples: `update_player_position` (`lib.rs:1380-1381`, the hottest path, 10 times per second per player), `login` session deactivation (926-927), `game_loop` tick counter (4813-4814), every arrival handler (4942-4943, 4958-4959, 4970-4971). Use the primary-key update in 2.x.
6. **[broken]** Any `Err` inside `game_loop` rolls back the whole tick, including the tick-counter increment. `process_packet_transfers` (`lib.rs:4908-4910`) and `ten_second_pulse` (5246, 5252, 5260, 5271) use `?`. Example: a storage device deleted mid-transfer makes `process_sphere_to_object_arrival` return `Err` (5045-5048) on every tick. Looks wrong (from code, not observed): the counter then never advances, so pulses and decay stop for good.
7. **[legacy]** Duplicated logic with an inconsistent rule. Five copies of the frequency-merge loop (`lib.rs:3988-4000`, 4053-4066, 4148-4160, 4189-4201, and `add_to_buffer` 5478-5492) and six copies of the tunnel-charge block (3956-3973, 4074-4091, 4209-4226, 4946-4963, 5005-5022, 2236-2245). The legacy copies move `Inactive → Charging` only when charge ≥ 100 (3968, 4082, 4217); the live arrival handlers do it on any charge (4954-4956, 5013-5015). The live rule is the verified one. `.claude/inventory-2026-12-20.md` section 3.4.
8. **[broken]** Frequency matching is inconsistent: tolerance 0.01 (`lib.rs:2987`, 5482), 0.001 (3003), $\mathrm{round}(100 \cdot f)$ keys (3164, 3457, 3735, 3816, 6002), and exact `f32::to_bits` in `merge_sphere_transfers` (5172). The exact-bits merge splits 1.047 and $\pi/3$ into two entries. It also resets amplitude to 1.0 and phase to 0 (5181-5186).
9. **[broken]** The routing table is one `OnceLock` static for the whole module (`lib.rs:88`), built from whichever world calls first (276-294). Routes on any other world use the wrong spheres or none. Spheres created after the first build are never in it. `get_route` returns a partial route when no path exists (245-248).
10. **[broken]** Client-predicted travel with no rollback. Unity sets the new world and loads it before the server answers (`TunnelTravelTrigger.cs:190-200`). If `travel_to_world` fails (for example the world does not exist, `lib.rs:1413-1417`), nothing reverts the client. The bot's `World/WorldManager` travel was not checked.
11. **[broken]** `AutomatonConfig` is not bound from configuration. `HeadlessClient.cs:294-298` builds it inline with only `AutomationEnabled` and `VerboseLogging`; every other key in `SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs` always uses its code default.
12. **[broken]** Missing server checks: `start_mining_v2` has no range, world or source-state check (`lib.rs:2847-2919`); `activate_tunnel` has no caller, ownership or proximity check (6056-6108); `create_storage_device` takes any position (4357-4391). `CLAUDE.md:303` "Server validates all captures" overstates this.
13. **[broken]** `packet_transfer` rows are never deleted. Arrival marks them `completed = true` and re-inserts (`lib.rs:5072-5079`). The table grows forever.
14. **[broken]** `distribution_sphere.transit_buffer` is only ever added to (`lib.rs:4938`, 4997). Nothing drains it ("unlimited capacity", 571).
15. **[broken]** `merge_sphere_transfers` keeps only the first transfer's destination (`lib.rs:5161-5201`). Transfers that share a sphere and next hop but go to different storage devices are delivered to the first one.
16. **[broken]** `depart_sphere_to_object` reads the sphere at `current_leg - 1` (`lib.rs:5324`) while arrivals use `current_leg` (4989). For multi-hop routes the final-leg ETA is computed from the previous sphere.
17. **[broken]** `initiate_transfer` checks storage capacity against `stored_composition` loaded once (`lib.rs:3834-3847`). It ignores earlier batches in the same call and transfers already in flight, so storage can exceed `capacity_per_frequency`. Delivery (5050-5054) has no cap.
18. **[broken]** `claim_mining_session_packets` (`lib.rs:5952-6038`) claims every extraction of the player, not just the named session, ignores arrival time and skips the 300 cap.
19. **[broken]** Extraction rows can leak. If capture fails (for example inventory full, `lib.rs:3186-3188`) the row stays; the only cleanup, `cleanup_old_extractions` (1989-2007), is called only by the dead `tick`.
20. **[broken]** `mining_session` rows are never deleted, only set inactive (`lib.rs:3245-3251`, 3295-3299, 1599-1603). Client `OnDelete` handlers therefore never fire, including the bot's claim fallback (`SYSTEM-headless-client/src/Mining/MiningController.cs:396-414`) and Unity's `HandleMiningSessionDeleted` (`MiningManager.cs:205`). Rows accumulate.
21. **[broken]** Bot transfer checks: `TickCompleteTransfer` looks for `SourceObjectType == "inventory"` (`AutomatonAgent.cs:458`) but the server writes `"Player"` (`lib.rs:3903`), so the check never matches; it works only because the inventory is debited at once. `TickFindStorage` picks the nearest device of any owner (`AutomatonAgent.cs:345-354`), and `initiate_transfer` rejects devices the bot does not own (`lib.rs:3798-3801`).
22. **[broken]** `spawn_spires_for_world` (`lib.rs:6172-6244`) puts spheres at radius 300, while `spawn_all_26_spires` puts them at 310 (4689-4705). Any world built by `check_and_spawn_world` would differ from Genesis.
23. **[broken]** PINs are not hashed: `hash_pin` returns `"hashed_" + pin` (`lib.rs:798-801`), and a failed login logs both the stored and the given value (903-904). Session tokens are predictable (803-813).
24. **[untested]** Looks wrong: `__identity_disconnected__` takes `account_id` from any `player_session` row of the identity (`lib.rs:1549-1553`), not from `player.account_id` as `disconnect` does (1630). With no session row the logged-out row loses its account link, and an account-based restore (1282-1284) cannot find it.
25. **[untested]** Looks wrong: horizontal source movement arrives only if one tick lands within 1.2 units of the destination (`lib.rs:5743-5756`). A stalled loop can skip past it and the source keeps circling.
26. **[legacy]** `extract_packets_v2` computes an extraction rate of 10% per crystal (`lib.rs:2996-2999`) but never uses it.
27. **[untested]** Tunnel connections are one-way. `activate_tunnel` sets `connected_to_world` only on the source tunnel (`lib.rs:6088-6104`); the neighbor has no spires, so there is no tunnel back.

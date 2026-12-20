# 07 Bot automaton

How the headless bots play the game: the Automaton finite state machine (FSM), the helper systems it drives (sensing, movement, mining, inventory), the older interactive behavior machine, and how bots are launched. Server rules the bot depends on are cited where the bot's behavior hinges on them; the full rules live in files 01-05.

## 1. Where the FSM runs

- **[verified]** Automaton mode is on when the bound config key `AutomatonMode` is true (default `false`, `SYSTEM-headless-client/src/Config/ClientConfig.cs:23`). `AutomatonBotName` (default `"Bot1"`, `ClientConfig.cs:29`) is used only in log lines (`SYSTEM-headless-client/src/HeadlessClient.cs:84`, `:309`).
- **[verified]** After login and player creation, if `AutomatonMode` is true, `HeadlessClient` builds an `AutomatonRunner` and calls `Enable()` (`HeadlessClient.cs:291-309`). Otherwise it builds the interactive `BehaviorStateMachine` (`HeadlessClient.cs:311-325`, section 9).
- **[verified]** The `AutomatonConfig` is built inline with only `AutomationEnabled = true` and `VerboseLogging = true` (`HeadlessClient.cs:294-298`). It is not bound from appsettings, environment or command line. Every other value is the code default in section 3.
- **[verified]** Main loop: about every 16 ms (`HeadlessClient.cs:109`) it updates, in order, `WorldManager`, `SourceDetector`, `MiningController`, then the runner (`HeadlessClient.cs:113-139`).
- **[verified]** Frame time is clamped: if the measured step exceeds 0.1 s it is replaced by 0.016 s (`HeadlessClient.cs:119-120`).
- **[verified]** `AutomatonRunner.Update` ticks the agent only when enabled and at least `TickIntervalSeconds` (0.5 s) have passed since the last tick (`SYSTEM-headless-client/src/Automaton/AutomatonRunner.cs:114-139`).
- **[verified]** `Enable()` subscribes the agent to `MiningSession.OnInsert` (`AutomatonRunner.cs:79`, `SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs:62-75`) and calls `Start()` (`AutomatonRunner.cs:81-84`). `Start()` resets `ConsecutiveFailures` and goes `Idle -> FindOrb` with reason `ManualOverride` (`AutomatonAgent.cs:121-132`).
- **[untested]** `Stop()` stops mining if active, stops walking, clears targets and goes to `Idle` (`AutomatonAgent.cs:137-155`). Called on shutdown via `Disable()` (`HeadlessClient.cs:500`, `AutomatonRunner.cs:90-97`).
- **[legacy]** `AutomatonRunner.Toggle`, `ForceStart`, `ForceStop`, `GetStatus`, `GetStateTimings` have no callers outside the runner (`AutomatonRunner.cs:102-221`). Only `GetStatusString` is used, by the 10 s status log (`HeadlessClient.cs:175-178`).

## 2. States, transitions and timeouts

State enum: `SYSTEM-headless-client/src/Automaton/AutomatonState.cs:7-63`. Verified loop from the February runs:

```text
Idle -> FindOrb -> StartMining -> CollectPackets -> FindStorage -> Transfer -> CompleteTransfer -> AssessWorld -> FindOrb
```

### 2.1 Tick rules (all states)

- **[verified]** Nothing runs when `AutomationEnabled` is false or the state is `Idle` (`AutomatonAgent.cs:162-165`).
- **[verified]** Global state timeout is checked before the state logic. If time in state exceeds `StateTimeoutSeconds` (300 s), the tick only handles the timeout and returns (`AutomatonAgent.cs:167-173`).
- **[verified]** `TransitionTo` ignores a transition to the current state; it does not reset the state timer in that case (`AutomatonAgent.cs:507-510`).
- **[verified]** A real transition records the reason, resets the state timer, and clears `StorageCreationAttempted` and `MiningStartRequested` (`AutomatonAgent.cs:512-515`, `AutomatonState.cs:168-173`). Entering `StartMining` also clears the session-confirmation fields (`AutomatonAgent.cs:518-523`).
- **[verified]** Time in state is wall-clock time since entry (`AutomatonState.cs:133-138`).

### 2.2 Timeout handling (`HandleStateTimeout`, `AutomatonAgent.cs:533-558`)

- **[untested]** Each timeout adds 1 to `ConsecutiveFailures`.
- **[untested]** `StartMining`, `CollectPackets` time out to `FindOrb` (reason `Timeout`).
- **[untested]** `FindStorage`, `Transfer`, `CompleteTransfer` time out to `AssessWorld` (reason `Timeout`).
- **[untested]** `AssessWorld` times out to `FindOrb`.
- **[broken]** `FindOrb` times out to `FindOrb`, which `TransitionTo` ignores. The timer is never reset, so after 300 s in `FindOrb` every tick hits the timeout branch and returns. The bot stops exploring and never picks a source again. Found by reading the code, not observed.

### 2.3 State table

| State | Entry actions | Per-tick logic and exits | Source |
|---|---|---|---|
| **[untested]** `Idle` | `Stop()` clears targets, stops mining and walking. | No logic. `Start()` leaves to `FindOrb` (`ManualOverride`). | `AutomatonAgent.cs:121-155` |
| **[verified]** `FindOrb` | Timer reset. | If any source is in range and `GetRichestSource()` returns one: set `TargetSourceId`, go `StartMining` (`SourceFound`). Else, if not walking: pick a random angle and walk `ExploreWanderDistance` (50) units. `FindOrbTimeoutSeconds` (30) only adds a log line. | `AutomatonAgent.cs:204-238` |
| **[verified]** `StartMining` | Clears session confirmation. | No target: go `FindOrb` (`NoSourcesAvailable`). Session confirmed by `OnInsert` for the target: record inventory count, go `CollectPackets` (`MiningSessionStarted`). Else if `IsMining` on the target: same. Else, once per state entry (`MiningStartRequested`), call `StartMiningWithDefaultCrystal(target)`. If still unconfirmed after 5 s: `ConsecutiveFailures++`, go `FindOrb` (`MiningStartFailed`). | `AutomatonAgent.cs:240-288` |
| **[verified]** `CollectPackets` | Inventory count saved by the caller. | If inventory fraction ≥ `InventoryFullThreshold` (0.9): stop mining, go `FindStorage` (`InventoryFull`). If not mining: wait while packets are in flight; then go `FindStorage` (`PacketsCollected`) if inventory > 0, else `FindOrb` (`SourceDepleted`). | `AutomatonAgent.cs:290-334` |
| **[verified]** `FindStorage` | Timer reset, `StorageCreationAttempted` cleared. | Find nearest `storage_device` within `StorageSearchRange` (100). None: after 5 s, once, call `CreateStorageDevice(x, y, z, "AutoStorage")` at own position; after 10 s go `FindOrb` (`NoStorageAvailable`). Found: set `TargetStorageId`; if within `StorageInteractionRange` (15) stop walking, go `Transfer` (`StorageReached`); else if not walking, walk toward it for the straight-line distance. | `AutomatonAgent.cs:336-402` |
| **[verified]** `Transfer` | Timer reset. | No target storage: go `FindStorage` (`TransferFailed`). Empty inventory: go `AssessWorld` (`TransferComplete`). Else call `InitiateTransfer(composition, TargetStorageId)` once and go `CompleteTransfer` (`TransferInitiated`) on the same tick. | `AutomatonAgent.cs:404-437` |
| **[verified]** `CompleteTransfer` | Timer reset. | Inventory count 0: reset `ConsecutiveFailures`, go `AssessWorld` (`TransferComplete`). Else, if no `packet_transfer` row with `source_object_type == "inventory"` and `!completed` exists and time > 2 s: log; if time > `TransferTimeoutSeconds` (30): `ConsecutiveFailures++`, go `AssessWorld` (`TransferTimeout`). | `AutomatonAgent.cs:439-476` |
| **[verified]** `AssessWorld` | Timer reset. | Every tick: for every `quantum_tunnel` with `ring_charge ≥ TunnelActivationThreshold` (100) and `tunnel_status == "Charging"`, call `ActivateTunnel(tunnel_id)`. After more than 1 s in state go `FindOrb` (`AssessmentComplete`). | `AutomatonAgent.cs:478-499` |

Notes on the table:

- **[verified]** Inventory-full test (`AutomatonAgent.cs:293-295`, `SYSTEM-headless-client/src/Inventory/InventoryTracker.cs:12`):

$$
\frac{n}{300} \ge 0.9
$$

where $n$ is the bot's inventory `total_count` as tracked by `InventoryTracker`. So the bot heads for storage at 270 packets or more.

- **[verified]** The 5 s mining-start window and the `OnInsert` confirmation are the February fix for bots looping `StartMining -> FindOrb` when sessions finished before the `IsMining` check (`.claude/current-session-status.md:318-332`; code at `AutomatonAgent.cs:28-31`, `:80-116`, `:249-287`).
- **[verified]** `OnMiningSessionInsert` confirms only if the session belongs to this bot's identity, the state is `StartMining`, and `session.source_id == TargetSourceId` (`AutomatonAgent.cs:93-115`).
- **[verified]** The `StorageCreationAttempted` flag and immediate `Transfer -> CompleteTransfer` step are February fixes (`.claude/current-session-status.md:300-304`).
- **[untested]** `CompleteTransfer` checks any player's inventory transfers, not only this bot's (`AutomatonAgent.cs:455-463`).
- **[untested]** The transfer timeout path. Typical causes from the server rules: storage not owned by the bot (`SYSTEM-server/src/lib.rs:3798-3801`), or storage at its per-frequency cap of 1000 (`lib.rs:4379`, `:3834-3847`). The bot sends its whole composition every time (`AutomatonAgent.cs:420-434`), so one full frequency fails the whole call.
- Looks wrong: `FindStorage` accepts any storage device in range, including other players' devices (`AutomatonAgent.cs:345-354`), but `initiate_transfer` rejects storage the caller does not own (`lib.rs:3798-3801`). In multi-bot runs a bot near another bot's device never creates its own and falls into the 30 s transfer timeout.
- Looks wrong: `create_storage_device` allows one device per player (`lib.rs:4365-4371`). A bot whose own device is more than 100 units away retries creation every `FindStorage` visit and always fails.
- Looks wrong: `FindStorage` and `AssessWorld` do not filter by world. `AssessWorld` activates any ready tunnel on any world.
- **[verified]** Several bots may call `ActivateTunnel` on the same tunnel in the same second. Only the first succeeds; the server rejects later calls because status is no longer `Charging` (`lib.rs:6066-6073`).

### 2.4 Transition reasons (`AutomatonState.cs:68-108`)

| Reason | Used by | Status |
|---|---|---|
| `SourceFound` | FindOrb -> StartMining | **[verified]** |
| `NoSourcesAvailable` | StartMining -> FindOrb (no target) | **[untested]** |
| `MiningSessionStarted` | StartMining -> CollectPackets | **[verified]** |
| `MiningStartFailed` | StartMining -> FindOrb after 5 s | **[untested]** |
| `InventoryFull` | CollectPackets -> FindStorage | **[verified]** |
| `PacketsCollected` | CollectPackets -> FindStorage | **[verified]** |
| `SourceDepleted` | CollectPackets -> FindOrb | **[untested]** |
| `StorageReached` | FindStorage -> Transfer | **[verified]** |
| `NoStorageAvailable` | FindStorage -> FindOrb | **[untested]** |
| `TransferInitiated` | Transfer -> CompleteTransfer | **[verified]** |
| `TransferFailed` | Transfer -> FindStorage | **[untested]** |
| `TransferComplete` | Transfer/CompleteTransfer -> AssessWorld | **[verified]** |
| `TransferTimeout` | CompleteTransfer -> AssessWorld | **[untested]** |
| `AssessmentComplete` | AssessWorld -> FindOrb | **[verified]** |
| `Timeout` | Global state timeout | **[untested]** |
| `ManualOverride` | Start / Stop | **[verified]** |
| `ExploreTimeout`, `MiningInterrupted`, `StorageFound`, `TunnelActivated`, `WorldChanged`, `Error`, `AutomationDisabled` | Never used | **[legacy]** |

### 2.5 Context fields (`AutomatonState.cs:113-184`)

| Field | Meaning | Status |
|---|---|---|
| `TargetSourceId` | Source chosen in FindOrb | **[verified]** |
| `TargetStorageId` | Storage chosen in FindStorage | **[verified]** |
| `ActiveTransferId` | Never set | **[legacy]** |
| `StateEnteredAt` / `TimeInState` | State timer | **[verified]** |
| `InventoryCountAtStateEntry` | Inventory at CollectPackets entry; only used in a log line | **[verified]** |
| `ConsecutiveFailures` | Counted and reported; nothing acts on it (no backoff, no abort) | **[untested]** |
| `LastTransitionReason` | For status output | **[verified]** |
| `StorageCreationAttempted` | One create call per FindStorage visit | **[verified]** |
| `MiningStartRequested` | One start call per StartMining visit | **[verified]** |

## 3. `AutomatonConfig` values

All defaults from `SYSTEM-headless-client/src/Automaton/AutomatonConfig.cs`. None can be changed at launch (section 1).

| Key | Default | Used? | Status |
|---|---|---|---|
| `MiningRange` | 20 (line 14) | Not read; `SourceDetector` has its own 20 | **[legacy]** |
| `FindOrbTimeoutSeconds` | 30 (line 19) | Log line only (`AutomatonAgent.cs:224-228`) | **[legacy]** |
| `ExploreWanderDistance` | 50 (line 24) | FindOrb wander length | **[verified]** |
| `InventoryFullThreshold` | 0.9 (line 31) | CollectPackets exit | **[verified]** |
| `PacketCollectionTimeoutSeconds` | 10 (line 36) | Not read | **[legacy]** |
| `MaxPacketsInFlight` | 5 (line 41) | Read in an empty `if` (`AutomatonAgent.cs:330-333`) | **[legacy]** |
| `StorageSearchRange` | 100 (line 48) | FindStorage search radius | **[verified]** |
| `StorageInteractionRange` | 15 (line 53) | FindStorage arrival radius | **[verified]** |
| `TransferTimeoutSeconds` | 30 (line 58) | CompleteTransfer timeout | **[untested]** |
| `TunnelActivationThreshold` | 100 (line 65) | AssessWorld activation test | **[verified]** |
| `ExploreNewWorlds` | true (line 70) | Not read; bots never travel | **[legacy]** |
| `AutomationEnabled` | true (line 77) | Gates runner and agent | **[verified]** |
| `TickIntervalSeconds` | 0.5 (line 82) | Runner tick spacing | **[verified]** |
| `StateTimeoutSeconds` | 300 (line 87) | Global state timeout | **[untested]** |
| `VerboseLogging` | true (line 92) | Transition logs | **[verified]** |

Other fixed numbers inside the agent: mining-start wait 5 s (`AutomatonAgent.cs:278`), storage-create delay 5 s and give-up 10 s (`:359`, `:366`), transfer "maybe failed" log after 2 s (`:465`), AssessWorld dwell 1 s (`:495`), storage device name `"AutoStorage"` (`:364`).

## 4. Finding sources

File: `SYSTEM-headless-client/src/Sensing/SourceDetector.cs`.

- **[verified]** `MINING_RANGE = 20` and `SCAN_INTERVAL = 1.0` s (`SourceDetector.cs:18-19`). A full scan runs once per second (`:57-64`) and once at startup (`HeadlessClient.cs:283`).
- **[verified]** In-range test, per source, over every `wave_packet_source` row (`SourceDetector.cs:79-95`, distance at `SYSTEM-headless-client/src/World/WorldManager.cs:572-578`):

$$
\lVert \mathbf{s} - \mathbf{p} \rVert = \sqrt{(s_x-p_x)^2 + (s_y-p_y)^2 + (s_z-p_z)^2} \le 20
$$

where $\mathbf{p}$ is the bot's local position and $\mathbf{s}$ the source's stored `position`.

- **[verified]** New sources inside range are also added immediately from `WavePacketSource.OnInsert` (`SourceDetector.cs:236-251`). Updates refresh the cached row (`:253-261`). Deletes remove it and raise exit-range (`:263-272`).
- **[verified]** `GetRichestSource` returns the in-range source with the largest `total_wave_packets`, using a strict greater-than from 0, so sources with 0 packets are never picked (`SourceDetector.cs:149-167`).
- **[untested]** No world filter: sources on every world are compared by local position.
- **[verified]** If nothing is in range, FindOrb explores (section 2.3): a uniform random heading, then a walk of 50 units.

$$
\theta \sim U[0, 2\pi), \quad f = \cos\theta, \quad r = \sin\theta
$$

where $\theta$ is the heading, $f$ the forward input and $r$ the right input passed to `StartWalkingForDistance` (`AutomatonAgent.cs:231-236`).

## 5. Mining as the bot does it

Server rules for mining are in `03-sources-mining`. Bot side only:

- **[verified]** `StartMiningWithDefaultCrystal` calls `StartMiningV2(source_id, crystal)` (`SYSTEM-headless-client/src/Mining/MiningController.cs:104-139`). If already mining the same source it does nothing; if mining another source it calls `StopMiningV2` first (`MiningController.cs:110-120`).
- **[verified]** Default crystal: six samples, amplitude 1, phase 0, count 10 each (`MiningController.cs:209-222`), at frequencies

$$
\omega_k = \frac{k\pi}{3}, \quad k = 0,1,\dots,5
$$

where $\omega_k$ is the sample `frequency` in radians (Red, Yellow, Green, Cyan, Blue, Magenta in order).

- **[verified]** "Mining" means: a `mining_session` row exists with this connection's identity and `is_active == true` (`MiningController.cs:42-58`).
- **[verified]** While mining, every `EXTRACTION_INTERVAL = 2.0` s the bot calls `ExtractPacketsV2(session_id, requests)` with one request of count 1 per crystal frequency (`MiningController.cs:25`, `:258-290`).
- **[verified]** `ExtractionTracker` records each of this player's `wave_packet_extraction` inserts and calls `CaptureExtractedPacketV2(packet_id)` once `expected_arrival` (ms since epoch) has passed (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:61-111`, `:122-138`). A failed capture is dropped, not retried (`ExtractionTracker.cs:152-155`). "Packets in flight" is the count of tracked rows (`ExtractionTracker.cs:33`).
- **[verified]** When this bot's session row is deleted while packets are still in flight, the bot calls `ClaimMiningSessionPackets(session_id)` as a fallback (`MiningController.cs:396-414`).
- **[verified]** Mining confirmation in the FSM: section 2.3, StartMining.
- Looks wrong: `HeadlessClient` also auto-mines in automaton mode. On every source entering range it starts mining if idle (`HeadlessClient.cs:420-431`), and when a session ends it starts mining the richest other source in range (`HeadlessClient.cs:460-475`). This runs beside the FSM, for example right after `CollectPackets` stops mining on the way to storage.

## 6. Inventory tracking

File: `SYSTEM-headless-client/src/Inventory/InventoryTracker.cs`.

- **[verified]** `MAX_CAPACITY = 300` (`InventoryTracker.cs:12`). `IsFull` when `TotalCount ≥ 300` (`:18`). This is a bot-side constant; the server's cap is in `04-inventory-transfers-routing-charging`.
- **[verified]** Tracks only the `player_inventory` row whose `player_id` matches the bot's player (`InventoryTracker.cs:63`, `:75`, `:87`).
- **[verified]** `TotalCount` and `Composition` are copied from the row's `total_count` and `inventory_composition` on load, insert and update; delete resets to 0 (`InventoryTracker.cs:44-59`, `:85-101`).
- **[verified]** The transfer call sends `Composition` unchanged as the `composition` argument: `InitiateTransfer(composition: Vec<WavePacketSample>, destination_device_id: u64)` (`AutomatonAgent.cs:420-434`; server signature `SYSTEM-server/src/lib.rs:3775`). The server splits it into batches.
- **[verified]** Frequency-to-colour buckets used for display (radians): red below 0.5, yellow below 1.3, green below 2.5, cyan below 3.5, blue below 4.5, else magenta (`InventoryTracker.cs:139-147`; same thresholds in `SourceDetector.cs:220-232`, `MiningController.cs:302-310`).

## 7. Movement

File: `SYSTEM-headless-client/src/World/WorldManager.cs`.

### 7.1 Constants and start position

- **[verified]** `WORLD_RADIUS = 300`, `SURFACE_OFFSET = 1`, `POSITION_UPDATE_INTERVAL = 0.1` s, `WALK_SPEED = 10` units/s (`WorldManager.cs:66-69`).
- **[verified]** Default position is the north pole at (0, 301, 0) with identity rotation (`WorldManager.cs:98-99`); after login it is replaced by the server `player.position` and `rotation` (`WorldManager.cs:126-131`, `HeadlessClient.cs:260-263`).

### 7.2 Walking

- **[verified]** Three walk modes: for a duration, for a distance, or indefinitely (`WorldManager.cs:181-220`). Inputs are clamped to [-1, 1]. `StopWalking` zeroes everything (`:226-236`). `IsWalking` is true while a duration is non-zero or a distance remains (`:87`).
- **[verified]** Per frame, the bot moves on the tangent plane, then snaps back to the walking radius (`WorldManager.cs:386-445`, `:519-556`):

$$
\mathbf{m} = v\,\Delta t\,(f\,\hat{\mathbf{F}} + r\,\hat{\mathbf{R}}), \qquad
\mathbf{p}' = 301 \cdot \frac{\mathbf{p} + \mathbf{m}}{\lVert \mathbf{p} + \mathbf{m} \rVert}
$$

where $v = 10$ is `WALK_SPEED`, $\Delta t$ the clamped frame time, $f$ and $r$ the forward and right inputs, $\hat{\mathbf{F}}$ the bot's forward vector (rotation applied to $(0,0,1)$) projected onto the tangent plane and normalised, $\hat{\mathbf{R}} = \hat{\mathbf{U}} \times \hat{\mathbf{F}}$ with $\hat{\mathbf{U}} = \mathbf{p}/\lVert\mathbf{p}\rVert$, $\mathbf{p}$ the old position and $\mathbf{p}'$ the new one.

- **[verified]** Distance travelled per frame is counted as

$$
\delta = v\,\Delta t\,\sqrt{f^2 + r^2}
$$

and a distance walk stops when the running total of $\delta$ reaches the requested distance (`WorldManager.cs:531-555`).

- **[verified]** After each move the rotation is rebuilt so local up equals the surface normal, keeping the projected forward (`WorldManager.cs:725-768`).
- **[verified]** Direction to a target, used by FindStorage (`WorldManager.cs:583-628`):

$$
\mathbf{t} = (\mathbf{g} - \mathbf{p}) - \big((\mathbf{g} - \mathbf{p})\cdot\hat{\mathbf{U}}\big)\hat{\mathbf{U}}, \qquad
f = \mathbf{t}\cdot\hat{\mathbf{F}}, \quad r = \mathbf{t}\cdot\hat{\mathbf{R}}
$$

where $\mathbf{g}$ is the target position and $\mathbf{t}$ the offset projected onto the tangent plane. FindStorage then normalises $(f, r)$ and walks the straight-line distance to the target (`AutomatonAgent.cs:389-400`).

- **[verified]** Every 0.1 s, moving or not, the bot calls `UpdatePlayerPosition(position, rotation)` (`WorldManager.cs:500-505`, `:561-567`). That is 10 reducer calls per second per bot.
- **[untested]** `Rotate(deg)` yaws around the surface normal (`WorldManager.cs:450-478`). `SetPosition` and `ResetToStart` teleport on the 301 sphere (`:137-170`). Only the API, MCP and chat commands use these.

### 7.3 Plan queue **[untested]**

- **[untested]** `QueuePlan` clears any current plan and walk, enqueues `Walk`, `Rotate` or `Wait` commands and starts the first (`WorldManager.cs:262-286`).
- **[untested]** `Walk` normalises (forward, right) and walks the distance; zero direction is skipped silently. `Rotate` converts radians to degrees, rotates, sends the position, then waits 0.1 s. `Wait` waits the given seconds (`WorldManager.cs:291-329`).
- **[untested]** Next command starts when the walk ends or the wait runs out (`WorldManager.cs:334-353`).
- **[untested]** Estimated durations: walk = distance / 10, rotate = 0.1 s, wait = seconds (`WorldManager.cs:34-43`).
- **[untested]** Only the HTTP `/plan` endpoint uses the plan queue. The FSM does not.

## 8. Login, identity and token files

- **[verified]** On subscription the bot logs in with `Login(username, pin, device_info)`, waiting up to 10 s for its `session_result` row (`SYSTEM-headless-client/src/Auth/AuthManager.cs:48-72`). On failure it calls `RegisterAccount(username, display_name, pin)`, waits 1 s and logs in again (`AuthManager.cs:77-104`). It then waits 2 s and reuses its `player` row or calls `CreatePlayer(display_name)` with a 10 s timeout (`AuthManager.cs:109-152`). Details in `01-auth-session-player`.
- **[verified]** `TokenStorage` writes the `session_token` from `session_result` to `Storage:TokenFilePath` (`SYSTEM-headless-client/src/Auth/TokenStorage.cs:15-19`, `AuthManager.cs:162`). Default path `.qai-token` (`ClientConfig.cs:71`).
- **[legacy]** `LoadToken` and `ClearToken` are never called. The SpacetimeDB connection is built without a stored token (`SYSTEM-headless-client/src/Connection/SpacetimeConnection.cs:41-47`), so every run gets a fresh SpacetimeDB identity. Bots keep their account through username and PIN, not through the token file.
- **[verified]** Per-bot token paths (`.token-bot1` etc.) only keep bots from overwriting each other's file. `.qai-token` and `.bot-token` in `SYSTEM-headless-client/` are older targets of the same write.
- **[verified]** The connection subscribes to all tables (`SpacetimeConnection.cs:57-60`).

## 9. Interactive `BehaviorStateMachine` (non-automaton mode)

File: `SYSTEM-headless-client/src/Behavior/BehaviorStateMachine.cs`. Used when `AutomatonMode` is false. Not exercised in the February runs.

- **[untested]** States: `Idle`, `Mining`, `InventoryFull`, `Wandering`, `Exploring` (`BehaviorStateMachine.cs:11-18`).
- **[untested]** Config section `Behavior` (bound from appsettings): `AutoMine` true, `WanderWhenIdle` true, `WanderInterval` 20 s, `WanderDistance` 30, `IdleWanderChance` 0.4, `ExploreOnStart` true (`BehaviorStateMachine.cs:23-31`).
- **[untested]** Start: goes to `Exploring` if `ExploreOnStart` (`BehaviorStateMachine.cs:273-280`, called at `HeadlessClient.cs:322`).
- **[untested]** `Idle`: if auto-mine, not full and not mining, mine the closest source. Else, when the wander cooldown is over: with no sources in range, more than 10 s idle and a 50% roll, go `Exploring`; otherwise wander with probability `IdleWanderChance`, then reset the cooldown to `WanderInterval` (`BehaviorStateMachine.cs:103-135`).
- **[untested]** `Mining`: event-driven only (`BehaviorStateMachine.cs:137-141`). Session insert goes `Mining`; session end goes `Idle` unless full; inventory full stops mining and goes `InventoryFull` (`:211-233`).
- **[untested]** `InventoryFull`: after 10 s, wander. It never transfers (`BehaviorStateMachine.cs:143-151`). With a full inventory the agent just wanders.
- **[untested]** `Wandering`: back to `Idle` when the walk ends (`BehaviorStateMachine.cs:153-160`).
- **[untested]** `Exploring`: any source in range goes `Idle`; otherwise, whenever not walking, walk `WanderDistance` in a random direction (`BehaviorStateMachine.cs:162-185`).
- **[untested]** A source entering range while `Idle` starts mining immediately (`BehaviorStateMachine.cs:235-243`).

## 10. Launching bots

### 10.1 Arguments and config layering

- **[verified]** Config sources, later wins: `appsettings.json` (required), `appsettings.<DOTNET_ENVIRONMENT>.json` (only if the variable is set), `appsettings.local.json` (optional), environment variables, command line (`SYSTEM-headless-client/src/Program.cs:6-23`). The result is bound to `ClientConfig` (`Program.cs:25-26`).
- **[verified]** `--Key=Value` and `--Section:Key=Value` flags override bound keys. Arguments without `--` are ignored by the binder.
- **[verified]** Positional arguments are then applied on top: if there are at least 2 arguments, `args[0]` is `QAI:Username` and `args[1]` is `QAI:Pin`; if at least 3, `args[2]` is `QAI:DisplayName` (`Program.cs:29-37`). Display name defaults to `"QAI"` (`ClientConfig.cs:65`).
- Looks wrong: positions are read by index without checking for `--`. Positional arguments must come first, or a flag becomes the username.
- **[verified]** Missing username or PIN prints usage and exits with code 1 (`Program.cs:40-46`). Environment form: `QAI__USERNAME`, `QAI__PIN`.
- **[verified]** Server URL default `ws://127.0.0.1:3000`, module `system` (`ClientConfig.cs:48-49`). A URL containing `maincloud` becomes `wss://<url>` (`ClientConfig.cs:52-58`).

### 10.2 The verified 3-bot launch **[verified]**

From `.claude/current-session-status.md:356-362`, run in `SYSTEM-headless-client/` after one `dotnet build --configuration Debug`:

```bash
dotnet run --no-build bot1 1234 Bot1 --AutomatonMode=true --AutomatonBotName=Bot1 --Storage:TokenFilePath=.token-bot1 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
dotnet run --no-build bot2 1234 Bot2 --AutomatonMode=true --AutomatonBotName=Bot2 --Storage:TokenFilePath=.token-bot2 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
dotnet run --no-build bot3 1234 Bot3 --AutomatonMode=true --AutomatonBotName=Bot3 --Storage:TokenFilePath=.token-bot3 --Twitch:Enabled=false --Discord:Enabled=false --Mcp:Enabled=false
```

- **[verified]** Result recorded: North tunnel reached 100%, `activate_tunnel` connected (0,0,0) to (0,1,0) in about 2 minutes (`.claude/current-session-status.md:334-351`).
- **[verified]** `--Twitch:Enabled=false` matters because `appsettings.json` turns Twitch on.
- **[legacy]** `--Mcp:Enabled=false` does nothing; no code reads it (see `06-chat-qai`, section 8.2).
- **[untested]** Each bot still starts the HTTP API on fixed port 8080; only the first bot gets it, the others log a failure and carry on (`SYSTEM-headless-client/src/Api/CommandServer.cs:44-78`).
- **[untested]** Each bot also starts an in-game chat listener (`HeadlessClient.cs:377-387`), see `06-chat-qai`.

# Spec extraction report, 2026-12-20

Prompt: `.claude/prompts/2026-12-20-spec-extraction.md`. Source: tag `pre-upgrade-baseline` (`4b47f09`). Nothing was committed. Only `spec/` and this report were created.

## Files written

| File | Lines |
|---|---:|
| `spec/00-overview.md` | 590 |
| `spec/01-auth-session-player.md` | 411 |
| `spec/02-world-spires.md` | 209 |
| `spec/03-sources-mining.md` | 520 |
| `spec/04-inventory-transfers-routing-charging.md` | 351 |
| `spec/05-tunnels-travel-growth.md` | 170 |
| `spec/06-chat-qai.md` | 233 |
| `spec/07-bot-automaton.md` | 285 |
| `spec/90-fixes-and-pitfalls.md` | 166 |
| `spec/README.md` | 28 |

## How it was produced

- Six agents worked in parallel, each with the same brief (rules, style, tag definitions) and its own files. Each agent also wrote a notes file of open questions; those are merged below.
- Checks after writing:
  - **Citations:** all 1,184 `file:line` citations point at lines that exist in the cited file. Ten random server citations were also read against the code, and all ten matched the claim.
  - **Formulas:** three formulas written as inline code were rewritten as LaTeX display blocks (two in `01`, one in `03`).
  - **Tags:** one unbolded tag in `03` was reworded so tag counts are exact.
  - **Secrets:** no secret values appear in `spec/`.
  - **Not checked:** whether every one of the 1,184 citations supports its exact claim.

## Rules per status tag

Counted as bold tags in `spec/*.md`. A tag marks one rule, reducer, flow, table field or constant.

| File | verified | untested | legacy | broken |
|---|---:|---:|---:|---:|
| `spec/00-overview.md` | 76 | 23 | 8 | 0 |
| `spec/01-auth-session-player.md` | 47 | 63 | 21 | 4 |
| `spec/02-world-spires.md` | 28 | 12 | 3 | 1 |
| `spec/03-sources-mining.md` | 87 | 42 | 11 | 4 |
| `spec/04-inventory-transfers-routing-charging.md` | 99 | 34 | 7 | 0 |
| `spec/05-tunnels-travel-growth.md` | 28 | 38 | 0 | 9 |
| `spec/06-chat-qai.md` | 0 | 76 | 2 | 0 |
| `spec/07-bot-automaton.md` | 85 | 37 | 10 | 1 |
| `spec/90-fixes-and-pitfalls.md` | 29 | 24 | 6 | 22 |
| **Total** | **479** | **349** | **68** | **41** |

What decided the tags:
- **Verified** was limited to the February 2026 headless-bot runs. Unity was not run, so every Unity-only flow is untested.
- The January 2026 chat session falls outside that window, so all of `06` is untested.
- Agent C tagged source emission and movement verified by inference. The February bots mined sources with exactly two frequencies, which only emitted sources have.
- Multi-hop routing and the claim fallback are tagged untested. The evidence suggests neither ran: bots stored packets next to themselves, and the claim fallback is triggered by a delete that never happens.

## Open questions

45 questions after merging duplicates across agents. Each gives the doc reference, the code reference, or both.

### Doc/code conflicts (the spec follows the code)

- Frequencies: `CLAUDE.md:299` lists 0, 1/6, 1/3, 1/2, 2/3, 5/6. Code uses radians 0 to 5.236 (`SYSTEM-server/src/lib.rs:61-76`, `SYSTEM-client-3d/Assets/Scripts/WavePacket/Core/FrequencyConstants.cs:12-17`). The unit matters, because transfer matching rounds the frequency times 100 (`lib.rs:3816-3820`).
- Mining range: `CLAUDE.md:300` says 20 units, while `CLAUDE.md:266` and `:704` say 30. Both clients use 20 (`MiningManager.cs:23`, `SourceDetector.cs:18`). The server enforces no range at all (`lib.rs:2847-2919`). Should the rebuild check range on the server?
- `CLAUDE.md:303` says the server validates all captures. Capture checks only ownership and the 300-packet cap (`lib.rs:3146-3188`), and claim skips the cap (`lib.rs:5952-6038`).
- `CLAUDE.md:301-302` gives the extraction rate as 1 packet per 2 s and packet travel as speed 5. Code has a 2 s cooldown with no count limit (`lib.rs:2965`) and a fixed 3000 ms flight (`lib.rs:3093`).
- `CLAUDE.md:265` says the player selects a crystal. Mining v2 never reads `player_crystal`; the crystal is whatever composition the client sends (`lib.rs:2850`). Should the server validate it?
- `.claude/mining-system-reconciliation.md:140` says extraction cleanup happens 10 s after departure. Code uses 13 s (`lib.rs:1998`), and the cleanup never runs because only the dead `tick` calls it.
- `CLAUDE.md:1186` says the server still uses `orb_id`. It does not; the key is `source_id` (`lib.rs:698`). `CLAUDE.md:80` and `:391` name `clear_all_orbs`, which is now `clear_all_sources` (`lib.rs:3322`).
- `CLAUDE.md:1018-1019` gives R/√2 and R/√3 as if they were spire radii. They are per-coordinate values. All spire bases sit at radius 300 and all spheres at 310 (`lib.rs:4655-4705`).
- `CLAUDE.md:1024` calls WorldCircuit "optional, not currently used". `__init__` creates 6 circuits (`lib.rs:6345`), and they are the only source emitters (`lib.rs:5257-5268`).
- `.claude/technical-architecture-doc.md` (around lines 4008-4191) describes auth that the code does not implement:
  - PINs hashed with bcrypt. Code stores `"hashed_" + pin` (`lib.rs:798-801`), and the `sha2` and `hex` crates are unused.
  - Usernames lowercased and restricted to alphanumerics and underscore. Code stores them as typed and checks only length 3 to 20 (`lib.rs:827`, `845`, `889`).
  - Registration creates a session. It does not (`lib.rs:816-869`).
  - Login failures give a generic error. Code returns "Account not found" or "Invalid PIN" (`lib.rs:896`, `905`).
  - Session tokens are cryptographically random. They are deterministic (`lib.rs:803-813`).
  - The `session_result` row is deleted after it is read. It is replaced only on the next login (`lib.rs:951-960`).
  - Sessions expire after 24 h of inactivity. Expiry is a fixed 24 h from login (`lib.rs:941`).
  - Logout can fail with "No active session". It never fails (`lib.rs:1095-1116`).
- `.claude/current-session-status.md:139` says `activate_tunnel` triggers world crystallization. It only links to a world that already exists and never calls `check_and_spawn_world` (`lib.rs:6096-6099`).
- `.claude/current-session-status.md:140` says decay affects only active tunnels. Code also decays charging tunnels, drops to Inactive at 0, and exempts world (0,0,0) (`lib.rs:6126-6153`). The comment at `lib.rs:6113` adds a "charge < 100" condition that the code lacks.
- `.claude/current-session-status.md:95-98` says tunnel travel loads a scene. It does not: both scene names are `"WorldScene"` (`SceneTransitionManager.cs:19,22`), and `WorldManager.cs:270-282` loads the world directly.
- `.claude/current-session-status.md:594` says the bot never calls `CaptureExtractedPacketV2`. It does (`SYSTEM-headless-client/src/Mining/ExtractionTracker.cs:135`).
- `.claude/current-session-status.md:463-468` says `claim_mining_session_packets` fires when a session ends. The bot triggers it on `MiningSession.OnDelete` (`MiningController.cs:396-414`), but the server never deletes sessions; it only marks them inactive (`lib.rs:3245-3251`). Does the C# SDK report a delete-then-insert of the same key as an update? If so, the delete handler can never fire.
- `CLAUDE.md:494-512` explains ghost objects as rows loaded with `.Iter()` never getting `OnDelete`. That does not fit how the SDK cache works (`SpacetimeDBEventBridge.cs:96-99`, `153-165`). The real cause is unknown, so the spec records the doc's explanation as a claim only.
- `CLAUDE.md:1254-1258` says every nearby player message gets a chat-bubble reply. Only free-form AI or fallback replies are broadcast. Keyword-command replies are not (`QaiCommandHandler.cs:93-134` vs `:170-171`). Should command replies be visible in the rebuild?
- `CLAUDE.md:1253` says in-game chat is processed as `!qai` commands. The code also treats every nearby player as privileged (`PlayerChatListener.cs:81`), so any nearby player can make QAI mine, walk or reset. Intended?
- `.claude/inventory-2026-12-20.md` (sections 2.1 and 6.3) says the `.token-botN` files give each bot a stable SpacetimeDB identity. That is wrong. They hold the server session token (`AuthManager.cs:162`), which is never reloaded, and the bot connects without a token (`SpacetimeConnection.cs:41-47`). Each run gets a new identity. Was a stable identity intended?
- Bedrock defaults: in code, `Enabled` is true, `MaxTokens` is 150 and `Temperature` is 0.8 (`BedrockConfig.cs:11`). `appsettings.json:49` and nearby lines set them to false, 80 and 0.7. Which should the rebuild use?
- The bot launch commands pass `--Mcp:Enabled=false`, but nothing reads that key. The MCP server is always created (`HeadlessClient.cs:334-346`).
- Sphere radius for new worlds: `spawn_spires_for_world` places spheres at 300 (`lib.rs:6212-6213`), while genesis uses 310 (`lib.rs:4701-4705`). Which is intended?
- Stale line references in docs, such as `current-session-status.md:221-224` and the `ensure_player_inventory` reference in CLAUDE.md, now point at the wrong lines. The spec uses current lines.

### Could not determine from code

- Which coordinate frame a player's position uses on a non-genesis world:
  - `calculate_spawn_position` offsets 10,000 units per world step (`lib.rs:1160-1162`), so travel to (0,1,0) puts the player at y = 10,301 (`lib.rs:1420`).
  - Spheres, sources and circuits use world-local coordinates.
  - Unity's `LATTICE_SPACING` is 3000 (`CircuitConstants.cs:25`).
- Unity's fallback world radius is 3000 (`WorldManager.cs:912-913`) instead of 300. Is that a dead value or a bug?
- Does the Unity client receive sphere, tunnel and circuit rows from every world? The insert handlers have no world filter (`EnergySpireManager.cs:145-149`), and `world_circuit` is subscribed unfiltered (`WorldCircuitSubscriptionController.cs:35-36`).
- Does an `Err` from a scheduled `game_loop` roll back the tick counter, stalling the loop on the same failure forever? That follows from the code (`lib.rs:4806-4851`), but it has never been observed and depends on SpacetimeDB's rollback rules.
- Can circuit emission slip from 10 s to 20 s if a tick fires early (`lib.rs:5259`)? Not observed.
- Intended player speed: the source comment calls 6 "player walk speed" (`lib.rs:33`), but the bot walks at 10 (`SYSTEM-headless-client/src/World/WorldManager.cs:69`).
- Distribution sphere size: the server and `CircuitConstants` use 40, but the `EnergySpireManager` primitive defaults to 1.5 (`EnergySpireManager.cs:24`). Prefabs were not checked.
- Did the disconnect handler, the restore paths in `create_player`, or position persistence ever run? No run records mention reconnects.
- Unity `GameManager.ConnectToServer` loads the saved token but never passes it to the connection builder (`GameManager.cs:537-553`). Intentional, or a regression?
- Was source emission really exercised in February? Tagged verified by inference only.
- `extraction_rate` is computed and logged but never applied (`lib.rs:2997`). Was it meant to scale the amount extracted?
- Keep `lifetime_ms`? It is set on every source, but time-based expiry was disabled (`lib.rs:1969`).
- Duplicate entries in one `extract_packets_v2` request can give the client more packets than the source loses (`lib.rs:2983-3057`). Is that a bug?
- Should `active_miner_count` drive any rule? Nothing reads it.
- Did any February transfer use more than one sphere, and was the routing table ever built?
- What is `transit_buffer` for? Nothing drains it (`lib.rs:571`).
- Where should edge and vertex tunnels lead? `direction_to_offset` knows only the 6 cardinal directions (`lib.rs:6041-6051`), so 20 of the 26 tunnels can charge but never activate.
- Did all three February bots bind port 8080 (`CommandServer.cs:44-78`), and did bots 2 and 3 log the bind failure?
- Did a bot ever pick another bot's storage device? The server rejects that (`AutomatonAgent.cs:345-354` vs `lib.rs:3798-3801`).
- Bots freeze after 300 s in FindOrb with no source: the timeout transitions to the same state, so the timer never resets (`AutomatonAgent.cs:539-544`, `507-510`). This comes from code only; the runs lasted about 2 minutes.
- Did HeadlessClient's own auto-mine handlers (`HeadlessClient.cs:420-431`, `460-475`) restart mining while the bot state machine was in FindStorage?
- Does typing "g" in the chat window close it? The G-key toggle has no focus check (`ChatWindow.cs:85-88`).

## Code that fits none of the spec files

- `WavePacketSignature` and its `to_color_string` (`lib.rs:642-671`) are unused. They are listed as legacy in `00`.
- `hash_password` (`lib.rs:794-796`) is unused; only `hash_pin` is called.
- No reducer checks for admin rights, so any connected client can call any debug reducer.
- There is no `client_connected` lifecycle reducer, so nothing happens on the server when a client connects.
- Unity visual-only constants in `CircuitConstants.cs:31-71` and `121-137` (LOD distances, ring radii, pulse and rotation speeds, `MAX_CIRCUITS_PER_WORLD`, 1500 offsets) are rendering details and were not specced.
- The HTTP `/move` command moves the bot by a single displacement in raw units, not a walk (`CommandHandler.cs:207-210`). It is mentioned briefly in `06`.
- `GameContextBuilder.BuildMinimal` (`GameContextBuilder.cs:82-95`) has no callers.
- Discord guild and channel filtering (`DiscordPlatform.cs:158-166`) is integration detail, so it was left out.
- Operational items, not spec:
  - `Assets/StreamingAssets/build-config.json` is tracked and points the editor at the test server.
  - Twitch tokens sit in tracked `appsettings*.json` files and should still be revoked.

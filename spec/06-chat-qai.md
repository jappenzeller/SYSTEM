# 06 Chat and QAI

In-game chat between players and the QAI bot: the two server chat tables and reducers, the bot-side proximity rule and `!qai` command handling, the external control surfaces (HTTP API, MCP), and the thin Unity side.

Status note: the whole chat feature was built and described in the January 2026 session (`.claude/current-session-status.md:12-21`, `:477-591`; `CLAUDE.md:1229-1268`). That session is not one of the February 2026 headless runs, so nothing in this file is tagged verified.

## 1. Server tables

### 1.1 `broadcast_message` **[untested]**

Public table. Declared at `SYSTEM-server/src/lib.rs:777-788`. Used for QAI replies shown as chat bubbles.

| Field | Type | Notes |
|---|---|---|
| `message_id` | `u64` | Primary key, `auto_inc` (`lib.rs:780-782`). |
| `sender_player_id` | `u64` | `player_id` of the sender's `player` row. |
| `sender_name` | `String` | Copy of `player.name` at send time. |
| `content` | `String` | Message text, stored as given. |
| `sent_at` | `u64` | Milliseconds since Unix epoch. |
| `expires_at` | `u64` | `sent_at + 60000` (see 2.1). |

### 1.2 `player_chat_message` **[untested]**

Public table. Declared at `SYSTEM-server/src/lib.rs:5875-5889`. Used for player-to-QAI chat.

| Field | Type | Notes |
|---|---|---|
| `message_id` | `u64` | Primary key, `auto_inc` (`lib.rs:5878-5880`). |
| `sender_player_id` | `u64` | Sender's `player_id`. |
| `sender_name` | `String` | Copy of `player.name`. |
| `content` | `String` | Message text, stored as given. |
| `position_x`, `position_y`, `position_z` | `f32` | Sender's position copied from the server `player` row (not sent by the client). |
| `sent_at` | `u64` | Milliseconds since Unix epoch. |
| `expires_at` | `u64` | `sent_at + 30000` (see 2.2). |

## 2. Server reducers

### 2.1 `broadcast_chat_message(content: String)` **[untested]**

`SYSTEM-server/src/lib.rs:5822-5852`.

- **[untested]** Sender must have a `player` row for `ctx.sender`, else `Err("Player not found")` (`lib.rs:5828-5829`).
- **[untested]** No other sender check. Any player can broadcast, not only QAI or bots.
- **[untested]** No content validation: no empty check, no length limit, no rate limit (`lib.rs:5823-5848`).
- **[untested]** Timestamp is the reducer timestamp in ms since epoch (`lib.rs:5831-5834`).
- **[untested]** Expiry is 60 seconds (`lib.rs:5836-5837`):

$$
t_{\text{exp}} = t_{\text{sent}} + 60000
$$

where $t_{\text{sent}}$ is `sent_at` and $t_{\text{exp}}$ is `expires_at`, both in milliseconds since the Unix epoch.

- **[untested]** Inserts one row, logs `[Broadcast] <name> says: <content>` (`lib.rs:5848-5849`).

### 2.2 `send_player_chat(content: String)` **[untested]**

`SYSTEM-server/src/lib.rs:5892-5925`.

- **[untested]** Sender must have a `player` row, else `Err("Player not found")` (`lib.rs:5898-5899`).
- **[untested]** No content validation: no empty check, no length limit, no rate limit.
- **[untested]** Position is taken from the server's `player.position` (last value written by `update_player_position`), not from the caller (`lib.rs:5914-5916`).
- **[untested]** Expiry is 30 seconds (`lib.rs:5906-5907`):

$$
t_{\text{exp}} = t_{\text{sent}} + 30000
$$

where $t_{\text{sent}}$ and $t_{\text{exp}}$ are `sent_at` and `expires_at` in milliseconds.

- **[untested]** The row carries no world coordinates. Only the local position is stored.

### 2.3 Expiry cleanup **[untested]**

- **[untested]** `cleanup_expired_broadcast_messages` deletes every `broadcast_message` row with `expires_at <= now` (`lib.rs:5855-5869`).
- **[untested]** `cleanup_expired_player_chat_messages` does the same for `player_chat_message` (`lib.rs:5928-5942`).
- **[untested]** Both are private functions, not reducers. `game_loop` calls them on every 100th tick, inside the ten-second pulse block (`lib.rs:4839-4844`).
- **[untested]** Because cleanup runs only every 100 ticks, a row lives a bit longer than its nominal lifetime:

$$
t_{\text{exp}} \le t_{\text{del}} < t_{\text{exp}} + 100 \cdot \Delta t
$$

where $t_{\text{del}}$ is the deletion time and $\Delta t$ is the game-loop tick period (100 ms at the 10 Hz schedule), so rows live at most about 10 s past expiry.

- **[untested]** If the game loop is not running, chat rows are never deleted.

## 3. Unity side (brief)

- **[untested]** `ChatWindow` opens and closes with **G** (`SYSTEM-client-3d/Assets/Scripts/UI/ChatWindow.cs:85-88`). **Escape** closes it (`ChatWindow.cs:91-94`).
- **[untested]** Opening unlocks the cursor and disables mouse look and player input. Closing reverses this (`ChatWindow.cs:105-160`).
- **[untested]** Send happens on the send button or on Return/KeypadEnter in the input (`ChatWindow.cs:61`, `:69-71`).
- **[untested]** The client trims the text. Empty text just closes the window (`ChatWindow.cs:166-171`). Non-empty text calls `SendPlayerChat(message)` (`ChatWindow.cs:179`). The window closes after sending (`ChatWindow.cs:193`).
- Looks wrong: the G toggle in `Update()` has no "input focused" guard (`ChatWindow.cs:85`), so typing the letter g may close the window. Not observed, read from code.
- **[untested]** `SpacetimeDBEventBridge` subscribes to `BroadcastMessage.OnInsert` and publishes `BroadcastMessageReceivedEvent` (`SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs:290`, `:877-891`). Unity does not subscribe to `player_chat_message` at all.
- **[untested]** `ChatBubbleController` "slow mode" rule (`SYSTEM-client-3d/Assets/Scripts/Game/ChatBubbleController.cs`):
  - Content is split after `.`, `!`, `?`, `,` or `;` followed by whitespace; punctuation stays with its phrase (regex `(?<=[.!?,;])\s+`, line 76). Empty parts are dropped. If nothing remains, the whole trimmed message is one phrase (lines 78-91).
  - Phrases are queued per `sender_player_id` (lines 50-58). One display coroutine runs per sender (lines 61-64).
  - Each phrase shows on the sender's player object via `SetStatus` for `phraseDisplayTime = 2.0` seconds (lines 19, 116, 121). Status is cleared when the queue is empty (line 125).
  - If the sender has no player object in the scene, nothing is shown (lines 102-108).

## 4. Headless bot: proximity listener

### 4.1 Where the 15-unit rule lives **[untested]**

The proximity rule is enforced only in the bot, in `SYSTEM-headless-client/src/Chat/PlayerChatListener.cs`. The server does no distance check.

- **[untested]** `PROXIMITY_RANGE = 15.0f` (`PlayerChatListener.cs:13`).
- **[untested]** The listener subscribes to `PlayerChatMessage.OnInsert` (`PlayerChatListener.cs:38`). Only inserts after the subscription is set up are seen.
- **[untested]** Messages from the bot's own `player_id` are ignored (`PlayerChatListener.cs:45-48`).
- **[untested]** Distance check (`PlayerChatListener.cs:51-60`, `:93-99`):

$$
d = \sqrt{(q_x - m_x)^2 + (q_y - m_y)^2 + (q_z - m_z)^2}
$$

where $q$ is the bot's own position as held locally in `WorldManager.Position` and $m$ is the message's stored `position_x/y/z`. The message is processed only if

$$
d \le 15
$$

- **[untested]** This is a straight-line (chord) distance, not a surface distance.
- **[untested]** No world check. A player on another world at the same local coordinates would pass. No age check against `expires_at`.
- **[untested]** A passing message is rewrapped as `"!qai " + content` with `Platform = "InGame"`, `ChannelId = "world"`, and handed to `QaiCommandHandler.HandleAsync` with `isPrivileged: true` (`PlayerChatListener.cs:66-81`). Any nearby player therefore gets privileged commands (mine, stop, walk, rotate, reset).
- **[untested]** Every headless client instance creates a listener, including automaton bots (`SYSTEM-headless-client/src/HeadlessClient.cs:377-387`). With several bots near one player, each bot answers.

### 4.2 Reply path **[untested]**

- **[untested]** Only free-form replies (AI or fallback text) are sent back into the game via `BroadcastChatMessage` (`SYSTEM-headless-client/src/Chat/QaiCommandHandler.cs:170-171`, `:197-208`).
- **[untested]** Keyword command replies (help, inventory, position, status, ...) are returned to the caller but never broadcast. For in-game chat the reply is only written to the console (`PlayerChatListener.cs:82`).
- Looks wrong: the comment at `PlayerChatListener.cs:84-85` says every reply is broadcast; the code only broadcasts free-form replies.

## 5. `QaiCommandHandler` (platform-agnostic `!qai` handling)

File: `SYSTEM-headless-client/src/Chat/QaiCommandHandler.cs`.

### 5.1 Parsing **[untested]**

- **[untested]** Command text is `Content` with the first 4 characters (`!qai`) removed, then trimmed; matching uses the lowercased copy (`QaiCommandHandler.cs:53-54`).
- **[untested]** The sender is looked up in `player` by name, case-insensitive (`QaiCommandHandler.cs:57-58`, `:66-77`). `isInGame` is true if found.

### 5.2 Commands **[untested]**

| Command (after `!qai`) | Who | Effect | Source |
|---|---|---|---|
| (empty) or `help` | everyone | Help text; privileged users get the long list | `QaiCommandHandler.cs:93-97` |
| `inventory` | everyone | `Inventory: n/300 (p%) \| R:.. Y:.. G:.. C:.. B:.. M:..` | `:100-101`, `:308-326` |
| `position` | everyone | Bot's local position | `:102-103`, `:328-333` |
| `status` | privileged | BehaviorStateMachine state, mining yes/no, uptime | `:109-110`, `:212-218` |
| `sources` | privileged | Count in range and richest packet count | `:111-112`, `:220-227` |
| `mine` | privileged | Refuses if inventory full; stops any session; mines closest source | `:113-114`, `:229-242` |
| `stop` | privileged | Stops mining | `:115-116`, `:244-251` |
| `scan` | privileged | Forces a source scan | `:117-118`, `:253-260` |
| `walkstop` | privileged | Stops walking | `:119-120`, `:275-282` |
| `reset` | privileged | Teleports bot to north pole (0, 301, 0) and sends position | `:121-122`, `:298-306` |
| `walk <dist>` | privileged | Walks straight forward `dist` units | `:125-129`, `:262-273` |
| `rotate <deg>` | privileged | Yaws `deg` degrees and sends position | `:130-134`, `:284-296` |
| `join <channel>` | privileged, Twitch only | Joins another Twitch channel | `SYSTEM-headless-client/src/Chat/ChatPlatformManager.cs:152-159`, `:184-202` |
| anything else | everyone | AI reply (Bedrock) or fallback text, then broadcast in game | `QaiCommandHandler.cs:138`, `:144-174` |

- **[untested]** A non-privileged user typing a privileged keyword falls through to the AI/fallback reply.
- **[untested]** Fallback text: in game, `Hello <name>. I see you at (x, y, z).`; not in game, `I hear your voice, <name>, but I cannot see you in the lattice. Are you outside?` (`QaiCommandHandler.cs:179-192`).
- Looks wrong: `status` reads `BehaviorStateMachine`, which is null in automaton mode, so it reports `unknown` (`QaiCommandHandler.cs:215`).
- Looks wrong: the privileged help text omits `walkstop` (`QaiCommandHandler.cs:96`).

### 5.3 Permission rules **[untested]**

- **[untested]** External platforms: a message is handled only if it starts with `!qai`, case-insensitive (`ChatPlatformManager.cs:137-138`).
- **[untested]** Privileged if the platform username is in `PrivilegedUsers`, compared case-insensitively (`ChatPlatformManager.cs:22`, `:142`).
- **[untested]** `PrivilegedUsers` default is `["superstringman", "exelbox"]` (`SYSTEM-headless-client/src/Config/ClientConfig.cs:34-38`); `appsettings.json` sets the same list.
- **[untested]** In-game proximity chat is always privileged (section 4.1).
- **[untested]** Platform replies longer than the platform limit are cut to limit minus 3 plus `...` (`ChatPlatformManager.cs:168-169`). Limits: Twitch 500 (`SYSTEM-headless-client/src/Twitch/TwitchPlatform.cs:23`), Discord 2000 (`SYSTEM-headless-client/src/Discord/DiscordPlatform.cs:18`).

### 5.4 Chat abstractions (brief) **[untested]**

- **[untested]** `IChatPlatform` (`SYSTEM-headless-client/src/Chat/IChatPlatform.cs:40-68`): `PlatformName`, `IsConnected`, `MaxMessageLength`, connect/disconnect, `SendMessageAsync`, `BroadcastAsync`, `OnMessageReceived`, `OnConnectionChanged`.
- **[untested]** `ChatMessage` (`IChatPlatform.cs:6-34`): `Platform`, `UserId`, `Username`, `Content`, `ChannelId`, `ChannelName`, `IsModerator`, `IsSubscriber`, `Timestamp`.
- **[untested]** `ChatPlatformManager` registers platforms, connects them all in parallel, and routes their messages to one `QaiCommandHandler` (`ChatPlatformManager.cs:28-59`, `:134-179`). One QAI identity across all platforms.
- **[legacy]** `ChatPlatformManager.AnnounceAsync` and the four `Announce*Async` helpers are never called (`ChatPlatformManager.cs:86-129`).

## 6. AI replies (brief)

- **[untested]** `QaiChatHandler` is created only when `Bedrock:Enabled` is true (`SYSTEM-headless-client/src/HeadlessClient.cs:349-364`). Class default is `true` (`SYSTEM-headless-client/src/AI/BedrockConfig.cs:11`); `appsettings.json` sets it to `false`.
- **[untested]** Prompt = personality prompt + `## Current Context` JSON + `## User Message <name>: <text>` (`SYSTEM-headless-client/src/AI/QaiChatHandler.cs:76-87`).
- **[untested]** Personality prompt is loaded from `PersonalityPromptPath`, trying several base folders, then extracting the block between the markers ```` ```\nYou are QAI ```` and ```` ```\n\n--- ````; a built-in minimal prompt is used if no file is found (`QaiChatHandler.cs:185-242`).
- **[untested]** Replies longer than 150 characters are cut to 147 plus `...` (`QaiChatHandler.cs:98-102`). Empty reply or any exception uses the fallback text (`QaiChatHandler.cs:92-96`, `:106-110`).
- **[untested]** `GameContextBuilder.Build` gives the model: player name, in-game flag, player position and world, QAI position, sources in range, richest source packets, mining status and source id, packets in flight, inventory count/capacity/full/composition, behavior state, uptime (`SYSTEM-headless-client/src/AI/GameContextBuilder.cs:18-76`).

## 7. Integrations (listed only)

Twitch, Discord and Bedrock internals are out of scope. Config key names only; never copy values from `appsettings*.json`.

| Integration | Config keys | Enabled flag default (code / `appsettings.json`) | Wiring |
|---|---|---|---|
| **[untested]** Twitch | `Twitch:Enabled`, `Twitch:Username`, `Twitch:OAuthToken`, `Twitch:Channel`, `Twitch:AnnounceEvents` (`SYSTEM-headless-client/src/Twitch/TwitchConfig.cs:8-12`) | `false` / `true` | `HeadlessClient.cs:396-401` |
| **[untested]** Discord | `Discord:Enabled`, `Discord:BotToken`, `Discord:GuildIds`, `Discord:AnnouncementChannelIds`, `Discord:AnnounceEvents`, `Discord:StatusMessage` (`SYSTEM-headless-client/src/Discord/DiscordConfig.cs:9-24`) | `false` / `false` | `HeadlessClient.cs:403-409` |
| **[untested]** AWS Bedrock | `Bedrock:Enabled`, `Bedrock:Region`, `Bedrock:ModelId`, `Bedrock:MaxTokens`, `Bedrock:TimeoutSeconds`, `Bedrock:Temperature`, `Bedrock:PersonalityPromptPath` (`BedrockConfig.cs:11-41`) | `true` / `false` | `HeadlessClient.cs:349-364` |

- **[legacy]** `SYSTEM-headless-client/src/Twitch/TwitchBot.cs` is an older standalone Twitch bot with its own command copy; nothing instantiates it.
- **[untested]** Config layering for these keys: `appsettings.json`, then `appsettings.<DOTNET_ENVIRONMENT>.json`, then `appsettings.local.json`, then environment variables, then command line (`SYSTEM-headless-client/src/Program.cs:6-23`).
- **[untested]** `appsettings.json` holds a non-empty `Twitch:OAuthToken` value in a tracked file. The new build must keep secrets out of tracked config.

## 8. Control surfaces (brief)

### 8.1 HTTP command API **[untested]**

- **[untested]** Port is the constant `API_PORT = 8080` (`HeadlessClient.cs:43`); not configurable.
- **[untested]** Binds `http://+:8080/`; on failure falls back to `http://localhost:8080/`; on second failure logs and continues without an API (`SYSTEM-headless-client/src/Api/CommandServer.cs:44-78`). With several bots on one machine only the first gets the port.
- **[untested]** No authentication.
- **[untested]** A leading `/qai` path prefix is stripped (CloudFront routing); `/` maps to `/status` (`CommandServer.cs:111-115`).

| Endpoint | Method | Handler | Source |
|---|---|---|---|
| `/status` | any | Status | `CommandServer.cs:124-126` |
| `/sources` | any | Sources in range | `:128-130` |
| `/mine/start` | POST | Body `{sourceId}` or `{mode: closest\|richest}`; empty body = closest | `:132-143`, `SYSTEM-headless-client/src/Api/CommandHandler.cs:117-158` |
| `/mine/stop` | POST | Stop mining | `CommandServer.cs:145-155` |
| `/move` | POST | `{forward, right}` one-shot move and/or `{yaw}` degrees, then sends position | `:157-168`, `CommandHandler.cs:183-230` |
| `/scan` | POST | Force scan | `CommandServer.cs:170-180` |
| `/walk` | GET, POST | Status; or `{stop}`, `{reset}`, `{rotate}` (radians), `{forward, right}` with `duration` or `distance` or neither (indefinite) | `:182-197`, `CommandHandler.cs:257-372` |
| `/plan` | GET, POST | Status; or `{commands:[{type: walk\|rotate\|wait, ...}]}` | `:199-214`, `CommandHandler.cs:402-490` |
| `/mcp` | POST | JSON-RPC 2.0 MCP | `:216-253` |

- **[untested]** Plan defaults per command: walk `forward = 1`, `right = 0`, `distance = 10`; rotate `radians = 0`; wait `seconds = 1` (`CommandHandler.cs:448-466`).
- Looks wrong: `/plan` with `cancel: true` is unreachable unless `commands` is non-empty, because the empty-commands check runs first (`CommandHandler.cs:426-436`).

### 8.2 MCP server **[untested]**

- **[untested]** Methods: `initialize`, `initialized`, `tools/list`, `tools/call`, `resources/list`, `resources/read` (`SYSTEM-headless-client/src/Mcp/McpServer.cs:52-61`). Protocol version string `2024-11-05`, server name `qai-agent` (`McpServer.cs:74-83`).
- **[untested]** Tools: `get_status`, `mine_start` (`sourceId`, `mode`), `mine_stop`, `walk` (`forward`, `right`, `distance`; required `forward`, `distance`), `walk_stop`, `scan` (`McpServer.cs:99-153`).
- **[untested]** Resources: `qai://status`, `qai://sources`, `qai://inventory` (`McpServer.cs:196-216`).
- **[untested]** The MCP server is always created and attached (`HeadlessClient.cs:334-346`). `Mcp:Enabled` exists in config (`ClientConfig.cs:41-44`) but nothing reads it, so `--Mcp:Enabled=false` has no effect.

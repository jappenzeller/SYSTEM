# 01 - Accounts, sessions and players

Scope: account registration, login and sessions, the `player` row lifecycle (create, restore, position updates, disconnect), crystal selection, player debug reducers, and the client-side login flows of the Unity client and the headless bots. World travel (`travel_to_world`) is in file 05. Inventory is in file 04.

## 1. Tables

### 1.1 `account` (private) **[verified]**

`SYSTEM-server/src/lib.rs:415-427`

| Field | Type | Notes |
|---|---|---|
| `account_id` | `u64` | Primary key, auto-increment. |
| `username` | `String` | Unique. Used only for login. Stored exactly as typed (no lowercasing). |
| `display_name` | `String` | Comment says "Shown in-game, permanent". No reducer ever changes it. Not used to name the player (see 4.1). |
| `pin_hash` | `String` | Output of `hash_pin` (see 2.1). |
| `created_at` | `u64` | Unix milliseconds. |
| `last_login` | `u64` | Unix milliseconds. Updated on every login. |

### 1.2 `player_session` (private) **[verified]**

`SYSTEM-server/src/lib.rs:429-443`

| Field | Type | Notes |
|---|---|---|
| `session_id` | `u64` | Primary key, auto-increment. |
| `account_id` | `u64` | Account that logged in. |
| `identity` | `Identity` | SpacetimeDB identity of the connection that logged in. Not unique. |
| `session_token` | `String` | See 2.2. |
| `device_info` | `String` | Free text from the client. Not validated. |
| `created_at`, `last_activity` | `u64` | Unix milliseconds. |
| `expires_at` | `u64` | Unix milliseconds. Login time + 24 h. |
| `is_active` | `bool` | Rows are never deleted; they are only flipped to `false`. |

### 1.3 `session_result` (public) **[verified]**

`SYSTEM-server/src/lib.rs:446-453`

| Field | Type | Notes |
|---|---|---|
| `identity` | `Identity` | Primary key. One row per identity. |
| `session_token` | `String` | Copy of the token. |
| `created_at` | `u64` | Unix milliseconds. |

- **[verified]** Purpose: reducers cannot return values, so the client learns that login succeeded by watching for an insert into this public table with its own identity (`SYSTEM-headless-client/src/Auth/AuthManager.cs:156-165`, `SYSTEM-client-3d/Assets/Scripts/Core/SpacetimeDBEventBridge.cs:389-424`).
- **[verified]** The row is replaced (delete then insert) on each login or restore for the same identity (`lib.rs:951-960`, `lib.rs:1078-1087`). It is never deleted otherwise. Rows for old identities pile up.
  - Looks wrong: the table is public and holds the session token for every identity, so any client can read every token.

### 1.4 `player` (public) **[verified]**

`SYSTEM-server/src/lib.rs:459-475`

| Field | Type | Notes |
|---|---|---|
| `player_id` | `u64` | Primary key, auto-increment. Kept across logout/restore and identity changes. |
| `identity` | `Identity` | Unique. |
| `name` | `String` | 1-20 bytes. Not unique. |
| `account_id` | `Option<u64>` | `None` if the player was created with no active session. |
| `current_world` | `WorldCoords` | Integer world grid coordinates (`lib.rs:314-318`). |
| `position` | `DbVector3` | Absolute position (world center offset included, see 4.3). |
| `rotation` | `DbQuaternion` | Default is identity `(0,0,0,1)` (`lib.rs:405-409`). |
| `last_update` | `u64` | Unix milliseconds of last write. |

### 1.5 `logged_out_player` (private) **[untested]**

`SYSTEM-server/src/lib.rs:477-490`

| Field | Type | Notes |
|---|---|---|
| `identity` | `Identity` | Primary key. Identity the player had when it was saved. |
| `player_id` | `u64` | Restored as the same `player_id`. |
| `name` | `String` | |
| `account_id` | `Option<u64>` | Used to restore under a new identity. |
| `logout_time` | `Timestamp` | |
| `last_world` | `WorldCoords` | Copied from `player.current_world`. |
| `last_position` | `DbVector3` | Copied from `player.position`. |
| `last_rotation` | `DbQuaternion` | Copied from `player.rotation`. |

### 1.6 `player_crystal` (public) **[legacy]**

`SYSTEM-server/src/lib.rs:716-724`, enum `CrystalType { Red, Green, Blue }` at `lib.rs:682-687`.

| Field | Type | Notes |
|---|---|---|
| `player_id` | `u64` | Primary key. |
| `crystal_type` | `CrystalType` | |
| `slot_count` | `u8` | Always 1 (comment: "1 for free, 2 for paid"). |
| `chosen_at` | `u64` | Unix milliseconds. |

- **[legacy]** No server code reads this table outside the two reducers that write it (`lib.rs:1466-1481`, `lib.rs:2027-2042`). Mining v2 takes a crystal composition from the client instead (file 03). The Unity client still reads the table in `SYSTEM-client-3d/Assets/Scripts/MiningManager.cs:1419`.

## 2. Credentials and tokens

### 2.1 PIN "hashing" **[verified]**

- **[verified]** `hash_pin(pin)` returns the string `"hashed_" + pin` (`lib.rs:798-801`). It is not a hash. The comment says "In production, use proper hashing like bcrypt".
  - Looks wrong: a failed login logs the expected and given "hash" (`lib.rs:903-904`), which puts the stored PIN in the server log in clear text.
- **[legacy]** `hash_password` (`lib.rs:794-796`) does the same thing and has no callers.
- **[legacy]** `sha2 = "0.10"` and `hex = "0.4"` are declared in `SYSTEM-server/Cargo.toml:17-18` but no code in `lib.rs` uses them.

### 2.2 Session token **[verified]**

`generate_session_token` (`lib.rs:803-813`) builds:

```
session_{account_id}_{identity}_{t}_{t mod 10000}
```

where

$$
t = \left\lfloor \frac{T_{ms}}{1000} \right\rfloor
$$

with $T_{ms}$ the reducer timestamp in Unix milliseconds and $t$ the same time in whole seconds.

- **[verified]** The token has no randomness. Anyone who knows the account id, identity and login second can rebuild it. Comment: "in production use proper crypto".

### 2.3 Session lifetime **[verified]**

$$
E = T_{ms} + 86\,400\,000
$$

where $E$ is `expires_at` and $T_{ms}$ is the login (or restore) time in Unix milliseconds; $86\,400\,000$ ms is 24 hours (`lib.rs:941`, `lib.rs:1065`).

- **[untested]** Expiry is only checked inside `restore_session` (`lib.rs:1037`). No other reducer looks at `expires_at` or `is_active` for access control. `create_player` uses `is_active` only to find the account id (`lib.rs:1249-1255`).

## 3. Account and session reducers

### 3.1 `register_account(username, display_name, pin)` **[verified]**

`SYSTEM-server/src/lib.rs:815-869`. Called by bots (`AuthManager.cs:85`) and Unity (`LoginUIController.cs:565`).

Rules, checked in this order:

- **[untested]** Username length must be 3 to 20, measured in UTF-8 bytes (`String::len`). Error: `"Username must be 3-20 characters"` (`lib.rs:827-830`). No character-set check.
- **[untested]** Display name length must be 3 to 20 bytes. Error: `"Display name must be 3-20 characters"` (`lib.rs:833-836`).
- **[untested]** PIN must be exactly 4 bytes and every char must pass `char::is_numeric`. Error: `"PIN must be exactly 4 digits"` (`lib.rs:839-842`). Looks wrong: `is_numeric` accepts non-ASCII numerals, so two 2-byte Arabic-Indic digits pass the 4-byte length check.
- **[untested]** Username must not already exist (exact, case-sensitive match on the unique index). Error: `"Username already taken"` (`lib.rs:845-848`).
- **[verified]** On success inserts one `account` row with `created_at = last_login = now` (`lib.rs:850-864`).
- **[verified]** Does NOT log in, create a session, or create a player. Both clients wait and then call login themselves (bots: 1 s delay, `AuthManager.cs:94-97`; Unity: 2 s delay, `LoginUIController.cs:596-621`).

### 3.2 `login(username, pin, device_info)` **[verified]**

`SYSTEM-server/src/lib.rs:871-998`. Called by bots (`AuthManager.cs:56`).

- **[untested]** Username and PIN must be non-empty. Error: `"Username and PIN required"` (`lib.rs:883-886`). No format check on PIN here.
- **[untested]** Unknown username gives `"Account not found"`; wrong PIN gives `"Invalid PIN"` (`lib.rs:889-906`). The two different messages reveal which usernames exist.
- **[verified]** Steps on success:
  1. All `player_session` rows with `identity == sender` and `is_active` are set inactive (`lib.rs:914-928`). Sessions of the same account on other identities stay active.
  2. A new `player_session` row is inserted with a new token and `is_active = true` (`lib.rs:931-946`). Its expiry is fixed at login (`lib.rs:941`):

     $$
     t_{\text{exp}} = t_{\text{now}} + 86\,400\,000
     $$

     where $t_{\text{exp}}$ is `expires_at` and $t_{\text{now}}$ is the current time, both in Unix milliseconds. The constant is 24 hours in milliseconds.
  3. The `session_result` row for the sender is replaced with the new token (`lib.rs:951-960`).
  4. Identity migration (see below).
  5. `account.last_login = now` (`lib.rs:989-993`).
- **[untested]** Identity migration (`lib.rs:963-986`): every `player` row with `account_id == this account` and a different identity is deleted and re-inserted with `identity = sender`. All other fields, including `player_id`, position and world, are kept. Purpose (comment): "allows headless clients (QAI) to reconnect with new identities".
  - It only looks at the live `player` table. A player already moved to `logged_out_player` is restored later by `create_player` (4.1, path C).
  - Rows keyed by the old identity in other tables (e.g. `mining_session.player_identity`) are not migrated.
  - If the sender already owns a different `player` row, the re-insert hits the unique `identity` index and the whole reducer fails.

### 3.3 `login_with_session(username, pin, device_info)` **[untested]**

`SYSTEM-server/src/lib.rs:1000-1015`. Called by Unity only (`LoginUIController.cs:501`, `:620`).

- **[untested]** Calls `login` with the same arguments and returns its result. No other behaviour.

### 3.4 `restore_session(session_token)` **[legacy]**

`SYSTEM-server/src/lib.rs:1017-1092`. No client calls it.

- **[legacy]** Finds the first `player_session` row with this token and `is_active`. Error: `"Invalid or expired session"` (`lib.rs:1026-1029`).
- **[legacy]** If `now > expires_at`, sets the row inactive and fails with `"Session expired"` (`lib.rs:1037-1048`).
- **[legacy]** Session identity must equal the sender. Error: `"Session identity mismatch"` (`lib.rs:1055-1059`). Both clients connect without a stored SpacetimeDB token (see 6.1, 6.2), so each connection has a new identity and this check would always fail for a real reconnect.
- **[legacy]** On success: `last_activity = now`, `expires_at` is pushed forward by the same 24-hour rule as login (step 2 above), account must exist (`"Account not found"`), `session_result` replaced with the same token (`lib.rs:1062-1087`). It does not touch the `player` table.

### 3.5 `logout()` **[untested]**

`SYSTEM-server/src/lib.rs:1094-1116`. Called by Unity only (`GameManager.cs:294`).

- **[untested]** Sets every active `player_session` row of the sender inactive. Never fails.
- **[untested]** Does not move the player to `logged_out_player`. Unity disconnects right after (`GameManager.cs:297-305`, after a blocking 100 ms sleep), and the disconnect lifecycle reducer (3.7) saves the player.

### 3.6 `cleanup_expired_sessions()` **[broken]**

`SYSTEM-server/src/lib.rs:1118-1149`.

- **[broken]** Sets `is_active = false` on every row with `is_active` and `expires_at < now`. Rows are not deleted.
- **[broken]** Its only caller is the dead `tick` reducer, hourly (`lib.rs:1685-1689`). `game_loop` does not call it. So expired sessions are never cleaned up unless someone runs it from the CLI. `player_session` rows grow by one per login forever.

### 3.7 `__identity_disconnected__` (lifecycle `client_disconnected`) **[untested]**

`SYSTEM-server/src/lib.rs:1538-1609`. Runs automatically when any client disconnects.

- **[untested]** If the sender has a `player` row, inserts a `logged_out_player` row copying `identity`, `player_id`, `name`, `current_world`, `position`, `rotation`, with `logout_time = now`, then deletes the `player` row (`lib.rs:1545-1575`).
  - `account_id` is taken from the first `player_session` row with this identity, active or not (`lib.rs:1550-1553`), not from `player.account_id`. If no session row exists it is saved as `None`. Looks wrong: `disconnect` (3.8) uses `player.account_id`.
  - `logged_out_player.identity` is a primary key. If a row for this identity already exists the insert fails and the player is not moved.
- **[untested]** Every active `mining_session` of the sender is set inactive, and the source's `active_miner_count` is decreased by 1, saturating at 0 (`lib.rs:1581-1604`). See file 03.
- **[untested]** Does NOT deactivate `player_session` rows. They stay `is_active = true` after the client leaves.

### 3.8 `disconnect()` **[legacy]**

`SYSTEM-server/src/lib.rs:1611-1663`. No client calls it.

- **[legacy]** Same player save as 3.7 but uses `player.account_id` (`lib.rs:1626-1638`).
- **[legacy]** Sets every active session of the sender inactive (`lib.rs:1646-1658`).
- **[legacy]** Does not clean up mining sessions.

## 4. Player reducers

### 4.1 `create_player(name)` **[verified]**

`SYSTEM-server/src/lib.rs:1194-1348`. Called by bots (`AuthManager.cs:138`) and Unity (`SpacetimeDBEventBridge.cs:440`, `GameManager.cs:215`).

Checks and paths, in code order:

- **[untested]** Name must be 1 to 20 bytes. Error: `"Player name must be 1-20 characters"` (`lib.rs:1199-1202`). No uniqueness or character check.
- **[verified]** If no `world` row with coords (0,0,0) exists, calls `init_worlds` (4.2) first (`lib.rs:1205-1208`). This runs before the duplicate check, so even a failing call can create the worlds. `__init__` does not create world rows (`lib.rs:6337-6354`); the first `create_player` after a fresh deploy does.
- **[untested]** If the sender already has a `player` row, fails with `"You already have a player named {name}"` (`lib.rs:1211-1215`).
  - Looks wrong: both clients test the failure text for `"already exists"` or `"already has a player"` (`AuthManager.cs:225-226`, `SpacetimeDBEventBridge.cs:592`). Neither matches "already have a player", so their fallback never fires. The bot avoids this by checking the `player` table before calling (`AuthManager.cs:123-132`).
- **[untested]** Path A, restore by identity (`lib.rs:1218-1246`): if a `logged_out_player` row exists for the sender, a `player` row is inserted with the saved `player_id`, `identity`, `name`, `account_id`, `last_world`, `last_position`, `last_rotation`, and `last_update = now`. The `logged_out_player` row is deleted. The `name` argument is ignored.
- **[verified]** The account id is taken from the first active `player_session` with `identity == sender`, or `None` (`lib.rs:1249-1255`).
- **[untested]** Path B, account already has a live player (`lib.rs:1258-1279`): if any `player` row has this `account_id`, its identity is changed to the sender (delete + insert, `player_id` and position kept). The `name` argument is ignored. Same effect as the migration in `login` (3.2), which normally runs first.
- **[untested]** Path C, account has a saved player (`lib.rs:1281-1313`): if any `logged_out_player` row has this `account_id`, the player is restored as in path A but with `identity = sender`. The old `logged_out_player` row is deleted. This is the normal path when a bot restarts with a new identity after a disconnect.
- **[untested]** With no active session the reducer only logs a warning and still creates the player with `account_id = None` (`lib.rs:1317-1319`).
- **[verified]** Path D, new player (`lib.rs:1321-1342`): inserts a `player` with `current_world = (0,0,0)`, `position` from `calculate_spawn_position` (4.3), identity rotation, `last_update = now`.
- **[verified]** `create_player` does not create an inventory, crystal or any other row. The `player_inventory` row is created lazily later (file 04).

### 4.2 `init_worlds` (helper) **[verified]**

`SYSTEM-server/src/lib.rs:1493-1532`. Only caller: `create_player` (`lib.rs:1207`).

- **[verified]** Inserts 7 `world` rows: (0,0,0) "Genesis", type "Core", shell 0; and the six face neighbours, type "Prime", shell 1: (1,0,0) "East Prime", (-1,0,0) "West Prime", (0,1,0) "North Prime", (0,-1,0) "South Prime", (0,0,1) "Upper Prime", (0,0,-1) "Lower Prime".
- **[verified]** It creates no spires or circuits for the six neighbours. See file 05 for what that blocks.
- **[verified]** Evidence it ran: the February bot run activated a tunnel from (0,0,0) to the existing world (0,1,0).

### 4.3 `calculate_spawn_position(world_coords)` (helper) **[verified]**

`SYSTEM-server/src/lib.rs:1155-1188`. Callers: `create_player` path D, `travel_to_world` (file 05), `debug_reset_spawn_position`, `debug_test_spawn_positions`, `debug_validate_all_players`.

Every world spawns at its north pole (+Y):

$$
\mathbf{p}_{spawn} = \big(D\,x_w,\ \ D\,y_w + R + s,\ \ D\,z_w\big)
$$

where $(x_w, y_w, z_w)$ are the integer world coordinates, $D = 10\,000$ is the hard-coded spacing between world centers (`lib.rs:1160-1162`), $R = 300$ is `WORLD_RADIUS` (`lib.rs:14`) and $s = 1$ is `SURFACE_OFFSET` (`lib.rs:17`).

For the center world this gives $(0,\ 301,\ 0)$.

- **[verified]** The code has a separate branch for (0,0,0) (`lib.rs:1165-1176`) that gives the same result as the general formula.
- **[verified]** The bots use the same constants: `WORLD_RADIUS = 300`, `SURFACE_OFFSET = 1`, default position $(0, 301, 0)$ (`SYSTEM-headless-client/src/World/WorldManager.cs:66-67`, `:98`).
- **[untested]** The spacing $D$ for worlds other than (0,0,0) is not used by any verified flow. Cross-check with file 05.

### 4.4 `update_player_position(position, rotation)` **[verified]**

`SYSTEM-server/src/lib.rs:1349-1384`. Called by bots (`WorldManager.cs:566`) and Unity (`PlayerController.cs:589`).

- **[verified]** Sender must have a `player` row. Error: `"Player not found"`.
- **[verified]** Overwrites `position`, `rotation`, `last_update = now`. No validation at all: no NaN check, no distance-from-surface check, no speed limit, no world check. The server trusts the client.
- **[verified]** Logs about 1 in 100 calls, using `last_update mod 100 == 0` on the previous millisecond timestamp (`lib.rs:1368-1372`). This is a sample, not a counter.
- **[verified]** Send rates: bots send every 0.1 s whether or not they moved (`WorldManager.cs:68`, `:500-505`). Unity sends at most every 0.1 s and only if position moved more than 0.01 units or rotation turned more than 0.1 degrees (`PlayerController.cs:90`, `:579-597`); that path is **[untested]**.
- **[verified]** Bots keep their position on a sphere of radius $R + s = 301$ around the origin (`WorldManager.cs:137-154`).

### 4.5 `choose_crystal(crystal_type)` **[legacy]**

`SYSTEM-server/src/lib.rs:1450-1487`. No client calls it.

- **[legacy]** Sender must have a player (`"Player not found"`). Fails if a `player_crystal` row already exists (`"You already have a crystal"`). Otherwise inserts one with `slot_count = 1`.

## 5. Player debug reducers

All are callable by any client; none checks for admin rights.

### 5.1 `debug_give_crystal(crystal_type)` **[legacy]**

`SYSTEM-server/src/lib.rs:2013-2055`. CLI only.

- **[legacy]** Sender must have a player. Deletes any existing `player_crystal` row and inserts a new one with `slot_count = 1`.

### 5.2 `debug_reset_spawn_position()` **[untested]**

`SYSTEM-server/src/lib.rs:2127-2165`. Called by Unity's `SYSTEM-client-3d/Assets/Scripts/Debug/WebGLSpawnDebugger.cs:284`.

- **[untested]** Sender must have a player. Sets `position = calculate_spawn_position(current_world)`, rotation to identity, `last_update = now`. World is unchanged.

### 5.3 `debug_test_spawn_positions()` **[untested]**

`SYSTEM-server/src/lib.rs:2167-2212`. CLI only. Only logs.

- **[untested]** For worlds (0,0,0), (1,0,0), (0,1,0), (0,0,1), (-1,-1,-1) it computes the spawn and compares its distance from the origin $m$ to

  $$
  m_{exp} = D\sqrt{x_w^2 + y_w^2 + z_w^2} + R + s
  $$

  where $D$, $R$, $s$, $x_w, y_w, z_w$ are as in 4.3. It warns when $|m - m_{exp}| > 1$.
  - Looks wrong: $m_{exp}$ is only right for worlds straight above the origin, such as (0,1,0). For (1,0,0) it always warns.

### 5.4 `debug_validate_all_players()` **[untested]**

`SYSTEM-server/src/lib.rs:2253-2327`. CLI only.

For each player, with $\mathbf{p}$ its position and

$$
m = \lVert \mathbf{p} \rVert
$$

its distance from the origin $(0,0,0)$:

- **[untested]** Invalid if any coordinate is NaN, any is infinite, $m < 10$, or (old default spawn) $|p_y - 100| < 1$ and $m < 200$ (`lib.rs:2270-2282`).
- **[untested]** An invalid player is moved to `calculate_spawn_position(current_world)`. Rotation is not reset (`lib.rs:2290-2301`).
- **[untested]** A valid player more than 5 units off the surface, $|m - (R+s)| > 5$, is only logged (`lib.rs:2308-2315`).
  - Looks wrong: $m$ is measured from the origin, so players on any world other than (0,0,0) are reported as off-surface. The loop also deletes and re-inserts `player` rows while iterating the same table.

### 5.5 Inventory creation reducers (brief; detail in file 04)

- **[untested]** `initialize_player_inventory()` (`lib.rs:3531-3558`): sender must have a player; fails with `"Inventory already initialized"` if a row exists; else inserts an empty `player_inventory` row. No client calls it.
- **[untested]** `ensure_player_inventory()` (`lib.rs:3563-3588`): same but returns `Ok` if a row exists. Called by Unity's `TransferWindow.cs:265` as a fallback.
- **[verified]** Neither runs at player creation. In the bot runs the inventory row was created lazily by the mining capture/claim reducers (`lib.rs:3193-3205`, `lib.rs:6032`; file 04).

## 6. Client login flows

### 6.1 Headless bots **[verified]**

Files: `SYSTEM-headless-client/src/HeadlessClient.cs`, `src/Auth/AuthManager.cs`, `src/Auth/TokenStorage.cs`, `src/Connection/SpacetimeConnection.cs`, `src/Program.cs`.

- **[verified]** Credentials come from args `<username> <pin> [display_name]` or config `QAI:Username`, `QAI:Pin`, `QAI:DisplayName` (default `"QAI"`), `QAI:DeviceInfo` (default `"QAI/1.0"`) (`Program.cs:28-37`, `src/Config/ClientConfig.cs:63-66`).
- **[verified]** Connect builds a `DbConnection` with URI and module name only, no `WithToken` (`SpacetimeConnection.cs:41-47`). Every run therefore gets a new SpacetimeDB identity. This is why server-side identity migration exists (3.2, 4.1 paths B and C).
- **[verified]** On connect it subscribes to all tables, then after the subscription is applied starts auth (`SpacetimeConnection.cs:50-70`, `HeadlessClient.cs:187-249`).
- **[verified]** Flow (`HeadlessClient.cs:208-231`):
  1. Call `login`. Success = a `session_result` insert for its own identity. Failure = `login` reducer status `Failed`. Timeout 10 s (`AuthManager.cs:48-72`, `:156-165`, `:191-201`).
  2. If login failed, call `register_account(username, display_name, pin)`, wait 1 s, then `login` again (`AuthManager.cs:77-104`).
  3. `CreatePlayerAsync(display_name)`: wait 2 s for table sync, scan the `player` table for its own identity; if found, use it; otherwise call `create_player(display_name)` and wait up to 10 s for a `player` insert with its identity (`AuthManager.cs:109-152`, `:167-179`).
- **[verified]** The bot names its player with the display name, not the username.
- **[verified]** `TokenStorage` writes the server session token (from `session_result`) to a file, default `.qai-token` (`TokenStorage.cs:15-19`, `ClientConfig.cs:71`). Nothing ever reads it back (`LoadToken` has no callers), and the bot never calls `restore_session`.
- **[verified]** Reducers the bots call here: `login`, `register_account`, `create_player`, `update_player_position`. Never: `login_with_session`, `logout`, `restore_session`, `disconnect`, `choose_crystal`.

### 6.2 Unity client **[untested]**

Files: `SYSTEM-client-3d/Assets/Scripts/Game/GameManager.cs`, `Game/LoginUIController.cs`, `Core/SpacetimeDBEventBridge.cs`, `Core/GameEventBus.cs`, `Core/GameData.cs`, `AuthToken.cs`.

- **[untested]** Connect: `GameManager.ConnectToServer` publishes `ConnectionStartedEvent`, loads the saved SpacetimeDB token, then builds the connection without `WithToken` (`GameManager.cs:529`, `:537-553`). The loaded token is unused, so Unity also gets a new identity on every connect. Looks wrong.
- **[untested]** On connect it saves the SpacetimeDB token to `PlayerPrefs` key `SpacetimeDB_AuthToken` and sets `GameData` player identity (`GameManager.cs:593-616`, `AuthToken.cs:5-15`).
- **[untested]** `SpacetimeDBEventBridge` publishes `ConnectionEstablishedEvent`, subscribes to all tables, and on apply publishes `SubscriptionReadyEvent` and checks the `player` table for its identity: found publishes `LocalPlayerReadyEvent`, else `LocalPlayerNotFoundEvent` (`SpacetimeDBEventBridge.cs:75-100`, `:153-213`). With a new identity every time, the player is normally not found here.
- **[untested]** Login button: needs non-empty username and a 4-character PIN (no digit check); sets `GameData.Username` before calling, publishes `LoginStartedEvent`, then calls `login_with_session(username, pin, device_info)` with `device_info = "{deviceModel}|{operatingSystem}|{deviceUniqueIdentifier}"` (`LoginUIController.cs:470-508`, `:591-594`).
- **[untested]** Register button: needs username, display name, 4-character PIN and matching confirm PIN; calls `register_account`, waits 2 s, then `login_with_session` (`LoginUIController.cs:525-626`).
- **[untested]** On its own `session_result` insert: saves session token and username to `PlayerPrefs` (`SpacetimeDB_SessionToken`, `SpacetimeDB_Username`), publishes `LoginSuccessfulEvent` and `SessionCreatedEvent`, waits 0.5 s, then if no player row exists calls `create_player(username)`, else publishes `LocalPlayerReadyEvent` (`SpacetimeDBEventBridge.cs:389-451`, `AuthToken.cs:29-34`). Unity names the player with the username, unlike the bots.
- **[untested]** A `player` insert for its identity publishes `LocalPlayerCreatedEvent` and `LocalPlayerReadyEvent` (`SpacetimeDBEventBridge.cs:339-361`). `LoginUIController.OnPlayerReady` publishes `WorldLoadStartedEvent`, waits 0.5 s, then publishes `WorldLoadedEvent` with a placeholder `World` row (`LoginUIController.cs:696-749`).
- **[untested]** Logout: calls `logout`, sleeps 100 ms, disconnects, clears the saved session (not the SpacetimeDB token), clears `GameData`, publishes `LogoutEvent`, loads the login scene (`GameManager.cs:281-331`).
- **[untested]** The saved session token is never sent back to the server. Unity never calls `restore_session`.
- **[untested]** Reducers Unity calls here: `register_account`, `login_with_session`, `create_player`, `update_player_position`, `logout`, `debug_reset_spawn_position`, `ensure_player_inventory`.

### 6.3 Unity `GameEventBus` state machine **[untested]**

States (`GameEventBus.cs:53-66`): `Disconnected`, `Connecting`, `Connected`, `CheckingPlayer`, `WaitingForLogin`, `Authenticating`, `Authenticated`, `CreatingPlayer`, `PlayerReady`, `LoadingWorld`, `InGame`.

Allowed transitions (`GameEventBus.cs:73-86`):

| From | To |
|---|---|
| Disconnected | Connecting |
| Connecting | Connected, Disconnected |
| Connected | CheckingPlayer, Disconnected |
| CheckingPlayer | WaitingForLogin, PlayerReady, Disconnected |
| WaitingForLogin | Authenticating, Disconnected |
| Authenticating | Authenticated, WaitingForLogin, Disconnected |
| Authenticated | InGame, CheckingPlayer, CreatingPlayer, PlayerReady, Disconnected |
| CreatingPlayer | PlayerReady, Authenticated, Disconnected |
| PlayerReady | InGame, LoadingWorld, Disconnected |
| LoadingWorld | InGame, PlayerReady, Disconnected |
| InGame | LoadingWorld, PlayerReady, Disconnected |

Event-driven transitions (`GameEventBus.cs:256-328`):

- **[untested]** `ConnectionStartedEvent` to Connecting; `ConnectionEstablishedEvent` to Connected; `SubscriptionReadyEvent` to CheckingPlayer.
- **[untested]** `LocalPlayerNotFoundEvent`: from CheckingPlayer to WaitingForLogin; from Authenticated to CreatingPlayer.
- **[untested]** `LoginStartedEvent` to Authenticating; `LoginSuccessfulEvent` to Authenticated; `SessionCreatedEvent` no change.
- **[untested]** `PlayerCreationStartedEvent`: from Authenticated or WaitingForLogin to CreatingPlayer.
- **[untested]** `LocalPlayerReadyEvent` and `LocalPlayerRestoredEvent` to PlayerReady; `WorldLoadStartedEvent` to LoadingWorld; `WorldLoadedEvent` to InGame; `ConnectionLostEvent` to Disconnected.
- **[untested]** A transition not in the table is refused by `TrySetState`; events are still delivered regardless of state.

**[untested]** Typical new-identity path: Disconnected, Connecting, Connected, CheckingPlayer, WaitingForLogin, Authenticating, Authenticated, PlayerReady, LoadingWorld, InGame.

## 7. Summary of reducers in this file

| Reducer | Line | Caller | Tag |
|---|---|---|---|
| `register_account` | `lib.rs:816` | bots, Unity | **[verified]** |
| `login` | `lib.rs:872` | bots | **[verified]** |
| `login_with_session` | `lib.rs:1001` | Unity | **[untested]** |
| `restore_session` | `lib.rs:1018` | none | **[legacy]** |
| `logout` | `lib.rs:1095` | Unity | **[untested]** |
| `cleanup_expired_sessions` | `lib.rs:1120` | dead `tick` only | **[broken]** |
| `create_player` | `lib.rs:1195` | bots, Unity | **[verified]** |
| `update_player_position` | `lib.rs:1350` | bots, Unity | **[verified]** |
| `choose_crystal` | `lib.rs:1451` | none | **[legacy]** |
| `__identity_disconnected__` | `lib.rs:1540` | lifecycle | **[untested]** |
| `disconnect` | `lib.rs:1612` | none | **[legacy]** |
| `debug_give_crystal` | `lib.rs:2014` | CLI | **[legacy]** |
| `debug_reset_spawn_position` | `lib.rs:2128` | Unity debug | **[untested]** |
| `debug_test_spawn_positions` | `lib.rs:2168` | CLI | **[untested]** |
| `debug_validate_all_players` | `lib.rs:2254` | CLI | **[untested]** |
| `initialize_player_inventory` | `lib.rs:3532` | none | **[untested]** |
| `ensure_player_inventory` | `lib.rs:3564` | Unity | **[untested]** |

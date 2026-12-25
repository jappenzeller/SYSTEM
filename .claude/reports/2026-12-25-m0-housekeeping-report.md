# M0 housekeeping: report

Prompt: `.claude/prompts/2026-12-25-m0-housekeeping.md`. Design: `design/m0-housekeeping.md`.

**Result:** all checks pass, except check 7 (machine sleep), which only Jim can observe. Jim hasn't confirmed the token revocation yet ("i'll deal with tokens later"). Pushed in code commit `171dab6`.

## 1. Secrets in git history

I scanned `git log --all -p` over `appsettings*.json`, `*.env`, `*secret*`, `*token*` and `*credential*` files. I also searched all of history for Discord-token, AWS-key, `ClientSecret`, `BotToken` and `DISCORD_TOKEN` patterns. No values are reproduced here.

| File | Commit(s) adding it | Secret |
|---|---|---|
| `SYSTEM-headless-client/appsettings.json` | `4de7dab` | Twitch OAuth token (`Twitch:OAuthToken`, `oauth:…`) |
| `SYSTEM-headless-client/appsettings.Development.json` | `4de7dab` | Twitch OAuth token |
| `SYSTEM-headless-client/appsettings.Production.json` | `4de7dab` | Twitch OAuth token |
| `SYSTEM-headless-client/appsettings.Test.json` | `bf10b95` | Twitch OAuth token |
| `SYSTEM-headless-client/bin/Debug/net8.0/appsettings.Development.json` | `4de7dab` | Copy of a token above (build output) |

- There are **4 distinct Twitch OAuth tokens**. The `bin/` copies were removed in `846b4ac`, and the rest in `89e6f3c`. They are all reachable from `origin/main` and the `pre-upgrade-baseline` tag.
- **Discord:** `Discord:BotToken` appears in `2e7255d`, but it is an empty string in every committed version. The real Discord token was never committed, so it needs no revocation.
- **Not secrets:** `SYSTEM-headless-client/aws/secrets-access-policy.json` is an IAM policy document with no keys in it. `TokenFilePath` and `TokenFile` are file paths.
- No AWS access keys or client secrets were found.

**Jim's confirmation:** not yet. Jim said he will revoke the 4 Twitch tokens later. History is not rewritten (option A in the design).

## 2. Tables, reducers and the gate

New module `server/src/admin.rs`; the pure rule is in `server/src/account_rules.rs`, which has no SpacetimeDB dependency and 3 host tests.

| Table | Visibility | Columns |
|---|---|---|
| `admin` | private | `identity` (primary key) |
| `server_config` | public singleton | `id` (primary key, always 0), `environment` (`Local`, `Test`, `Production`) |
| `bot_account` | private | `identity` (primary key), `kind` (`Qai`, `TestSpawn`) |

**Reducers:** `set_environment(environment)`, `register_bot(identity, kind)` (insert or update) and `unregister_bot(identity)` are admin-only, through `require_admin`. `init` now calls `admin::add_init_admin`, which makes its caller (the owner) an admin on a fresh database.

**Gate:** `admin::require_may_act(ctx)` reads the environment (no row means `Production`) and the caller's `bot_account` kind, then applies `account_rules::may_act`:
- `TestSpawn` is allowed only in `Local` or `Test`.
- `Qai` and unregistered players are allowed everywhere.
- A refused caller gets "Test spawn accounts can't act in the Production environment".

**Gated reducers** (the first line of each calls the gate):
- `lib.rs`: `join`, `set_name`, `update_position`
- `mining.rs`: `choose_starting_crystal`, `start_mining`
- `transfers.rs`: `place_storage`, `send_to_storage`, `charge_tunnel`
- `travel.rs`: `travel`

**Not gated:**
- `stop_mining` and `cancel_stream` only end things, so a refused spawn can still stop.
- Scheduled reducers. A spawn's mining session that is already running keeps extracting until it ends normally.
- Lifecycle reducers.

**C# naming:** the generated enum is `SpacetimeDB.Types.Environment`, which clashes with `System.Environment`. The bots alias it as `DbEnvironment`. The client only calls `.ToString()` on it, so it needs no alias.

**Tests:** 46 of 46 host tests pass (3 new). The publish added only the 3 new tables, with no wipe, and all 12 player rows were kept.

## 3. Admin bootstrap and roster

- **Admin:** the CLI identity `0xc200e642f722830b6b1e5a4279c3db1a576748c46f535fcf47602369939216dd`, added once with the allowed owner SQL insert (`INSERT INTO admin (identity) VALUES (0x…)`). `init` doesn't run again on this database.
- **Environment:** `set_environment(local)`. Arguments to `spacetime call` use lower-camel variant names: `'{"local":[]}'`, `'{"testSpawn":[]}'`.
- **Roster**, all registered as `TestSpawn`:

| Bot | Identity |
|---|---|
| Bot1 | `0xc20094c51f549a71f7a125038eab33ed2aec4e9d48ba49c237ba87f5a7ea12f9` |
| Bot2 | `0xc20001c020141ce39d5cae4bad9b62076df24ae9db0c7cb05c53d7709fc97914` |
| Bot3 | `0xc200295d7bd0b042bebddff2654381df552ea25f9b0b9af6e4dc4401427e40dd` |
| Bot4 | `0xc2000f7c83f4a2e7dc6fd71e85ab83c9c2328fa2854169fe128fc70d2003093e` |
| Bot5 | `0xc2001cf428f87400191f5adc8b5949c4867175eb07b8e6c6326b467966a0b856` |
| Bot6 | `0xc20062c92c02dccd32ea8b4b64aa9344833282bf6200942571157f2b9676463d` |
| Bot7 | `0xc20040c8225f51d2f59b218fb71a5ba2e4f7b7dddd18689f50bc8b25273fd0ea` |
| Bot8 | `0xc200132411a179b3a7c5fb4f529bc072cd1f61ed70ebcdb06d0a5ea01c416aae` |
| Bot9 | `0xc200e9edce7b53b2b766c781a74b2a50a28ad537762ebef4e53eeb65d5b97f94` |
| Bot10 | `0xc200e809f4cb2378db71cba6b85d638fda8cb7b273f3e797f5d735d878dcf394` |

- **QAI:** `0xc200e6f1b03a82c877af74887d4a818aed17484002a234996b2c9ea109088d51`, registered as `Qai`. It joined at 12:41:15 with `--BotName=QAI --TokenFile=qai.token --BotKind=Qai` and chose Green. `bots/qai.token` is ignored by `*.token`.

## 4. Bot session loop

- **`bots/BotSession.cs`:** one session per connection. It owns the `DbConnection`, its callbacks, the `SphereWalker` and the `Miner` (which owns the `Storer`), so nothing outlives a session.
- **How a session ends** (`Run(token)` returns one of these):
  - `Stopped`: Ctrl+C.
  - `Disconnected`: connect error, disconnect, or subscription error.
  - `Fatal`: a failed first `join`.
- **Uptime and reason:** the session records how long it was connected and why it ended. On connect it logs `Reconnected … after X s down`.
- **`bots/Program.cs`:** reads the token each time, so a token written on the first connect is reused. It runs sessions in a loop with a backoff of 1, 2, 4 … 60 s, reset after a session up at least 60 s. It exits with code 1 on `Fatal` or an unreadable token file, and with 0 on Ctrl+C.
- **State on reconnect:** a new session rebuilds everything from the tables. The storer already waits on the `outbound_stream` row, so a running stream is left alone.
- **Environment gate in the bot:** `GateAllows()` runs every frame, so the loop pauses and resumes when the environment changes; each change is logged once. It refuses:
  - a test spawn in `Production` (`--BotKind`, default `TestSpawn`);
  - any test-only flag outside `Local`/`Test`: `--Test*`, plus `--StorageNear` and `--StoreNow`, which the config already called test-only.

## 5. Client

`Bootstrap` subscribes to `server_config`. `StatusLabel` appends the environment once the subscription is applied (no row means `Production`).

The optional tag on QAI and spawn players is **skipped**: `bot_account` is private, and there's no public way for the client to know a player's kind. A public view or column would be a design decision.

## 6. Check evidence

1. **Player rows:** 12 before, 13 after. The only new row is `QAI`.
2. **Reconnect:** Bot6 and QAI were running. SpacetimeDB was stopped at 12:42:38 and started at 12:43:15 (ready 12:43:18).
   ```
   12:42:38 [QAI] Disconnected after 84 s up: The remote party closed the WebSocket connection without completing the close handshake.. Reconnecting in 1 s.
   12:42:41 [QAI] No connection: connection failed: Unable to connect to the remote server. Retrying in 2 s.
   12:42:45 [QAI] No connection: connection failed: Unable to connect to the remote server. Retrying in 4 s.
   12:42:51 [QAI] No connection: connection failed: Unable to connect to the remote server. Retrying in 8 s.
   12:43:01 [QAI] No connection: connection failed: Unable to connect to the remote server. Retrying in 16 s.
   12:43:28 [QAI] No connection: connection failed: The operation was canceled.. Retrying in 32 s.
   12:44:00 [QAI] Reconnected as identity C200E6F1…D51 after 81.5 s down.
   12:44:00 [QAI] Environment is Local: running.
   12:44:00 [QAI] Player row found. Name: QAI. Position: (-16.17, 300.51, 6.00).
   12:44:00 [QAI] Crystal: Green.
   12:44:00 [QAI] Walking to source 21307 (Green 82, Magenta 19), 10.3 away.
   12:44:00 [QAI] Session 407 started on source 21307.
   12:44:05 [QAI] Arrival +1: inventory 42 + 1 reserved (Green 42).
   ```
   Bot6 logged the same sequence and was back at 12:44:00. It is idle by design (device full, no non-full Green tunnel on its world). Downtime was 81.5 s for a 37 s outage: the attempt at 12:43:17 hit the server while it was starting and was cancelled, then the 32 s backoff ran. That's as designed; the 60 s cap bounds it.
3. **Environment gate:** `set_environment(production)` at 12:44:37.
   - Bot6 (TestSpawn): `12:44:38 Environment is Production and this bot is a test spawn (BotKind=TestSpawn): not running the loop.`
   - QAI: `12:44:38 Environment is Production: running.` It kept mining (arrivals at 12:44:43 and later).
   - **Server enforcement:** Bot7 was started with a false `--BotKind=Qai`, so its own gate let it run. The server refused it 181 times in 20 s:
     `update_position failed: Test spawn accounts can't act in the Production environment` and `start_mining(21194) failed: Test spawn accounts can't act in the Production environment`.
   - **`join` refusal:** not exercised live. Every roster bot already has a row, and the only way to call `join` again is the test flag `--TestDoubleJoin`, which the bot itself refuses in Production. `join` calls the same gate as its first line.
   - **Back to Local:** `set_environment(local)` at 12:45:35, and Bot6 logged `Environment is Local: running.` the same second.
4. **Non-admin callers:** `spacetime call … --anonymous` (a non-admin identity; the CLI can't call as a bot's identity) for `set_environment`, `register_bot` and `unregister_bot` each returned `Admin only`. Nothing changed: the config stayed `production` during the test, and Bot6 stayed `testSpawn`.
5. **Test flag in Production:** Bot8 with `--BotKind=Qai --TestDoubleJoin=true` logged `Environment is Production: test-only flags (TestDoubleJoin) are refused outside Local or Test. Not running the loop.`
6. **Client:** Jim pressed Play and confirmed `Local` in the status label.
7. **Machine sleep:** not testable here. **QAI is left running** (task `b0w0478ob`, log in the session scratchpad at `qai.log`) for Jim to check after his next sleep: it should log `Disconnected …` and then `Reconnected … after N s down` on wake, without a restart.

## State left behind

- SpacetimeDB is running (restarted for check 2; now background task `bil0iy0rx`). Environment is `Local`.
- QAI is running for the sleep observation. Bot6, Bot7 and Bot8 are stopped.
- Unity editor open; Jim's Play session is his.
- `.vscode/settings.json` is still modified and not staged.
- No world data was edited. The only SQL write was the `admin` insert.

## Commits

```
171dab6 M0: bot reconnect, bot accounts, environment flag
   edc3166..171dab6  main -> main
```

The report is in the next commit.

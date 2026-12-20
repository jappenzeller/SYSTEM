# Report: slice 1 — create player rows only on explicit join

Date: 2026-12-20
Prompt: `.claude/prompts/2026-12-20-slice1-join.md`
Result: all checks a–e passed. Committed `0e2f7d4` and pushed.

## Code changes

`server/src/lib.rs`
- `client_connected`: if the caller has a row, sets `online = true` (primary-key update). Otherwise it does nothing; it no longer inserts.
- `client_disconnected`: if the caller has a row, sets `online = false` and `last_seen`. Otherwise it does nothing (the old warning log is gone).
- New reducer `join(name: String) -> Result<(), String>`:
  - Returns `Err("already joined")` if the caller has a row.
  - Validates the name, then inserts the row with `spawn_pose`, `name = Some(name)`, `world = GENESIS`, `online = true` and `last_seen = ctx.timestamp`.
- New private `validate_name(ctx, sender, &str) -> Result<String, String>`, shared by `join` and `set_name`. It trims the name, requires 3–20 characters, and rejects a name another identity already has (case-insensitive). It returns the trimmed name.
- `set_name`: now the rename reducer. It runs `validate_name` and still errors with "No player row for this identity" if the caller has no row.
- `update_position`: unchanged.
- No table or type changes.

`design/slice-1-identity-position.md`
- The lifecycle section now opens with the join rule and its reason: the CLI and other non-playing connections must not create permanent rows in a persistent world.
- `join` is listed with the reducers.
- Also updated to match:
  - The note on the `name` column.
  - The bot behavior line.
  - The client name panel: it calls `join`, and later renames call `set_name`.
  - Acceptance item 4: the editor player joins.

`bots/`
- `Program.cs`:
  - The `set_name` path and its `OnSetName` handler are removed.
  - Once the subscription is applied, if the bot has no row, it calls `join(BotName)` once.
  - The walker is created, and positions are sent, only once the bot's own row is in the client cache, which happens after the insert arrives.
  - The `OnJoin` handler logs committed and failed calls. If the first `join` fails, the bot stops with exit code 1, because it can't play without a row.
- `BotConfig.cs`: new `TestDoubleJoin` flag (default `false`), used for check e. Once the bot's row exists, it calls `join` a second time and logs the result.
- `module_bindings/`: regenerated with `scripts/generate-bindings.ps1`. Adds `Reducers/Join.g.cs` and one line in `SpacetimeDBClient.g.cs`.

## Publish and migration plan

`spacetime build` succeeded. Command:

```
spacetime publish system --server local --module-path server --yes
```

There was no `--delete-data`. Output:

```
Uploading to local => http://127.0.0.1:3000
Checking for breaking changes...
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
Database Migration Plan
━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━


Publishing module...
Updated database with name: system, identity: c200325476e80b2aaf885ddd5cab80c45c310a2be059f20b3499aec433d89191
```

The migration plan is empty. Adding a reducer doesn't show up as a migration step.

## DELETE of the CLI's stray row

Before:

```
 identity                                                           | name            | online
 0xc200e642f722830b6b1e5a4279c3db1a576748c46f535fcf47602369939216dd | (none = ())     | true
 0xc20094c5...12f9                                                  | (some = "Bot1") | false
 0xc20001c0...7914                                                  | (some = "Bot2") | false
```

Command (run as the database owner):

```
spacetime sql system "DELETE FROM player WHERE identity = 0xc200e642f722830b6b1e5a4279c3db1a576748c46f535fcf47602369939216dd" --server local
```

Output: only the CLI's "UNSTABLE" warning and an empty result, with no error.

After: two rows, Bot1 and Bot2. SQL `DELETE` with a hex identity literal works in 2.19.

## Checks

**a. CLI queries don't create rows.** Pass.

I ran `COUNT(*)`, then `SELECT identity, name`, then `SELECT online`, then `COUNT(*)` again. The count was 2 both times, and no nameless row appeared.

**b. Bot1 and Bot2 with their existing tokens.** Pass.

```
[Bot1] Connected as identity C20094C51F549A71F7A125038EAB33ED2AEC4E9D48BA49C237BA87F5A7EA12F9.
[Bot1] Player row found. Name: Bot1. Position: (-157.81, 248.38, 63.27).
[Bot2] Connected as identity C20001C020141CE39D5CAE4BAD9B62076DF24AE9DB0C7CB05C53D7709FC97914.
[Bot2] Player row found. Name: Bot2. Position: (-165.26, 250.10, -27.20).
[Bot1] Online (2): Bot1, Bot2
```

Neither bot logged a `join`, and the server log shows only `client_connected ... reconnected` for both. Two queries 5 s apart:

```
Bot1 | true | (-224.84, 183.25, 80.42)   ->  (-251.54, 153.72, 60.82)
Bot2 | true | (-83.51, 289.18, -1.33)    ->  (-78.01, 290.71, 1.53)
```

**c. Bot3 with a new token file.** Pass.

```
[Bot3] No token file at H:\SpaceTime\SYSTEM\bots\bot3.token; connecting as a new identity.
[Bot3] Connected as identity C200295D7BD0B042BEBDDFF2654381DF552EA25F9B0B9AF6E4DC4401427E40DD.
[Bot3] No player row; calling join("Bot3").
[Bot3] join("Bot3") committed.
[Bot3] Player row found. Name: Bot3. Position: (23.19, 300.08, 3.95).
server: INFO: join ... player c200295d... joined as 'Bot3' at (23.19, 300.08, 3.95)
```

- In SQL, the new row is named `Bot3` with `online = true`.
- The spawn point is at radius 301.001, 23.47 units of arc from the north pole, which is within 30.

**d. Stop Bot3, then restart it with the same token.** Pass.

- I stopped Bot3's background task. No `SystemBots.exe` was left running from it, and its row stayed with `online = false`.
- On restart it connected as the same identity, `C200295D...40DD`, and logged "Player row found. Name: Bot3." without calling `join`.
- The server logged `client_connected ... reconnected`, and `COUNT(*)` was 3.

**e. Calling `join` again from an identity that already has a row.** Pass.

The restart in d ran with `--TestDoubleJoin=true`, so the second `join` was this flag's call, not the bot's normal path.

```
[Bot3] TestDoubleJoin: calling join("Bot3") again; expecting "already joined".
[Bot3] join("Bot3") failed: already joined
server: ERROR: join: already joined
```

All bots were stopped through their background tasks, and no `SystemBots.exe` processes remain. All three rows are `online = false`. The local server is still running.

## New 2.19 differences found

- SQL DML works through `spacetime sql` for the owner. `DELETE FROM player WHERE identity = 0x<hex>` accepts a hex literal for an `Identity` column.
- A failed reducer's `Err(String)` reaches the C# client as `Status.Failed(reason)`, with the string unchanged. The server log records it as `ERROR: <reducer>: <message>`.
- Adding a reducer leaves the migration plan empty.

## Notes

- I first wrote the bots' logs outside the repo (`H:\SpaceTime\SYSTEM-join-bot*.log`), then moved them to the session scratchpad.
- `bots/bot3.token` is new and gitignored by `*.token`.

## Commits and push

- `0e2f7d4` Slice 1: create player rows on explicit join. Includes the prompt, the updated design, the server, the bots and the bindings.

```
To github.com:jappenzeller/SYSTEM.git
   9e8a1e7..0e2f7d4  main -> main
```

- The report commit follows this file.

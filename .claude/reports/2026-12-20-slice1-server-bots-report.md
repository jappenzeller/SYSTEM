# Slice 1 server and bots: report, 2026-12-20

Prompt: `.claude/prompts/2026-12-20-slice1-server-bots.md`. Design: `design/slice-1-identity-position.md`.

## Result: stopped at the first publish

Not done:
- **Publish:** nothing was published.
- **Checks:** acceptance checks 1 to 3 and the republish check were not run.
- **Commit:** nothing was committed or pushed. The prompt says to stop, report and not commit when a step fails in a way it doesn't cover.
- **CLAUDE.md:** not updated, because its build and publish commands would be unverified.

Done and working:
- The CLI is on 2.19.0, and the local 2.19 server is running.
- The server module builds.
- Bindings are generated.
- The bots build with 0 warnings and 0 errors.
- `.gitignore` is updated.

### Why publishing is blocked

`spacetime publish` needs the CLI's login token. The saved token in `%LOCALAPPDATA%\SpacetimeDB\config\cli.toml` was issued by `https://auth.spacetimedb.com` in May 2025.

The 2.19 server checks that token against the issuer's current keys and rejects it:

```
$ spacetime sql system "SELECT COUNT(*) AS n FROM player" --server local
Error: Invalid token: InvalidSignature
Caused by: HTTP status client error (401 Unauthorized) for url (http://127.0.0.1:3000/v1/database/c200325476e8.../sql)

server log:
token_validation.rs:242: Getting validator for issuer https://auth.spacetimedb.com
token_validation.rs:316: No key id in header. Trying all keys.
token_validation.rs:329: Validating with JWKS key failed
```

The token's own claims say it expires in 2027. The failure is a signature mismatch: the key that signed it is no longer published.

2.19 has no server-issued local login. `spacetime login --help` offers only `--auth-host`, `--token` and `--no-browser`. Every CLI login goes through spacetimedb.com.

The other routes don't work either:
- **New local identity:** can't publish to `system`. The existing `system` database (from 1.x) is owned by identity `c200e642...`, the one behind the stale token.
- **`--anonymous`:** creates an owner that can't be reused, so the later republish and the persistence rule would fail.
- **Moving the old data aside:** the prompt allows that only if the server fails to start, and it started fine.

### What Jim needs to do

1. Run `spacetime login` and sign in with the same spacetimedb.com account. This opens a browser. The same account gives back identity `c200e642...`, which owns `system`, and it also refreshes Maincloud access.
2. Confirm with `spacetime sql system-test "SELECT * FROM st_table LIMIT 1" --server local`. It should no longer return 401.
3. Re-run this prompt from step 2 ("publish to database name `system` with a fresh database").

Re-running is safe. The toolchain, server, bindings and bots are already in place, and nothing would be redone except the build.

## Versions and toolchain

- **V = 2.19.0.** This is the latest stable release (GitHub `v2.19.0`, 2026-12-17). The crate (`spacetimedb` 2.19.0), the NuGet package (`SpacetimeDB.ClientSDK` 2.19.0) and the Unity SDK tag (`v2.19.0`) all exist at this version.
- **CLI:** installed with the CLI's built-in version manager, which is the official upgrade path for an existing install: `spacetime version install 2.19.0 --use -y`. `spacetime --version` reports `spacetimedb tool version 2.19.0; spacetimedb-lib version 2.19.0` (commit 204c032b). Version 1.1.2 is still installed but inactive (`spacetime version list` shows both). It was not uninstalled.
- **Rust:** the 2.19.0 crate requires Rust 1.97, and the machine had 1.87.0.
  - I installed toolchain **1.100.1** (latest stable) with the wasm32 target: `rustup toolchain install 1.100.1 --profile minimal --target wasm32-unknown-unknown`.
  - It is pinned in `server/rust-toolchain.toml`. The default `stable` toolchain (1.87.0) was not changed.
  - Side effect: rustup updated itself from 1.28.2 to 1.29.4 during the install.
- **.NET:** the bots target `net8.0` and build with SDK 9.0.103, the newest installed SDK.
  - .NET 8 and 9 both reached end of support on 2026-11-10. The current LTS is .NET 10, but its SDK isn't installed, and installing it needs an admin prompt.
  - The official 2.19 `chat-console-cs` template also targets `net8.0` with `CheckEolTargetFramework=false`, and the bots do the same.
  - Recommendation: install the .NET 10 SDK and move to `net10.0`.
- **Old local server data:** nothing was moved aside. The 2.19 server started on the 1.1.2 data folder (`%LOCALAPPDATA%\SpacetimeDB\data`, `metadata.toml` version 1.1.2) and lists the old databases (`system`, `system-test`, `blackholio` and several unnamed ones). Whether 2.19 can run the old 1.x modules was not tested, because the token problem blocked queries. The new `system` will replace the old one on the first publish with `--delete-data=always`.
- **Local server:** started with `spacetime start --non-interactive` and left running, as the prompt asks.

## How API facts were checked

I used the version's own sources, not memory of 1.x:
- The official 2.19 templates, generated with the 2.19 CLI into a scratch folder: `spacetime init --lang rust --server-only` and `spacetime init --template chat-console-cs`. These include the official 2.19 SDK guides (`rust-server.mdc`, `csharp-client.mdc`, `unity.mdc`, `cli.mdc`).
- The source of the `spacetimedb` 2.19.0 crate in the cargo registry, for example `src/rng.rs` and `src/table.rs`.
- The bindings generated by the 2.19 CLI.

## Where 2.x differs from what the design assumed

The design is written at the level of intent, so none of these changes its intent.

| Topic | 2.19 behavior | What I did |
|---|---|---|
| Table declaration | `#[spacetimedb::table(accessor = player, public)]`: `accessor` replaces 1.x `name` | Used `accessor` |
| Caller identity | `ctx.sender()` is a method (1.x had a field) | Used `ctx.sender()` |
| Lifecycle reducers | `#[reducer(client_connected)]` and `#[reducer(client_disconnected)]` | Named them `client_connected` and `client_disconnected`, as in the design |
| Primary-key update | `ctx.db.player().identity().update(row)` | Used for every change; nothing uses delete+insert |
| RNG | `ctx.random::<f32>()` returns a value in [0, 1), seeded by the reducer timestamp (rand 0.8) | Used for the spawn draw |
| Rust version | Crate requires Rust 1.97 (edition 2024) | Pinned 1.100.1 |
| Fresh publish flag | `--delete-data` now takes a value: `--delete-data=always` or `on-conflict`. Note `-c` is now short for `--delete-data` | Will use `--delete-data=always` on the first publish only |
| Project config | 2.x `spacetime init` creates `spacetime.json` and `spacetime.local.json` | Not used. Commands pass `--module-path`, `--server` and the database name explicitly |
| C# package pin | NuGet `Version="2.19.0"` means at least 2.19.0 | Pinned exactly with `[2.19.0]` |
| Name uniqueness | No case-insensitive unique index | `set_name` compares lowercase names across all player rows. Fine at this scale; a later slice may want a lowercase indexed column |
| Spawn rotation | Design gives no spawn rotation | Spawn rotation turns +Y onto the surface normal |

## Server (`server/`)

- `player` table, public, keyed by `identity`, with the fields from the design. `client_connected` inserts a row for a new identity, or sets `online = true` for a known one.
- `client_disconnected` sets `online = false` and `last_seen`.
- `set_name` trims, requires 3 to 20 characters (counted as characters, not bytes), and rejects a name another player already has (case-insensitive). It errors if the caller has no row.
- `update_position` errors if the caller has no row.
- Spawn is uniform over the spherical cap with arc length 30 around +Y, at radius 301. It uses the formulas from the prompt.
- Constants live in `server/src/lib.rs` `mod consts`: `WORLD_RADIUS = 300`, `SPAWN_CAP_ARC = 30`, `SPAWN_HEIGHT = 1`, and name length 3 to 20.
- `spacetime build` succeeded, with no compiler warnings shown. The output is `target/wasm32-unknown-unknown/release/system_server.opt.wasm` (191,616 bytes).

## Bots (`bots/`)

- **Config:** `appsettings.json`, then the optional `appsettings.local.json`, then command-line `--Key=Value`. Keys: `ServerUrl`, `Database`, `BotName`, `TokenFile`, `WalkSpeed` (10) and `PositionHz` (10).
- **Token:** if `TokenFile` exists, the bot connects with that token (`WithToken`). On connect it writes the token the server returns.
- **Subscription:** `conn.SubscriptionBuilder().AddQuery(q => q.From.Player()).Subscribe()`, the typed query builder.
- **Startup:** once the subscription is applied, the bot finds its own row and calls `SetName(BotName)` if the name is unset.
- **Movement:** `SphereWalker` picks targets uniformly within 100 units of arc, walks the great circle at `WalkSpeed`, and keeps the spawn radius. Rotation faces the direction of travel with up along the surface normal, using Unity's `LookRotation` convention (+Z forward, +Y up). The bot sends `update_position` at `PositionHz`.
- **Logging:** the bot logs its identity on connect and the list of online players every 10 s.
- **Shutdown:** Ctrl+C sets a flag. The loop exits, calls `Disconnect()` and keeps ticking for up to 2 s.
- `FrameTick()` runs on the main loop thread, as the SDK requires.
- Run, once published (from `bots/`):

  ```
  dotnet run -c Release -- --BotName=Bot1 --TokenFile=bot1.token
  dotnet run -c Release -- --BotName=Bot2 --TokenFile=bot2.token
  ```

## Files

| File | Lines |
|---|---:|
| `server/rust-toolchain.toml` | 4 |
| `server/Cargo.toml` | 12 |
| `server/Cargo.lock` | 786 |
| `server/src/lib.rs` | 170 |
| `bots/Bots.csproj` | 28 |
| `bots/appsettings.json` | 8 |
| `bots/BotConfig.cs` | 14 |
| `bots/SphereWalker.cs` | 118 |
| `bots/Program.cs` | 134 |
| `bots/module_bindings/Reducers/SetName.g.cs` | 68 |
| `bots/module_bindings/Reducers/UpdatePosition.g.cs` | 76 |
| `bots/module_bindings/SpacetimeDBClient.g.cs` | 629 |
| `bots/module_bindings/Tables/Player.g.cs` | 71 |
| `bots/module_bindings/Types/Player.g.cs` | 57 |
| `bots/module_bindings/Types/Quat.g.cs` | 42 |
| `bots/module_bindings/Types/Vec3.g.cs` | 38 |
| `bots/module_bindings/Types/WorldCoords.g.cs` | 38 |
| `scripts/generate-bindings.ps1` | 19 |

`bots/module_bindings/` is generated by `scripts/generate-bindings.ps1`, with namespace `SpacetimeDB.Types`.

`.gitignore` gained: `server/target/`, `bots/bin/`, `bots/obj/`, `bots/*.token`, `*.token` and `bots/appsettings.local.json`.

## For the Unity prompt

- **Bindings:** enable the commented `client/` line in `scripts/generate-bindings.ps1`. It writes to `client/Assets/Scripts/module_bindings`, namespace `SpacetimeDB.Types`.
- **Unity SDK:** reference the Unity SDK package by git tag `v2.19.0` (`https://github.com/clockworklabs/com.clockworklabs.spacetimedbsdk.git#v2.19.0`). The official `unity.mdc` guide for 2.19 is in the `chat-console-cs` template (`spacetime init --template chat-console-cs`).
- **Connection:** `DbConnection.Builder().WithUri(url).WithDatabaseName("system").WithToken(savedTokenOrNull).OnConnect((conn, identity, token) => { save token; subscribe }).OnConnectError(...).OnDisconnect(...).Build()`. `conn.FrameTick()` must run on the main thread every frame.
- **Token:** pass `null` the first time, then save the token from `OnConnect` and reuse it. The design says to store it in `PlayerPrefs`.
- **Reducers:** `conn.Reducers.SetName(string)` and `conn.Reducers.UpdatePosition(Vec3, Quat)`. Failures arrive in `conn.Reducers.OnSetName` and `OnUpdatePosition` as `Status.Failed(reason)`.
- **Rows:** `conn.Db.Player`, with fields `Identity`, `Name` (`string?`), `World`, `Position`, `Rotation`, `Online` and `LastSeen`. Callbacks: `OnInsert`, `OnUpdate`, `OnDelete`.
- **Coordinates:** world-local, sphere center at the origin, +Y is the north pole. Bot rotations use Unity's convention, so they can go straight into `transform.rotation`.

## Commits and push

None. See "Result" above.

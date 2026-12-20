# Prompt: slice 1, part 1 — server and bots on SpacetimeDB 2.x

Date: 2026-12-20
Design: `design/slice-1-identity-position.md` (read it first; it is the source of truth for this slice)
Report to: `.claude/reports/2026-12-20-slice1-server-bots-report.md`

## Scope

Build the `server/` module and the `bots/` client for slice 1, and prove acceptance checks 1–3 from the design. The Unity client is a separate prompt. Don't create `client/`.

## Rules

- Follow the design. If the design and the SpacetimeDB API disagree, follow the API, keep the design's intent, and list the difference in the report.
- **Check every SpacetimeDB API you use against the docs for the exact pinned version** (spacetimedb.com/docs, docs.rs for the crate, the C# SDK reference). 2.x changed a lot from 1.x. Don't write from memory of 1.x code, and don't copy from `../SYSTEM-legacy`. Use the legacy code only to read old behavior.
- Primary-key updates only. No delete+insert to change a row.
- Don't use `--delete-data` except on the very first publish of the new database. If a later publish in this prompt fails to migrate, stop and report rather than wiping.
- Don't touch `spec/`, `design/` (except listing differences in the report), the research folders, or `../SYSTEM-legacy`.
- If a step fails in a way the prompt doesn't cover, stop, write the report, and don't commit.

## Steps

### 1. Toolchain

- Find the latest stable SpacetimeDB 2.x release (GitHub releases for clockworklabs/SpacetimeDB). Use that exact version everywhere below. Call it `V`.
- Install the `spacetime` CLI at version `V` using the official install method for Windows. Confirm with `spacetime --version`.
- The old local server data (from CLI 1.1.2) may not be readable by 2.x. If the local server fails to start because of old data, move the old data folder aside (rename it, don't delete it) and record the path in the report.
- Confirm Rust has the `wasm32-unknown-unknown` target. Add a `server/rust-toolchain.toml` pinning the installed stable Rust version.

### 2. Server (`server/`)

- New Rust module crate. `spacetimedb = "=V"`. Commit `Cargo.lock`.
- Implement the design's `player` table (public), `client_connected`, `client_disconnected`, `set_name`, `update_position`.
- Supporting types `WorldCoords`, `Vec3`, `Quat` as SpacetimeDB types.
- Spawn rule for new players: a random point within 30 units of arc distance from the north pole of a sphere of radius 300, placed just above the surface. Use the module's deterministic RNG from the reducer context. Sample uniformly over the cap:

  $$
  \theta_{max} = \frac{30}{300}, \qquad \theta = \arccos\big(1 - u\,(1 - \cos\theta_{max})\big), \qquad \varphi = 2\pi v
  $$

  where $u$ and $v$ are uniform random numbers in $[0, 1)$, $\theta$ is the angle from the north pole (+Y), and $\varphi$ is the angle around it. The spawn position is

  $$
  p = (R + h)\,\big(\sin\theta\cos\varphi,\ \cos\theta,\ \sin\theta\sin\varphi\big)
  $$

  where $R = 300$ is the sphere radius and $h = 1$ is the height above the surface.
- Constants (`WORLD_RADIUS = 300.0`, spawn cap 30, spawn height 1) in one place in the code.
- `set_name`: trim; 3–20 characters; error if another player has the same name (case-insensitive compare).
- `update_position`: error if the caller has no row.
- Build, start the local server, and publish to database name `system` with a fresh database (first publish only).

### 3. Bindings script

- `scripts/generate-bindings.ps1`: from `server/`, run `spacetime generate` for C# into `bots/module_bindings/`. Leave a clearly marked, commented-out line for the future `client/` target. Run it.

### 4. Bots (`bots/`)

- New .NET console project (net8.0 or newer LTS). SpacetimeDB C# SDK at exactly `V`.
- Config from `appsettings.json`, overridable on the command line: `ServerUrl` (default `http://127.0.0.1:3000`), `Database` (default `system`), `BotName`, `TokenFile`, `WalkSpeed` (default 10), `PositionHz` (default 10).
- Token: if `TokenFile` exists, connect with that token. On connect, write the token the server returns to `TokenFile`.
- Subscribe to `player` with the typed query builder.
- After the subscription is applied: if this bot's row has no name, call `set_name(BotName)`.
- Movement: pick a random target point on the sphere within 100 units of the current position, move toward it along the surface at `WalkSpeed`, pick a new target on arrival. Send `update_position` `PositionHz` times per second. Rotation: face the direction of travel, with up along the surface normal.
- Logging: own identity and name on connect; every 10 s, a one-line list of online players with names.
- Clean shutdown on Ctrl+C (disconnect).
- No Twitch, Discord, Bedrock, MCP or HTTP server.

### 5. Repo hygiene

- `.gitignore` entries: `server/target/`, `bots/bin/`, `bots/obj/`, `bots/*.token`, any local appsettings override file.
- Token files are named `*.token` (e.g. `bot1.token`).
- Update root `CLAUDE.md`: add the pinned version `V`, the folder layout (`server/`, `bots/`, `scripts/`), and how to build, publish (no `--delete-data`), generate bindings and run bots. Keep it short.

### 6. Acceptance checks 1–3 (from the design)

Run these and capture the output for the report.

1. Server built and published (already done in step 2).
2. Start Bot1 and Bot2 (separate processes, separate token files). After 2 minutes, query with `spacetime sql`:
   - both rows `online = true` with their names;
   - run the position query twice, about 5 s apart; positions must differ.
3. Stop Bot2. Query: Bot2's row still exists with `online = false`. Start Bot2 again with the same token file. Query: the row count is still 2, and Bot2 is `online = true` with the same identity as before.

Also publish the server once more without any change and without `--delete-data`, and confirm both rows survive. This checks the persistence rule.

Stop the bots when done. Leave the local server running.

### 7. Commit and push

Only if checks 1–3 and the republish check pass:
- Commit `server/`, `bots/`, `scripts/`, `.gitignore`, `CLAUDE.md`, `design/slice-1-identity-position.md`, and this prompt.
  - Subject: `Slice 1: server and bots on SpacetimeDB V (identity + position)`
- Write the report, commit it, push.

## Report

Write `.claude/reports/2026-12-20-slice1-server-bots-report.md` with:
- The version `V`, how the CLI was installed, Rust version, .NET version.
- Anything moved aside (old local server data).
- Every place the 2.x API differed from what the design assumed, and what you did.
- The output of each acceptance check, trimmed to the relevant lines.
- File list of `server/` and `bots/` with line counts.
- Anything left for the Unity prompt to know (binding namespace, connection builder calls, token handling).
- Commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, version used, anything that blocked you.

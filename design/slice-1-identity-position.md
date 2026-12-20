# Slice 1: identity and position — design

Date: 2026-12-20. Status: decisions settled 2026-12-20; ready for the prompt.

## Goal

Server, bots and the Unity client talk to each other on SpacetimeDB 2.x. Players are identified, appear in the world, and move. Nothing else.

## Decisions already made

- Guiding principle: SYSTEM is a persistent world. When a choice is open, lean toward keeping data and state over resetting it.

- Identity model: **B now, C later.** In slice 1 the SpacetimeDB identity is the account. A client connects with no token the first time, the server issues one, and the client saves it and reuses it. SpacetimeAuth (OIDC, with Twitch/GitHub/Google/Discord/magic link) comes later.
- Server in Rust. Bots in C#. Client in Unity 6.7 LTS.
- New top-level folders: `server/`, `bots/`, `client/`. Shared scripts in `scripts/`.

## Keeping the path to C open

- The `player` row is keyed by identity, and nothing else in the schema assumes how the identity was obtained.
- No username/PIN tables, no session tables.
- Later, C adds one check in `client_connected` (token issuer, with an exception for bot identities) and can take the display name from the token's claims. With no real players yet, switching gives everyone new identities, and that's acceptable.

## Versions

- One exact SpacetimeDB 2.x version for the CLI, the `spacetimedb` crate (`=x.y.z`) and the C# SDK. Use the latest stable 2.x at the time the prompt runs, and record it in `CLAUDE.md`.
- `server/Cargo.lock` is committed.
- The Unity SDK package is referenced by git tag, never a bare URL.
- The installed CLI (1.1.2) gets replaced.

## Server (`server/`)

### Table `player` (public)

| Field | Type | Notes |
|---|---|---|
| `identity` | Identity | primary key |
| `name` | Option<String> | set by `join`; changed by `set_name` |
| `world` | WorldCoords {x, y, z: i32} | always (0,0,0) in this slice |
| `position` | Vec3 {x, y, z: f32} | world-local, relative to the world's center |
| `rotation` | Quat {x, y, z, w: f32} | |
| `online` | bool | |
| `last_seen` | Timestamp | |

Positions are world-local. The old code offset positions by 10,000 per world step and mixed frames (spec open question); this slice fixes that by never mixing them.

### Lifecycle and reducers

Join rule (decided 2026-12-20): a player row is created only when a client explicitly calls `join`. Connecting alone never creates a row. Why: the CLI and other non-playing connections must not create permanent rows in a persistent world.

- `client_connected`: if the caller has a row, set `online = true`. Otherwise do nothing.
- `client_disconnected`: if the caller has a row, set `online = false` and `last_seen`. Otherwise do nothing.
- `join(name)`: reject with "already joined" if the caller has a row. Validate the name with the same rules as `set_name`. Insert the row with the name set, `online = true`, `last_seen` = now. New players spawn at a random point within 30 units (arc distance on the surface) of the genesis world's north pole, just above radius 300, so they don't stack on one spot.
- `set_name(name)`: rename. Trim, require 3 to 20 characters, reject if another player already has that name (case-insensitive). Reject if the caller has no row. Shares one validation function with `join`.
- `update_position(position, rotation)`: update the caller's row with a primary-key update. Reject if the caller has no row.

No delete+insert anywhere. No movement validation in this slice (decided: later).

## Bots (`bots/`)

- New .NET project on the matching 2.x SDK. No Twitch, Discord, Bedrock, MCP or HTTP server in this slice.
- Config: server URL, database name, bot name, token file path, walk speed.
- Token: load the token file if it exists and connect with it; save the token the server returns. Restarting a bot keeps its identity.
- Subscribes to `player` with the typed query builder.
- Behavior: after the subscription is applied, if it has no row, call `join(BotName)` and wait for its row to appear. Then walk a random path on the sphere surface at speed 10 units/s and call `update_position` 10 times a second.
- Logs: its own identity, and the players online every 10 seconds.
- Several bots run from one build by passing different names and token files.

## Client (`client/`)

- New Unity 6.7 LTS project: URP, Input System, the AI Assistant package with Unity MCP, and the SpacetimeDB SDK.
- Jim's manual steps: link the project to Unity Cloud, and confirm the Unity subscription that MCP needs.
- Enter Play Mode with domain reload off (6.7 default). No static mutable state, or reset it on Play.
- Token kept in `PlayerPrefs` (persists in WebGL too).
- Scene: a placeholder sphere of radius 300; the local player as a capsule moved with WASD along the sphere surface at 10 units/s; other players as capsules that move toward their latest server position. A small panel to enter a name and join (calls `join`; later renames call `set_name`).
- Sends `update_position` at most 10 times a second, only while moving.
- Must build for WebGL and connect to the local server from the browser.

## Bindings

One script, `scripts/generate-bindings.ps1`, generates the C# bindings into both `bots/` and `client/` from `server/`. Nothing is copied by hand.

## Acceptance check (to agree before the prompt is written)

1. The server builds and publishes to a local 2.x server with a fresh database.
2. Two bots run for 2 minutes. Both have a `player` row with `online = true`, a name, and a position that changes between two SQL queries.
3. Stop one bot: its row stays, with `online = false`. Start it again with the same token file: no new row, and `online` is back to `true`.
4. Unity editor Play Mode: the two bots move on screen. The editor player joins and appears as a third row and its movement shows in SQL.
5. The same in a WebGL build in the browser.

## Settled questions

- Walk speed: 10 units/s for players and bots.
- Spawn: random within 30 units of the north pole.
- Server movement validation: later slice.
- Offline players: kept forever. Persistent world.

## Persistence rule from this slice on

- Only the very first publish uses a fresh database. After that, publishes keep the data.
- Schema changes must go through SpacetimeDB's automatic migration. If a change can't migrate, the slice's design says how existing rows are carried over, instead of wiping the database.
- No debug reducers that wipe tables in normal builds.

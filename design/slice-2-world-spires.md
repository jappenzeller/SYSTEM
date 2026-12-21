# Slice 2: world and spires — design

Date: 2026-12-21. Status: decisions settled (1A, 2B, 3B); acceptance check waiting on Jim.

Reference: `spec/02-world-spires.md`, `spec/00-overview.md` §1.4 (26 directions), `spec/90-fixes-and-pitfalls.md`.

## Goal

The genesis world exists in the database with its 26 spires (distribution sphere + quantum tunnel each). Bots see them. The client draws the Bloch-grid world and the 26 spires. No charging, routing, sources or travel yet.

## Decisions

1. **Only genesis exists.** Neighbor worlds are created later, when a tunnel to them first activates (slice 5). This avoids the old bug of six neighbor worlds with nothing in them.
2. **Seeding by an owner-only reducer**, called once from the CLI. `init` calls the same internal function, so a future fresh database seeds itself.
   - First check that 2.19 offers a reliable way to tell the database owner from other callers. If it doesn't, fall back to calling the same idempotent seed function from `join` and `client_connected`, and report it.
3. **Two tables:** `spire` for what never changes, `tunnel` for what does. Direction is an enum; color and class are derived in code.

## Server

### Types

- `Direction` enum, the 26 names in the order of `spec/00-overview.md` §1.4: North (+Y), South (−Y), East (+X), West (−X), Forward (+Z), Back (−Z); the 12 edges; the 8 vertices.
- Helpers in code (not stored): `class()` → Cardinal / Edge / Vertex; `color()` → cardinal Y green, X red, Z blue; edge XY yellow, YZ cyan, XZ magenta; vertex white; `unit()` → the unit vector (axis, or the sum of two or three axes normalized).
- `TunnelStatus` enum: Inactive, Charging, Active.

### Tables (all public)

| Table | Field | Type | Notes |
|---|---|---|---|
| `world` | `world_id` | u32 | primary key, auto-inc |
| | `coords` | WorldCoords | unique (use separate x, y, z columns with a multi-column unique index if 2.19 can't index a struct) |
| | `name` | String | "Genesis" |
| | `created_at` | Timestamp | |
| `spire` | `spire_id` | u32 | primary key, auto-inc |
| | `world_id` | u32 | indexed |
| | `direction` | Direction | unique together with `world_id` |
| | `sphere_position` | Vec3 | world-local, `unit() * 310` |
| `tunnel` | `spire_id` | u32 | primary key (one tunnel per spire) |
| | `charge` | f32 | 0..100, starts at 0 |
| | `status` | TunnelStatus | starts Inactive |
| | `connected_world_id` | Option<u32> | None |
| | `formed_at` | Option<Timestamp> | None |

Geometry constants in one place: world radius 300, sphere height 10 (sphere at 310), ring height 20 (ring at 320). The ring position is not stored; clients compute `unit() * 320`.

`player.world` stays `WorldCoords` for now. Genesis is (0,0,0).

### Seeding

- Internal `seed_genesis(ctx)`: idempotent. Creates the genesis `world` row if missing, then for each of the 26 directions creates the missing `spire` and `tunnel` rows. Never duplicates, never deletes, never changes existing rows.
- Reducer `seed_world()`: owner only (see decision 2), calls `seed_genesis`.
- `init` calls `seed_genesis`.

### Migration

Three new tables, no change to `player`. The publish must go through as an automatic migration without `--delete-data`, keeping the five existing players.

## Bots

- Subscribe to `world`, `spire`, `tunnel` with the typed query builder.
- Log once after the subscription is applied: world count, spire count, tunnel count, and the nearest spire's direction.
- Test flag `--TestSeed=true`: the bot calls `seed_world` once and logs the result (expected: rejected, because a bot isn't the owner).

## Client and visuals

### Copy from `H:\SpaceTime\SYSTEM-legacy\SYSTEM-client-3d\Assets` (with `.meta`)

- `Shaders/WorldSphereEnergy.shader` — Bloch-sphere grid with the six state markers. Must compile on URP 17.7 and in WebGL.
- `Meshes/HighResSphere_LOD1.asset` — world mesh (radius 1, scaled by 300).
- `Prefabs/DistributionSpherePrefab.prefab` and whatever material or shader it references.

Old scripts are not copied. Read them for sizes and look only.

### Rewrite

- `WorldView`: world sphere with the copied mesh and a material on `WorldSphereEnergy`.
- `SpireRegistry`: listens to `spire` and `tunnel`. For each spire: the distribution sphere at `sphere_position`; the tunnel ring at `unit() * 320`; both oriented with up along the outward normal; ring color from `color()`; ring brightness scaled by `charge / 100` (all 0 now, so dim). The ring is a simple torus mesh built once in code or an editor script. Take its size and the sphere's visual size from the old `QuantumTunnelRenderer`, `RingAssemblyController`, `CircuitConstants` and `EnergySpireManager` (read via `git show pre-upgrade-baseline:<path>` or the legacy worktree).
- Only rows whose `world_id` is the genesis world are drawn.
- Cursor lock (slice 1 follow-up): lock on click once the local player exists, Esc releases, stay unlocked while the join panel shows. WebGL needs a user gesture.

### Scene

`SceneBuilder` stays the source of truth for the scene and gets updated. Unity MCP may be used to inspect the scene and capture screenshots for the report.

## Acceptance check (to agree before the prompt)

1. Publish without `--delete-data`. The migration plan lists only the three new tables. All five player rows are still there.
2. Before seeding, `world`, `spire`, `tunnel` are empty. Run `seed_world` from the CLI as the owner: 1 world (Genesis, (0,0,0)), 26 spires, 26 tunnels. Every `sphere_position` has length 310. Each direction appears once.
3. Run `seed_world` again: the counts don't change.
4. A bot with `--TestSeed=true` gets a rejection. Counts unchanged.
5. A bot logs 1 world, 26 spires, 26 tunnels.
6. Editor Play Mode: the grid world with its six state markers, 26 spheres and 26 colored rings in the right places. The integrator captures a screenshot through Unity MCP for the report; Jim confirms by eye. Cursor lock works.
7. WebGL build in the browser: same picture, shader compiles (no magenta), cursor lock works after a click.

## Open questions

- Visual size of the distribution sphere: the server stored 40, the old Unity primitive default was 1.5, and the prefab size is unknown. Take it from the prefab and report.
- If the world shader doesn't compile on URP 17.7, use a plain URP Lit fallback for this slice and report what failed.

# Report: slice 2, part 1 — server and bots (world, spires, tunnels)

Date: 2026-12-21
Prompt: `.claude/prompts/2026-12-21-slice2-server-bots.md`
Design: `design/slice-2-world-spires.md`

**Result: checks 1–5 passed. I used the fallback for decision 2, because 2.19 has no way for a reducer to recognize the database owner. Committed `c787115` and pushed.**

## Owner check: the fallback path

**Finding:** SpacetimeDB 2.19 gives a normal reducer no reliable way to tell the database owner from other callers. I'm highly confident in this.

Evidence, all from the `spacetimedb` 2.19.0 crate source in the cargo registry, plus the 2.19 `rust-server.mdc` guide:

- **The `ReducerContext` API** (`spacetimedb-2.19.0/src/lib.rs`) has `sender()`, `connection_id()`, `sender_auth()`, `database_identity()`/`identity()`, plus the view and rng helpers. None of them returns or checks the owner.
- **`database_identity()` is the database's own identity, not its owner's.** The crate docs use `ctx.sender() == ctx.database_identity()` to detect *scheduled* (internal) calls.
- **`AuthCtx::is_internal()`'s doc says** "It is false in `init`, whose sender is the database's owner." So the owner is known only inside `init`. `init` runs once, when the database is created, and this database was created in slice 1.
- **The only "owner" code in the 2.19 libraries** is `spacetimedb-lib`'s `owner_permissions` / `SqlPermissions` (`identity.rs`). It is server-side SQL authorization that a module can't reach.
- **The guide mentions the owner** only for private-table access and scheduled reducers. There is no owner API.

**Path taken:** the design's fallback.

- `world::seed_genesis(ctx)` is idempotent. It runs from `init` (for a future fresh database), `client_connected` and `join`.
- There is **no `seed_world` reducer** and no `--TestSeed` bot flag. With no reducer, there would be no binding to call.

**Effect on the checks:**

- **Check 2:** any connection seeds, including the CLI's own `spacetime sql` connection. So the first SQL query after the publish did the seeding. "Empty before seeding" is shown by the module log and the seed's own log, not by a query.
- **Check 3:** "seed again" means more connections. I made five more (`spacetime sql` and the bots).
- **Check 4:** "a non-owner gets a rejection" becomes:
  1. `spacetime call system seed_world` fails, even as the owner, because the reducer doesn't exist.
  2. A non-owner connection (Bot3) runs the seed and changes nothing.

**Another option, not built** (for Jim to decide on later):

- `init` could store `ctx.sender()` (the owner) in a private `admin` table.
- On this already-created database, the owner would insert their identity once with `spacetime sql "INSERT INTO admin ..."`. The owner can write to private tables; other clients can't.
- An owner-only reducer would then check `admin`.

That is reliable, but it isn't a 2.19 feature: it's a table plus a manual bootstrap step. So I kept to the design's stated fallback.

## 2.19 differences from the design

1. **`world.coords` became three columns, `x`, `y`, `z` (i32).**
   - 2.19 can index only primitive types and payload-free enums. Plain enums derive `FilterableValue` and `DirectIndexKey` in `bindings-macro/src/sats.rs`. A struct column can't be indexed.
   - `World::coords()` returns a `WorldCoords` for code that wants one.
2. **No multi-column unique constraint in 2.19.**
   - `#[unique]` is a column attribute only. Table-level `index(..., btree(columns = [...]))` is always non-unique (`bindings-macro/src/table.rs`).
   - So `world.by_coords` on (x, y, z) and `spire.by_world_direction` on (world_id, direction) are plain btree indexes. `seed_genesis` enforces uniqueness by looking up before every insert.
   - `spire.world_id` also has its own btree index, as the design asks.
3. **SQL shows enum variants in lowerCamelCase:** `(north = ())`, `(northEastForward = ())`, `(inactive = ())`. The generated C# enums use PascalCase: `Direction.North`, `TunnelStatus.Inactive`.
4. **`class()`, `color()` and `unit()` exist only in the Rust module.** Bindings carry no methods. Bots and the client must compute them themselves (see "For part 2").
5. **Adding an `init` reducer to an existing database is accepted, and it doesn't run.** The migration plan doesn't mention it.

## Migration plan (check 1)

```
spacetime publish system --server local --module-path server --yes
```

There was no `--delete-data`. My `tail` cut off the start of the CLI's printed plan. Its visible part shows `Created user table: tunnel (public)` and `Created user table: world (public)` with their columns, unique constraints, indexes and sequences.

The database log has the whole migration:

```
2026-12-21T23:18:16.545658Z INFO: Updated program to b5dbf61ae7814ca870ddad06db6d3c97f9126c76985f4bdd432a8a73eda0a22c
2026-12-21T23:18:16.545846Z INFO: Creating table `spire`
2026-12-21T23:18:16.546462Z INFO: Creating table `tunnel`
2026-12-21T23:18:16.546611Z INFO: Creating table `world`
2026-12-21T23:18:16.547185Z INFO: Database updated
```

The server log shows `planned auto-migration ... from d0fb9a67... to b5dbf61a...`. There is no change to `player`.

```
SELECT COUNT(*) AS players FROM player   ->  5   (before the publish, and again after)
```

**Check 1: PASS.**

## Checks 2–5

### Check 2: seeding — PASS

- No seed line appeared between `Database updated` (23:18:16) and the first connection. The first `spacetime sql` (23:18:27) ran `client_connected`, which logged:

  ```
  INFO: client_connected src\world.rs:267: seed_genesis: created 1 world, 26 spires, 26 tunnels (world_id 1)
  ```

  It creates only missing rows, so all three tables were empty before.
- Results:

  ```
  worlds 1   spires 26   tunnels 26
   world_id | x | y | z | name      | created_at
   1        | 0 | 0 | 0 | "Genesis" | 2026-12-21T23:18:27.231006+00:00
  ```

- Validation, scripted over the full `SELECT * FROM spire` and `SELECT * FROM tunnel`:
  - 26 spire rows, 26 distinct directions, each exactly once. All have `world_id` 1.
  - Every `sphere_position` has length 310.0000 (range 310.0000 to 310.0000; tolerance 0.01).
  - 26 tunnel rows whose `spire_id`s match the spires. Every one has `charge 0`, `(inactive = ())`, `connected_world_id (none)` and `formed_at (none)`.

### Check 3: re-seeding is a no-op — PASS

- Five more connections: three `SELECT COUNT(*)` queries, plus the query that fetched each dump.
- `diff` of the full `spire` and `tunnel` dumps before and after: identical.
- `world` still has one row with the same `created_at`.
- `seed_genesis` appears once in the module log, so later runs created nothing.

### Check 4: a non-owner can't seed or change world rows — PASS (adjusted)

```
$ spacetime call system seed_world --server local
Error: No such reducer OR procedure `seed_world` for database `system` ...
Here are some existing reducers: set_name, join, update_position
```

Bot3, a non-owner identity, connected. That ran `seed_genesis` through `client_connected`. Afterwards `spire` and `tunnel` were identical to the first dump, `world` count was 1, and there was still only one `seed_genesis` log line.

### Check 5: a bot sees the world — PASS

```
[Bot1] Connected as identity C20094C5...12F9.
[Bot1] Player row found. Name: Bot1. Position: (-207.23, 132.89, 173.19).
[Bot1] World: 1 world(s), 26 spires, 26 tunnels. Nearest spire: NorthWestForward (spire 21, 54.4 units).
[Bot3] Player row found. Name: Bot3. Position: (8.02, 297.47, -45.28).
[Bot3] World: 1 world(s), 26 spires, 26 tunnels. Nearest spire: North (spire 1, 47.7 units).
```

I checked both distances by hand against the spire table below.

- **Bots:** built once with `dotnet build -c Release` (0 warnings, 0 errors), then each started with `--no-build`. I stopped both bot tasks after the check.
- **Players:** all five rows are kept. Bot1 and Bot3 were briefly online during the check.

## Spire table

From the database; class and color as computed by the helpers.

| spire_id | Direction | Class | Color | sphere_position (x, y, z) |
|---|---|---|---|---|
| 1 | North | Cardinal | Green | (0.000, 310.000, 0.000) |
| 2 | South | Cardinal | Green | (0.000, -310.000, 0.000) |
| 3 | East | Cardinal | Red | (310.000, 0.000, 0.000) |
| 4 | West | Cardinal | Red | (-310.000, 0.000, 0.000) |
| 5 | Forward | Cardinal | Blue | (0.000, 0.000, 310.000) |
| 6 | Back | Cardinal | Blue | (0.000, 0.000, -310.000) |
| 7 | NorthEast | Edge | Yellow | (219.203, 219.203, 0.000) |
| 8 | NorthWest | Edge | Yellow | (-219.203, 219.203, 0.000) |
| 9 | SouthEast | Edge | Yellow | (219.203, -219.203, 0.000) |
| 10 | SouthWest | Edge | Yellow | (-219.203, -219.203, 0.000) |
| 11 | NorthForward | Edge | Cyan | (0.000, 219.203, 219.203) |
| 12 | NorthBack | Edge | Cyan | (0.000, 219.203, -219.203) |
| 13 | SouthForward | Edge | Cyan | (0.000, -219.203, 219.203) |
| 14 | SouthBack | Edge | Cyan | (0.000, -219.203, -219.203) |
| 15 | EastForward | Edge | Magenta | (219.203, 0.000, 219.203) |
| 16 | EastBack | Edge | Magenta | (219.203, 0.000, -219.203) |
| 17 | WestForward | Edge | Magenta | (-219.203, 0.000, 219.203) |
| 18 | WestBack | Edge | Magenta | (-219.203, 0.000, -219.203) |
| 19 | NorthEastForward | Vertex | White | (178.979, 178.979, 178.979) |
| 20 | NorthEastBack | Vertex | White | (178.979, 178.979, -178.979) |
| 21 | NorthWestForward | Vertex | White | (-178.979, 178.979, 178.979) |
| 22 | NorthWestBack | Vertex | White | (-178.979, 178.979, -178.979) |
| 23 | SouthEastForward | Vertex | White | (178.979, -178.979, 178.979) |
| 24 | SouthEastBack | Vertex | White | (178.979, -178.979, -178.979) |
| 25 | SouthWestForward | Vertex | White | (-178.979, -178.979, 178.979) |
| 26 | SouthWestBack | Vertex | White | (-178.979, -178.979, -178.979) |

- The `spire_id`s follow the spec §1.4 insertion order, because rows are inserted in `Direction::ALL` order with `auto_inc`.
- Edge spires sit at 310/√2 ≈ 219.203 per axis, and vertex spires at 310/√3 ≈ 178.979.

## For part 2 (client)

- **Bindings:** the client bindings are regenerated and committed, as `.g.cs` only. The open editor hadn't refreshed, so Unity hasn't created `.meta` files yet. It will on the next asset refresh; commit those with part 2.
- **New types in `SpacetimeDB.Types`:**
  - `World`: `WorldId`, `X`, `Y`, `Z`, `Name`, `CreatedAt`.
  - `Spire`: `SpireId`, `WorldId`, `Direction`, `SpherePosition`.
  - `Tunnel`: `SpireId`, `Charge`, `Status`, `ConnectedWorldId` (`uint?`), `FormedAt`.
  - Enums `Direction` (26, PascalCase) and `TunnelStatus`.
- **Indexes the client can use:**
  - `conn.Db.Spire.SpireId.Find`, `conn.Db.Spire.WorldId.Filter`, `conn.Db.Spire.ByWorldDirection.Filter((worldId, dir))`
  - `conn.Db.Tunnel.SpireId.Find`
  - `conn.Db.World.ByCoords.Filter((x, y, z))`
- **Genesis:** the world with (X, Y, Z) = (0, 0, 0). `world_id` is 1 on this database, but look it up by coords rather than hard-coding it.
- **Subscribe** with `.AddQuery(q => q.From.World()).AddQuery(q => q.From.Spire()).AddQuery(q => q.From.Tunnel())`, chained after `Player()`, as the bots do.
- **The client must re-derive the helpers in C#.** The bindings have no methods:
  - **Direction signs:** the axes follow the name. North/South is ±Y, East/West is ±X, Forward/Back is ±Z.
  - **`unit()`:** the normalized sum of the signs. Equivalently, `SpherePosition.normalized`, since every spire sits on the 310 sphere.
  - **`class()` and `color()`:** count the axes in the name. One axis is cardinal: Y Green, X Red, Z Blue. Two are an edge: XY Yellow, YZ Cyan, XZ Magenta. Three are a vertex, which is White.
  - **Ring position:** `unit() * 320` (`TUNNEL_RING_RADIUS`).
  - Keep these as C# constants mirroring `server/src/lib.rs` `consts`: world 300, sphere 310, ring 320, charge max 100.
- **Seeding is automatic:** every connection, the client's included, runs `seed_genesis` in `client_connected`. The genesis rows already exist, so the client never has to trigger anything.

## Other notes

- **`CLAUDE.md` updated:**
  - Seeding section (automatic, from `init`, `client_connected` and `join`; no `seed_world`, and why).
  - The bindings script writes both trees.
  - `client/` is no longer "not yet created".
  - The inspect line no longer says the CLI has a player row. That was outdated since the join rule.
  - The uncommitted Unity MCP section is now committed with it.
- **Server restart:** the local SpacetimeDB server had stopped with the previous session. I restarted it in the background as task `byylb54sd`, and it is still running.
- **Left uncommitted:**
  - `.vscode/settings.json`, which I didn't touch.
  - `client/Assets/InputSystem_Actions.inputactions`, which the Unity editor modified. Not mine, and not in this prompt's scope.

## Commits and push

- `c787115` Slice 2 part 1: world, spires and tunnels on the server. It contains:
  - `server/src/lib.rs` and `server/src/world.rs`
  - `bots/Program.cs` and `bots/module_bindings/`
  - the client `.g.cs` bindings
  - `CLAUDE.md` and `design/slice-2-world-spires.md`
  - this prompt and `.claude/prompts/2026-12-21-slice1-checks-4-5.md`

  ```
  To github.com:jappenzeller/SYSTEM.git
     69873ee..c787115  main -> main
  ```

- The report commit follows: this file only.

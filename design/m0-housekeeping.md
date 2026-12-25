# M0 Housekeeping — design

Date: 2026-12-25. Status: draft with chosen defaults; Jim may change any of them.
Plan: `design/plan.md` (M0).

Four items. All small; together they make test runs repeatable and prepare for the cloud deploy (M2).

## 1. Twitch tokens in git history

Four plaintext Twitch OAuth tokens are in tracked `appsettings*.json` files in old commits (last touched in `306f150`, removed from the tree in `89e6f3c`), and on `origin`.

| Option | What | Pros | Cons |
|---|---|---|---|
| **A. Revoke only (chosen)** | Jim revokes the tokens at Twitch (and rotates the app's client secret if one is in there too). History keeps dead strings. | Nothing in the repo changes; the tag, worktree and all commit hashes stay valid. | Dead tokens stay readable in history. |
| B. Revoke and rewrite history | Also purge the files with `git filter-repo` and force-push. | Clean history. | Every commit hash changes: the `pre-upgrade-baseline` tag, the legacy worktree and every hash quoted in design docs and reports break. |

Revoked tokens are worthless, so A is enough. **Jim's action;** the integrator can't do it. Also check that the Discord bot token (moved to `SYSTEM-legacy-untracked`) was never committed; if it was, revoke it too.

**Exit:** Jim confirms the four tokens (and any Discord token found in history) are revoked.

## 2. Bot reconnect

Today a disconnect sets `running = false` and the process exits. After a machine sleep the WebSocket times out and the bot stays dead.

What survives a disconnect on the server: the player row (marked offline), inventory, storage, transfers in flight, outbound streams. What ends: the mining session (`mining::on_disconnect`). So a bot that reconnects can pick up from the tables alone.

| Option | What | Pros | Cons |
|---|---|---|---|
| A. External supervisor | A script (or later the cloud host's restart policy) restarts the process when it exits. | No bot code change. | Restart logic lives outside the repo's bot code; logs split per process start; needs a script per platform now. |
| **B. Session loop in the process (chosen)** | `Program` runs a loop: build a connection and all per-connection helpers (walker, miner, storer, callbacks) as one session object; on disconnect, drop the whole session and build a new one after a backoff. | One process, continuous log; the bot never holds stale state, because nothing outlives a session. Also makes it cheap to host several bots in one process later (useful for M2). | A refactor of `Program.cs` (about 200 lines): every helper that holds `conn` moves into the session. |

Details for B:
- Backoff 1, 2, 4 … 60 s, reset after a session that stayed up for 60 s.
- Exit only on Ctrl+C or a fatal error (a failed first `join`; a bad token file).
- On a new session the bot rebuilds its state from the tables (as at a fresh start) and resumes its loop; an outbound stream that is still running is left alone.
- Log each disconnect with its reason and each reconnect with the downtime.

The cloud host in M2 still gets a restart policy as a second layer, for crashes.

**Exit:** with a bot running, stop SpacetimeDB for about 30 s and start it again: the bot reconnects and resumes mining or storing without being restarted. And after a real machine sleep (Jim), the bot is back on its own after wake.

## 3. Bot accounts: QAI and test spawns

Today: Bot1–Bot10 exist as player rows (persistent, never deleted) because test runs kept making new ones. Jim's direction: QAI is the single resident AI; other bots are test spawns that exist only in test environments; production starts with QAI alone.

| Option | What | Pros | Cons |
|---|---|---|---|
| A. Roster by convention only | A fixed list of spawn names and token files in bot config; prompts say "use the roster". | No server change. | Nothing stops a new account; the server can't tell a spawn from a player (dynamics numbers, production rules, client labels). |
| **B. Roster plus a server-side account kind (chosen)** | A new private table `bot_account(identity, kind)` with kind `Qai` or `TestSpawn`. Bots must be registered there. | The server knows who is a spawn: production can refuse spawns, analysis can exclude them, clients can label them. A new table, so no migration issue. | Needs an admin check (see below). |

Details for B:
- **Admin.** A private `admin(identity)` table. `init` inserts its caller (the owner) for future fresh databases; on the current database the owner inserts the CLI identity once by SQL (the owner can run DML). Admin-only reducers check `ctx.sender()` against it. This is the backlog's admin pattern, needed now.
- **Registration:** `register_bot(identity, kind)` and `unregister_bot(identity)`, admin-only.
- **Roster:** Bot1–Bot10 are registered as `TestSpawn` (they already exist; persistent world, so they stay). Their names and token files are the roster; test prompts pick from it and never create new accounts. If more are needed, extend the roster deliberately, not per run.
- **QAI:** one new identity, registered as `Qai`, named `QAI`. Its token file is a secret like the others (gitignored). It runs the same bot code for now, with the routine M1 designs.
- **Enforcement:** in an environment other than `local` or `test` (see item 4), `join` and every gameplay reducer refuse a `TestSpawn` caller. (A spawn row may exist; it just can't act.)
- **Client:** shows a small tag on remote players that are QAI or a spawn. Optional this milestone if cheap.

**Exit:** the roster runs a test with no new player rows; a `TestSpawn` caller is refused when the environment is set to `production` (checked on the local database by switching the flag and back); QAI exists and joins.

## 4. Environment flag

| Option | What | Pros | Cons |
|---|---|---|---|
| **A. Config row in the database (chosen)** | A public singleton table `server_config` with `environment` (`Local`, `Test`, `Production`). Admin-only `set_environment`. Same module binary for every environment. | One build everywhere; the flag lives with the data it protects; clients and bots can read it. | A database could carry the wrong flag if someone sets it wrong. |
| B. Compile-time Cargo feature | Separate module builds per environment. | Can't be changed at runtime. | Different binaries per environment; publishing a test build to production is an easy mistake. |

Details for A:
- **Missing row = `Production`** (most restrictive). Setup of a new database always sets it. The current local database gets `Local` once.
- **What the flag gates now:** spawn rules (item 3). Later: any debug or test reducer, test-only bot flags.
- **Bots** read the flag from the table after subscribing; a `TestSpawn` refuses to start its loop in `Production` and logs why. Test-only bot flags (`--Test*`) are refused outside `Local`/`Test`.
- **Client** shows the environment in the status label (as the old WebGL overlay did).

**Exit:** the flag reads `Local` on the current database; switching it to `Production` and back changes spawn behavior as in item 3; the client shows it.

## Also in M0

- Commit `design/plan.md` (staged, uncommitted).
- No world data edits; no new accounts except QAI.

## Out of scope

- QAI's behavior (M1) and mind (M4). In M0, QAI is just an identity that joins and runs the ordinary bot loop.
- Hosting several bots in one process: the session loop makes it possible; decide in M2.

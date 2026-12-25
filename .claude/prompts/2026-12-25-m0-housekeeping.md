# Prompt: M0 housekeeping — reconnect, bot accounts, environment flag

Date: 2026-12-25
Design: `design/m0-housekeeping.md` (source of truth). Plan: `design/plan.md` (M0).
Report to: `.claude/reports/2026-12-25-m0-housekeeping-report.md`

## Scope

Server, bots, and a small client change. Four items: Twitch token check (Jim's action), bot session loop with reconnect, bot accounts (admin, `bot_account`, roster, QAI), environment flag. No gameplay changes.

## Rules

- Same as earlier prompts: 2.19 patterns in root `CLAUDE.md`; pure logic in SpacetimeDB-free modules with host tests; per-item error isolation; MCP in the open editor for the client; no package changes via MCP.
- **Migration:** new tables only; no new columns on existing tables. Publish without wiping data.
- **No world data edits.** The only SQL writes allowed are the one-time admin bootstrap insert (step 3) if a reducer can't do it. Everything else goes through reducers.
- **No new player accounts** except `QAI`. Use the existing Bot1–Bot10 tokens.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Twitch tokens (Jim).** List every tracked file in history that held a token or secret (`git log --all -p` over `appsettings*.json` and similar; check for the Discord token too). Put the list (file, commit, what kind of secret; never the secret itself) in the report. Ask Jim to revoke them and to confirm. Don't rewrite history.

2. **Server tables and reducers** (new module, e.g. `server/src/admin.rs`, with the pure rule in a SpacetimeDB-free module):
   - private `admin(identity)`; `init` inserts its caller.
   - public singleton `server_config` with `environment` enum (`Local`, `Test`, `Production`); a missing row means `Production`. Admin-only `set_environment`.
   - private `bot_account(identity, kind)` with kind enum (`Qai`, `TestSpawn`). Admin-only `register_bot(identity, kind)` and `unregister_bot(identity)`.
   - one helper used by `join` and every gameplay reducer (mining, storage, transfers, streams, charging, travel): refuses a `TestSpawn` caller unless the environment is `Local` or `Test`. Scheduled reducers are unaffected.
   - host tests for the pure rule (environment × kind → allowed).

3. **Publish and bootstrap** (local, no wipe):
   - Publish; regenerate bindings with `scripts/generate-bindings.ps1`.
   - Make the CLI identity an admin. `init` doesn't run again on this database, so use the owner's SQL insert into `admin` once (the allowed exception). Say which identity.
   - `set_environment(Local)`.
   - Register Bot1–Bot10 as `TestSpawn` (identities from the `player` table by name; list them in the report).

4. **Bots: session loop** (`bots/Program.cs` and helpers):
   - Each connection is a session object owning the connection and everything that uses it (walker, miner, storer, callbacks). On disconnect, drop the session and build a new one after a backoff of 1, 2, 4 … 60 s, reset after a session that stayed up 60 s.
   - Exit only on Ctrl+C or a fatal error (failed first `join`, unreadable token file).
   - A new session rebuilds state from the tables, like a fresh start; it leaves a running outbound stream alone.
   - Log each disconnect with its reason and each reconnect with the downtime.

5. **Bots: environment and kind.** After subscribing, read `server_config` (subscribe to it). If the environment is `Production` and the bot is a registered `TestSpawn`, log why and don't start the loop. (`bot_account` is private, so the bot can't read it: use a `BotKind` config value, `TestSpawn` by default, `Qai` for QAI; the server enforces anyway.) Refuse any `--Test*` flag outside `Local` or `Test`.

6. **QAI account:** start a bot with `--BotName=QAI --TokenFile=qai.token --BotKind=Qai` once so it joins; register its identity as `Qai`. Token gitignored like the others. It runs the ordinary bot loop.

7. **Client:** the status label shows the environment from `server_config`. Optional if cheap: a small tag above remote players that are QAI or a spawn (the client can't read `bot_account`; skip unless there's a public way, and say so).

8. **Docs:** root `CLAUDE.md`: the roster rule (Bot1–Bot10 test spawns, QAI; never create accounts in tests), the admin pattern, the environment flag, how to switch it.

9. **Checks** (record evidence for each in the report):
   1. Player row count before and after the whole run: only `QAI` added.
   2. **Reconnect:** with Bot6 (or any roster bot with something to do) running, stop SpacetimeDB for about 30 s and start it again. The bot reconnects on its own and resumes. Paste the log lines.
   3. **Environment gate:** `set_environment(Production)`; a roster bot is refused by `join`/gameplay reducers (and its loop doesn't start); QAI still acts; `set_environment(Local)` and the bot works again.
   4. A non-admin caller (any bot) calling `set_environment` or `register_bot` is refused.
   5. A `--Test*` flag in `Production` is refused by the bot.
   6. Client: Jim presses Play and sees `Local` in the status label.
   7. Machine-sleep recovery: not testable by you; leave a roster bot running at the end and note it for Jim to observe after his next sleep.
   WebGL check not needed.

10. **Clean up.** Stop anything you started except SpacetimeDB and the one bot left for the sleep observation (say which).

11. **Commit and push** if the checks pass: server, bots, client, bindings, `CLAUDE.md`, `design/plan.md`, `design/m0-housekeeping.md`, this prompt. Not `.vscode/settings.json`, not tokens. Subject: `M0: bot reconnect, bot accounts, environment flag`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-25-m0-housekeeping-report.md` with: the secrets found in history (no values) and Jim's confirmation; tables, reducers and the gate helper; which reducers are gated; the admin bootstrap; roster identities; QAI identity; the session loop structure; check evidence; state left behind; commit hashes and push output.

In chat, give a 3-line summary only: checks pass/fail, Jim's token confirmation yes/no, pushed yes/no.

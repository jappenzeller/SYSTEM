# Prompt: slice 2, part 1 — server and bots (world, spires, tunnels)

Date: 2026-12-21
Design: `design/slice-2-world-spires.md` (source of truth)
Report to: `.claude/reports/2026-12-21-slice2-server-bots-report.md`

## Scope

Server tables and seeding, bot logging and the seed test. Acceptance checks 1–5. The client is part 2 (separate prompt). Don't touch `client/`.

## Rules

- All earlier rules hold: check every API against SpacetimeDB 2.19.0; primary-key updates only; **never `--delete-data`**. If the publish can't migrate automatically, stop and report.
- The five existing player rows must survive.
- Build bots once (`dotnet build -c Release`), then start each with `--no-build`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Owner check.** Find out how a 2.19 Rust reducer can tell that the caller is the database owner (check the 2.19 docs, the crate source, the `rust-server.mdc` guide). Record what you found and how sure you are.
   - If there is a reliable way: implement design decision 2 as written.
   - If not: use the fallback in the design (idempotent seed from `join` and `client_connected`, no `seed_world` reducer). Adjust checks 2–4 accordingly and say so in the report.

2. **Server.** Implement the design's `Direction` and `TunnelStatus` enums with their helpers, the `world`, `spire` and `tunnel` tables, the geometry constants, `seed_genesis`, `seed_world` and the `init` call. Unique constraints as the design says; if 2.19 can't index a struct column, use separate columns and say so.

3. **Publish** to `system` on `local` without `--delete-data`. Record the migration plan. **Check 1:** the plan lists only the three new tables; `SELECT COUNT(*) FROM player` is still 5.

4. **Bindings and bots.** Run `scripts/generate-bindings.ps1` (it also writes the client bindings; leave them in place uncommitted-safe, they get committed with this slice). Bots: subscribe to `world`, `spire`, `tunnel`; log the counts and the nearest spire's direction once the subscription is applied; add the `--TestSeed` flag from the design.

5. **Check 2.** Before seeding, the three tables are empty. Run `spacetime call system seed_world --server local` (as the CLI identity, the owner). Then: 1 world named Genesis at (0,0,0), 26 spires, 26 tunnels (all charge 0, Inactive). Check every `sphere_position` has length 310 (within 0.01) and each direction appears exactly once.

6. **Check 3.** Call `seed_world` again. Counts unchanged, no row changed.

7. **Check 4.** Start Bot3 with `--TestSeed=true`. It logs the rejection. Counts unchanged.

8. **Check 5.** Start Bot1. It logs 1 world, 26 spires, 26 tunnels and a nearest spire. Stop the bots.

9. **Docs.** Update root `CLAUDE.md`: how to seed (`seed_world`, owner only), and note that `CLAUDE.md` now also contains the Unity MCP section (already written, uncommitted).

10. **Commit and push** if checks 1–5 pass: `server/`, `bots/`, the regenerated `client/Assets/Scripts/module_bindings/` (with `.meta` files if Unity has created them; otherwise just the `.g.cs` files), `CLAUDE.md`, `design/slice-2-world-spires.md`, this prompt, and the uncommitted `.claude/prompts/2026-12-21-slice1-checks-4-5.md`. Not `.vscode/settings.json`. Subject: `Slice 2 part 1: world, spires and tunnels on the server`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-21-slice2-server-bots-report.md` with: the owner-check finding and which path you took; any 2.19 differences from the design; the migration plan; the output of checks 1–5 (trimmed); the spire table (direction, class, color, position) as you computed it; anything part 2 (client) needs to know; commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, owner-check path, pushed yes/no.

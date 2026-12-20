# Prompt: commit the spec, then remove the old game code

Date: 2026-12-20
Report to: `.claude/reports/2026-12-20-commit-spec-remove-old-report.md`

## Background

SYSTEM is being rebuilt from scratch in this same repo (Rust server on SpacetimeDB 2.x, bots on the 2.x C# SDK, Unity 6.7 LTS client). The old code is tagged `pre-upgrade-baseline` (`4b47f09`) and stays there. `spec/` now describes what the old code does. The old folders and docs only get in the way of agents working on the new code, so they come out of the working tree.

## Rules

- Use `git rm` for tracked files. No history rewriting, no force push.
- Never delete an untracked or ignored file. Move leftovers out of the repo instead (step 4).
- Leave the "keep" list in step 3 alone, including anything untracked in it.
- If any step doesn't go as described, stop, write the report, and don't push.

## Steps

1. **Commit the spec.** Stage `spec/`, `.claude/prompts/` and `.claude/reports/` (this report doesn't exist yet; that's fine). Commit:
   - Subject: `Add spec extracted from pre-upgrade-baseline`
   - Body: `Spec of the old game (server, bots, client rules) for the rebuild. Includes integrator prompts and reports from 2026-12-20.`

2. **Reference checkout of the old code.** Create a worktree outside the repo so the spec's `file:line` citations stay readable:
   `git worktree add ../SYSTEM-legacy pre-upgrade-baseline`
   (detached HEAD is expected). Confirm `../SYSTEM-legacy/SYSTEM-server/src/lib.rs` exists.

3. **Remove the old code and docs with `git rm -r`.**

   Remove:
   - `SYSTEM-client-3d/`, `SYSTEM-headless-client/`, `SYSTEM-server/`, `Scripts/`
   - `CLAUDE.md`, `CLAUDE.md.backup`, `CLAUDE.md.bak`, `README.md`
   - every tracked file directly in `.claude/` except `inventory-2026-12-20.md` and `settings.local.json` (keep `.claude/prompts/` and `.claude/reports/`)
   - `Logs/`, tracked files under `target/`
   - root files: `apply_batching.py`, `apply_full_batching.py`, `fix_frequency_tracking.py`, `fix_one_per_pulse.py`, `fix_pulse_errors.py`, `initiate_transfer_new.rs`, `transfer_batching.patch`, `transfer_timing_fix.patch`, `spawn_orbs.sh`, `debug.log`, `server_logs.txt`, `temp-config.json`, `temp-index.html`, `bucket-policy.json`, `cf-config.json`, `cors-config.json`, `distribution-config.json`

   Keep (do not touch, tracked or not):
   - `.gitignore`, `.vscode/`, `.sfdx/`, `Secure/`
   - `Documentation/`, `Matlab/`, `Music/`, `Quantum/`, `quantum-minigame-prototype/`, `quantum-phase-analysis/`
   - `spec/`, `.claude/prompts/`, `.claude/reports/`, `.claude/inventory-2026-12-20.md`, `.claude/settings.local.json`

   If the root has anything not named in either list, leave it and list it in the report.

4. **Move leftovers out of the repo.** After `git rm`, the removed folders may still exist on disk with untracked or ignored files (Unity `Library/`, `Temp/`, `obj/`, `bin/`, `target/`, `.token-*` files, `appsettings.local.json`). Move each remaining removed folder, as is, into `H:\SpaceTime\SYSTEM-legacy-untracked\` (create it). Do the same for a leftover root `target/`. List what was moved, with sizes.

5. **New `CLAUDE.md`** at the repo root, short (under 40 lines):
   - The repo is mid-rebuild. Old code is at tag `pre-upgrade-baseline`, checked out read-only at `../SYSTEM-legacy`.
   - `spec/` describes the old game. It is the reference for each rebuild slice. Status tags: verified, untested, legacy, broken. `spec/90-fixes-and-pitfalls.md` lists fixes to keep and bugs not to copy.
   - Stack: Rust server module on SpacetimeDB 2.x, C# headless bots on SDK 2.x, Unity 6.7 LTS client. New code goes in new top-level folders, named when each slice starts.
   - Build order: vertical slices, each server → bot → client: (1) account/login/position, (2) world/spires, (3) sources/mining, (4) inventory/transfers/routing/charging, (5) tunnels/travel/growth, (6) chat/QAI.
   - Working convention: prompts arrive as `.claude/prompts/YYYY-MM-DD-<topic>.md`; write the full report to `.claude/reports/YYYY-MM-DD-<topic>-report.md` and give only a short summary in chat.
   - Don't read `../SYSTEM-legacy` docs (`CLAUDE.md`, `.claude/*.md`) as current guidance. Code there is reference only.
   - Research folders (`Documentation/`, `Matlab/`, `Quantum/`, `quantum-*`) are not part of the game build.

6. **Commit the removal.** Stage the removals and the new `CLAUDE.md`. Run `git status --porcelain` and confirm nothing from the keep list is staged for deletion. Commit:
   - Subject: `Remove old game code for rebuild (kept at pre-upgrade-baseline)`
   - Body: list the removed top-level paths.

7. **Push** `git push origin main`.

## Report

Write `.claude/reports/2026-12-20-commit-spec-remove-old-report.md` with:
- Both commit hashes, and the push output.
- The worktree path and its HEAD.
- The list of removed tracked paths with file counts.
- What was moved to `H:\SpaceTime\SYSTEM-legacy-untracked\`, with sizes.
- Root items not in either list, left in place.
- `git status --porcelain` at the end, and `ls` of the repo root.

Then commit the report and push again, so it's on GitHub too.

In chat, give a 3-line summary only: committed and pushed yes/no, what was moved out, anything unexpected.

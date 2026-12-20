# Prompt: rollback point before Unity 6.7 LTS upgrade

Date: 2026-12-20
Report to: `.claude/reports/2026-12-20-rollback-point-report.md`

## Goal

Commit the world-travel work in progress, stop the bot token files from being committed, push, and tag `pre-upgrade-baseline`. The old Unity project becomes reference material for the 6.7 LTS client rebuild, and this tag is the point to diff against.

## Rules

- Do only the steps below. Do not build, publish, run bots, or edit any other file.
- Stage by explicit path only. No `git add .` or `git add -A`.
- If anything in step 1 doesn't match what's expected, stop, write the report, and don't commit.

## Steps

1. Run `git status --porcelain` and `git log origin/main..HEAD --oneline`. Expected:
   - 7 modified tracked files:
     - `.claude/current-session-status.md`
     - `.claude/settings.local.json`
     - `SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs`
     - `SYSTEM-client-3d/Assets/Scripts/Game/WorldManager.cs`
     - `SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs`
     - `SYSTEM-headless-client/src/Automaton/AutomatonRunner.cs`
     - `SYSTEM-headless-client/src/Automaton/AutomatonState.cs`
   - Untracked: `SYSTEM-client-3d/Assets/Scripts/Game/NeighborWorldRenderer.cs`, `SYSTEM-client-3d/Assets/Scripts/Game/TunnelTravelTrigger.cs`, `SYSTEM-headless-client/.token-bot1`, `.token-bot2`, `.token-bot3`, `.claude/inventory-2026-12-20.md`, and this prompt file under `.claude/prompts/`.
   - 6 unpushed commits.

2. Append `.token-bot*` to `SYSTEM-headless-client/.gitignore`. Confirm with `git check-ignore -v SYSTEM-headless-client/.token-bot1`.

3. Stage the 7 modified files, the 2 new `.cs` files, `SYSTEM-headless-client/.gitignore`, `.claude/inventory-2026-12-20.md` and `.claude/prompts/2026-12-20-rollback-point.md`. Run `git diff --cached --name-only` and confirm no token, `.env` or `appsettings*` file is staged.

4. Commit.
   - Subject: `WIP: world travel (untested in Unity) + automaton changes; ignore bot tokens`
   - Body: `Snapshot before Unity 6.7 LTS upgrade. TunnelTravelTrigger and NeighborWorldRenderer have never been compiled in Unity. Includes repo inventory 2026-12-20.`

5. Create annotated tag `pre-upgrade-baseline` on that commit, message `Last state before Unity 6.7 LTS upgrade / client rebuild`.

6. Push: `git push origin main`, then `git push origin pre-upgrade-baseline`.

7. Write the report file (leave it untracked).

## Report

Write `.claude/reports/2026-12-20-rollback-point-report.md` with:

- Commit hash and tag target hash (should match).
- Output of `git diff --cached --name-only` from step 3.
- Output of `git status --porcelain` after push. Only the report file should appear.
- Output of `git log origin/main..HEAD --oneline` after push. Should be empty.
- Any step that didn't go as expected, with the exact command output.

In chat, give a 3-line summary only: committed yes/no, tag pushed yes/no, anything unexpected.

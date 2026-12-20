# Rollback point report, 2026-12-20

Prompt: `.claude/prompts/2026-12-20-rollback-point.md`

**Result:** steps 1 to 5 succeeded. **Step 6 (push) failed**, so neither `main` nor the tag is on GitHub yet. The commit and tag exist only on this machine.

## Commit and tag

- Commit: `4b47f09478621a7d8634175e97e6af17bebbe941`
- Tag `pre-upgrade-baseline` (annotated) points at: `4b47f09478621a7d8634175e97e6af17bebbe941`. Matches the commit.

## Step 1: pre-flight

Matched expectations: 7 modified tracked files; untracked were the 2 new `.cs` files, 3 `.token-bot*` files, `.claude/inventory-2026-12-20.md` and `.claude/prompts/` (containing only the prompt file); 6 unpushed commits (`98718b0` to `9dc3113`).

The `.claude/settings.local.json` change was checked before staging. It adds two Claude Code permission entries, `Bash(for i in 1 2 3 4 5 6)` and `Bash(do sleep 30)`, and contains no secrets.

## Step 2: ignore rule

`.token-bot*` appended to `SYSTEM-headless-client/.gitignore` (line 5).

```
$ git check-ignore -v SYSTEM-headless-client/.token-bot1
SYSTEM-headless-client/.gitignore:5:.token-bot*	SYSTEM-headless-client/.token-bot1
```

## Step 3: `git diff --cached --name-only`

```
.claude/current-session-status.md
.claude/inventory-2026-12-20.md
.claude/prompts/2026-12-20-rollback-point.md
.claude/settings.local.json
SYSTEM-client-3d/Assets/Scripts/Game/EnergySpireManager.cs
SYSTEM-client-3d/Assets/Scripts/Game/NeighborWorldRenderer.cs
SYSTEM-client-3d/Assets/Scripts/Game/TunnelTravelTrigger.cs
SYSTEM-client-3d/Assets/Scripts/Game/WorldManager.cs
SYSTEM-headless-client/.gitignore
SYSTEM-headless-client/src/Automaton/AutomatonAgent.cs
SYSTEM-headless-client/src/Automaton/AutomatonRunner.cs
SYSTEM-headless-client/src/Automaton/AutomatonState.cs
```

No token, `.env` or `appsettings*` file was staged. A search of the staged diff for Twitch and Discord token strings found none.

## Step 6: push failed

`git push origin main` failed from Git Bash, and again from PowerShell. `pre-upgrade-baseline` was not pushed, because that push only runs after `main` succeeds.

```
$ git push origin main
git@github.com: Permission denied (publickey).
fatal: Could not read from remote repository.

Please make sure you have the correct access rights
and the repository exists.
```

- Remote: `git@github.com:jappenzeller/SYSTEM.git`
- The Windows ssh-agent is running and holds one ED25519 key (`SHA256:2LU6GFPgmDQEZtCJmN4Heonj5cSBwrmTdtnNS7RJvYw`). GitHub rejects it.
- `~/.ssh` also contains `github_rsa`, which is not loaded in the agent. It is likely the key GitHub expects, but that was not tested.
- No SSH or git configuration was changed. To finish, once SSH access works:

```
git push origin main
git push origin pre-upgrade-baseline
```

## After the push attempt

`git status --porcelain` (the report file did not exist yet when this ran):

```
?? .claude/reports/
```

`git log origin/main..HEAD --oneline`. It should be empty but is not, because the push failed:

```
4b47f09 WIP: world travel (untested in Unity) + automaton changes; ignore bot tokens
9dc3113 Verify full game loop with automaton FSM
2280c4c Document game loop auto-start on fresh deploy
62bae4e Fix tunnel charging pipeline - add to actual arrival handlers
306f150 Wire Automaton FSM and document tunnel charging pipeline bug
6198678 Add server loop completion and Automaton FSM
98718b0 Add quantum visualization and dynamical systems analysis tools
```

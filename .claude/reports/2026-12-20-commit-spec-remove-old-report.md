# Commit spec and remove old code: report, 2026-12-20

Prompt: `.claude/prompts/2026-12-20-commit-spec-remove-old.md`

**Result:** all steps succeeded. Nothing untracked or ignored was deleted. Leftovers were moved out of the repo.

## Commits and push

| Step | Commit | Subject |
|---|---|---|
| 1 | `0f061e3ad9a467f33cc4fcf676762a996a84b29e` | Add spec extracted from pre-upgrade-baseline |
| 6 | `89e6f3c24cdf78a32d609c825d77d519f8a46558` | Remove old game code for rebuild (kept at pre-upgrade-baseline) |

Step 7 push:

```
To github.com:jappenzeller/SYSTEM.git
   4b47f09..89e6f3c  main -> main
```

This report is committed and pushed afterwards, in a separate commit.

One change before step 1: `.claude/reports/2026-12-20-fix-push-report.md` quoted ssh debug output that contained a personal email address as the key comment. Before the first commit, that was replaced with `<key comment: personal email>`. Existing commits use the GitHub noreply address, so the report would have been the only place the address appeared.

## Reference worktree

- Path: `H:/SpaceTime/SYSTEM-legacy`. Detached HEAD at `4b47f09478621a7d8634175e97e6af17bebbe941` (`pre-upgrade-baseline`).
- `../SYSTEM-legacy/SYSTEM-server/src/lib.rs` exists (241,839 bytes).

## Removed tracked paths (1,693 files)

| Files | Path |
|---:|---|
| 1317 | `SYSTEM-client-3d/` |
| 265 | `SYSTEM-headless-client/` |
| 31 | `Logs/` |
| 30 | `.claude/ (direct files)` |
| 20 | `SYSTEM-server/` |
| 7 | `Scripts/` |
| 2 | `target/` |
| 1 | `transfer_timing_fix.patch` |
| 1 | `transfer_batching.patch` |
| 1 | `temp-index.html` |
| 1 | `temp-config.json` |
| 1 | `spawn_orbs.sh` |
| 1 | `server_logs.txt` |
| 1 | `initiate_transfer_new.rs` |
| 1 | `fix_pulse_errors.py` |
| 1 | `fix_one_per_pulse.py` |
| 1 | `fix_frequency_tracking.py` |
| 1 | `distribution-config.json` |
| 1 | `debug.log` |
| 1 | `cors-config.json` |
| 1 | `cf-config.json` |
| 1 | `bucket-policy.json` |
| 1 | `apply_full_batching.py` |
| 1 | `apply_batching.py` |
| 1 | `README.md` |
| 1 | `CLAUDE.md.bak` |
| 1 | `CLAUDE.md.backup` |
| 1 | `CLAUDE.md` |

The old `CLAUDE.md` was removed and a new one added in the same commit, so git shows it as modified rather than deleted. Keep-list check: no file under any keep-list path was staged for deletion.

## Moved to `H:\SpaceTime\SYSTEM-legacy-untracked\`

These are the untracked and ignored files left on disk after `git rm`. Each folder was moved whole, unchanged, by a same-drive rename.

| Folder | Size | Files | Contents |
|---|---:|---:|---|
| `SYSTEM-client-3d/` | 5.1 GB | 46,793 | Unity `Library/`, `Temp/`, `Logs/`, `UserSettings/`, generated `.csproj` files, builds |
| `SYSTEM-server/` | 371 MB | 1,293 | `target/` build output, ignored `Cargo.lock` |
| `SYSTEM-headless-client/` | 184 MB | 691 | `bin/`, `obj/`, `.bot-token`, `.qai-token`, `.token-bot1` to `.token-bot3`, `appsettings.local.json` |
| `Logs/` | 15 MB | 16 | Ignored Unity log files |

`Scripts/` and the root `target/` had no leftovers, so nothing was moved for them. The `appsettings.local.json` moved here holds a Discord bot token.

## Root items in neither list

None. Every root entry was either removed or on the keep list.

## Final state

`git status --porcelain` (before this report was written):

```
(empty)
```

`ls -A` of the repo root:

```
.claude
.git
.gitignore
.sfdx
.vscode
CLAUDE.md
Documentation
Matlab
Music
Quantum
Secure
quantum-minigame-prototype
quantum-phase-analysis
spec
```

# Prompt: slice 1, part 1 — resume from the publish step

Date: 2026-12-20
Original prompt: `.claude/prompts/2026-12-20-slice1-server-bots.md` (all its rules still apply)
Previous report: `.claude/reports/2026-12-20-slice1-server-bots-report.md`
Report to: `.claude/reports/2026-12-20-slice1-server-bots-resume-report.md`

## Background

The first run stopped at the first publish: the CLI login token from May 2025 failed signature checks (`InvalidSignature`, 401). Jim has since run `spacetime login` with the same spacetimedb.com account. The toolchain (CLI 2.19.0, Rust 1.100.1 pinned), `server/`, the bindings, `bots/` and `.gitignore` are already in place and uncommitted. Don't redo them.

## Steps

1. **Check the login.** Run `spacetime login show` and record the identity (it should be `c200e642...`, the owner of the existing local `system` database). Then run `spacetime sql system "SELECT * FROM st_table LIMIT 1" --server local`. It must not return 401. If either check fails, stop and report.
2. **Confirm the local server is running** (start it with `spacetime start --non-interactive` if not).
3. **Rebuild** the server module (`spacetime build`) to confirm nothing changed.
4. **First publish** to `system` on `local` with `--delete-data=always`. This is the only fresh publish. It replaces the old 1.x `system` database.
5. **Regenerate bindings** with `scripts/generate-bindings.ps1` and rebuild the bots, in case the publish changed anything.
6. Continue with the original prompt's **step 5** (update `CLAUDE.md`), **step 6** (acceptance checks 1–3 plus the republish check without `--delete-data`) and **step 7** (commit and push, only if all checks pass). Include the first run's report in the commit.

## Report

Write `.claude/reports/2026-12-20-slice1-server-bots-resume-report.md` with the login check output, the publish output, the acceptance check output (trimmed to the relevant lines), the republish check, any new 2.19 differences, and the commit hashes and push output.

In chat, give a 3-line summary only: checks passed yes/no, commit pushed yes/no, anything that blocked you.

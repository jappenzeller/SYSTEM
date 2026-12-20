# CLAUDE.md

## State of the repo

SYSTEM, a multiplayer wave-packet mining game, is being rebuilt from scratch in this repo.

- The old code is at tag `pre-upgrade-baseline` (`4b47f09`). A read-only checkout of it is at `../SYSTEM-legacy`.
- `spec/` describes what the old game does. It is the reference for each rebuild slice. Start with `spec/README.md`.
- Spec status tags: **[verified]**, **[untested]**, **[legacy]**, **[broken]**. Only verified behavior was seen working, and only with headless bots.
- `spec/90-fixes-and-pitfalls.md` lists fixes to keep and bugs not to copy. Read it before each slice.

## Stack

- Server: a Rust module on SpacetimeDB 2.x.
- Bots: C# headless clients on the SpacetimeDB 2.x SDK.
- Client: Unity 6.7 LTS.
- New code goes in new top-level folders, named when each slice starts.

## Build order

Build in vertical slices. Each slice goes server first, then bot, then client.

1. Account, login and position
2. World and spires
3. Sources and mining
4. Inventory, transfers, routing and charging
5. Tunnels, travel and growth
6. Chat and QAI

## Working convention

- Prompts arrive as `.claude/prompts/YYYY-MM-DD-<topic>.md`.
- Write the full report to `.claude/reports/YYYY-MM-DD-<topic>-report.md`. Give only a short summary in chat.

## Don't

- Don't treat docs in `../SYSTEM-legacy` (`CLAUDE.md`, `.claude/*.md`) as current guidance. They are often out of date. Use the code there as reference only.
- The research folders (`Documentation/`, `Matlab/`, `Quantum/`, `quantum-minigame-prototype/`, `quantum-phase-analysis/`) are not part of the game build.

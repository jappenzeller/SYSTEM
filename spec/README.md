# SYSTEM spec

This spec describes what the old SYSTEM code does. It was extracted from the code at tag `pre-upgrade-baseline` (commit `4b47f09`). The new server, bots and Unity client are built against it, one vertical slice at a time. Where code and older docs disagree, the spec follows the code.

All line citations (`file:line`) refer to the code at `pre-upgrade-baseline`.

## Files

- [00-overview.md](00-overview.md): the world model, every table, shared constants and the `game_loop` schedule.
- [01-auth-session-player.md](01-auth-session-player.md): accounts, login, sessions, logout, disconnect, player creation, position saving and restore, and the client login flow.
- [02-world-spires.md](02-world-spires.md): how worlds, spires, distribution spheres, quantum tunnels and circuits are created, with positions and colors.
- [03-sources-mining.md](03-sources-mining.md): source emission, source movement, dissipation, frequencies and mining v2.
- [04-inventory-transfers-routing-charging.md](04-inventory-transfers-routing-charging.md): inventory and storage, the current transfer pipeline, sphere routing and tunnel charging.
- [05-tunnels-travel-growth.md](05-tunnels-travel-growth.md): tunnel activation and decay, world travel on the server and client, and why world growth is blocked.
- [06-chat-qai.md](06-chat-qai.md): broadcast and player chat, the 15-unit proximity rule and QAI command handling.
- [07-bot-automaton.md](07-bot-automaton.md): the bot state machine, its config values, and how bots are launched.
- [90-fixes-and-pitfalls.md](90-fixes-and-pitfalls.md): fixes the rebuild must keep, and known bugs it must not reproduce.

## Status tags

Every rule, reducer and flow carries exactly one tag.

- **[verified]**: shown working in the February 2026 headless-bot runs recorded in `.claude/current-session-status.md`. Unity was not run then.
- **[untested]**: implemented, but never run end to end. This includes every Unity-only flow.
- **[legacy]**: dead or replaced code, such as the old transfer pipeline (`tick`, `tick_player_transfers`, `world_sphere_pulse`, `complete_transfer`).
- **[broken]**: known not to work, such as world growth past the first seven worlds.

"Verified" means the behavior ran, not that it is correct. Several verified rules also carry a one-line "Looks wrong" note.

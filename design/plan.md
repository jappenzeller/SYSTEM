# SYSTEM project plan

Started 2026-12-25. Owner: Jim. Living document: update it when a milestone closes or a decision changes the order.

## Principles

- **Persistent world.** On open choices, lean toward keeping data. Schema changes follow the 2.19 migration rule (add columns only at the end with a constant default; otherwise new tables).
- **The living world is designed early.** The tech is proven (SpacetimeDB 2.19, Unity 6.7, WebGL, MCP). With agentic development the cost of features has dropped; the scarce resource is design, so the world's flows get worked out before more features.
- **Vertical slices,** server → bot → client, each designed first (options, then a settled design in `design/`), then integrator prompts in `.claude/prompts/`, reports in `.claude/reports/`.
- **No dates.** Sequence matters more than calendar.
- **WebGL check** only for shaders, packages/SDK, Unity version, or platform-specific code.

## QAI and bots (Jim, 2026-12-25)

- **QAI is a single AI that believes it lives in SYSTEM.** It is the one resident of the world, not a fleet.
- **Other bots are test spawns.** Allowed in the test environment for load and dynamics work; they don't normally exist. Production starts with QAI as the only bot.
- Consequence for design: the living world must work with **players plus one QAI**, not with many bots keeping it busy. Test spawns are a measuring tool, not part of the world's balance.
- QAI's body (an SDK client with a persistent identity) and its mind (the AI service that drives it) are separate; the client never runs ML.

## Done (2026-12-20 to 2026-12-25)

Rebuild of the whole stack on SpacetimeDB 2.19 / Unity 6.7:

| Item | Commit |
|---|---|
| Slice 1 identity and position | `d8595d1`, `0e2f7d4`, `6c59ddb` |
| Slice 2 world and spires | `c787115`, `08ba682` |
| Slice 3a sources | `36969cb`, `988ca28` |
| Slice 3b mining | `d4cd37c`, `511d275` |
| Slice 4 storage, transfers, charging | `1c3222b`, `0961703` |
| Slice 5 tunnels, worlds, travel, cross-world transfers | `dc51154`, `6b07135` |
| Slice 5b packet movement (rise, arc, drop; pulses; pooling; streams) | `6c9e411`, `57a1b3a` |
| Visuals 1 glowing streams | `7530c65` |
| Visuals 2 lattice sky (hybrid-ready) | `a04646d` |

## Milestones

### M0 Housekeeping (small, first)

- Revoke the four Twitch OAuth tokens in git history (open since 2026-12-20; confirm if already done).
- Bot reconnect loop (bots drop on WebSocket idle after sleep and don't come back).
- Bot account policy: test spawns reuse a fixed set of names and tokens; no new accounts per test run.
- Environment flag (local / test / production) in server config and bots, so test-only things (spawns, debug reducers) are explicit.

**Exit:** a bot survives a machine sleep and resumes; a full test run creates no new player rows.

### M1 Living world (design-heavy)

Goal: energy keeps flowing in a world with players and one QAI, with no manual help.

- Design the flows end to end: where energy comes from (sources, emission), where it goes (charging, network fee, future decay), and what keeps storage from filling and stalling (storage as a sender, consumption, travel to worlds with unfilled tunnels).
- Bot behavior to match: QAI's loop as the resident, and test spawns that exercise the same rules.
- Answer: what does a world look like after a week with no players? It should be alive, not frozen.

**Exit:** in the test environment, QAI plus 4 test spawns run 24 h unattended; no device stays full for more than an agreed time; at least one new world opens without help.

### M2 Cloud test deployment (part of option 3)

- Publish the module to a SpacetimeDB cloud test database; host the WebGL build; bots (QAI plus spawns) run against it.
- Migration discipline from here on: every schema change carries live data.
- Production database later, with QAI only.

**Exit:** the world runs in the cloud for several days; a schema change is published without losing data; you can watch it from any browser.

### M3 Dynamics analysis

- Host simulator over the SpacetimeDB-free rule modules (`wave`, `mining_rules`, `transfer_rules`, `world_rules`, `packet_path`) to run long stretches fast and sweep constants.
- Compare against telemetry from the cloud test world.
- Open items: dissipation drains secondary colors first (off-color crystals starve); pace (a 5-hop trip about 4.5 min); network fee rate and the network going free when tunnels are full; sending under a charging tunnel loses the whole send; white tunnels; tunnel decay.

**Exit:** a written analysis with chosen constants and the reasons; the simulator kept in step with the server rules.

### M4 QAI resident and chat (original slice 6)

- QAI as the persistent resident: its own identity, home, routine, and presence in the world.
- Chat between players and QAI (proximity chat as in the old game, rebuilt).
- QAI's mind: the AI service that believes it lives in SYSTEM, sees the world through the same tables, and acts through the same reducers as a player.

**Exit:** a player can find QAI in the world, talk to it, and see it act.

### M5 Network shape

- Edge and vertex tunnels and their slots (open: slot coordinates; assumed current coords + direction signs).
- Color mixing; white (vertex) tunnels.
- Tunnel decay, growth and contraction: redo the 2025-12 world-growth doc (fuel cells, amplifiers, stabilizers, isolation, collapse) against the new architecture and the M3 numbers.

**Exit:** the lattice can grow in all 26 directions and shrink under neglect, with Genesis as the anchor.

### M6 Economy

- Storage as a sender; transport contracts (players physically carrying goods through tunnels, cheaper than the network fee); trade.

**Exit:** a player can earn by carrying another player's goods.

### M7 Quantum gameplay

- Rework the Bloch sphere minigame doc onto the wave sample model (frequency, amplitude, phase, count); decide where puzzles sit (mining, charging, crafting).

**Exit:** settled design, then slices.

## Parallel tracks

- **Visuals** (small passes, any time): hybrid sky with real spheres for the 26 adjacent slots (needs the far-plane / second-camera decision); mining beam as a transporter with particles; route lines; Blender and Asset Store pipeline (keep materials and meshes swappable); sound.
- **Platform:** Twitch login through SpacetimeAuth (identity option C); subscribing only to nearby worlds; production deploy after M2.

## Backlog (no slot yet)

- Pace of node-to-node arcs (M3 may answer).
- Admin pattern: store the owner identity from `init` in a private table.
- Cleanup of old research folders in the repo root.

## Decisions log

Settled designs live in `design/`. Running decisions and status: project doc `claude/handoff-2026-12-20.md`.

- 2026-12-25: order is M0 → M1 → M2 → M3 → M4 → M5 → M6 → M7, with visuals and platform alongside (option 1 with the deploy part of option 3).
- 2026-12-25: QAI is a single resident AI; other bots are test-only spawns; production starts with QAI alone.

# SYSTEM project plan

Started 2026-12-25. Owner: Jim. Living document: update it when a milestone closes or a decision changes the order.

## Principles

- **Persistent world.** On open choices, lean toward keeping data. Schema changes follow the 2.19 migration rule (add columns only at the end with a constant default; otherwise new tables). **Persistence is a design principle for the game, not for development data (Jim, 2026-12-25):** local and test data can be wiped at any time, so a wipe is an acceptable way out when a migration is awkward. Production data is the one that must survive.
- **The living world is designed early.** The tech is proven (SpacetimeDB 2.19, Unity 6.7, WebGL, MCP). With agentic development the cost of features has dropped; the scarce resource is design, so the world's flows get worked out before more features.
- **Vertical slices,** server → bot → client, each designed first (options, then a settled design in `design/`), then integrator prompts in `.claude/prompts/`, reports in `.claude/reports/`.
- **Limits plus trade (Jim, 2026-12-25).** No player can do everything efficiently. Restrict through limits and cooldowns (e.g. several crystals allowed, but a long cooldown to switch), not hard bans; trade covers the gaps.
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

### M1 Living world, including network shape (design-heavy)

Goal: energy keeps flowing in a world with players and one QAI, with no manual help, and the network itself grows and shrinks with that flow. Network shape is part of the living world (Jim, 2026-12-25): decay, growth and new tunnel types are where energy goes, so they're designed together with the sources and sinks.

Designed as one whole, built in two parts with the cloud deploy (M2) between them:

- **M1a:** flow fixes (close the storage-fills-up stall) and tunnel decay as a sink.
- **M1b** (after M2): edge and vertex tunnels, color mixing, white tunnels, growth and contraction. These become the first slices that migrate live data.

Scope:

- **Flows:** where energy comes from (sources, emission), where it goes (charging, network fee, decay, new worlds), and what keeps storage from filling and stalling (storage as a sender, consumption, travel to worlds with unfilled tunnels).
- **Network shape:** edge and vertex tunnels and their slots (open: slot coordinates; assumed current coords + direction signs); color mixing and white (vertex) tunnels; tunnel decay, growth and contraction (redo the 2025-12 world-growth doc against the new architecture), with Genesis as the anchor.
- **Behavior:** QAI's routine as the resident, and test spawns that exercise the same rules.
- The question to answer: what does the world look like after a week with no players? It should be alive, not frozen, and not collapsed to Genesis.

**M1a remaining (folded in as notes arrive; goes into the next M1a prompt):**

- **Charge menu, remote charging (Jim, 2026-12-26).** No proximity: a player charges any tunnel on a world where they stand or have a storage device, picked from a menu (C). Source: inventory (tunnels on the player's current world) or a storage device (tunnels on the device's own world). To charge a far world, ship to a device there first, then tell it to charge. Server: drop `charge_tunnel`'s range check; restrict `send_from_storage` tunnel targets to the device's world. Menu lists eligible tunnels with charge and expected points; unusable ones disabled with the reason. Design: `design/m1a-living-world.md`, "Where you can charge from".

- **Send only what's needed** (from the part 2 report): a charge send carries the tunnel's need plus a fee margin, not the whole source; shorter ships, and growth ships don't stall at 99 from fees.
- All three are in `.claude/prompts/2026-12-26-m1a-final.md`.
- **Direction names by axis color (Jim, 2026-12-26).** Drop North/South/East/West/Forward/Back. Axes are colors: X = R, Y = G, Z = B. Labels are signed, always in R, G, B order: cardinal `+R`, `−R`, `+G`, `−G`, `+B`, `−B`; edge e.g. `+R+G`, `+G−B`; vertex e.g. `+R+G+B`. An edge label also reads as its tunnel color (R+G = Yellow, G+B = Cyan, R+B = Magenta; three axes = White). Code: enum variants `PlusR`, `MinusR`, `PlusRPlusG`, … (Rust and C#), display labels with the signs. Everywhere: server enum, bindings, client `DirectionInfo`, HUD, menus, logs, bots, `CLAUDE.md`, current design docs (old docs and reports stay as written). Renaming enum variants changes the `spire` table's type, so local data is wiped (acceptable). "North pole" (the +G pole) stays as an informal term in player-facing text and conversation, to ground people; code and labels use +G.

**Exit M1a:** in the test environment, QAI plus 4 test spawns run 24 h unattended; no device stays full for more than an agreed time; neglected tunnels decay.

**Exit M1b:** new worlds open and neglected ones shrink without help; the lattice can grow in all 26 directions; mixing works end to end.

### Before M2: player model (Jim, 2026-12-26)

Replace the placeholder player capsules before the game goes on the cloud test site. Jim chose the abstract probe (core in the crystal color, R/G/B satellites); QAI glows all the colors; `bot_account` becomes public so the client knows who is QAI. Also storage devices as orbital shapes (spherical-harmonic surfaces; $d_{z^2}$ for storage), semi-opaque wave packet discs, and starting crystals limited to Red, Green and Blue (Jim, 2026-12-26), panel keys that toggle, labels hidden by the planet, and the inventory HUD splitting "arriving" (mining) from "sending" (outgoing) (storage text showed through the world) (C closes the charge menu and re-locks the cursor) (Jim: too translucent, but keep the blending where packets overlap; trails fine). Design: `design/visuals-3-player-probe.md`; prompt `.claude/prompts/2026-12-26-visuals-3-player-probe.md` (after the final M1a prompt).

### M2 Cloud test deployment (part of option 3; between M1a and M1b)

- Publish the module to a SpacetimeDB cloud test database; host the WebGL build; bots (QAI plus spawns) run against it.
- Migration discipline from here on: every schema change carries live data.
- Production database later, with QAI only.

**Exit:** the world runs in the cloud for several days with QAI and spawns in Fargate; the M1a 24 h check and a QAI-alone run pass there; you can play it from any browser. Design: `design/m2-cloud-test.md`. (Migrating live data is no longer an exit item: development data may be wiped.)

### M3 Dynamics analysis

- Host simulator over the SpacetimeDB-free rule modules (`wave`, `mining_rules`, `transfer_rules`, `world_rules`, `packet_path`) to run long stretches fast and sweep constants.
- Compare against telemetry from the cloud test world.
- Open items (plus everything M1 adds, e.g. decay and mixing rates): dissipation drains secondary colors first (off-color crystals starve); pace (a 5-hop trip about 4.5 min); network fee rate and the network going free when tunnels are full; sending under a charging tunnel loses the whole send; white tunnels; tunnel decay.

**Exit:** a written analysis with chosen constants and the reasons; the simulator kept in step with the server rules.

### M4 QAI resident and chat (original slice 6)

- QAI as the persistent resident: its own identity, home, routine, and presence in the world.
- Chat between players and QAI (proximity chat as in the old game, rebuilt).
- QAI's mind: the AI service that believes it lives in SYSTEM, sees the world through the same tables, and acts through the same reducers as a player.

**Exit:** a player can find QAI in the world, talk to it, and see it act.

### M5 Economy

- Storage as a sender; transport contracts (players physically carrying goods through tunnels, cheaper than the network fee); trade.

**Exit:** a player can earn by carrying another player's goods.

### M6 Quantum gameplay

- Rework the Bloch sphere minigame doc onto the wave sample model (frequency, amplitude, phase, count); decide where puzzles sit (mining, charging, crafting).

**Exit:** settled design, then slices.

## Parallel tracks

- **Visuals** (small passes, any time): hybrid sky with real spheres for the 26 adjacent slots (needs the far-plane / second-camera decision); mining beam as a transporter with particles; route lines; Blender and Asset Store pipeline (keep materials and meshes swappable); sound.
- **Platform:** Twitch login through SpacetimeAuth (identity option C); subscribing only to nearby worlds; production deploy after M2.

## Backlog (no slot yet)

- Pace of node-to-node arcs (M3 may answer).
- **Progression (Jim, 2026-12-25, idea):** what a player contributes to the network (fees paid, maintenance) counts as experience; levels unlock construction tech, more crystal slots, shorter crystal-switch cooldowns. Design with construction (after M3); recording starts then (Jim: development data can be wiped anyway).
- **Construction notes (Jim, 2026-12-26):** devices take quantum-orbital shapes (order $\ell$ can show tier; full hydrogen shapes with radial nodes for upgrades). Components attach to devices as add-ons. Research and development is mixing colors: you build difficult color cubes or parts, which become components. Open: whether orbital shapes also mark player development (e.g. shells on the probe) or only world objects.
- Admin pattern: store the owner identity from `init` in a private table.
- Cleanup of old research folders in the repo root.

## Decisions log

Settled designs live in `design/`. Running decisions and status: project doc `claude/handoff-2026-12-20.md`.

- 2026-12-25: order is M0 → M1a → M2 → M1b → M3 → M4 → M5 → M6, with visuals and platform alongside (option 1 with the deploy part of option 3).
- 2026-12-25: network shape (edge/vertex tunnels, mixing, decay, growth) merged into M1 living world (Jim); M1 split around the deploy (option b). Purpose of the plan (Jim): an overall direction so the work doesn't drift, not a schedule.
- 2026-12-25 (M1 direction, Jim): tunnels decay; a fully collapsed tunnel kills the branch beyond it; players with holdings on collapsed worlds get a refund with a penalty. Metric: QAI alone keeps the core (Genesis) links alive. Construction is part of the game (build storage devices, miners, upgrade components). Network fee is universal (no color matching): free for a one-node trip, charged for more nodes, higher across worlds.
- 2026-12-25 (Jim): the fee is not burned; it charges the node's tunnel. Every node takes a small fee, the first one too (lower rate), more for more nodes and world crossings. Fee charge only **maintains** (offsets decay); growth to new worlds still needs direct charging. Color harmonics set efficiency (fee packets maintain a tunnel better the closer their color is to the tunnel's). Construction comes after M3.
- 2026-12-25: QAI is a single resident AI; other bots are test-only spawns; production starts with QAI alone.

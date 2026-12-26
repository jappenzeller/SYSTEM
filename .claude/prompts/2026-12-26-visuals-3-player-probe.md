# Prompt: visuals pass 3 — the player probe

Date: 2026-12-26
**Run after the final M1a prompt (charge menu, direction names) is committed.**
Design: `design/visuals-3-player-probe.md` (source of truth). Plan: `design/plan.md` ("Before M2: player model").
Report to: `.claude/reports/YYYY-MM-DD-visuals-3-player-probe-report.md` (date of the run)

## Scope

Replace the player capsules with the probe; QAI gets its own look; spawns get a "test" tag; wave packet discs get a semi-opaque body under their glow (Jim: too translucent, but keep the color blending where packets overlap). Storage devices become orbital shapes (Jim: don't launch the test with the cylinder). Starting crystals limited to R, G and B (Jim). Server: make `bot_account` public, and the starting-crystal rule. No other gameplay changes.

## Rules

- Same as earlier client prompts: MCP in the open editor; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP (use the text path Unity 6 already ships); tunables in one place.
- Development data may be wiped if `bot_account`'s visibility can't change by automatic migration; say so if you do, and re-register QAI and the roster after.
- No new accounts. No world data edits except reducers.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Server:** `bot_account` public. Publish locally (automatic migration if 2.19 allows it, otherwise wipe; report which). Regenerate bindings. If wiped: `set_environment(Local)`, the admin bootstrap as in M0, re-register QAI and Bot1–Bot10 after their joins.
1b. **Starting crystal (Jim, 2026-12-26):** `choose_starting_crystal` accepts only the three primaries (Red, Green, Blue); host test. Client `CrystalPanel` offers only those three. Bots: `--CrystalColor` accepts only R/G/B (refuse others with a log line). Existing crystals of other colors are left alone.
1c. **Menu toggle (Jim, 2026-12-26):** the key that opens a panel also closes it (C for the charge menu, V likewise), and closing a panel by any means (its key, Esc, the send button if it closes) re-locks the cursor and hides it, including on WebGL (pointer-lock bridge). Apply to every panel that unlocks the cursor.
1d. **Inventory HUD wording (Jim, 2026-12-26):** the inventory line shows `+N incoming` from `inventory.reserved_packets`, which mixes mining packets flying to you with packets you're sending out (reserved because leftovers may return). Next to the inventory it reads as "coming to my inventory". Split it, from rows the client already has: **arriving** = your mining flights (`PacketFlight` to you); **sending** = your outbound stream's remaining plus your transfers in flight from your inventory. E.g. `23 / 300   +2 arriving   40 sending`. Leave the storage line's "in transit" as it is unless it has the same mix.
1e. **Fee margin (M1a final report, note 1):** the "send what's needed" margin counts only route links that are Active and below 100 at send time, but links decay during the trip (+R went 100 → 99.67 and took 7). Count **every Active link on the route** as a fee node for the margin; extra packets return as leftovers. Update the test; publish locally.
2. **Prefab and view:** `PlayerProbe` prefab and `PlayerProbeView` per the design (core with solid inner sphere plus glow shell, three satellites on local-axis orbits, front visor, nameplate, states idle/walking/mining, optional send pulse). QAI variant (six satellites, hue-cycling core, 1.3×). Spawn tag.
2b. **Crystal satellite** per the design ("The crystal is a satellite"): the satellite of the crystal's color is the crystal (larger, faceted); while mining it sits on the core-to-source line at a fixed distance (default 2.5), eased, and the mining beam runs from it to the source; it returns to orbit after. Same for remote players and QAI.
3. **Registry:** `PlayerRegistry` instantiates the prefab; `CapsuleOf` → `AvatarOf` everywhere; beam origin from the crystal satellite; kind from `bot_account`, crystal from `Crystal`, mining from `MiningSession`, speed from `RemotePlayerView`.
4. **Semi-opaque discs** per the design ("Solid discs"): alpha-blended vertex-colored body (opacity tunable, default 0.7, no depth write) plus the existing additive glow, for sources, flights and transfers; fades by alpha; tunables in `GlowSettings`; trails unchanged. Keep the internal glow of `design/img/disc-glow-reference-*.png` (Jim: exactly the effect he wants): draw the body under the glow so the white-hot core stays bright; compare side by side with the references. Ask Jim to tune the opacity by eye.
4b. **Storage orbital** per the design ("Storage device: an orbital"): editor script that generates real-spherical-harmonic surface meshes ($\ell$, $m$, $r_0$, $s$, resolution) as mesh assets; storage uses $\ell=2, m=0$, upright along the surface normal, about 3 tall; semi-opaque body material shared with the discs; tint by stored colors, brightness by fill, faint pulse for reserved; owner label like the nameplate. Device prefab replaces the cylinder in `StorageRegistry`.
   **Labels must be hidden by the planet (Jim, 2026-12-26):** today's storage text mesh shows through the world sphere (its font material doesn't depth-test, likely `GUI/Text Shader` with `ZTest Always`). Every nameplate and device label must depth-test against the world (and still fade with distance). Check it by looking at a device just over the horizon.
5. **Scene:** update `SceneBuilder`; console 0 errors.
6. **Checks, editor, with Jim** (design's acceptance list): his probe idle, walking, mining (crystal leaves orbit, stays between him and the source while he circles it, beam from the crystal, returns after); a roster bot's probe (color, nameplate, test tag); QAI running with `--Keeper` (six satellites, hue cycle, always glowing); bloom rule; discs read as more solid while overlapping packets still blend; Jim's chosen opacity recorded; the inventory line separates arriving and sending; labels of devices and players beyond the horizon are hidden by the planet; C closes the charge menu and the cursor locks and hides again; the crystal panel offers only Red, Green, Blue and the server refuses Yellow (CLI or bot); storage devices look as designed (empty, partly full, full). Screenshots: `.claude/reports/img/YYYY-MM-DD-probe-*.png` (Jim's probe from the camera, a remote spawn with nameplate, QAI, a mining probe).
7. **WebGL** (needed: disc body shader): build and ask Jim to look in Chrome.
8. **Clean up.** Stop what you started except SpacetimeDB; leave QAI running with `--Keeper`.
9. **Commit and push:** server, bindings, client, `design/visuals-3-player-probe.md`, `design/img/disc-glow-reference-*.png`, this prompt. Subject: `Visuals pass 3: player probe, QAI look, discs, orbital storage`. Then the report, commit, push.

## Report

Write the report with: migration or wipe; the prefab structure and where tunables live; how kind, crystal, mining and speed reach the view; tuned values; what Jim confirmed; screenshots (add one of the discs in a stream and one of a storage device); WebGL result; state left behind; commit hashes and push output.

In chat, give a 3-line summary only: checks pass/fail, wiped yes/no, pushed yes/no.

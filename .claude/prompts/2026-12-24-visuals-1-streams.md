# Prompt: visuals pass 1 — glowing disc streams

Date: 2026-12-24
Design: `design/visuals-1-streams.md` (source of truth)
Context: `.claude/reports/2026-12-24-slice5b-client-report.md` ("Notes for the visuals discussion"; how transfers, waits and grouping are computed)
Report to: `.claude/reports/2026-12-24-visuals-1-streams-report.md`

## Scope

Client only. No server, schema or binding changes. Make all wave packet discs (sources, mining flights, transfers) glow with one shared emissive material, add bloom, trails, size by count, event effects, glowing halo bands, and nodes that glow with the packets in them.

## Rules

- Same as earlier client prompts: MCP in the open editor (no batch mode while it's open); no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP (if a URP setting or package is needed, edit files and say so); no `Unity_AssetGeneration_*`.
- One shared disc material; tunable values (emission intensity, bloom threshold and intensity, trail lengths, flash and fade times, size clamp, node glow ease) in one place.
- Keep materials and meshes swappable: reference them through serialized fields, not hard-coded paths in logic (Jim may bring Blender or Asset Store art later).
- Discs stay flat to the surface.
- Reuse objects; no per-frame allocation in the hot paths.
- **Don't edit world data** (no SQL updates to tunnels, sources, inventories) to stage a test. Use bots and normal play.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Baseline:** with SpacetimeDB and two bot streams running (Bot2 and Bot7 have no room; pick bots whose devices have room or that can charge a non-full tunnel; say which), record the editor frame time over 30 s in Play Mode before any change.

2. **Material and bloom:** shared emissive disc material (vertex colors × intensity > 1); a URP Volume with Bloom (and tone mapping if needed) on the main camera's volume stack; check the world sphere and grid don't bloom into haze.

3. **Trails:** moving transfer discs and pooled groups get a trail in their composition colors (about 1.5 s); mining flights a shorter one; no trail while waiting. Handle a group splitting or merging without trails jumping across the map (e.g. clear or hand over the trail).

4. **Size by count:** transfer and flight disc scale per the design formula with the clamp; sources unchanged.

5. **Event effects:** fee flash on the halo (detect a composition decrease at a node from the row update); merge/split pulse; fade in at emission, fade out at delivery.

6. **Halos and nodes:** glowing halo band; node glow from the packets at that node at that moment (additive RGB mix weighted by count, brightness by count, eased; faint neutral core when empty).

7. **Scene:** update `SceneBuilder`; run via MCP; console 0 errors.

8. **Check, editor, interactive.**
   - Same bots running. Record the frame time again over 30 s; compare with the baseline.
   - Ask Jim to press Play, watch streams on genesis (and send one of his own with T or charge with C), and look at nodes while packets wait and pass.
   - Capture MCP screenshots: a stream with trails along an arc, a node glowing with mixed colors, a halo flash if you can catch one, a pooled disc next to a single one. Save as `.claude/reports/img/2026-12-24-visuals1-*.png`.
   - Ask Jim to confirm by eye: glow, trails, size by count, node glow, halo flash, fades, colors distinct, no haze.

9. **Check, WebGL** (needed: new material and post-processing). Stop Play Mode; build WebGL in the open editor via MCP; serve on 8080; ask Jim to look in Chrome as `superstringmanweb`: no magenta, bloom working. If bloom is too costly or broken in WebGL, add a documented fallback (e.g. a quality switch that turns bloom off on WebGL and raises emission) and say so.

10. **Clean up.** Stop anything you started except SpacetimeDB.

11. **Commit and push** if Jim confirms both: `client/` (tracked parts), screenshots, `design/visuals-1-streams.md`, this prompt. Not `.vscode/settings.json`. Subject: `Visuals pass 1: glowing disc streams, trails, node glow`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-24-visuals-1-streams-report.md` with: what changed and where the tunables live; frame times before and after; how fee flashes, merges/splits and node glow are detected; what Jim confirmed; WebGL result and any fallback; screenshot links; notes for the sky pass (bloom settings it should respect, background color); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

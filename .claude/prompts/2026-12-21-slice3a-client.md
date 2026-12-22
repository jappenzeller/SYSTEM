# Prompt: slice 3a, part 2 — sources and circuits in the client

Date: 2026-12-21
Design: `design/slice-3a-sources.md` (client and visuals section)
Part 1 report: `.claude/reports/2026-12-21-slice3a-server-bots-report.md` ("For the client prompt": types, live-position formula, timestamps, frequency rules, constants)
Report to: `.claude/reports/2026-12-21-slice3a-client-report.md`

## Background

The server emits up to 8 sources per cardinal circuit (48 on genesis). They move along the surface, rise and rest at radius 301, and slowly dissipate. Bindings for `Circuit`, `Source`, `WaveSample`, `SourceState` are generated and committed. The editor is open on `client/` with Unity MCP.

## Rules

- Same as slice 2 part 2: work through the open editor via MCP, no batch mode while it's open; no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- Old assets: copy only what's listed, with `.meta`, into `client/Assets/Legacy/` (same relative paths). Old scripts are for reading sizes and look only; strip missing-script components from copied prefabs.
- One frequency helper in C#, matching the server exactly (exact k·π/3, wrap to [0, 2π), circular tolerance 0.01). Use `bots/Frequencies.cs` as the reference; don't invent another tolerance.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Copy assets** from `pre-upgrade-baseline:SYSTEM-client-3d/Assets`, with `.meta`:
   - `Shaders/WavePacketDisc.shader` (and `WavePacketDisc_Opaque.shader` if referenced)
   - `Prefabs/WavePacketSource_Prefab.prefab` and everything it references (follow GUIDs; list them)
   - `Prefabs/WorldCircuit.prefab` and everything it references
   - Read `Resources/WavePacketSettings_Source.asset` for its values (size, colors, animation). Don't copy it unless its script type is trivial to recreate; record the values you used.
   Refresh via MCP; console must show 0 errors. If a shader doesn't compile on URP 17.7, use a plain URP material for that object and record the errors.

2. **`FrequencyInfo`** (C#, `System.Client`): base frequencies, wrap, `SameMode`, hue color for a frequency, and the display color of a composition (count-weighted hue average, as the design says; a placeholder until mixing is designed). Pure static functions only.

3. **`SourceRegistry`:** listens to `Source` insert/update/delete; draws only the genesis world. Each source:
   - position every frame from the part 1 formula (slerp of directions, lerp of radius, `s` from `StateStartedAt`/`StateEndsAt` against `DateTimeOffset.UtcNow` in µs; `FromPosition` when `StateEndsAt` is null);
   - up along the outward normal;
   - color from the composition; size scaled by `TotalPackets` within sensible bounds (take the base size from the legacy prefab/settings and record it);
   - a short visible pulse when `LastDissipation` changes (cheap: scale or brightness blip).

4. **`CircuitView`:** the WorldCircuit visual at each circuit's surface point (`Unit(direction) * 300`), up along the normal, tinted with the circuit's primary color.

5. **`Bootstrap`:** subscribe to `Circuit` and `Source` too.

6. **Scene:** update `SceneBuilder` with `SourceRegistry` and `CircuitView`; run it via MCP; console 0 errors.

7. **Check 8 (editor), interactive.**
   - Make sure SpacetimeDB is running. Start Bot1 and Bot2 (build once, `--no-build`).
   - Ask Jim to press Play, join or reconnect, and walk toward the North circuit (near spawn).
   - While he watches, trigger fresh emissions so he can see movement: delete one or two North sources by SQL as the owner (`DELETE FROM source WHERE source_id = N`); the next 10 s tick emits replacements that move out and settle.
   - Capture screenshots via MCP: a close view of the North circuit with sources around it, one mid-move if possible, and a wider view. Save as `.claude/reports/img/2026-12-21-slice3a-*.png`.
   - Ask Jim to confirm: sources visible and colored by composition (mostly green with a second color around North), moving out and settling, the circuit visible, the dissipation blip noticeable but not distracting.

8. **Check 8 (WebGL), interactive.** Ask Jim to stop Play Mode. Build WebGL in the open editor via MCP. Serve `client/Builds/Web` on 8080. Ask Jim to check the same in Chrome (no magenta, sources moving after you trigger another refill).

9. **Clean up.** Stop bots and the static server. Leave SpacetimeDB running.

10. **Commit and push** if Jim confirms both: `client/` (tracked parts), screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 3a part 2: sources and circuits in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-21-slice3a-client-report.md` with: assets copied and their dependencies; shader results (editor and WebGL); sizes and values used and their sources; script list with line counts; how live position is computed and any clock issues seen; what Jim confirmed; screenshot links; WebGL build time and size; anything that didn't match the design; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

# Prompt: visuals pass 2 — the sky

Date: 2026-12-25
Design: `design/visuals-2-sky.md` (source of truth)
Context: `.claude/reports/2026-12-24-visuals-1-streams-report.md` ("For the sky pass": bloom threshold and knee, render order, camera clear)
Report to: `.claude/reports/2026-12-25-visuals-2-sky-report.md`

## Scope

Client only. No server, schema or binding changes. Replace the default skybox with a dark shader sky that draws other worlds of the lattice in their true positions (with parallax) and their state, over procedural stars. Build the entry list so a later hybrid pass can move entries to real spheres; this pass draws everything in the sky.

## Rules

- Same as earlier client prompts: MCP in the open editor (no batch mode while it's open); no mutable statics, no singletons; scripts as files; `SceneBuilder` is the source of truth; no package changes via MCP; no `Unity_AssetGeneration_*`.
- Tunables in one `SkySettings` asset (like `GlowSettings`). Materials and an optional background cubemap through serialized fields.
- `SkyModel` (entry building) is plain C#: no scene lookups, takes the cache rows and the current world as inputs, returns the entries. The component that feeds the shader is separate.
- Respect the bloom rule: only linked outlines go above the threshold (1.5); stars, unlinked and potential rings stay below about 0.75.
- **Don't edit world data** to stage a test (no SQL on tunnels, worlds, inventories). Use the worlds that exist and normal play.
- **Don't create new bot accounts.** If a test needs a charging tunnel, use an existing bot that can still charge, or Jim charging with C; say which. If none can, skip that check and say so.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Look first.** List the worlds and tunnels that exist now (`spacetime sql`, read only): coords, tunnel statuses, charges, `connected_world_id`. Note which materials and objects are lit (not unlit) and where ambient and reflection come from today. Put both in the report.

2. **Constant:** `WorldConstants.LatticeSpacing = 3000f`, commented as a client-only render constant used by the sky and the future hybrid spheres.

3. **SkyModel:** builds entries per the design (existing worlds within distance 3, potential adjacent slots from the current world's tunnels, cap 64 nearest first; state, color, charge fraction, render position, renderer flag from `geometryMaxDistance`, 0 for now). Slot for any direction = current coords + direction signs (cardinal only appear today). Rebuild on `CurrentWorld.WorldChanged`, World insert, Tunnel insert/update; no per-frame allocation.

4. **Sky shader** `SYSTEM/LatticeSky` (URP skybox, works on WebGL 2):
   - two `float4[64]` arrays plus a count, per the design;
   - per entry: direction and angular radius from `_WorldSpaceCameraPos` and the entry position (true parallax);
   - linked: bright ring plus soft inner glow; unlinked: dim neutral ring; potential: faint dashed ring plus a solid progress arc for the charge (arc starts at a fixed reference, e.g. the projection of world up, so it doesn't spin with the camera); brightness × 1/k;
   - near-black blue base; procedural stars below 0.75; optional cubemap with intensity, used instead of procedural stars when set.

5. **Feeder component** (`LatticeSkyView` or similar): owns the skybox material instance, uploads entries when `SkyModel` rebuilds, skips `Geometry` entries.

6. **Lighting side effects:** set ambient to a fixed color (or trilight) and environment reflections so lit objects look as before; match the camera's unused `backgroundColor` to the sky base.

7. **Scene:** update `SceneBuilder` (skybox material, settings asset, feeder, lighting settings); run via MCP; console 0 errors.

8. **Check, editor, interactive.** Ask Jim to press Play and check, per the design's acceptance list:
   - dark sky, faint stars, streams stand out more;
   - existing worlds in their true directions and sizes, linked bright in the tunnel color; the planet hides worlds below the horizon;
   - a charging tunnel's potential ring with its arc matching the charge (if a charging tunnel can be produced without editing data);
   - travel to a linked world (T at the tunnel): the sky rebuilds and Genesis shows in the opposite direction, linked;
   - walking shifts neighbors slightly, no popping;
   - stars and unlinked rings don't bloom; linked rings do;
   - lit objects keep their lighting.
   Record the editor frame time over 30 s (any bot streams running or none; say which) and compare with the pass 1 number (1.76 ms).
   Capture MCP screenshots: a linked neighbor near the horizon, a potential ring with a partial arc, the view after travel. Save as `.claude/reports/img/2026-12-25-sky-*.png`.

9. **Check, WebGL** (needed: new shader with uniform arrays). Stop Play Mode; build WebGL via MCP; serve on 8080; ask Jim to look in Chrome as `superstringmanweb`: sky renders, rings visible, no magenta, no black screen. If the uniform arrays fail on WebGL, report the error and stop before committing.

10. **Clean up.** Stop anything you started except SpacetimeDB.

11. **Commit and push** if Jim confirms both: `client/` (tracked parts), screenshots, `design/visuals-2-sky.md`, this prompt. Not `.vscode/settings.json`. Subject: `Visuals pass 2: lattice sky`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-25-visuals-2-sky-report.md` with: what changed and where the tunables live; the world/tunnel state found in step 1; what was lit and how lighting was handled; how entries are built and uploaded; tuned values; frame time; what Jim confirmed; WebGL result; screenshot links; notes for the hybrid pass (far plane, depth, how to move entries to geometry); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: editor check pass/fail, WebGL check pass/fail, pushed yes/no.

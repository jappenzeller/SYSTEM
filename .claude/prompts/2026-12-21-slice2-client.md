# Prompt: slice 2, part 2 — client (world shader, spires, rings, cursor lock)

Date: 2026-12-21
Design: `design/slice-2-world-spires.md` (client and visuals section; source of truth)
Part 1 report: `.claude/reports/2026-12-21-slice2-server-bots-report.md` ("For part 2" section: types, indexes, helper rules, constants)
Report to: `.claude/reports/2026-12-21-slice2-client-report.md`

## Background

The server now has `world`, `spire`, `tunnel`, seeded automatically on connect (genesis, 26 spires at radius 310, 26 tunnels at charge 0). Client bindings are regenerated and committed (`.g.cs` only; Unity hasn't made their `.meta` files yet). The Unity editor is open on `client/` and connected to Claude Code through Unity MCP.

## Rules

- Earlier rules hold: no static mutable state, no singletons, scripts written as files, logic in scripts, `SceneBuilder` remains the source of truth for the scene, no package changes through MCP, no `Unity_AssetGeneration_*`.
- **Work through the open editor via Unity MCP** (asset refresh, running editor menu items or static methods, console, screenshots). Don't run Unity in batch mode while the editor is open. If something can only be done in batch mode, stop and ask Jim to close the editor.
- Old code at `pre-upgrade-baseline` (read with `git show pre-upgrade-baseline:<path>`, or `H:\SpaceTime\SYSTEM-legacy`) is for reading sizes and look only. Copy only the assets listed below, each with its `.meta`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Refresh.** Refresh assets through MCP so Unity imports the new bindings and creates their `.meta` files. Read the console: 0 compile errors.

2. **Copy assets** from `SYSTEM-client-3d/Assets` at the tag into `client/Assets`, keeping paths under a `Legacy/` folder or the same relative paths (your choice, say which), each with its `.meta`:
   - `Shaders/WorldSphereEnergy.shader`
   - `Meshes/HighResSphere_LOD1.asset`
   - `Prefabs/DistributionSpherePrefab.prefab`, plus every material, shader, mesh or texture it references (follow the GUIDs in its YAML; list them in the report).
   Refresh, then check the console for shader compile errors and missing references. If `WorldSphereEnergy` doesn't compile on URP 17.7, use a plain URP Lit material for the world this slice and record the errors.

3. **Shared constants and helpers** (C#, in `System.Client`): world radius 300, sphere radius 310, ring radius 320, charge max 100; `DirectionInfo` with axis signs, `Unit`, `Class` and `Color` derived exactly as the part 1 report describes. Pure static functions and consts are fine; no mutable statics.

4. **Scripts:**
   - `Bootstrap`: also subscribe to `World`, `Spire`, `Tunnel` (same chain as the bots).
   - `WorldView`: world sphere with the copied mesh, scaled to radius 300, material on `WorldSphereEnergy` (or the fallback).
   - `SpireRegistry`: listens to `spire` and `tunnel` insert/update/delete. Finds the genesis `world_id` by coords (0,0,0) via `ByCoords`; draws only spires of that world. For each spire: the distribution sphere prefab at `SpherePosition`; a ring at `Unit * 320`; both with up along the outward normal. Ring color from `Color`, brightness scaled by `Charge / 100` with a visible minimum so dim rings still show. Update on tunnel updates.
   - Ring mesh: a torus built once (in code at startup or by an editor script saved as an asset). Ring size and the sphere's visual scale come from the old `QuantumTunnelRenderer`, `RingAssemblyController`, `CircuitConstants`, `EnergySpireManager` and the prefab itself; record the values you used and where they came from.
   - Cursor lock: once the local player exists and the join panel is hidden, a click locks and hides the cursor; Esc releases it; while the join panel shows, the cursor stays free. WebGL only locks on a user gesture, which the click provides. Mouse look only while locked.

5. **Scene.** Update `SceneBuilder` (replace the plain world sphere with `WorldView`, add `SpireRegistry` with its references). Run it through MCP. Save the scene. Console: 0 errors.

6. **Check 6 (editor), interactive.**
   - Make sure the local SpacetimeDB server is running (start it in the background if not). Start Bot1 and Bot2 (build once, then `--no-build`).
   - Ask Jim in chat to press Play, join or reconnect, click to lock the cursor, and look around the north pole. Wait for his reply.
   - While he's in Play Mode, capture screenshots through MCP (game view, and a scene view of the whole sphere if possible). Save them under `.claude/reports/img/2026-12-21-slice2-*.png`.
   - Ask Jim to confirm by eye: the grid with its six state markers, 26 spheres, 26 colored rings in the right places, the bots moving, the cursor lock and Esc release.

7. **Check 7 (WebGL), interactive.**
   - Ask Jim to stop Play Mode. Build WebGL by calling `BuildScript.BuildWeb` through MCP in the open editor (no batch mode). Record build time and size. Check the build log for shader errors.
   - Serve `client/Builds/Web` on port 8080 in the background. Ask Jim to open `http://localhost:8080/` in Chrome, join or reconnect, click to lock the cursor, and confirm the same picture with no magenta.

8. **Clean up.** Stop the bots and the static server you started. Leave SpacetimeDB running.

9. **Commit and push** if checks 6 and 7 pass: `client/` (tracked parts, including the new bindings `.meta` files and `InputSystem_Actions.inputactions` if the editor changed it), the screenshots, this prompt. Not `.vscode/settings.json`. Subject: `Slice 2 part 2: world shader, spires and rings in the client`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-21-slice2-client-report.md` with: assets copied (with their referenced dependencies) and where they live; shader compile result on URP 17.7 and in WebGL; ring and sphere sizes used and their sources; script list with line counts; what Jim confirmed for checks 6 and 7; links to the screenshots; WebGL build time and size; anything that didn't match the design; commit hashes and push output.

In chat, give a 3-line summary only: check 6 pass/fail, check 7 pass/fail, pushed yes/no.

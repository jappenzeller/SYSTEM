# Report: slice 2, part 2 — client (world shader, spires, rings, cursor lock)

Date: 2026-12-21
Prompt: `.claude/prompts/2026-12-21-slice2-client.md`
Design: `design/slice-2-world-spires.md`

**Result: check 6 (editor) passed and check 7 (WebGL) passed, both confirmed by Jim by eye. Committed `08ba682` and pushed.**

I did all the Unity work through the open editor with Unity MCP. Unity never ran in batch mode.

## Assets copied

I copied these from `pre-upgrade-baseline:SYSTEM-client-3d/Assets` with `git show`, each with its original `.meta`, so the GUIDs are kept. They live under **`client/Assets/Legacy/`**, at the same relative paths:

| Asset | New path | Notes |
|---|---|---|
| `Shaders/WorldSphereEnergy.shader` (+ .meta) | `Assets/Legacy/Shaders/` | URP unlit HLSL: pulsing base, three great circles, six state markers |
| `Meshes/HighResSphere_LOD1.asset` (+ .meta) | `Assets/Legacy/Meshes/` | 2,562 vertices, radius 1 (bounds extents 1) |
| `Prefabs/DistributionSpherePrefab.prefab` (+ .meta) | `Assets/Legacy/Prefabs/` | see below |

The prefab references three GUIDs. I followed each one:

- **`m_Mesh`** `{fileID: 10207, guid: 0000000000000000e000000000000000}` is Unity's built-in Sphere (diameter 1). It's built in, so nothing to copy.
- **`m_Materials`** `guid 31321ba15b8f8eb4c954353edc038b1d` is URP's own `Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat`. It's in the package, so nothing to copy. The old repo's URP global settings used the same GUID as `m_DefaultMaterial`.
- **`m_Script`** `guid d306098de72334346bea059075f58576` is a MonoBehaviour whose script **is not in the repo at the tag**. It was already missing in the old project, and the prompt says old scripts aren't copied. After the import, I removed that missing-script component from the copied prefab with `GameObjectUtility.RemoveMonoBehavioursWithMissingScript`, run through MCP. The prefab now has a Transform, MeshFilter, MeshRenderer and SphereCollider. `SpireRegistry` removes the collider from each instance at runtime.

## Shader compile result

- **URP 17.7, editor:** `SYSTEM/WorldSphereEnergy` has `isSupported = true` and 0 shader messages (`ShaderUtil.GetShaderMessages`). No fallback was needed. The world renders with the grid and markers (see screenshots).
- **WebGL:** both WebGL builds succeeded with 0 errors and 0 warnings. The editor log has no shader errors, and Jim confirmed no magenta in Chrome.

## Ring and sphere sizes

**What the old client actually drew.** The old `WorldScene.unity` `EnergySpireManager` had `distributionSpherePrefab` and `quantumTunnelRingPrefab` both **unassigned** (`{fileID: 0}`). So the old game always used the fallback primitives:

| Thing | Value used | Source |
|---|---|---|
| Distribution sphere visual radius | **1.5** (instance scale 3, because the prefab mesh has diameter 1) | `EnergySpireManager.distributionSphereRadius = 1.5` (old `WorldScene.unity` and script default) |
| Tunnel ring radius | **3** | `EnergySpireManager.tunnelRingRadius = 3` (old fallback: a flat cylinder of radius 3) |
| Ring tube radius | **0.15** | `EnergySpireManager.tunnelRingHeight = 0.3` (the old cylinder's thickness), halved for a torus tube |
| Sphere and ring positions | 310 and 320 | server `sphere_position` and `unit * 320` (design) |

Values I considered and didn't use:

- **`CircuitConstants.DISTRIBUTION_SPHERE_RADIUS = 40`** and **`PRIMARY_RING_RADIUS = 24`**: these belong to the old circuit and ring-assembly system (`RingAssemblyController`). That system sat at different heights (45 and 67.5) and was never applied to the tunnel rings.
- **`QuantumTunnelRenderer`**: it only defines beam widths (`beamWidth 1`, `packetSize 0.5`), not ring size.

This answers the design's open question: the prefab itself is diameter 1. The size the game actually used was 1.5 (radius), from `EnergySpireManager`.

**Ring look:**

- A torus (48 segments × 12 sides) built once at startup by `TorusMesh.Build`.
- Per-ring material instances of `Assets/Materials/TunnelRing.mat` (URP Unlit).
- `_BaseColor` = the direction color × brightness, where brightness = `Lerp(0.3, 1, charge / 100)`. With all charges at 0, every ring shows at the 30% floor.

## Scripts (`System.Client`) and editor scripts

| File | Lines | Change |
|---|---|---|
| `Scripts/WorldConstants.cs` | 17 | **new.** World 300, player 301, sphere 310, ring 320, charge max 100 (mirror of the server `consts`) |
| `Scripts/DirectionInfo.cs` | 73 | **new.** `Signs`, `Unit`, `Class`, `Color` per the part 1 rules; pure static functions |
| `Scripts/TorusMesh.cs` | 50 | **new.** Pure torus builder |
| `Scripts/WorldView.cs` | 26 | **new.** Scales the mesh to 300 and uses the WorldSphereEnergy material, or the Lit fallback if unsupported |
| `Scripts/SpireRegistry.cs` | 149 | **new.** Handles world/spire/tunnel callbacks; finds genesis through `World.ByCoords.Filter((0,0,0))`; draws only genesis spires; updates ring brightness on tunnel updates |
| `Scripts/PointerLock.cs` | 25 | **new.** Real pointer-lock state: the browser's in WebGL, `Cursor.lockState` elsewhere |
| `Plugins/WebGL/PointerLock.jslib` | 8 | **new.** `document.pointerLockElement != null` |
| `Scripts/Bootstrap.cs` | 132 | also subscribes to `World`, `Spire` and `Tunnel` |
| `Scripts/LocalPlayerController.cs` | 124 | cursor lock: a click locks, Esc releases, yaw only while locked, WebGL resync |
| `Scripts/CameraFollow.cs` | 54 | distance 9; mouse-Y pitch between 15° and 80° while locked |
| `Editor/SceneBuilder.cs` | 295 | world uses `WorldView` with the legacy mesh and materials; new `Spires` object with `SpireRegistry` |

Unchanged: `JoinPanel` (75), `PlayerRegistry` (117), `RemotePlayerView` (28), `StatusLabel` (24), `BuildScript` (53), `ProjectSetup` (28).

New assets made by `SceneBuilder`:

- `Assets/Materials/WorldSphereEnergy.mat`, on the copied shader.
- `Assets/Materials/TunnelRing.mat`, URP Unlit.

## Steps and console

1. **Refresh:** done through MCP (`AssetDatabase.Refresh`). Unity created the `.meta` files for the 8 new binding files. Console: 0 errors. The only warning is from the VS integration ("Unable to use UDP port 56962"), which is not ours.
2. **Scene:** `SYSTEM/Build World Scene` ran through MCP, four times in all, after each script change. Each run saved `World.unity`, and the console showed 0 errors each time. Root objects: World (genesis), Directional Light, Global Volume, Main Camera, SpacetimeDB Network Manager, Bootstrap, **Spires**, EventSystem, UI.
3. **MCP connection:** the bridge dropped for 10–20 s during each domain reload after a compile, and the tools reported "Unity not detected". Waiting for the discovery file in `~/.unity/mcp/connections/` to refresh, then retrying, worked every time.

## Check 6: editor Play Mode — PASS

- **Setup:** SpacetimeDB was already running (task `byylb54sd`). The bots were built once, then started with `--no-build`: Bot1 (task `bbbtufynr`, PID 35336) and Bot2 (task `bxgeifwh9`, PID 80232). Each logged "1 world(s), 26 spires, 26 tunnels".
- **Verified in Play Mode through MCP:**
  - `Spires` has 26 sphere and 26 ring children.
  - The world material is `WorldSphereEnergy` at scale 300.
  - Capsules for `superstringman` (local, radius 301.0), Bot1 and Bot2.
- **Jim confirmed:** "a sphere and ring at least in the right places", he saw a bot moving, Esc gives back the cursor, and a click hides it.
- **Changes during the check, at Jim's request** (not in the prompt; see "Didn't match the design"):
  1. **"Look up and down with mouse isn't working."** Added mouse-Y pitch to `CameraFollow`.
  2. **"Lets you go down too far ... may want the camera to default a bit closer."**
     - Distance 13.4 → 9, start pitch 25°, lowest elevation 15°.
     - Jim then placed the camera at its lowest acceptable spot. I measured it through MCP: elevation 15.0°, distance 9.0, 3.46 units above the ground.
     - I removed the "look-up past the lowest angle" aim raise, so the camera stops there.
     - Jim: "just compile and move on". The final camera values weren't re-checked in the editor, but check 7 tested the same code in WebGL.

**Screenshots,** captured from Play Mode through MCP by rendering cameras to PNG:

- [game view (player camera)](img/2026-12-21-slice2-game-view.png): the North sphere and green ring above the local capsule, and the cyan great circle.
- [whole sphere](img/2026-12-21-slice2-whole-sphere.png): three great circles and orange state markers at ±X, ±Y and ±Z.
- [north pole](img/2026-12-21-slice2-north-pole.png): the |0⟩ marker, the North sphere at 310 and the green ring at 320.
- [top-down](img/2026-12-21-slice2-top-down.png)
- Spire close-ups, one per color family at charge 0 (30% brightness):
  - [East (red)](img/2026-12-21-slice2-spire-east-red.png)
  - [NorthEast (yellow)](img/2026-12-21-slice2-spire-northeast-yellow.png)
  - [NorthForward (cyan)](img/2026-12-21-slice2-spire-northforward-cyan.png)
  - [EastForward (magenta)](img/2026-12-21-slice2-spire-eastforward-magenta.png)
  - [NorthEastForward (white)](img/2026-12-21-slice2-spire-northeastforward-white.png)

The far-off spires are tiny in the whole-sphere view, because sphere radius 1.5 and ring radius 3 are small against a 300-unit world. That matches what the old game showed.

## Check 7: WebGL — PASS

- **Builds:** `BuildScript.BuildWeb` ran inside the open editor through MCP (`SYSTEM/Build/Web (WebGL)`), not in batch mode.

  | Build | Time | Errors | Warnings | Size |
  |---|---|---|---|---|
  | 1 | 278.2 s | 0 | 0 | 53.0 MB reported |
  | 2, after the pointer-lock fix | 162.0 s | 0 | 0 | 53.0 MB reported |

  `client/Builds/Web` is 54 MB: `Web.wasm` 44.6 MB, `Web.data` 10.6 MB, `Web.framework.js` 353 KB, `Web.loader.js` 28 KB.
- **Shaders:** no shader errors in the editor log. Jim saw no magenta.
- **Served:** `python -m http.server 8080` from `client/Builds/Web` (task `bco6pgn8u`, PID 68584). `index.html` returned 200, and `Web.wasm` returned 200 as `application/wasm`.
- **Jim:** "looks good", with one problem: after Esc released the cursor, mouse look kept going.
  - **Cause:** in WebGL the browser releases pointer lock on Esc itself, and Unity's `Cursor.lockState` stays `Locked`.
  - **Fix:**
    - `PointerLock.jslib` and `PointerLock.cs` ask the browser for the real state (`document.pointerLockElement`), and yaw and pitch run only while it's locked.
    - `LocalPlayerController` resets `Cursor.lockState` to `None` when the browser has dropped the lock, so a click can request it again. It allows a 0.5 s grace window after a lock request.
    - Rebuilt, and confirmed `SystemIsPointerLocked` is in `Web.framework.js`.
  - Jim, after a hard refresh: "works".

## Cleanup

| What | Task | PID | State |
|---|---|---|---|
| Bot1 | `bbbtufynr` | 35336 | stopped |
| Bot2 | `bxgeifwh9` | 80232 | stopped |
| Static server | `bco6pgn8u` | 68584 | stopped (port 8080 closed) |
| SpacetimeDB | `byylb54sd` | | still running |

## Didn't match the design or prompt

1. **The prefab's old MonoBehaviour was removed** from the copied prefab, because its script didn't exist (see above).
2. **Camera pitch was added,** and the camera distance changed from 12 back / 6 up to distance 9 at 25° elevation (range 15°–80°). The design asked only for yaw ("Mouse X turns"). Jim asked for pitch during check 6. Pitch only moves the camera and is never sent to the server.
3. **A WebGL pointer-lock bridge** (`.jslib`) was added, because `Cursor.lockState` doesn't follow the browser's Esc release. The design expected the click/Esc lock to work with Unity's API alone.
4. **Sizes are the old in-game values** (1.5 and 3), not the 40 stored by the old server. They're small at world scale. If they should be more visible from far away, that's a design decision for a later slice.
5. **The editor changed** `client/Assets/InputSystem_Actions.inputactions` (reformatted) and the legacy `_Color` field in the three existing `.mat` files. I committed them as the prompt allows.

## Commits and push

- `08ba682` Slice 2 part 2: world shader, spires and rings in the client. 57 files:
  - `client/Assets/`: scripts, editor scripts, `Legacy/`, materials, the scene, the jslib, and the binding `.meta` files
  - the screenshots in `.claude/reports/img/`
  - this prompt
  - `.vscode/settings.json` was not staged.

  ```
  To github.com:jappenzeller/SYSTEM.git
     3f406e6..08ba682  main -> main
  ```

- The report commit follows: this file only.

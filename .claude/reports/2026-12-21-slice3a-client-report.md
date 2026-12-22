# Report: slice 3a, part 2 — sources and circuits in the client

Date: 2026-12-21 (UTC timestamps below are 2026-12-22)
Prompt: `.claude/prompts/2026-12-21-slice3a-client.md`
Design: `design/slice-3a-sources.md` (client and visuals)

**Result: check 8 passed in the editor and in WebGL, both confirmed by Jim. Committed `988ca28` and pushed.**

All Unity work went through the open editor with Unity MCP. Unity never ran in batch mode.

## Assets copied

I copied these from `pre-upgrade-baseline:SYSTEM-client-3d/Assets` with `git show`, each with its original `.meta` so the GUIDs are kept. They live under `client/Assets/Legacy/`, at the same relative paths.

| Asset | Its references (followed by GUID) | Result |
|---|---|---|
| `Shaders/WavePacketDisc.shader` | none | Copied. CG (UnityCG) unlit shader driven by vertex colors |
| `Prefabs/WavePacketSource_Prefab.prefab` | `bab4e797…` = the old `Scripts/Game/WavePacketVisual.cs` (a script, not copied) | Copied. I removed the missing-script component through MCP, so the prefab is now an **empty Transform**. The old visual was built entirely in code. |
| `Prefabs/WorldCircuit.prefab` | `{fileID 10207, guid 0000…e000…}` = Unity's built-in Sphere mesh; `31321ba1…` = URP package `Runtime/Materials/Lit.mat` | Copied. Transform, MeshFilter, MeshRenderer and SphereCollider; no scripts. Both references come from Unity itself, so nothing else to copy. |

Not copied:

- **`Shaders/WavePacketDisc_Opaque.shader`:** nothing in the old project references it (only its own `.meta`).
- **`Resources/WavePacketSettings_Source.asset`:** its script type (`WavePacketSettings`, GUID `d8a408ca…`) is a ScriptableObject that isn't trivial to recreate. I read its values and wrote them as constants instead (see "Sizes and values").

## Shader results

- **`SYSTEM/WavePacketDisc` in the editor (URP 17.7):** `isSupported = true` and 0 shader messages. URP draws it through the untagged (`SRPDefaultUnlit`) pass, so no fallback was needed.
- **WebGL:** `BuildWeb` succeeded with 0 errors and 0 warnings, and the editor log has no shader errors. Jim saw no magenta in Chrome.
- **Circuit material:** the WorldCircuit prefab uses URP Lit (from the package), which is included in the build because the scene references the prefab.

## Sizes and values used

**Disc mesh** (`WavePacketDiscMesh`, a rewrite of the old `WavePacketMeshGenerator`; values from `WavePacketSettings_Source.asset`):

- `discRadius 1`, grid resolution 32 (`meshQuality`), two-sided: a top face and a mirrored bottom face.
- **Ring per sample:** each sample makes a Gaussian ring with width `0.03` and height `count × 0.00625` (`heightScale`).
- **Ring radius by hue:** `0.75 − 0.125 × (hue / (π/3))`. That is Red 0.75, Yellow 0.625, Green 0.5, Cyan 0.375, Blue 0.25, Magenta 0.125, which matches `ringRadii` [0.75 … 0.125]. The old mapping used per-color lookups; this continuous form gives the same values at the base colors and also handles colors in between.
- **Vertex color:** the hue color of the nearest ring, at brightness `max(0.5, clamp01(contribution / 5))`, as in the old generator. Vertices outside the disc get alpha 0, and the shader discards them.
- **Hue colors:** `Color.HSVToRGB(hue / 2π)`. This gives exactly the old settings' colors (Red 1,0,0 · Yellow 1,1,0 · Green 0,1,0 · Cyan 0,1,1 · Blue 0,0,1 · Magenta 1,0,1).

**Source size:**

- Scale = `1 × clamp(sqrt(TotalPackets / 100), 0.5, 1.2)`. The base of 1 is the old `discRadius`. The mapping from packet count to size is new, because the old client used a fixed size.
- **Dissipation blip:** a +30% scale bump shaped like sin(πt), lasting 0.4 s. It's mine; the old client had `pulseAmount 0.05` and `pulseSpeed 2` for a continuous idle pulse.

**Circuit:**

- The WorldCircuit sphere sits at `Unit(direction) × 300` and is scaled to `(4, 1, 4)`. That makes a dome of radius 2 that rises 0.5 above the surface.
- The source of that size is the old `EnergySpireManager` values `circuitBaseRadius 2` and `circuitBaseHeight 0.5`. The old scene never assigned the circuit prefab and used those values on a fallback primitive.
- Tinted with the primary color through a URP Lit `_BaseColor` instance: Green N/S, Red E/W, Blue Forward/Back.

## Scripts (`System.Client`)

| File | Lines | Role |
|---|---|---|
| `Scripts/FrequencyInfo.cs` | 80 | **new.** Base frequencies (the same f32 arithmetic as the server), `Wrap`, `Distance`, `SameMode` (0.01 circular), `BaseIndex`, `Name`, `HueColor`, `DisplayColor` (count-weighted hue average, placeholder) |
| `Scripts/WavePacketDiscMesh.cs` | 98 | **new.** Fills a mesh from a composition (see above) |
| `Scripts/SourceRegistry.cs` | 163 | **new.** Handles Source insert/update/delete; draws genesis only; live position each frame; rebuilds the mesh when the composition changes; blip when `LastDissipation` changes |
| `Scripts/CircuitView.cs` | 89 | **new.** Handles Circuit insert/delete; places the WorldCircuit dome per genesis circuit |
| `Scripts/Bootstrap.cs` | 134 | also subscribes to `Circuit` and `Source` |
| `Editor/SceneBuilder.cs` | 316 | new `Circuits` and `Sources` objects; `Assets/Materials/WavePacketDisc.mat` on the legacy shader |

The rules from earlier slices still hold:

- No mutable statics; the new statics are pure functions and `const` values.
- References are serialized fields set by `SceneBuilder`.
- Rows are wired through Bootstrap's `ConnectionBuilt` and `SubscriptionReady` events.

## Live position and clock

- Computed in `SourceRegistry.LivePosition`, the same formula as `server/src/geom.rs::state_position`:
  - `s = clamp01((now − StateStartedAt) / (StateEndsAt − StateStartedAt))`, with all timestamps from `Timestamp.MicrosecondsSinceUnixEpoch`.
  - `now` = `(DateTime.UtcNow.Ticks − DateTime.UnixEpoch.Ticks) / 10` µs.
  - Direction = `Vector3.Slerp` of the endpoint directions; radius = `Lerp` of the endpoint radii.
  - `FromPosition` when `StateEndsAt` is null (Resting).
- **No clock issues on localhost.** Jim watched replacements fly out from the circuit and settle, in the editor and in Chrome. With a remote server, local clock skew would shift the animation, as the design notes.
- **One limit on evidence:** I couldn't get a mid-move screenshot. MCP took about 6 s to run the capture, longer than the ~4 s move plus 0.5 s rise, so the "mid-move" shot shows the source already resting. It's named `north-above`. Jim saw the movement in both the editor and the browser.

## What Jim confirmed

**Editor:**

- "Everything looks pretty good". He walked to the North circuit, saw the circuit and sources, and the dissipation blip.
- **He asked why the sources weren't mixed colors.**
  - What I found: the client was drawing the database correctly. Every North source was single-color at that point. SQL showed only Green in each composition, after about 15 minutes of dissipation (details below), and a probe of one mesh found 1594 green vertices and no others.
  - What happened next: I triggered a refill. The fresh sources (#55, #56: Green + Magenta) rendered with a magenta core inside the green ring (`source-closeup.png`). Jim: "i did see the inner color on the new ones".

**WebGL:** "everything looks great, i went to three different color circuits and walked around". The refill at 00:45:05 produced #62 and #63 (Green + Blue).

## Design note for the architect (not changed: Jim says this is the architect's call)

**Dissipation drains the secondary color first.**

- The rule (design and old server): each tick removes 1 packet from a **random non-empty sample**, chosen uniformly per sample.
- A fresh source is about 80/20, so half the losses hit the 20-packet secondary. It's gone after about 40 losses, roughly 15 minutes, while the source lives 30–40 minutes. Sources then show only their primary color.
- Seen live: every North source was pure Green after about 15 minutes, and #57 went from about 20 Magenta to 2 in about 8 minutes.
- **One alternative:** choose a packet uniformly, weighting samples by count. Each source would then keep roughly its 80/20 mix all the way down.
- **Also visual:** from the low player camera, the primary's ring is about 4× taller than the secondary's, so the second color shows mainly when looking down onto a disc.

## Screenshots

All captured from editor Play Mode through MCP:

- [player view](img/2026-12-21-slice3a-game-view.png)
- [North circuit from above, sources around it](img/2026-12-21-slice3a-north-above.png)
- [North circuit at a low angle](img/2026-12-21-slice3a-north-circuit.png)
- [wide view](img/2026-12-21-slice3a-wide.png)
- [fresh source #55 from above: magenta core, green ring](img/2026-12-21-slice3a-source-closeup.png)
- [an older source after dissipation: green only](img/2026-12-21-slice3a-old-source-all-green.png)

## WebGL build

- `BuildScript.BuildWeb` ran in the open editor through MCP.
- **Succeeded in 258.3 s**, 0 errors, 0 warnings, 53.1 MB reported.
- `client/Builds/Web` is **54 MB**: `Web.wasm` 44.7 MB, `Web.data` 10.6 MB, `Web.framework.js` 353 KB, `Web.loader.js` 28 KB.
- Served with `python -m http.server 8080` (task `bwqothj8b`, PID 70728). `index.html` returned 200, and `Web.wasm` returned 200 as `application/wasm`.

## Test actions on the server (as the owner)

To trigger refills for Jim to watch, I deleted these North sources with `DELETE FROM source WHERE source_id = N`: 3 and 6 (00:32:43), 5 (00:37:09), 4 and 7 (00:45:00). Each next 10 s tick refilled the circuit to 8. I made no server code change and no publish.

## Cleanup

| What | Task | State |
|---|---|---|
| Bot1 | `bx5rmif35` | stopped |
| Bot2 | `bl3mm36em` | stopped |
| Static server | `bwqothj8b` | stopped (port 8080 closed) |
| SpacetimeDB | `byylb54sd` | still running |

## Didn't match the design or prompt

1. **The disc shows each sample's own color, not one blended color.**
   - The design says a source's display color is the count-weighted hue average. I kept the old disc look instead: one ring per sample, in that sample's hue.
   - The reason: averaging cancels opposite hues. Green + Magenta averages to almost pure green, which would hide the secondary color that check 8 asks to see.
   - `FrequencyInfo.DisplayColor` is implemented as designed. It isn't used for the disc yet, so it's available if the architect wants a single-color look.
2. **The source prefab is empty after stripping** (its look was all script-generated). The disc mesh and material are added in code at runtime.
3. **The size mapping and the dissipation blip are new**; the old client had a fixed size and a continuous pulse. Values are above.
4. **No mid-move screenshot,** because MCP capture latency was longer than the move.

## Commits and push

- `988ca28` Slice 3a part 2: sources and circuits in the client. It contains:
  - `client/Assets/`: 4 new scripts, `Bootstrap`, `SceneBuilder`, the scene, the `WavePacketDisc` material, and the `Legacy/` shader and prefabs with `.meta`
  - the 6 screenshots
  - this prompt
  - `.vscode/settings.json` was not staged.

  ```
  To github.com:jappenzeller/SYSTEM.git
     ff7467f..988ca28  main -> main
  ```

- The report commit follows: this file only.

# Visuals pass 1: glowing disc streams — report

Date: 2026-12-24
Prompt: `.claude/prompts/2026-12-24-visuals-1-streams.md`
Design: `design/visuals-1-streams.md`

## Result

- **Editor check:** pass. Jim confirmed glow, trails, size by count, node glow, fades and colors: "everything looks pretty good", then "everything worked". The halo flash was **not seen**: the server shows no fee taken during the check (World (0,0,1) Forward stayed at 29.6), and no screenshot caught one.
- **WebGL check:** pass. Jim: "webgl works" (no magenta, bloom working). No fallback was needed.
- **Frame time:** comparable. 1.66 ms before and 1.76 ms after (details below).
- **Client only.** No server, schema or binding changes, and no world data edited.

## What changed

| File | Change |
|---|---|
| `client/Assets/Shaders/GlowAdditive.shader` (new) | `SYSTEM/GlowAdditive`, the one glow shader. Unlit, additive (`Blend One One`, no depth write), URP HLSL. Color = vertex color × `_Color` × `_Intensity` × `_Fade`. `_Soft` brightens surfaces that face the camera (node orbs); `_Cull` can be set per material (trails use cull off). A fade to 0 is invisible, so it needs no alpha sorting. |
| `client/Assets/Scripts/GlowSettings.cs` (new), `client/Assets/Settings/GlowSettings.asset` (new) | **All tunables in one place:** disc intensity; size formula (s0, reference count, clamp); fade in and out times; trail times, width and intensity; merge/split pulse; halo intensity, minimum brightness and flash; node core color, intensity, brightness curve, ease and pass window; bloom threshold, intensity and scatter; WebGL bloom switch and no-bloom boost. Also provides `DiscScale(n)`. |
| `client/Assets/Scripts/GlowPostFx.cs` (new) | Sits on the Global Volume. At start it applies the bloom values from GlowSettings to a runtime copy of the profile (the asset is not changed). Bloom turns off on WebGL if `bloomOnWebGL` is false; that's the documented fallback, and it is unused. |
| `client/Assets/Scripts/DiscColors.cs` (new) | A fixed-capacity composition (frequency and count, at most 8 colors) for the per-frame paths. Same-mode samples are summed via `FrequencyInfo.SameMode`. Also provides an order-independent signature, the count-weighted RGB sum, the additive normalization (brightest channel = 1), and the trail gradient. |
| `TransferRegistry.cs` (rewritten) | Struct group keys instead of strings. Pooled visuals, each a disc plus a `TrailRenderer`. Trails emit only while moving. Size by count, fade in and out, merge/split pulse, fee flash detection and node loads (see below). |
| `FlightRegistry.cs` | Pooled visuals, disc meshes cached by composition, size by count, short trail, fade in at departure and fade out on landing. |
| `SpireRegistry.cs` | The halo is a glowing band: tunnel color × charge brightness × `haloIntensity`, with the Active pulse as before and `Flash()`. The node is an orb on a white-vertex copy of the prefab mesh, glowing from `AddNodeLoad()` with easing and a faint core. One shared material each, values set per renderer through MaterialPropertyBlocks. |
| `SourceRegistry.cs` | Uses the shared disc material at `discIntensity`. Sizes are unchanged. |
| `WavePacketDiscMesh.cs`, `TorusMesh.cs` | `Fill(Mesh, DiscColors)` overload; the torus gets white vertex colors. |
| `System.Client.asmdef` | References `Unity.RenderPipelines.Core.Runtime` and `Unity.RenderPipelines.Universal.Runtime`, which GlowPostFx needs. No package change. |
| `Editor/SceneBuilder.cs` | Creates the glow materials `WavePacketDisc`, `DiscTrail`, `TunnelRing` and `NodeGlow`; the disc and ring materials were switched to the new shader. Creates GlowSettings, turns post-processing on for the main camera (it was **off**, so the volume's bloom never ran before), adds GlowPostFx, and assigns settings, trail material, node material and the `spires` reference. The settings asset is loaded again after `NewScene`, because a just-created asset was unloaded by it and its references were saved as null on the first run. |

**Swappable art:** materials and meshes are serialized fields on the registries (`discMaterial`, `trailMaterial`, `ringMaterial`, `nodeMaterial`, `spherePrefab`). Logic never loads them by path.

**Allocations:** the per-frame paths use struct keys, pooled groups and visuals, reused lists and dictionaries, and MaterialPropertyBlocks. Meshes and trail gradients are rebuilt only when a group's composition signature changes. Flight meshes are cached by signature.

### Tuned values

| Setting | Value |
|---|---|
| Disc intensity | 3 |
| Trail intensity | 2 |
| Halo intensity | 2.5 (min brightness 0.25) |
| Bloom threshold | 1.5 |
| Bloom intensity | 1 |
| Bloom scatter | 0.65 |
| Tone mapping | Neutral (the existing profile, unchanged) |

I started with a threshold of 1.1 and raised it. With URP's soft knee (half the threshold), the world's brightest unlit colors, grid 1.0 and markers 1.0, then sit below the knee and don't bloom, while discs (vertex brightness 0.5–1 × 3) and full halos do.

## How events are detected

- **Fee flash:** comes from `NetworkTransfer.OnUpdate`. Per color, the old count (the client's copy) minus the new count gives the absorbed packets. If any were absorbed, the node is the last waypoint whose arrival time is at or before now + 250 ms. If that waypoint is a node (not the sender or end), its spire's halo flashes in the absorbed colors (additive mix, normalized) for `flashTime`.
  - A **delete before the end waypoint** means the transfer was fully absorbed (the server deletes an emptied transfer at the node). The same flash fires with the full composition, and the disc fades out at that node.
- **Delivery and fade:** on delete at or after the end arrival, the disc stays as its own "ending" group at the end position and fades over `fadeOutTime`. A transfer fades in over `fadeInTime` from when its row arrived. Flights do the same on insert and delete.
- **Merge and split:** each transfer remembers its group key from the previous frame.
  - **Merge:** a group whose members came from two or more previous groups.
  - **Split:** a group whose members all came from one *other* group that had a different member count.
  - Either one starts a pulse of `pulseTime`: scale +40 % and intensity ×2 at the peak. A group that just loses members while keeping its key doesn't pulse, and fading discs are excluded.
- **Trails across key changes:** a new group key always gets a cleared trail, so trails never jump across the map. When a moving group's key ends (it reaches a node, or a pass-through starts a new leg), its disc hides and its trail stops emitting and fades in place, then returns to the pool. Waiting and crossing discs don't emit.
- **Node glow:** each frame, every transfer at node i (reached, and either waiting before its departure or within `nodePassWindow` = 0.25 s of arriving) adds its count-weighted RGB sum and packet count to that spire.
  - **Target color** = the sum scaled so the brightest channel is 1 (Green + Magenta → white) × min(2.5, √(n/10)).
  - **Easing:** the shown glow eases toward the target with a 0.3 s time constant, over the core `nodeCoreColor` (0.22, 0.24, 0.3).

## Frame time

Two bot streams were running in each window. Measured over 30 s in editor Play Mode at the main camera's end of rendering.

| | When | Streams | Frames | Average | Median | p95 | Max | fps | Editor focused | Transfer visuals |
|---|---|---|---|---|---|---|---|---|---|---|
| Before (old code) | 16:44:53 | Bot6 Green 156 (cross-world), Bot8 Green 300 | 19 143 | 1.66 ms | 1.50 ms | 1.81 ms | 1885 ms* | 638 | no | 5 |
| After (pass 1) | 17:38:29 | Bot9 Green 300, Bot10 Red 300 | 17 196 | 1.76 ms | 1.68 ms | 2.11 ms | 297 ms* | 573 | yes | 15 |

\* One-off hitches, probably from the measurement script's own compile.

The two windows differ in editor focus, in which bots streamed (Bot6 and Bot8 had filled their devices by then, so I started new bots Bot9 and Bot10), and in visuals on screen (15 vs 5). Even so, the change is about 0.1 ms per frame. Raw lines are in the scratchpad `frametimes.txt`.

## Bots

| Bot | Run | Purpose |
|---|---|---|
| Bot6 | Existing (device 8 had room), restarted with `--StoreNow` | Baseline stream |
| Bot8 | New, Green | Baseline stream |
| Bot9 | New, Green | After-measurement stream |
| Bot10 | New, Red | After-measurement stream |

- I restarted Bot9 and Bot10 later with `--TestFarStorage` so their streams would cross several nodes. That would give arcs, pooled groups and possibly a mixed-color node for screenshots.
- That didn't pan out. Bot9's device filled (1000), and Bot10 couldn't find Red sources nearby (sources lose their secondary colors to dissipation; noted in slice 3a), so no long streams ran during Play Mode after the WebGL build.

## Screenshots

- [Stream rising with its trail](img/2026-12-24-visuals1-stream-rise-trail.png): Jim's Blue stream rising with its trail into the EastForward node, which glows blue with the waiting packets. The waiting group (scale 1.83, several transfers) is next to single discs (0.75).
- [Node glow, side view](img/2026-12-24-visuals1-node-glow.png): the EastForward node glowing blue while packets wait, with its halo band.
- [North pole](img/2026-12-24-visuals1-north-halo-sources.png): the glowing Active halo, glowing sources and the grid, with no haze. The orange glow at the pole is the world shader's own soft state marker; it was there before and doesn't bloom.
- [Transfer dropping](img/2026-12-24-visuals1-transfer-drop-trail.png): a Bot8 transfer dropping from North to its device with a green trail.
- **Not captured:**
  - a stream with a trail along an arc between nodes (no multi-node bot stream ran while I could shoot);
  - a node with mixed colors;
  - a halo flash (no fee was taken during the check).

## WebGL

- The build succeeded with 0 errors and 53.5 MB (`client/Builds/Web`).
- It took **1648 s**, against about 250 s before. The first build compiled the URP post-processing and new shader variants for WebGL; later builds should be faster again.
- Bloom works on WebGL with the Mobile URP asset (HDR on, render scale 0.8). The fallback (`bloomOnWebGL = false`, intensities × `noBloomBoost`) exists but is unused.

## Notes

### For the sky pass

- **Background:** the main camera clears to the default **Skybox** (grey/blue gradient). `backgroundColor` (0.19, 0.30, 0.47) is unused. Additive glow reads weakly against the bright sky and strongly against the dark world sphere, so a dark sky will make the streams pop much more.
- **Bloom:** keep the sky's brightest values below the threshold's soft knee (about 0.75 with threshold 1.5), or stars and outlines will bloom. Exceptions are those meant to glow, which should go above 1.5. Bloom values live in `GlowSettings`, and `GlowPostFx` applies them at runtime; the volume profile asset still holds the old values (threshold 1, intensity 0.25) and is overridden at start.
- **Rendering order:** glow objects are transparent-queue, additive, with no depth write. A sky drawn as a skybox stays behind them. A sky made of real spheres must write depth or render before them.

### Other

- **Jim's request for a later prompt:** the mining beam should look more like a transporter, with a particle effect. Not done in this pass (out of scope).
- `minRingBrightness` moved from SpireRegistry to `GlowSettings.haloMinBrightness`. The Active pulse settings stay on SpireRegistry.

## State left behind

- **Running:** SpacetimeDB (task `byylb54sd`).
- **Stopped:** Bot6, Bot8, Bot9, Bot10 and the 8080 server, all started by me.
- **Editor:** open, out of Play Mode, scene saved.
- **New accounts and devices:** Bot8 (device 10), Bot9 (device 11, full), Bot10 (device 12). Tokens `bot8–10.token` are gitignored.
- **Device fill:** the devices of Bot1–9 are full (Bot6's device 8 included). Bot10's device 12 has 900 Red.
- **Not committed:** `.vscode/settings.json`.

## Commits

- `7530c65`: Visuals pass 1: glowing disc streams, trails, node glow (`1f8a591..7530c65 main -> main`).
- This report: in its own commit, next.

# Visuals pass 2: lattice sky, report

Prompt: `.claude/prompts/2026-12-25-visuals-2-sky.md`. Design: `design/visuals-2-sky.md`.

Result: editor check passed, WebGL check passed, pushed. Code commit `a04646d`.

## What changed

The default procedural skybox is gone. The camera now sees a dark shader sky that draws the other lattice worlds at their true positions, over faint procedural stars.

| File | What it does |
|---|---|
| `client/Assets/Scripts/WorldConstants.cs` | Adds `LatticeSpacing = 3000f`, a client-only render constant for the sky and the future hybrid spheres. |
| `client/Assets/Scripts/SkySettings.cs` | ScriptableObject holding every sky tunable (menu SYSTEM/Sky Settings). |
| `client/Assets/Settings/SkySettings.asset` | The one settings instance. **All tunables live here.** |
| `client/Assets/Scripts/SkyModel.cs` | Plain C#. Builds the sorted entry list from world and tunnel rows. |
| `client/Assets/Scripts/LatticeSkyView.cs` | MonoBehaviour. Owns the skybox material instance, rebuilds the model when rows change or the player travels, uploads the arrays. |
| `client/Assets/Shaders/LatticeSky.shader` | `SYSTEM/LatticeSky`, a URP skybox shader. |
| `client/Assets/Materials/LatticeSky.mat` | Template material; the view makes a runtime instance. |
| `client/Assets/Settings/EnvironmentReflection.cubemap` | 16 px RGBAHalf cubemap for environment reflections. SceneBuilder rewrites its faces from the settings. |
| `client/Assets/Editor/SceneBuilder.cs` | Sets the skybox, ambient, reflections and camera background; adds the `Sky` object with `LatticeSkyView`. |
| `client/Assets/Scenes/World.unity` | Rebuilt by SceneBuilder. |

## World and tunnel state found (step 1, read only)

Worlds: 1 Genesis (0,0,0); 2 (0,1,0); 3 (−1,0,0); 4 (0,0,−1); 5 (0,−1,0); 6 (0,0,1); 7 (1,0,0); 8 (0,2,0).

Tunnels with charge:

- Genesis: all six cardinal tunnels Active at 100, linked: North→2, South→5, East→7, West→3, Forward→6, Back→4.
- Each neighbor's opposite tunnel is Active at 100 and linked back to Genesis (spires 28, 55, 83, 105, 136, 160).
- World 2's North (spire 27) is Active and linked to World 8 (0,2,0); World 8's South (184) links back to 2.
- World 6's Forward tunnel (tunnel 135, Blue) is **Charging at 29.6**, not linked. It's the only charging tunnel, so it was the only potential slot available: (0,0,2) as seen from World 6.
- All edge and vertex tunnels are Inactive at 0.

## Lighting: what was lit and how it's handled now

**Before:**

- Ambient mode was Skybox, from the Default-Skybox (Procedural). Reflections came from the same skybox.
- Lit (URP Lit) materials: LocalPlayer, RemotePlayer, StorageDevice, the World fallback, and the default URP Lit material on the DistributionSphere and WorldCircuit prefabs.
- Unlit, so unaffected: WorldSphereEnergy (custom, no SH), MiningBeam (URP Unlit), all glow materials (discs, trails, halos, nodes).
- Camera clear was Skybox with an unused background color (0.19, 0.30, 0.47).

Measured ambient probe before (linear): up (0.139, 0.218, 0.376), forward (0.188, 0.235, 0.308), right (0.202, 0.257, 0.349), down (0.151, 0.136, 0.121).

**Now:**

- Ambient is **Trilight**, colors from `SkySettings` (sky, equator, ground) set to the measured probe values. `RenderSettings` trilight colors are sRGB, so SceneBuilder applies them as `.gamma`. The first try without that was far too dark (SH up 0.024, 0.044, 0.104).
- Resulting probe: up (0.165, 0.231, 0.355), side (0.184, 0.230, 0.311), down (0.171, 0.186, 0.216). Close to before; down is slightly bluer.
- Reflections are **Custom**, from `EnvironmentReflection.cubemap` (+Y sky color, −Y ground, sides equator), intensity 1.
- Camera background color = the sky base color.

Jim confirmed lit objects look as before.

## How entries are built and uploaded

`SkyModel.Build(current, currentWorldId, worlds, tunnels, settings)`:

1. Each Active tunnel on the current world marks its `ConnectedWorldId` as linked, in the tunnel's direction color.
2. Every existing world with lattice distance 0 < k ≤ `maxLatticeDistance` (3) becomes an entry: Linked or Unlinked. k is the Chebyshev distance.
3. Each tunnel that is Charging, or Inactive with charge > 0, gives a Potential entry at slot = current coords + direction signs, unless a world already exists there. Charge fraction = charge / 100. Only cardinal slots appear today, but the rule covers any direction.
4. Entries are sorted by render distance and capped at `maxEntries` (64).
5. Renderer = Geometry if k ≤ `geometryMaxDistance` (0 for now), else Sky.

Render position P = (V − W) × `LatticeSpacing`. The model reuses its lists, so a rebuild allocates nothing per frame.

`LatticeSkyView`:

- Marks the model dirty on World insert, Tunnel insert and update, subscription ready, and `CurrentWorld.WorldChanged`.
- In `LateUpdate`, rebuilds if dirty, then writes the Sky entries into two `float4[64]` arrays: `_EntryPos` (xyz, state code 0 linked / 1 unlinked / 2 potential) and `_EntryColor` (rgb × 1/k, charge), plus `_EntryCount`. Geometry entries are skipped.
- Sets the arrays on the material **every frame**. A shader reimport during Play Mode dropped them once and the worlds vanished; setting them each frame costs two small array uploads.

Shader, per entry (nearest first):

- Direction and angular radius asin(R / |P − C|), with R = 300 and C = `_WorldSpaceCameraPos`. That's the true parallax.
- Linked: bright ring plus a soft inner glow.
- Unlinked: dim neutral ring.
- Potential: faint dashed ring plus a solid arc for the charge. The arc starts at the projection of world up (forward when the slot is near the poles), so it doesn't spin with the camera.
- An existing world's disc hides farther entries and the stars behind it. This was needed: World (0,2,0) drew inside the nearer North disc.
- Ring width has a minimum in pixels (`fwidth`), so far rings don't shimmer.
- Optional `backgroundCubemap` replaces the procedural stars when set (none is set).

The planet hides worlds below the horizon by depth, since the sky draws behind everything.

## Tuned values

Changed from my first defaults after the first look (stars were too dense and too bright):

- `starProbability` 0.12 → **0.03**
- `starBrightness` 0.55 → **0.35**

All others are the first defaults:

| Group | Values |
|---|---|
| Entries | maxLatticeDistance 3, maxEntries 64, geometryMaxDistance 0 |
| Background | baseColor (0.006, 0.008, 0.02), cubemapIntensity 1 |
| Stars | starDensity 140, starSize 0.1 |
| Rings | ringWidth 0.035, ringMinPixels 1.2, discOcclusion 1 |
| Linked | linkedIntensity 3, linkedGlowIntensity 0.3, linkedGlowFalloff 3 |
| Unlinked | unlinkedColor (0.7, 0.75, 0.85), unlinkedIntensity 0.35 |
| Potential | potentialDashIntensity 0.22, potentialArcIntensity 0.6, dashCount 24 |

Bloom rule: only linked outlines go above the bloom threshold (1.5). Stars, unlinked and potential rings stay below about 0.75.

## Frame time

Editor, 30 s, on World (0,0,1), **no bot streams running**, editor focused: 17,950 frames, average **1.67 ms**, median 1.58, p95 2.32, max 13.9 (about 598 fps).

Pass 1 was 1.76 ms with two bot streams running, so the runs aren't directly comparable. The sky adds no visible cost.

## What Jim confirmed

- Dark sky, faint stars; the worlds render in their true directions, linked ones bright in the tunnel color.
- Travel Genesis → World (0,0,1) (15:12:56), back (15:14:56) and out again: the sky rebuilt each time, with Genesis as a blue linked ring in the opposite direction.
- Walking shifts the neighbors slightly, with no popping.
- Linked rings bloom; stars and grey rings don't.
- Lit objects look as before.

The potential ring was checked from screenshots: the dashed blue ring for (0,0,2) with a solid arc about 30 % round, matching the charge of 29.6. **The charging arc was not watched growing live:** nobody pressed C, and no data was edited to stage it.

## WebGL

Built via MCP in 277.5 s, 53.6 MB, 0 errors, 0 warnings, no shader errors in `Editor.log`. Jim checked it in Chrome: works. The uniform arrays are fine on WebGL 2 (128 vectors, under its 224 limit).

## Screenshots

- [Linked neighbor near the horizon](img/2026-12-25-sky-linked-horizon.png): Genesis, green North link low toward the pole.
- [Potential ring with a partial arc](img/2026-12-25-sky-potential-arc.png): World (0,0,1), dashed blue slot (0,0,2) with a 30 % arc.
- [After travel](img/2026-12-25-sky-after-travel.png): World (0,0,1), Genesis blue and linked overhead, other worlds as grey rings.
- [Player view on Genesis](img/2026-12-25-sky-genesis-player-view.png): blue Forward link overhead, a red world on the horizon.

## Notes for the hybrid pass

- **Far plane.** The camera's far plane is 3000. A geometry sphere at one lattice step needs about 3S + R for k = 3 (9300), or S + R for adjacent only (3300). Raise it before moving entries to geometry.
- **Depth.** On WebGL there's no reversed Z, so a near plane of 0.3 with a far plane near 10,000 will z-fight on far spheres. Options: draw neighbor spheres with a second camera (own near/far) layered before the main one, or keep only adjacent worlds as geometry.
- **Moving entries to geometry.** Raise `geometryMaxDistance` in `SkySettings` (1 covers all 26 adjacent slots). `SkyModel` already marks those entries `Renderer = Geometry`, and `LatticeSkyView` already skips them, so the shader stops drawing them without code changes. Geometry entries share `Position` with the sky, so the handover is seamless if the sphere uses the same R and spacing. A geometry view needs to subscribe to `SkyModel` entries (the `Model` property is public for that).
- **Still open:** how edge and vertex tunnels name their slots. Today only cardinal tunnels activate, so only cardinal slots appear.

## Errors fixed

- Trilight too dark: colors applied as `.gamma`.
- Stars too dense and too bright: retuned (above).
- A farther world drawn inside a nearer disc: nearest-first occlusion.
- Worlds vanished after a shader reimport in Play Mode: arrays set every frame.
- An apparent "no rebuild after travel" was a false alarm: Jim had already traveled back.

Console: no errors from our code. One Unity AI Toolkit "Token refresh failed" error (Unity account) and the old VS UDP port warning.

## State left behind

- SpacetimeDB still running (task `byylb54sd`). No world data edited; no bots running; no new accounts.
- 8080 static server stopped. `client/Builds/Web` holds the pass 2 build (ignored by git).
- Editor open on `World`, Play Mode stopped.
- `.vscode/settings.json` still modified and not staged.
- `superstringman` is on World (0,0,1).

## Commits

```
a04646d Visuals pass 2: lattice sky
   034ca4b..a04646d  main -> main
```

The report is in the next commit.

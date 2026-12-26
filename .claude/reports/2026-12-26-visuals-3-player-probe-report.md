# Visuals pass 3: player probe, QAI look, discs, orbital storage — report

Date: 2026-12-26
Prompt: `.claude/prompts/2026-12-26-visuals-3-player-probe.md`. Design: `design/visuals-3-player-probe.md`.

## Summary

- **Checks:** all pass. Jim checked in the editor and in WebGL; the disc opacity stays at 0.7, Jim's choice.
- **Wiped:** no. `bot_account` became public by automatic migration.
- **WebGL:** the first build had two bugs, fixed in the second (see "WebGL").

## Server

**`bot_account` public:** `#[spacetimedb::table(accessor = bot_account, public)]`. The publish showed "Database Migration Plan ▸ Changed access for table bot_account (private → public)" with no wipe: 11 registrations and 12 players kept. Bindings regenerated (`Tables/BotAccount.g.cs` in both copies).

**Starting crystal:**
- `mining_rules::starting_crystal` and `STARTING_CRYSTALS` accept Red, Green and Blue only.
- `choose_starting_crystal` checks the color **before** "already have a crystal" (input before state), so any account can check the rule.
- Live: Bot5 (holding Green) with `--TestCrystalChecks --CrystalColor=Yellow` logged:
  - `CrystalColor 'Yellow' refused: a starting crystal must be Red, Green or Blue; using Green.`
  - `choose_starting_crystal(Yellow) failed: Frequency 1.0471976 is not a starting color (Red, Green or Blue)`
- Existing crystals of other colors are left alone.

**Fee margin (M1a final report, note 1):** the pure function `transfer_rules::margin_rates(active, first, later)` counts **every Active link** on the route before the target, also one at 100 now. `send_from_storage` uses it.

**Host tests:** 65 pass. New:
- `starting_crystals_are_the_primaries`
- `margin_counts_every_active_link`: the M1a final case now sends more than 424 for a need of 415.

## Bots

- `--CrystalColor` accepts Red, Green or Blue only. Another value is refused with a log line and the name default is used (`BotConfig.DefaultCrystalColor`, `StartingColors`).
- `--TestCrystalChecks` asks for Yellow (must fail), also when the bot already has a crystal.
- `CLAUDE.md` updated.

## Client

### The probe

`Prefabs/PlayerProbe.prefab`, built by `ProbeAssets.BuildProbePrefab` from `SceneBuilder`:

```text
PlayerProbe (PlayerProbeView; pivot = the player row's position, 1 above the surface)
├─ Core (lowered so its center is coreHeight above the surface; scaled to coreDiameter)
│  ├─ Solid   unit sphere, ProbeSolid (URP Unlit, opaque, writes depth): crystal color × intensity
│  ├─ Glow    unit sphere × glowShellScale, ProbeGlow (SYSTEM/GlowAdditive, facing falloff)
│  └─ Visor   60° tube arc on the front (Meshes/ProbeVisor.asset), ProbeVisor (glow)
├─ Satellite 0..5   unit spheres, ProbeSolid; players use 0–2 (R, G, B), QAI all six
└─ Nameplate        TextMesh on SYSTEM/TextWorld (depth-tested), billboard, fades 45–60
```

**Orbits:**
- Players: R around local right, G around local up, B around local forward, 120° apart.
- QAI: six base colors on two rings tilted ±35°.
- Satellites trail the motion by `lagPerSpeed` × the local velocity.

**States** (eased over `stateEase`):
- Idle: 4 s orbit; core 0.9 and glow 0.5, below bloom.
- Walking: the period divides by 1 + speed × 0.25.
- Mining: 0.8 s orbit; core 2.6 and glow 1.6, above the 1.5 threshold.
- QAI: core cycles the hue wheel every 20 s at 1.8 (always above bloom); 1.3× size.

**Send pulse:** a network transfer of a player's own stream inserts → `Pulse(color)` → the satellites flash for 0.4 s.

**Nameplate:** none for the local player; test spawns get `  [test]`.

**Tunables:** `Assets/Settings/ProbeSettings.asset` (`ProbeSettings`): sizes, periods, intensities, QAI, nameplate. All at their defaults; Jim changed none.

**How the inputs reach the view** (`PlayerRegistry.Update`, each frame for each active probe):

| Input | Source |
|---|---|
| Kind | `bot_account` row (`Qai` → QAI, `TestSpawn` → test spawn, none → player); the client now subscribes to `bot_account` |
| Crystal | the first `Crystal` row of the owner |
| Mining | a `MiningSession` row with that miner |
| Speed | measured by the view from its own transform's motion. That works for the local player (`LocalPlayerController`) and remote ones (`RemotePlayerView` smoothing) alike. |

`CapsuleOf` became `AvatarOf` everywhere: flights, HUD, mining controller, travel. The new `BeamOrigin` gives the front of the core, where `MiningBeams` starts the beam.

### Discs

`SYSTEM/DiscBody` (new) has two passes on one renderer:
1. **Body** (`SRPDefaultUnlit`): vertex-colored, `Blend SrcAlpha OneMinusSrcAlpha`, no depth write; alpha = vertex alpha × `_DiscBodyOpacity` × `_Fade`; color × `_DiscBodyBrightness`.
2. **Glow** (`UniversalForward`): the visuals pass 1 additive glow, unchanged, drawn over the body, so the white-hot core stays bright and blooms (the look of `design/img/disc-glow-reference-*.png`).

More:
- Fades work by `_Fade`, as before; nothing else changed.
- Trails are unchanged (still `GlowAdditive`).
- Used by sources, flights and transfers: `WavePacketDisc.mat` switched shader.
- **Tunables** (`GlowSettings`): `discBodyOpacity` **0.7** (Jim: "0.7 opacity is fine") and `discBodyBrightness` 0.6. `GlowPostFx` sets them as shader globals every frame, so they're live-tunable.
- No sort flicker between overlapping discs was seen.

### Storage orbital

**Mesh:** `ProbeAssets.GetOrbitalMesh(l, m, r0, s, resolution)` builds r(θ, φ) = r0 + s·|Y_l^m(θ, φ)|:
- Real, orthonormal spherical harmonics (associated Legendre recursion).
- θ is measured from local up.
- Two submeshes: Y ≥ 0 and Y < 0.
- Saved as `Meshes/Orbital_l2_m0.asset`.
- Storage uses l = 2, m = 0, r0 = 0.15, s = 2.14, resolution 64, which gives 1.65 × 3.0 × 1.65 (two lobes along the surface normal and a waist ring). Menu: SYSTEM/Generate Orbital Mesh.

**Prefab:** `Prefabs/StorageOrbital.prefab` holds a Body (two submeshes, both on `StorageOrbital.mat`, `SYSTEM/DiscBody`) and a Label (`TextWorld`).

**`StorageRegistry`:**
- The device stands on the surface (center 0.5 above the device position, so the lower lobe touches the ground).
- The lobes take the color with the most packets, the ring the second color (else the same).
- Glow goes from `storageGlowEmpty` 0.15 to `storageGlowFull` 1.7 with fill (the fullest color / 1000; full is just above bloom).
- Reserved packets add a pulse (+0.35, 1.6 s).
- The owner label shows name and landed total (`+reserved`), depth-tested, fading 45–60.
- Tunables live in `GlowSettings`.

**Labels hidden by the planet:** `SYSTEM/TextWorld` (new) is like `GUI/Text Shader` but uses `ZTest LEqual` and no depth write. Nameplates and device labels use it; the per-registry material instance takes the font atlas at runtime. Jim confirmed labels disappear over the horizon.

### Panels and cursor (1c)

**`LocalPlayerController.RequestLock()`:**
- Allows the lock, locks and hides the cursor.
- Ignores Esc in the same frame, so Esc can close a panel without unlocking again.
- On WebGL, arms `SystemRequestPointerLockOnNextInput` (jslib): a one-shot `keyup` or `mouseup` listener that calls `canvas.requestPointerLock()`, since browsers require a user gesture.

**Which panel locks when:**
- **Charge menu:** **C** or **V** toggles it (same key closes it); Esc closes it; closing calls `RequestLock`.
- **Crystal panel:** holds the cursor free every frame while shown, and calls `RequestLock` when it closes (crystal chosen).
- **Join panel:** calls `RequestLock` when it closes, **only if the player already has a crystal**. Otherwise the crystal panel opens next and keeps the cursor.

**While a panel holds the cursor:** `SystemCancelPointerLock` drops a pending request and releases the pointer lock.

### Inventory line (1d)

`total / 300   +N arriving   N sending`:
- **arriving** = the player's `PacketFlight` packets in the air.
- **sending** = the outbound stream's remainder plus the player's network transfers from the inventory: storage sends and own charges, not a device's sends.
- `reserved_packets` is no longer shown.
- The storage line's "in transit" (device reservations) is unchanged; it doesn't mix the two.

### Crystal panel (1b)

Three buttons: Red, Green, Blue (checked in the scene: `Red Button`, `Green Button`, `Blue Button`).

## Checks with Jim (editor)

| Check | Result |
|---|---|
| His probe: idle, walking, mining | pass. Green core, R/G/B satellites, visor; beam from the front while mining. Jim: "everything works". |
| A roster bot's probe | pass. Bot2's red probe, nameplate `Bot2  [test]`, mining beam from its front (`img/2026-12-26-probe-mining.png`, `-remote-spawn.png`). |
| QAI (running with `--Keeper`) | pass. Six satellites, hue-cycling core, always glowing, "QAI" nameplate (`-qai.png`, and Jim's screenshot with QAI in yellow). |
| Bloom rule | pass. Idle probes don't bloom; mining cores and QAI do. |
| Discs | pass. More solid while overlaps still blend; opacity 0.7 kept (`-discs.png`: a source disc with a Blue mining flight over it). |
| Inventory line | pass. `+N arriving` while mining, `N sending` while storing. |
| Labels beyond the horizon | pass. Hidden by the planet. |
| C toggle and re-lock | pass. |
| Crystal panel and server refusal | pass. Three buttons in the scene; Yellow refused live by the server (Bot5). |
| Storage orbitals | pass. Empty grey, partly full and nearly full orbitals all in view (`-storage.png`; the bots' devices at 104–482 Green and 600 Red). |

Screenshots in `.claude/reports/img/`: `2026-12-26-probe-local.png`, `-remote-spawn.png`, `-qai.png`, `-mining.png`, `-discs.png`, `-storage.png`. The remote, QAI and mining shots are taken from the main camera's side so the nameplates read correctly.

## WebGL

1. **Build 1** (279 s, 53.9 MB, 0 errors). Jim found two bugs:
   - **The crystal buttons didn't respond.** After joining, the join panel locked the cursor and my WebGL listener grabbed pointer lock on the first mouse release, so clicks never reached the buttons. The editor run didn't show it (that account already had a crystal).
   - **Esc left fullscreen.** The browser binds Esc to "exit fullscreen".
2. **Fixes:**
   - The join panel locks only if a crystal exists; the crystal panel holds the cursor every frame; the controller cancels pending requests and exits pointer lock while a panel holds the cursor.
   - `SystemInstallFullscreenKeyboardLock`: while fullscreen, `navigator.keyboard.lock(["Escape"])` keeps a short Esc for the game. Leaving fullscreen takes a long Esc press (Chrome).
3. **Build 2** (140 s, 53.9 MB, 0 errors). Jim: "works now, both fixed". The disc shader renders in WebGL (no magenta).

## Notes

1. **The local probe's visor** faces away from the default camera (you see the back of your own probe). That's correct, but the visor shows best on other players.
2. **WebGL re-lock** needs one key or mouse release after a panel closes (a browser rule). Closing with the panel's key does that by itself.
3. **Unused materials:** `LocalPlayer.mat`, `RemotePlayer.mat` and `StorageDevice.mat` are no longer used; left in place.
4. **Send pulse** is in (cheap): satellites flash in the stream's colors when a batch of the player's own stream leaves.

## State left behind

- **SpacetimeDB:** running (task `bil0iy0rx`). Local; `bot_account` public with 11 rows; no wipe.
- **Bots:** only **QAI** running with `--Keeper=true` (task `bnw36nefn`). Bot1–Bot3 stopped.
- **Unity:** Play Mode stopped; scene rebuilt by `SceneBuilder`; console 0 errors. WebGL build in `client/Builds/Web` (not served).
- **Git:**
  - `.vscode/settings.json` still modified, not committed.
  - Left staged, not on this prompt's list: the architect's edits to `.claude/prompts/2026-12-26-m2-cloud-test.md`, `design/m2-cloud-test.md` and `design/plan.md`.

## Commits

- Code: `891ada6` "Visuals pass 3: player probe, QAI look, discs, orbital storage". Push: `60fc44d..891ada6  main -> main`.
- Report: this file, in its own commit.

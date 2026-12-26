# Visuals pass 3: the player probe, discs and storage — design

Date: 2026-12-26. Status: Jim chose option A (abstract probe) and a distinct QAI that "glows all the colors"; the rest are defaults he may change.
Plan: `design/plan.md` ("Before M2: player model").

## Today

Players are Unity primitive capsules built in code (`PlayerRegistry.CreateCapsule`); pivot at the capsule center, at radius 301 (1 above the surface). Other scripts find a player through `PlayerRegistry.CapsuleOf` (mining beams, flights, inventory HUD, mining controller). No nameplates. The old game's player (tag `pre-upgrade-baseline`, `PlayerPrefab.prefab`) was a sphere with three small red, green and blue spheres and a nameplate.

## The probe

A glowing core with three satellites, one per axis color, in the Tron and glowing-disc style of visuals pass 1.

| Part | Look | Default size |
|---|---|---|
| Core | A sphere hovering at the player's position, raised so its bottom clears the surface. Color = the player's crystal color. Solid emissive inner sphere (writes depth) plus an additive glow shell, so satellites behind it are hidden. | Diameter 1.0, center 0.6 above the pivot surface point |
| Satellites | Three small spheres, R, G and B, each orbiting the core around its own axis in the player's local frame: R around local right, G around local up, B around local forward. Reads like a gyroscope; ties to the axis colors (+R, +G, +B). | Diameter 0.25, orbit radius 0.85 |
| Front | A small bright visor arc on the front of the core, so facing is clear from behind and from other players. | Arc about 60°, thin |
| Nameplate | Name above the probe, faces the camera, fades out beyond about 60 units; none for the local player. Text through whatever text path Unity 6 already has (TextMesh Pro in uGUI, or UI Toolkit world space); no new package. | About 1.6 above the core |

States (all eased, no snapping):

| State | How it shows |
|---|---|
| Idle | Slow orbits (period about 4 s); core at normal glow (below bloom). |
| Walking | Orbits speed up with speed; satellites lag slightly behind the motion. |
| Mining | Core brightens above the bloom threshold; the crystal satellite moves out between the probe and the source and the beam runs from it (see below); the other satellites spin faster. |
| Sending or charging | Satellites flash briefly in the colors leaving (one pulse per stream pulse). Optional if cheap. |

Remote players: speed from position changes (already smoothed in `RemotePlayerView`); mining from `MiningSession` rows; crystal from `Crystal` rows.

## QAI

"Glows all the colors" (Jim). Defaults:
- **Six satellites,** one per base color (R, Y, G, C, B, M), on two tilted rings of three.
- **Core cycles through the hue wheel** slowly (period about 20 s) and sits a little above the bloom threshold, so QAI always glows.
- Core 1.3 times a player's. Nameplate "QAI" in white.

**Spawns** (test only): the normal probe, with a small "test" tag after the name.

## How the client knows who is QAI

`bot_account` is private today, so the client can't tell. Make it **public**: it holds only bot identities and kinds, nothing secret. If 2.19 can't change a table's visibility by automatic migration, wipe the local database (development data may be wiped); M2 starts fresh anyway. (Alternative if visibility can't change and a wipe is unwanted: a new public table mirroring it.)

## Code shape

- A `PlayerProbe` prefab with a `PlayerProbeView` component taking: kind (Player, Qai, TestSpawn), crystal frequency, speed, mining, and the stream pulse event. All tunables (sizes, periods, intensities) on the component or a `ProbeSettings` asset, like `GlowSettings`.
- `PlayerRegistry` instantiates the prefab instead of the capsule; `CapsuleOf` becomes `AvatarOf` (all callers updated); the mining beam origin comes from the probe's front point.
- Reuse the glow shader and bloom settings from visuals pass 1; the solid inner core uses a simple emissive material.
- Swappable art: the prefab is the one place the look lives; a Blender or Asset Store model can replace it later.

## The crystal is a satellite (Jim, 2026-12-26)

The mining crystal looks like one of the probe's orbitals: the satellite of the crystal's color (starting crystals are R, G or B, so it's always one of the three) **is** the crystal. It's drawn a little larger than the others and faceted (an octahedron), so it reads as the crystal.

- **Mining:** the crystal leaves its orbit and moves onto the line from the probe's core to the source being mined, a fixed distance from the core (default 2.5 units), and holds that place as the player moves: it stays between the player and the source, eased so it doesn't jitter. The **mining beam runs from the crystal to the source** (no longer from the probe). A faint tether from the core to the crystal is optional; try it and keep it only if it reads well.
- **Stop mining:** the crystal eases back into its orbit.
- **Remote players:** same, from their `MiningSession` rows.
- **Later, several crystals:** each crystal is a satellite; the one mining leaves orbit.
- **QAI:** its crystal (Green today) is the green one of its six satellites and does the same.

## Solid discs (Jim, 2026-12-26)

The wave packet discs feel too translucent, "a bit ephemeral". Cause: since visuals pass 1 they use only the additive glow shader (`SYSTEM/GlowAdditive`: `Blend One One`, no depth write), so the world shows through them and overlapping discs just add up. Trails are fine as they are.

Fix (Jim: more opaque, but not fully, because the color blending where parts of one packet sit in front of others is worth keeping): each disc gets a **semi-opaque body** under the existing additive glow.

- **Reference look (Jim, 2026-12-26):** `design/img/disc-glow-reference-1.png` and `-2.png`. The **internal glow** is exactly the effect wanted: a bright, near-white hot core inside a translucent colored disc, with the outer rings and other packets blending where they overlap. The body must not cover or dull that core; it only makes the outer disc less see-through.
- **Body:** unlit, vertex-colored per ring, **alpha-blended** (`Blend SrcAlpha OneMinusSrcAlpha`), no depth write, opacity a tunable (default 0.7). It hides most of the world behind the disc, while overlapping rings and packets still mix.
- **Glow:** the existing additive layer on top, for bloom.
- **Fades:** the pass 1 fade-in and fade-out work by alpha again (no scale-down needed).
- **Sorting:** transparent objects sort by distance per object; rings within one disc share a mesh, so their order is the mesh's. If overlapping discs flicker in order, report it and try sorting groups by camera distance.
- Applies to sources, mining flights and transfers. Trails unchanged. Opacity, body brightness and glow intensity are tunables in `GlowSettings`.
- Needs a small alpha-blended vertex-color shader (or an existing URP one if it supports vertex colors and HDR), so the **WebGL check is needed** for this pass.

## Storage device: an orbital (Jim, 2026-12-26)

Today a storage device is a primitive cylinder with one main color and a text label (`StorageRegistry`). Jim doesn't want to launch the test with it.

**Shape language (direction for all world devices, not only storage):** devices are shaped like **quantum orbitals**, the angular part of hydrogen wave functions. A surface whose distance from the center in each direction is the magnitude of a real spherical harmonic:

$$
r(\theta, \varphi) = r_0 + s\,\lvert Y_\ell^m(\theta, \varphi) \rvert
$$

where $r$ is the surface's distance from the device center, $\theta$ the angle from the device's up axis (the surface normal), $\varphi$ the angle around it, $Y_\ell^m$ the real spherical harmonic of order $\ell$ and index $m$, $r_0$ a small base radius so the shape stays closed, and $s$ the lobe scale.

- The order $\ell$ can later encode a device's **tier**: higher-order devices have more lobes. That ties construction and progression to what you can see. Radial nodes (the full hydrogen $\psi_{n\ell m}$, nested shells) can come later for upgrades; they need an isosurface mesh, so not now.
- **Storage now:** $\ell = 2$, $m = 0$ (the $d_{z^2}$ shape: two lobes along the up axis and a ring around the waist), standing on the surface along its normal, about 3 units tall.
- **Fill and colors:** the two lobes and the ring share the semi-opaque body material of the discs. The stored colors tint the surface (top colors by share; the ring shows the second color if there is one); brightness grows with the fill fraction; a full device sits just above the bloom threshold. Reserved (incoming) packets show as a faint pulse.
- **Owner label** like the probe's nameplate (fades with distance), replacing the text mesh.
- **Mesh:** generated by an editor script from the formula (like the high-res sphere generator), saved as a mesh asset, parameterized by $\ell$, $m$, $r_0$, $s$ and resolution. MATLAB stays the place to explore shapes; any shape Jim likes there can be reproduced from its $(\ell, m)$ or exported as OBJ.
- Swappable: the device prefab is the only place the look lives.

## Starting crystal (Jim, 2026-12-26)

At character creation a player picks only a primary: Red, Green or Blue. The secondaries (Yellow, Cyan, Magenta) come later through mixing or construction. Server: `choose_starting_crystal` refuses anything else; client: the crystal panel shows three choices.

## Acceptance check

1. Mining: the crystal satellite moves out between Jim's probe and the source, holds that line while he walks around the source, the beam runs from the crystal to the source, and it returns to orbit when mining stops.
1b. Editor: Jim sees his probe from the camera (core in his crystal color, satellites orbiting, visor shows facing), walks (orbits speed up), mines (core brightens, beam from the front).
2. Remote players: a roster bot's probe walks and mines with the right color and a nameplate; a spawn shows "test".
3. QAI: six satellites, the hue-cycling core, always glowing, "QAI" nameplate.
4. Bloom rule holds: idle probes don't bloom, mining cores and QAI do.
5. Storage devices are $d_{z^2}$ orbitals standing on the surface, tinted by their stored colors and brighter as they fill, with an owner label.
6. Discs read as more solid (the world mostly hidden behind them) while overlapping packets still blend colors; they still glow and bloom; trails unchanged. Jim tunes the opacity by eye.
7. WebGL check: needed (the solid disc shader).

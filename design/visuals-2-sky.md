# Visuals pass 2: the sky — design

Date: 2026-12-25. Status: settled 2026-12-25.

Goal (Jim): a dark sky that makes the glowing streams stand out, showing the other worlds of the lattice in their true directions, with their state. Built so a later **hybrid pass** can draw nearby worlds as real low-detail spheres without rework. Eventually the hybrid covers all **26 adjacent slots** (Jim).

Client only: no server, schema or binding change.

## Geometry

**Directions.** Every world's local axes match the lattice (North = +Y, East = +X, Forward = +Z), and the world sphere sits at the Unity origin unrotated. A world V seen from the current world W has the render-space center

$$
P = (V - W)\,S
$$

where $V$ and $W$ are the integer lattice coordinates and $S$ is the lattice spacing in render units.

**Spacing.** $S = 3000$, a client-only render constant (`WorldConstants.LatticeSpacing`). It sets apparent size: a world at lattice distance $k$ spans

$$
\alpha = 2\arcsin\!\left(\frac{R}{|P - C|}\right)
$$

where $\alpha$ is the angular diameter, $R = 300$ the world radius and $C$ the camera position; $|P - C| \approx kS$. A face neighbor ($k = 1$) spans about 11.5°, an edge slot ($k=\sqrt2$) about 8°, two steps about 5.7°.

**Parallax is real.** The sky shader computes each world's direction and size from the camera position (`_WorldSpaceCameraPos`), not from the world center. The camera sits about 300 units from the center, so the difference is up to about 6° for a face neighbor. Using true positions means a world drawn in the sky and the same world drawn later as a real sphere are in exactly the same place, so the hybrid swap is seamless.

## One model, two renderers

`SkyModel` builds one list of entries from the client cache. Rebuilt on `CurrentWorld.WorldChanged`, World insert, and Tunnel insert/update (cheap: tens of entries).

Each entry:
- lattice offset $V - W$ (integers) and render position $P$;
- kind: `Existing` (a world row) or `Potential` (an empty adjacent slot);
- state: `Linked`, `Unlinked`, `Charging`;
- color (the linking tunnel's direction color for linked and potential; neutral for unlinked);
- charge fraction (potential only);
- **renderer: `Sky` or `Geometry`.**

The renderer is chosen by one rule in settings (`geometryMaxDistance`). In this pass it is 0, so every entry is `Sky`. The hybrid pass sets it to cover the 26 adjacent slots and adds the sphere renderer; the sky shader already skips `Geometry` entries.

### Which entries

- **Existing worlds** within lattice distance 3 (Euclidean on integer offsets), excluding the current world.
- **Potential slots:** adjacent slots with no world row, one per tunnel on the current world that is `Charging`, or `Inactive` with charge > 0. Today only cardinal tunnels activate, so only the 6 cardinal slots appear. The slot for an edge or vertex direction is assumed to be $W + \text{signs}(d)$, the same rule as cardinal (`neighbor_coords`); the server only defines it for cardinal today. **Open:** confirm when edge and vertex activation is designed.
- **Cap:** 64 entries, nearest first. More is not expected for a long time.

### States and look

| State | Look | Bloom |
|---|---|---|
| Linked (a tunnel on the current world is Active with `connected_world_id` = this world) | Bright outline ring in that tunnel's color, soft inner glow | Yes (above the threshold) |
| Existing, not linked to the current world | Dim neutral outline | No |
| Potential | Faint dashed ring in the tunnel's color; a solid arc grows around it with charge (a progress ring) | No |
| Distance | Size from the formula above; brightness × $1/k$ | — |

Values meant to glow go above the bloom threshold (1.5). Everything else stays below the soft knee (about 0.75).

## The sky shader

- A URP skybox material (`RenderSettings.skybox`), drawn behind everything; the world sphere hides worlds below the horizon. Glow objects (additive, no depth write) draw over it.
- Entries passed as two `float4` arrays of 64: (position xyz, state code) and (color rgb, charge). That is 128 uniform vectors, inside the WebGL 2 minimum of 224 fragment uniform vectors. Plus a count.
- Per pixel: loop over the count, angular distance from the view direction to each entry's direction compared with its angular radius; draw the outline, glow or progress arc. Entries flagged `Geometry` are skipped (count them out on the CPU side, or a state code).
- **Background:** near-black blue base. An optional cubemap slot with an intensity, for an Asset Store or Blender skybox later. With no cubemap, cheap procedural stars (hash of the direction on a grid of cells), kept below 0.75 so they don't bloom. Stars are the same from every world.
- All tunables in a `SkySettings` asset (like `GlowSettings`): base color, star density and brightness, ring widths, intensities per state, dash count, distance cutoff, cap, `geometryMaxDistance`.

## Side effects to handle

- **Ambient light.** A dark skybox changes environment lighting if ambient comes from the skybox. Set ambient to a fixed color (or trilight) and environment reflections to none or a fixed cubemap, so lit objects don't go dark. Check what is lit today first.
- **Camera clear.** Keep Skybox clear; the unused `backgroundColor` can be set dark to match.

## For the hybrid pass (not now)

- Real spheres need the camera far plane past about $3S + R$; it is 3000 today, which would clip a face neighbor. Options then: a larger far plane (watch depth precision on WebGL, which has no reversed Z), or a second camera for the far layer. Decide in that pass.
- Beams between linked tunnel rings, crossing transfers along them, and Blender or Asset Store world models build on the same entries.

## Acceptance check

1. Editor: the sky is dark with faint stars; streams and halos stand out more than before.
2. From Genesis, existing worlds appear in their true directions and sizes, linked ones bright in their tunnel's color; looking down, the world sphere hides worlds below the horizon.
3. A charging cardinal tunnel shows a faint potential ring whose arc matches its charge, updating as it charges.
4. Travelling to another world rebuilds the sky: Genesis now appears in the opposite direction, linked.
5. Walking across the surface shifts neighbors slightly (parallax), no popping.
6. Stars and unlinked outlines don't bloom; linked outlines do.
7. Lit objects (players, devices) keep their lighting.
8. **WebGL check required** (new shader with uniform arrays).

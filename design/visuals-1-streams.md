# Visuals pass 1: glowing disc streams — design

Date: 2026-12-24. Status: settled 2026-12-24.

Vision (Jim): glowing, illuminated streams of colorful discs, inspired by the discs in Tron. This pass is client-only: no server or schema change.

Later passes (decided 2026-12-24): **pass 2, the sky** — a dynamic skybox drawn by a shader showing neighbor worlds in their true lattice directions (glowing outlines with state: exists, linked, charging), over a star background; later a hybrid with real low-detail spheres for the 6 direct neighbors. Jim may bring in Blender (now with AI support) and Asset Store assets he already owns at some point; keep materials and meshes swappable.

## Scope

All wave packet discs share one look: sources, mining flights and transfers. Halos and nodes get the same treatment.

## Look

1. **Emissive discs.** The disc material becomes emissive (or additive), colored per ring by the existing per-color vertex colors, with an intensity above 1 so bloom picks it up. One material shared by sources, flights and transfers.
2. **Bloom.** A URP Volume with Bloom on the main camera (threshold just under the disc intensity, so the world sphere and grid don't bloom unless intended). Tone mapping as needed so colors don't wash to white.
3. **Trails.** Each moving transfer disc (and pooled group) leaves a short trail along its path, in its composition's colors, fading over about 1.5 s, so a stream reads as a continuous line, including along the arcs between nodes. Mining flights get a shorter trail. Trails stop while a disc waits at a node.
4. **Size by count.** Disc scale grows with packet count, so a pooled group reads as a bigger packet:

   $$
   s = s_0 \sqrt{\frac{n}{5}}
   $$

   where $s$ is the disc scale, $s_0 = 0.75$ is today's scale for a 5-packet transfer, and $n$ is the packet count. Clamped between $0.5 s_0$ and $3 s_0$. Sources keep their own existing size rule.
5. **Event effects** (short, cheap):
   - **Fee absorbed:** when a transfer's composition shrinks at a node, the halo there flashes in the absorbed color (brightness spike, about 0.5 s). Packets vanishing into a charging tunnel then read as feeding it.
   - **Merge and split:** when a pooled group forms or separates, a quick pulse on the resulting disc(s).
   - **Delivery:** the disc fades out over about 0.3 s at the device instead of popping.
   - **Emission:** the disc fades in at the sender.
6. **Halos.** The halo becomes a glowing band (emissive, tunnel color, brightness from charge as now, Active pulse as now).
7. **Nodes glow with what's in them (Jim).** A node's glow color and brightness come from the packets at that node at that moment: transfers waiting there for their pulse, plus ones passing through in the current instant. Color = additive RGB mix of their colors weighted by packet count (not a hue average, which cancels opposites: Green + Magenta mixes toward white, which reads as "mixed"). Brightness grows with the packet count and eases over about 0.3 s so pulses read as the node filling and emptying. An empty node keeps a faint neutral core.

## Constraints

- One shared disc material; parameters (intensity, trail length, flash time, size clamp) in one place.
- Keep materials and meshes swappable (later Blender or Asset Store art).
- Discs stay flat to the surface (Jim's rule).
- Performance: trails only on moving discs; reuse objects rather than create and destroy per frame.
- **WebGL check required** (new materials and post-processing).

## Acceptance check

1. Editor: streams read as glowing lines of discs along the rise, arcs and drops; pooled groups look bigger; halos flash when a fee is absorbed; deliveries fade; halos glow as bands.
2. The world sphere and grid don't bloom into a haze; colors stay distinct.
3. Frame rate stays comparable to before with two bot streams running (record before and after in the editor).
4. WebGL: the same look in Chrome, no magenta, bloom working (or a documented fallback if WebGL bloom is too costly).

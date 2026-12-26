using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Visuals pass 2: every tunable of the lattice sky in one asset
    /// (Assets/Settings/SkySettings.asset, assigned by SceneBuilder). Read by SkyModel (which
    /// entries), LatticeSkyView (shader values) and SceneBuilder (ambient light). Values only;
    /// the sky material and the optional background cubemap are fields of LatticeSkyView.
    /// Bloom rule: only linked outlines go above the threshold (1.5, GlowSettings); stars,
    /// unlinked and potential rings stay below about 0.75.
    /// </summary>
    [CreateAssetMenu(menuName = "SYSTEM/Sky Settings", fileName = "SkySettings")]
    public sealed class SkySettings : ScriptableObject
    {
        [Header("Entries (SkyModel)")]
        [Tooltip("Existing worlds within this lattice distance (Euclidean on integer offsets) are shown.")]
        public float maxLatticeDistance = 3f;
        [Tooltip("At most this many entries, nearest first. The shader holds 64.")]
        [Range(1, 64)] public int maxEntries = 64;
        [Tooltip("Entries at or within this lattice distance are drawn as real spheres (hybrid pass). " +
                 "0 in this pass: everything is drawn in the sky.")]
        public float geometryMaxDistance = 0f;

        [Header("Background")]
        [Tooltip("Near-black blue base of the sky (linear).")]
        public Color baseColor = new Color(0.006f, 0.008f, 0.02f, 1f);
        [Tooltip("Brightness of the optional background cubemap (LatticeSkyView.backgroundCubemap); " +
                 "used instead of procedural stars when set.")]
        public float cubemapIntensity = 1f;

        [Header("Procedural stars (below 0.75: no bloom)")]
        [Tooltip("Grid cells per unit of direction; higher = more, smaller cells.")]
        public float starDensity = 140f;
        [Tooltip("Share of cells that hold a star.")]
        [Range(0f, 1f)] public float starProbability = 0.03f;
        [Tooltip("Peak brightness of the brightest stars.")]
        [Range(0f, 0.75f)] public float starBrightness = 0.35f;
        [Tooltip("Star radius as a share of a cell.")]
        [Range(0.01f, 0.4f)] public float starSize = 0.1f;

        [Header("Rings")]
        [Tooltip("Ring half-width as a share of the world's angular radius.")]
        public float ringWidth = 0.035f;
        [Tooltip("Minimum ring half-width in screen pixels, so far worlds stay visible.")]
        public float ringMinPixels = 1.2f;
        [Tooltip("Stars are hidden inside world discs (worlds are bodies). 0..1.")]
        [Range(0f, 1f)] public float discOcclusion = 1f;

        [Header("Linked (blooms)")]
        [Tooltip("Outline brightness × tunnel color; above the bloom threshold.")]
        public float linkedIntensity = 3f;
        [Tooltip("Soft inner glow brightness at the rim (below the knee).")]
        public float linkedGlowIntensity = 0.3f;
        [Tooltip("Inner glow falloff exponent (higher = thinner glow near the rim).")]
        public float linkedGlowFalloff = 3f;

        [Header("Existing, not linked (no bloom)")]
        public Color unlinkedColor = new Color(0.7f, 0.75f, 0.85f, 1f);
        [Range(0f, 0.75f)] public float unlinkedIntensity = 0.35f;

        [Header("Potential slot (no bloom)")]
        [Tooltip("Brightness of the dashed ring in the tunnel color.")]
        [Range(0f, 0.75f)] public float potentialDashIntensity = 0.22f;
        [Tooltip("Brightness of the solid charge arc.")]
        [Range(0f, 0.75f)] public float potentialArcIntensity = 0.6f;
        [Tooltip("Dashes around the ring.")]
        public float dashCount = 24f;

        [Header("Isolated world (M1a; no bloom: peak below 0.75)")]
        public Color isolatedColor = new Color(1f, 0.45f, 0.05f, 1f);
        [Range(0f, 0.75f)] public float isolatedIntensity = 0.7f;
        [Tooltip("Pulses per second.")]
        public float isolatedPulseHz = 0.8f;

        [Header("Collapsed world (M1a; dead: grey, broken ring, no bloom)")]
        public Color collapsedColor = new Color(0.45f, 0.45f, 0.45f, 1f);
        [Range(0f, 0.75f)] public float collapsedIntensity = 0.3f;

        [Header("Ambient light, linear (SceneBuilder applies them as a trilight; values measured from the old default sky's ambient probe)")]
        public Color ambientSkyColor = new Color(0.139f, 0.218f, 0.376f, 1f);
        public Color ambientEquatorColor = new Color(0.195f, 0.246f, 0.329f, 1f);
        public Color ambientGroundColor = new Color(0.151f, 0.136f, 0.121f, 1f);
    }
}

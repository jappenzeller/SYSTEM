using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Visuals pass 1: every tunable of the glowing disc streams in one asset
    /// (Assets/Settings/GlowSettings.asset, assigned by SceneBuilder). Read by the registries
    /// that draw discs, trails, halos and nodes, and by GlowPostFx for bloom. Values only; the
    /// materials and meshes stay serialized fields of the registries, so art can be swapped.
    /// </summary>
    [CreateAssetMenu(menuName = "SYSTEM/Glow Settings", fileName = "GlowSettings")]
    public sealed class GlowSettings : ScriptableObject
    {
        [Header("Disc glow (sources, flights, transfers)")]
        [Tooltip("Disc color multiplier; above the bloom threshold so rings glow.")]
        public float discIntensity = 3f;

        [Header("Disc body (visuals pass 3): semi-opaque, under the glow (SYSTEM/DiscBody)")]
        [Tooltip("Body opacity of discs and storage orbitals (0 = glow only, as in pass 1).")]
        [Range(0f, 1f)] public float discBodyOpacity = 0.7f;
        [Tooltip("Body color brightness (keep below the bloom threshold; the glow on top blooms).")]
        [Range(0f, 1.5f)] public float discBodyBrightness = 0.6f;

        [Header("Storage orbital (visuals pass 3): glow by fill, pulse while reserved")]
        [Tooltip("Glow intensity of an empty device (below bloom).")]
        public float storageGlowEmpty = 0.15f;
        [Tooltip("Glow intensity of a full device (just above the bloom threshold).")]
        public float storageGlowFull = 1.7f;
        [Tooltip("Extra glow at the reserved pulse's peak, and its period (s).")]
        public float storageReservedPulse = 0.35f;
        public float storagePulsePeriod = 1.6f;
        [Tooltip("Color of an empty device's body.")]
        public Color storageEmptyColor = new(0.55f, 0.58f, 0.65f, 1f);
        [Tooltip("Device label: fully visible within this distance, gone beyond the end.")]
        public float storageLabelFadeStart = 45f;
        public float storageLabelFadeEnd = 60f;

        [Header("Size by count (transfers and flights): s = s0 · sqrt(n / reference), clamped")]
        [Tooltip("s0: scale of a 5-packet transfer (slice 5b scale).")]
        public float discBaseScale = 0.75f;
        public float referencePackets = 5f;
        [Tooltip("Clamp, as a factor of s0.")]
        public float minScaleFactor = 0.5f;
        public float maxScaleFactor = 3f;

        [Header("Fades (s)")]
        [Tooltip("Fade in at the sender (transfers) or source (flights).")]
        public float fadeInTime = 0.3f;
        [Tooltip("Fade out at delivery, landing or full absorption.")]
        public float fadeOutTime = 0.3f;

        [Header("Trails")]
        [Tooltip("Lifetime of a moving transfer disc's trail (s).")]
        public float transferTrailTime = 1.5f;
        [Tooltip("Lifetime of a mining flight's trail (s).")]
        public float flightTrailTime = 0.5f;
        [Tooltip("Trail width at the disc, as a factor of the disc scale.")]
        public float trailWidthFactor = 0.6f;
        public float trailIntensity = 2f;
        public float trailMinVertexDistance = 0.15f;

        [Header("Merge and split pulse")]
        public float pulseTime = 0.35f;
        [Tooltip("Extra scale at the pulse peak.")]
        public float pulseScale = 0.4f;
        [Tooltip("Extra intensity factor at the pulse peak.")]
        public float pulseBrightness = 1f;

        [Header("Halos (tunnel bands)")]
        [Tooltip("Halo color multiplier at full charge; charge 0 gives minBrightness of it.")]
        public float haloIntensity = 2.5f;
        [Range(0f, 1f)] public float haloMinBrightness = 0.25f;
        [Tooltip("Fee flash: duration (s) and peak intensity added in the absorbed color.")]
        public float flashTime = 0.5f;
        public float flashIntensity = 4f;
        [Tooltip("M1a decay cue: an Active link below tuning.keeper_threshold pulses toward this color.")]
        public Color haloWarningColor = new(1f, 0.45f, 0.05f, 1f);
        [Tooltip("Warning pulse period (s).")]
        public float haloWarningPeriod = 0.9f;
        [Tooltip("Share of the halo color replaced by the warning color at the pulse peak.")]
        [Range(0f, 1f)] public float haloWarningAmount = 0.85f;

        [Header("Nodes (glow from the packets in them)")]
        [Tooltip("Easing time constant (s) of node color and brightness.")]
        public float nodeGlowEase = 0.3f;
        [Tooltip("Faint neutral core of an empty node.")]
        public Color nodeCoreColor = new(0.22f, 0.24f, 0.3f, 1f);
        public float nodeIntensity = 1.6f;
        [Tooltip("Brightness = min(max, sqrt(packets / reference)).")]
        public float nodeReferencePackets = 10f;
        public float nodeMaxBrightness = 2.5f;
        [Tooltip("A packet passing through without waiting counts at the node this long (s).")]
        public float nodePassWindow = 0.25f;

        [Header("Bloom (applied to the Global Volume at runtime by GlowPostFx)")]
        public float bloomThreshold = 1.5f;
        public float bloomIntensity = 1f;
        [Range(0f, 1f)] public float bloomScatter = 0.65f;
        [Tooltip("Off: no bloom in WebGL builds; glow intensities are multiplied by noBloomBoost there.")]
        public bool bloomOnWebGL = true;
        public float noBloomBoost = 1.3f;

        /// <summary>Whether bloom runs on this platform.</summary>
        public bool BloomActive => bloomOnWebGL || Application.platform != RuntimePlatform.WebGLPlayer;

        /// <summary>Multiplier for glow intensities (raised where bloom is off).</summary>
        public float IntensityScale => BloomActive ? 1f : noBloomBoost;

        /// <summary>Disc scale for a group of <paramref name="packets"/> packets (design formula, clamped).</summary>
        public float DiscScale(int packets)
        {
            float f = Mathf.Sqrt(Mathf.Max(0, packets) / referencePackets);
            return discBaseScale * Mathf.Clamp(f, minScaleFactor, maxScaleFactor);
        }

        /// <summary>Easing factor for one frame of <paramref name="dt"/> seconds toward a target.</summary>
        public float NodeEase(float dt) => nodeGlowEase <= 0f ? 1f : 1f - Mathf.Exp(-dt / nodeGlowEase);
    }
}

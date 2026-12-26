using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Visuals pass 3: every tunable of the player probe (Assets/Settings/ProbeSettings.asset,
    /// assigned by SceneBuilder; read by PlayerProbeView and PlayerRegistry). Sizes are in world
    /// units; intensities multiply the color (the bloom threshold is GlowSettings.bloomThreshold,
    /// 1.5: idle parts stay below it, mining cores and QAI go above).
    /// </summary>
    [CreateAssetMenu(menuName = "SYSTEM/Probe Settings", fileName = "ProbeSettings")]
    public sealed class ProbeSettings : ScriptableObject
    {
        [Header("Core")]
        public float coreDiameter = 1.0f;
        [Tooltip("Core center above the surface point under the player (the pivot is 1 above the surface).")]
        public float coreHeight = 0.6f;
        [Tooltip("Solid inner sphere brightness when idle (below bloom).")]
        public float coreIdleIntensity = 0.9f;
        [Tooltip("Solid inner sphere brightness while mining (above bloom).")]
        public float coreMiningIntensity = 2.6f;
        [Tooltip("Glow shell diameter as a share of the core.")]
        public float glowShellScale = 1.35f;
        public float glowIdleIntensity = 0.5f;
        public float glowMiningIntensity = 1.6f;
        [Tooltip("Seconds to ease between idle and mining.")]
        public float stateEase = 0.35f;

        [Header("Satellites")]
        public float satelliteDiameter = 0.25f;
        public float orbitRadius = 0.85f;
        [Tooltip("Orbit period when idle (s).")]
        public float idlePeriod = 4f;
        [Tooltip("Orbit period while mining (s).")]
        public float miningPeriod = 0.8f;
        [Tooltip("Orbit speed-up per unit of walking speed (period divides by 1 + speed × this).")]
        public float walkSpeedUp = 0.25f;
        [Tooltip("How far the satellites trail the motion, per unit/s of speed.")]
        public float lagPerSpeed = 0.025f;
        public float satelliteIntensity = 1.1f;
        [Tooltip("Extra brightness of a send pulse (decays over pulseTime).")]
        public float pulseIntensity = 2f;
        public float pulseTime = 0.4f;

        [Header("Visor (front)")]
        [Tooltip("Arc on the front of the core, degrees.")]
        public float visorArcDegrees = 60f;
        public float visorThickness = 0.06f;
        public float visorIntensity = 1.2f;

        [Header("QAI")]
        public float qaiScale = 1.3f;
        [Tooltip("Hue cycle period of the core (s).")]
        public float qaiHuePeriod = 20f;
        [Tooltip("QAI's core sits a little above bloom.")]
        public float qaiCoreIntensity = 1.8f;
        [Tooltip("Tilt of QAI's two satellite rings from the core's equator (degrees).")]
        public float qaiRingTilt = 35f;

        [Header("Nameplate")]
        public float nameplateHeight = 1.6f;
        public float nameplateCharacterSize = 0.05f;
        [Tooltip("Fully visible within this distance from the camera.")]
        public float nameplateFadeStart = 45f;
        [Tooltip("Invisible beyond this distance.")]
        public float nameplateFadeEnd = 60f;
        public Color nameplateColor = Color.white;
        public string testTag = "  [test]";
    }
}

using UnityEngine;

namespace SystemClient
{
    public enum ProbeKind { Player, Qai, TestSpawn }

    /// <summary>
    /// Visuals pass 3: the player probe (prefab Assets/Prefabs/PlayerProbe.prefab, built by
    /// SceneBuilder). A core in the crystal color (a solid unlit inner sphere that writes depth,
    /// plus an additive glow shell), satellites on local-axis orbits (R around local right, G
    /// around local up, B around local forward; QAI: six base colors on two tilted rings), a
    /// visor arc on the front, and a nameplate (not for the local player). States are eased:
    /// idle (slow orbits, below bloom), walking (orbits speed up with speed, satellites trail
    /// the motion), mining (core above bloom, fast orbits). Pulse() flashes the satellites
    /// (a stream pulse leaving). Inputs come from PlayerRegistry: SetIdentity, SetCrystal,
    /// SetMining; speed is measured here from the transform's motion. Tunables: ProbeSettings.
    /// The pivot is the player row's position (1 above the surface); the prefab is the one place
    /// the look lives.
    /// </summary>
    public sealed class PlayerProbeView : MonoBehaviour
    {
        [SerializeField] ProbeSettings settings;
        [SerializeField] Transform core;
        [SerializeField] MeshRenderer coreSolid;
        [SerializeField] MeshRenderer coreGlow;
        [SerializeField] MeshRenderer visor;
        [Tooltip("Six satellites; players use the first three (R, G, B).")]
        [SerializeField] Transform[] satellites = new Transform[6];
        [SerializeField] TextMesh nameplate;
        [Tooltip("SYSTEM/TextWorld material (depth-tested labels); its font texture is set at runtime.")]
        [SerializeField] Material textMaterial;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        MaterialPropertyBlock block;
        MeshRenderer[] satelliteRenderers;
        Material nameplateMaterial;
        Color[] satelliteColors = { Color.red, Color.green, Color.blue };

        ProbeKind kind = ProbeKind.Player;
        bool isLocal;
        string displayName = "";
        Color crystalColor = new(0.8f, 0.8f, 0.8f);
        bool mining;
        float miningBlend;
        float orbitAngle;
        Vector3 lastPosition;
        bool hasLast;
        Vector3 velocity;
        float pulseAt = float.NegativeInfinity;
        Color pulseColor = Color.white;

        public ProbeKind Kind => kind;
        public bool Mining => mining;
        /// <summary>Smoothed speed along the surface (units/s).</summary>
        public float Speed { get; private set; }

        /// <summary>The front of the core: where the mining beam starts.</summary>
        public Vector3 FrontPoint => core.position + transform.forward * (CoreRadius * Scale);

        float CoreRadius => settings.coreDiameter * 0.5f;
        float Scale => kind == ProbeKind.Qai ? settings.qaiScale : 1f;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            satelliteRenderers = new MeshRenderer[satellites.Length];
            for (int i = 0; i < satellites.Length; i++)
                satelliteRenderers[i] = satellites[i] != null ? satellites[i].GetComponent<MeshRenderer>() : null;
            if (nameplate != null && textMaterial != null)
            {
                nameplateMaterial = new Material(textMaterial) { mainTexture = nameplate.font.material.mainTexture };
                nameplate.GetComponent<MeshRenderer>().sharedMaterial = nameplateMaterial;
            }
            ApplySizes();
        }

        void OnDestroy()
        {
            if (nameplateMaterial != null) Destroy(nameplateMaterial);
        }

        public void SetIdentity(string name, ProbeKind probeKind, bool local)
        {
            bool changed = probeKind != kind || name != displayName || local != isLocal;
            kind = probeKind;
            displayName = name;
            isLocal = local;
            if (!changed) return;
            satelliteColors = kind == ProbeKind.Qai
                ? new[] { Color.red, Color.yellow, Color.green, Color.cyan, Color.blue, Color.magenta }
                : new[] { Color.red, Color.green, Color.blue };
            for (int i = 0; i < satellites.Length; i++)
                if (satellites[i] != null) satellites[i].gameObject.SetActive(i < satelliteColors.Length);
            if (nameplate != null)
            {
                nameplate.gameObject.SetActive(!isLocal);
                nameplate.text = kind == ProbeKind.TestSpawn ? name + settings.testTag : name;
            }
            ApplySizes();
        }

        public void SetCrystal(float? frequency) =>
            crystalColor = frequency is float f ? FrequencyInfo.HueColor(f) : new Color(0.8f, 0.8f, 0.8f);

        public void SetMining(bool value) => mining = value;

        /// <summary>A stream pulse left this player: flash the satellites in <paramref name="color"/>.</summary>
        public void Pulse(Color color)
        {
            pulseColor = color;
            pulseAt = Time.time;
        }

        void ApplySizes()
        {
            float s = Scale;
            core.localPosition = Vector3.up * ((settings.coreHeight - 1f) * s);
            core.localScale = Vector3.one * (settings.coreDiameter * s);
            coreGlow.transform.localScale = Vector3.one * settings.glowShellScale;
            for (int i = 0; i < satellites.Length; i++)
                if (satellites[i] != null) satellites[i].localScale = Vector3.one * (settings.satelliteDiameter * s);
            if (nameplate != null)
            {
                nameplate.transform.localPosition = core.localPosition + Vector3.up * settings.nameplateHeight * s;
                nameplate.characterSize = settings.nameplateCharacterSize;
            }
        }

        void Update()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            float now = Time.time;

            // Speed and velocity from the motion (local and remote players alike).
            var p = transform.position;
            if (hasLast)
            {
                var v = (p - lastPosition) / dt;
                velocity = Vector3.Lerp(velocity, v, 1f - Mathf.Exp(-8f * dt));
            }
            lastPosition = p;
            hasLast = true;
            Speed = velocity.magnitude;

            miningBlend = Mathf.MoveTowards(miningBlend, mining ? 1f : 0f, dt / Mathf.Max(0.01f, settings.stateEase));

            float period = Mathf.Lerp(settings.idlePeriod, settings.miningPeriod, miningBlend) / (1f + Speed * settings.walkSpeedUp);
            orbitAngle = (orbitAngle + 360f * dt / Mathf.Max(0.05f, period)) % 360f;

            PlaceSatellites();
            ApplyColors(now);
            UpdateNameplate();
        }

        void PlaceSatellites()
        {
            float r = settings.orbitRadius * Scale;
            var center = core.localPosition;
            // Trail the motion: offset against the local velocity.
            var lag = -transform.InverseTransformDirection(velocity) * settings.lagPerSpeed;
            int n = satelliteColors.Length;
            for (int i = 0; i < n && i < satellites.Length; i++)
            {
                if (satellites[i] == null) continue;
                Vector3 local;
                if (kind == ProbeKind.Qai)
                {
                    // Two rings of three, tilted ± from the equator; alternate rings.
                    int ring = i % 2;
                    float phase = orbitAngle + (i / 2) * 120f + ring * 60f;
                    var tilt = Quaternion.AngleAxis(ring == 0 ? settings.qaiRingTilt : -settings.qaiRingTilt, Vector3.forward);
                    local = tilt * (Quaternion.AngleAxis(phase, Vector3.up) * Vector3.forward * r);
                }
                else
                {
                    // R around local right, G around local up, B around local forward.
                    float phase = orbitAngle + i * 120f;
                    local = i switch
                    {
                        0 => Quaternion.AngleAxis(phase, Vector3.right) * Vector3.up,
                        1 => Quaternion.AngleAxis(phase, Vector3.up) * Vector3.forward,
                        _ => Quaternion.AngleAxis(phase, Vector3.forward) * Vector3.right,
                    } * r;
                }
                satellites[i].localPosition = center + local + lag;
            }
        }

        void ApplyColors(float now)
        {
            Color baseColor;
            float coreIntensity, glowIntensity;
            if (kind == ProbeKind.Qai)
            {
                baseColor = Color.HSVToRGB(Mathf.Repeat(now / Mathf.Max(1f, settings.qaiHuePeriod), 1f), 1f, 1f);
                coreIntensity = Mathf.Lerp(settings.qaiCoreIntensity, settings.coreMiningIntensity, miningBlend);
                glowIntensity = Mathf.Lerp(settings.glowMiningIntensity, settings.glowMiningIntensity * 1.3f, miningBlend);
            }
            else
            {
                baseColor = crystalColor;
                coreIntensity = Mathf.Lerp(settings.coreIdleIntensity, settings.coreMiningIntensity, miningBlend);
                glowIntensity = Mathf.Lerp(settings.glowIdleIntensity, settings.glowMiningIntensity, miningBlend);
            }

            block.Clear();
            block.SetColor(BaseColorId, baseColor * coreIntensity);
            coreSolid.SetPropertyBlock(block);

            block.Clear();
            block.SetColor(ColorId, baseColor);
            block.SetFloat(IntensityId, glowIntensity);
            coreGlow.SetPropertyBlock(block);

            block.Clear();
            block.SetColor(ColorId, Color.Lerp(baseColor, Color.white, 0.6f));
            block.SetFloat(IntensityId, settings.visorIntensity);
            visor.SetPropertyBlock(block);

            float pulse = settings.pulseTime > 0f ? Mathf.Clamp01(1f - (now - pulseAt) / settings.pulseTime) : 0f;
            for (int i = 0; i < satelliteColors.Length && i < satelliteRenderers.Length; i++)
            {
                if (satelliteRenderers[i] == null) continue;
                block.Clear();
                var c = satelliteColors[i] * settings.satelliteIntensity + pulseColor * (settings.pulseIntensity * pulse);
                block.SetColor(BaseColorId, c);
                satelliteRenderers[i].SetPropertyBlock(block);
            }
        }

        void UpdateNameplate()
        {
            if (nameplate == null || isLocal) return;
            var cam = Camera.main;
            if (cam == null) return;
            var t = nameplate.transform;
            t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, cam.transform.up);
            float d = Vector3.Distance(cam.transform.position, t.position);
            float a = 1f - Mathf.InverseLerp(settings.nameplateFadeStart, settings.nameplateFadeEnd, d);
            var c = settings.nameplateColor;
            c.a *= a;
            nameplate.color = c;
        }
    }
}

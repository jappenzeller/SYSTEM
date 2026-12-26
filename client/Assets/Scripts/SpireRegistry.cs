using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws the current world's spires: a distribution sphere (the node) at
    /// spire.sphere_position (radius 310) and the tunnel ring as a halo around it at the same
    /// height (slice 5b: node radius 3, halo radius 6), both with up along the outward normal.
    /// Only spires of the local player's current world are drawn; everything is rebuilt when
    /// that world changes.
    ///
    /// Visuals pass 1 (both on the shared glow shader, values in GlowSettings):
    /// - Halo: a glowing band in the tunnel color; brightness follows tunnel.charge / 100 (never
    ///   below haloMinBrightness); Active (linked) tunnels pulse slowly. Flash(spire, color)
    ///   adds a short spike in the absorbed color when a fee is taken there.
    ///   M1a: an Active link below tuning.keeper_threshold pulses toward haloWarningColor.
    ///   IsWarning(spire) tells the HUD.
    /// - Node: glows with the packets in it. TransferRegistry reports each frame's packets at
    ///   a node with AddNodeLoad (count-weighted sum of hue colors, packet count); the target
    ///   color is that sum scaled so its brightest channel is 1 (an additive mix: Green +
    ///   Magenta reads white), brightness min(max, sqrt(n / reference)). Color and brightness
    ///   ease toward the target (nodeGlowEase); an empty node keeps a faint neutral core.
    /// </summary>
    public sealed class SpireRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] GlowSettings settings;
        [Tooltip("Node visual; its mesh is drawn with nodeMaterial.")]
        [SerializeField] GameObject spherePrefab;
        [Tooltip("Halo material (SYSTEM/GlowAdditive).")]
        [SerializeField] Material ringMaterial;
        [Tooltip("Node material (SYSTEM/GlowAdditive with a facing falloff).")]
        [SerializeField] Material nodeMaterial;

        [Header("Sizes")]
        [Tooltip("Node (distribution sphere) radius; slice 5b design: 3.")]
        [SerializeField] float sphereRadius = 3f;
        [Tooltip("Halo radius around the node; slice 5b design: 6.")]
        [SerializeField] float ringRadius = 6f;
        [SerializeField] float ringTubeRadius = 0.3f;
        [Header("Active (linked) tunnels")]
        [SerializeField] float pulsePeriod = 2.5f;
        [Tooltip("Extra intensity at the pulse peak.")]
        [Range(0f, 1f)]
        [SerializeField] float pulseAmount = 0.6f;
        [Tooltip("Ring scale at the pulse peak (1 = no growth).")]
        [SerializeField] float pulseScale = 1.15f;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        sealed class SpireVisual
        {
            public GameObject Sphere;
            public MeshRenderer SphereRenderer;
            public GameObject Ring;
            public MeshRenderer RingRenderer;
            public Direction Direction;
            public bool Active;
            public float Charge;
            public float Brightness;
            public Color FlashColor;
            public float FlashAt = float.NegativeInfinity;
            public Color LoadSum;
            public int LoadPackets;
            public Color Glow;
        }

        readonly Dictionary<uint, SpireVisual> visuals = new();
        readonly List<uint> removeIds = new();
        Mesh ringMesh;
        Mesh nodeMesh;
        MaterialPropertyBlock block;

        public int SpireCount => visuals.Count;

        /// <summary>True when the spire's tunnel is an Active link below the keeper threshold.</summary>
        public bool IsWarning(uint spireId) =>
            visuals.TryGetValue(spireId, out var v) && v.Active
            && v.Charge < LivingRules.KeeperThreshold(bootstrap.Connection);

        void Awake()
        {
            block = new MaterialPropertyBlock();
            ringMesh = TorusMesh.Build(ringRadius, ringTubeRadius);
            nodeMesh = WhiteCopy(spherePrefab.GetComponentInChildren<MeshFilter>().sharedMesh);
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            Destroy(ringMesh);
            Destroy(nodeMesh);
        }

        /// <summary>A copy of the node mesh with white vertex colors (the glow shader multiplies by them).</summary>
        static Mesh WhiteCopy(Mesh source)
        {
            var mesh = Instantiate(source);
            mesh.name = "NodeGlow";
            var colors = new Color[mesh.vertexCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.white;
            mesh.colors = colors;
            return mesh;
        }

        /// <summary>Adds packets at a node for this frame (TransferRegistry, every frame).</summary>
        public void AddNodeLoad(uint spireId, Color weightedRgb, int packets)
        {
            if (!visuals.TryGetValue(spireId, out var v)) return;
            v.LoadSum += weightedRgb;
            v.LoadPackets += packets;
        }

        /// <summary>Flashes a halo in <paramref name="color"/> (a fee was absorbed there).</summary>
        public void Flash(uint spireId, Color color)
        {
            if (!visuals.TryGetValue(spireId, out var v)) return;
            v.FlashColor = color;
            v.FlashAt = Time.time;
            LastFlashSpire = spireId;
            LastFlashAt = Time.time;
            FlashCount++;
        }

        /// <summary>For checks: the last halo flash (spire id, Time.time) and how many this session.</summary>
        public uint LastFlashSpire { get; private set; }
        public float LastFlashAt { get; private set; } = float.NegativeInfinity;
        public int FlashCount { get; private set; }

        void Rebuild()
        {
            removeIds.Clear();
            removeIds.AddRange(visuals.Keys);
            foreach (var id in removeIds) Remove(id);
            SyncAll();
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Spire.OnInsert += (_, row) => SyncSpire(row);
            conn.Db.Spire.OnUpdate += (_, _, row) => { Remove(row.SpireId); SyncSpire(row); };
            conn.Db.Spire.OnDelete += (_, row) => Remove(row.SpireId);
            conn.Db.Tunnel.OnInsert += (_, row) => ApplyTunnel(row);
            conn.Db.Tunnel.OnUpdate += (_, _, row) => ApplyTunnel(row);
            conn.Db.Tunnel.OnDelete += (_, row) => ApplyTunnelState(row.SpireId, 0f, false);
        }

        void SyncAll()
        {
            if (bootstrap.Connection == null || currentWorld.WorldId is not uint world) return;
            foreach (var spire in bootstrap.Connection.Db.Spire.WorldId.Filter(world)) SyncSpire(spire);
        }

        void SyncSpire(Spire spire)
        {
            if (!currentWorld.IsCurrent(spire.WorldId)) return;
            if (visuals.ContainsKey(spire.SpireId)) return;

            Vector3 up = DirectionInfo.Unit(spire.Direction);
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, up);
            var position = new Vector3(spire.SpherePosition.X, spire.SpherePosition.Y, spire.SpherePosition.Z);
            string label = DirectionInfo.Label(spire.Direction);

            // The prefab is a unit-diameter sphere: scale by the diameter.
            var sphere = Instantiate(spherePrefab, transform);
            sphere.name = $"Sphere {label}";
            sphere.transform.SetPositionAndRotation(position, rotation);
            sphere.transform.localScale = Vector3.one * (sphereRadius * 2f);
            if (sphere.TryGetComponent<Collider>(out var collider)) Destroy(collider);
            sphere.GetComponentInChildren<MeshFilter>().sharedMesh = nodeMesh;
            var sphereRenderer = sphere.GetComponentInChildren<MeshRenderer>();
            sphereRenderer.sharedMaterial = nodeMaterial;
            sphereRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var ring = new GameObject($"Ring {label}");
            ring.transform.SetParent(transform, false);
            ring.transform.SetPositionAndRotation(position, rotation);
            ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
            var ringRenderer = ring.AddComponent<MeshRenderer>();
            ringRenderer.sharedMaterial = ringMaterial;
            ringRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            visuals[spire.SpireId] = new SpireVisual
            {
                Sphere = sphere, SphereRenderer = sphereRenderer,
                Ring = ring, RingRenderer = ringRenderer, Direction = spire.Direction,
            };

            var tunnel = bootstrap.Connection.Db.Tunnel.SpireId.Find(spire.SpireId);
            if (tunnel != null) ApplyTunnel(tunnel);
            else ApplyTunnelState(spire.SpireId, 0f, false);
        }

        void ApplyTunnel(Tunnel tunnel)
        {
            if (!visuals.ContainsKey(tunnel.SpireId))
            {
                var spire = bootstrap.Connection.Db.Spire.SpireId.Find(tunnel.SpireId);
                if (spire != null) SyncSpire(spire);
                return; // SyncSpire applies the tunnel state
            }
            ApplyTunnelState(tunnel.SpireId, tunnel.Charge,
                tunnel.Status == TunnelStatus.Active && tunnel.ConnectedWorldId.HasValue);
        }

        void ApplyTunnelState(uint spireId, float charge, bool active)
        {
            if (!visuals.TryGetValue(spireId, out var v)) return;
            v.Active = active;
            v.Charge = charge;
            if (!active) v.Ring.transform.localScale = Vector3.one;
            float t = Mathf.Clamp01(charge / WorldConstants.TunnelChargeMax);
            v.Brightness = Mathf.Lerp(settings.haloMinBrightness, 1f, t);
        }

        void LateUpdate()
        {
            float now = Time.time;
            float phase = 0.5f + 0.5f * Mathf.Sin(now * 2f * Mathf.PI / pulsePeriod);
            float ease = settings.NodeEase(Time.deltaTime);
            float scale = settings.IntensityScale;
            float threshold = LivingRules.KeeperThreshold(bootstrap.Connection);
            // Never fully back to the tunnel color: a third of the tint stays at the pulse's low point.
            float warn = settings.haloWarningAmount * (0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(now * 2f * Mathf.PI / Mathf.Max(0.05f, settings.haloWarningPeriod))));
            foreach (var v in visuals.Values)
            {
                // Halo: tunnel color × charge brightness (× Active pulse), plus a fee flash.
                float boost = v.Active ? 1f + pulseAmount * phase : 1f;
                if (v.Active) v.Ring.transform.localScale = Vector3.one * Mathf.Lerp(1f, pulseScale, phase);
                Color halo = DirectionInfo.Color(v.Direction) * (v.Brightness * boost * settings.haloIntensity);
                if (v.Active && v.Charge < threshold)
                    halo = Color.Lerp(halo, settings.haloWarningColor * (boost * settings.haloIntensity), warn);
                float ft = now - v.FlashAt;
                if (settings.flashTime > 0f && ft >= 0f && ft < settings.flashTime)
                    halo += v.FlashColor * (settings.flashIntensity * (1f - ft / settings.flashTime));
                halo.a = 1f;
                block.SetColor(ColorId, halo);
                block.SetFloat(IntensityId, scale);
                v.RingRenderer.SetPropertyBlock(block);

                // Node: eased glow from this frame's packets, over a faint neutral core.
                Color target = Color.clear;
                if (v.LoadPackets > 0)
                {
                    float b = Mathf.Min(settings.nodeMaxBrightness, Mathf.Sqrt(v.LoadPackets / settings.nodeReferencePackets));
                    target = DiscColors.Normalized(v.LoadSum) * b;
                }
                v.Glow = Color.Lerp(v.Glow, target, ease);
                Color node = settings.nodeCoreColor + v.Glow;
                node.a = 1f;
                block.SetColor(ColorId, node);
                block.SetFloat(IntensityId, settings.nodeIntensity * scale);
                v.SphereRenderer.SetPropertyBlock(block);

                v.LoadSum = Color.clear;
                v.LoadPackets = 0;
            }
        }

        void Remove(uint spireId)
        {
            if (!visuals.Remove(spireId, out var v)) return;
            Destroy(v.Sphere);
            Destroy(v.Ring);
        }
    }
}

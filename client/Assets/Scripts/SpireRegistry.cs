using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws the current world's spires: a distribution sphere (the node) at
    /// spire.sphere_position (radius 310) and the tunnel ring as a halo around it at the same
    /// height (slice 5b: node radius 3, halo radius 6), both with up along the outward normal. Ring color
    /// comes from the direction; brightness follows tunnel.charge / 100, never below a visible
    /// minimum. Active (linked) tunnels are fully bright and pulse slowly. Only spires of the
    /// local player's current world are drawn; everything is rebuilt when that world changes.
    /// </summary>
    public sealed class SpireRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] GameObject spherePrefab;
        [SerializeField] Material ringMaterial;

        [Header("Sizes (old client: EnergySpireManager in WorldScene)")]
        [Tooltip("Node (distribution sphere) radius; slice 5b design: 3.")]
        [SerializeField] float sphereRadius = 3f;
        [Tooltip("Halo radius around the node; slice 5b design: 6.")]
        [SerializeField] float ringRadius = 6f;
        [SerializeField] float ringTubeRadius = 0.3f;
        [Range(0f, 1f)]
        [SerializeField] float minRingBrightness = 0.3f;
        [Header("Active (linked) tunnels")]
        [SerializeField] float pulsePeriod = 2.5f;
        [Tooltip("Emission-like boost on top of full color at the pulse peak.")]
        [Range(0f, 1f)]
        [SerializeField] float pulseAmount = 0.6f;
        [Tooltip("Ring scale at the pulse peak (1 = no growth).")]
        [SerializeField] float pulseScale = 1.15f;

        sealed class SpireVisual
        {
            public GameObject Sphere;
            public GameObject Ring;
            public Material RingMaterial;
            public Direction Direction;
            public bool Active;
        }

        readonly Dictionary<uint, SpireVisual> visuals = new();
        Mesh ringMesh;

        public int SpireCount => visuals.Count;

        void Awake()
        {
            ringMesh = TorusMesh.Build(ringRadius, ringTubeRadius);
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            foreach (var v in visuals.Values) Destroy(v.RingMaterial);
            Destroy(ringMesh);
        }

        void Rebuild()
        {
            foreach (var id in new List<uint>(visuals.Keys)) Remove(id);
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
            string label = spire.Direction.ToString();

            // The prefab is a unit-diameter sphere: scale by the diameter.
            var sphere = Instantiate(spherePrefab, transform);
            sphere.name = $"Sphere {label}";
            sphere.transform.SetPositionAndRotation(
                new Vector3(spire.SpherePosition.X, spire.SpherePosition.Y, spire.SpherePosition.Z), rotation);
            sphere.transform.localScale = Vector3.one * (sphereRadius * 2f);
            if (sphere.TryGetComponent<Collider>(out var collider)) Destroy(collider);

            var ring = new GameObject($"Ring {label}");
            ring.transform.SetParent(transform, false);
            ring.transform.SetPositionAndRotation(
                new Vector3(spire.SpherePosition.X, spire.SpherePosition.Y, spire.SpherePosition.Z), rotation);
            ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
            var ringMat = new Material(ringMaterial) { name = $"Ring {label}" };
            ring.AddComponent<MeshRenderer>().sharedMaterial = ringMat;

            visuals[spire.SpireId] = new SpireVisual
            {
                Sphere = sphere, Ring = ring, RingMaterial = ringMat, Direction = spire.Direction,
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
            if (!active) v.Ring.transform.localScale = Vector3.one;
            float t = Mathf.Clamp01(charge / WorldConstants.TunnelChargeMax);
            SetRingColor(v, Mathf.Lerp(minRingBrightness, 1f, t));
        }

        static void SetRingColor(SpireVisual v, float brightness)
        {
            // Above 1 the color is pushed toward white, so a full ring still visibly pulses.
            Color baseColor = DirectionInfo.Color(v.Direction);
            Color c = brightness <= 1f
                ? baseColor * brightness
                : Color.Lerp(baseColor, Color.white, brightness - 1f);
            c.a = 1f;
            v.RingMaterial.SetColor("_BaseColor", c);
        }

        void Update()
        {
            float phase = 0.5f + 0.5f * Mathf.Sin(Time.time * 2f * Mathf.PI / pulsePeriod);
            foreach (var v in visuals.Values)
            {
                if (!v.Active) continue;
                SetRingColor(v, 1f + pulseAmount * phase);
                v.Ring.transform.localScale = Vector3.one * Mathf.Lerp(1f, pulseScale, phase);
            }
        }

        void Remove(uint spireId)
        {
            if (!visuals.Remove(spireId, out var v)) return;
            Destroy(v.Sphere);
            Destroy(v.Ring);
            Destroy(v.RingMaterial);
        }
    }
}

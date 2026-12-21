using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws the genesis world's spires: a distribution sphere at spire.sphere_position and a
    /// tunnel ring at Unit(direction) * 320, both with up along the outward normal. Ring color
    /// comes from the direction; brightness follows tunnel.charge / 100, never below a visible minimum.
    /// Only spires whose world is genesis (coords 0,0,0) are drawn.
    /// </summary>
    public sealed class SpireRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] GameObject spherePrefab;
        [SerializeField] Material ringMaterial;

        [Header("Sizes (old client: EnergySpireManager in WorldScene)")]
        [Tooltip("Old distributionSphereRadius = 1.5.")]
        [SerializeField] float sphereRadius = 1.5f;
        [Tooltip("Old tunnelRingRadius = 3.")]
        [SerializeField] float ringRadius = 3f;
        [Tooltip("Old tunnelRingHeight = 0.3, so tube radius 0.15.")]
        [SerializeField] float ringTubeRadius = 0.15f;
        [Range(0f, 1f)]
        [SerializeField] float minRingBrightness = 0.3f;

        sealed class SpireVisual
        {
            public GameObject Sphere;
            public GameObject Ring;
            public Material RingMaterial;
            public Direction Direction;
        }

        readonly Dictionary<uint, SpireVisual> visuals = new();
        Mesh ringMesh;
        uint? genesisId;

        public int SpireCount => visuals.Count;

        void Awake()
        {
            ringMesh = TorusMesh.Build(ringRadius, ringTubeRadius);
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            foreach (var v in visuals.Values) Destroy(v.RingMaterial);
            Destroy(ringMesh);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.World.OnInsert += (_, _) => SyncAll();
            conn.Db.Spire.OnInsert += (_, row) => SyncSpire(row);
            conn.Db.Spire.OnUpdate += (_, _, row) => { Remove(row.SpireId); SyncSpire(row); };
            conn.Db.Spire.OnDelete += (_, row) => Remove(row.SpireId);
            conn.Db.Tunnel.OnInsert += (_, row) => ApplyTunnel(row);
            conn.Db.Tunnel.OnUpdate += (_, _, row) => ApplyTunnel(row);
            conn.Db.Tunnel.OnDelete += (_, row) => ApplyCharge(row.SpireId, 0f);
        }

        bool ResolveGenesis()
        {
            if (genesisId.HasValue) return true;
            if (bootstrap.Connection == null) return false;
            foreach (var w in bootstrap.Connection.Db.World.ByCoords.Filter((0, 0, 0)))
            {
                genesisId = w.WorldId;
                return true;
            }
            return false;
        }

        void SyncAll()
        {
            if (!ResolveGenesis()) return;
            foreach (var spire in bootstrap.Connection.Db.Spire.WorldId.Filter(genesisId.Value)) SyncSpire(spire);
        }

        void SyncSpire(Spire spire)
        {
            if (!ResolveGenesis() || spire.WorldId != genesisId.Value) return;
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
            ring.transform.SetPositionAndRotation(up * WorldConstants.TunnelRingRadius, rotation);
            ring.AddComponent<MeshFilter>().sharedMesh = ringMesh;
            var ringMat = new Material(ringMaterial) { name = $"Ring {label}" };
            ring.AddComponent<MeshRenderer>().sharedMaterial = ringMat;

            visuals[spire.SpireId] = new SpireVisual
            {
                Sphere = sphere, Ring = ring, RingMaterial = ringMat, Direction = spire.Direction,
            };

            var tunnel = bootstrap.Connection.Db.Tunnel.SpireId.Find(spire.SpireId);
            ApplyCharge(spire.SpireId, tunnel != null ? tunnel.Charge : 0f);
        }

        void ApplyTunnel(Tunnel tunnel)
        {
            if (!visuals.ContainsKey(tunnel.SpireId))
            {
                var spire = bootstrap.Connection.Db.Spire.SpireId.Find(tunnel.SpireId);
                if (spire != null) SyncSpire(spire);
                return; // SyncSpire applies the charge
            }
            ApplyCharge(tunnel.SpireId, tunnel.Charge);
        }

        void ApplyCharge(uint spireId, float charge)
        {
            if (!visuals.TryGetValue(spireId, out var v)) return;
            float t = Mathf.Clamp01(charge / WorldConstants.TunnelChargeMax);
            float brightness = Mathf.Lerp(minRingBrightness, 1f, t);
            Color c = DirectionInfo.Color(v.Direction) * brightness;
            c.a = 1f;
            v.RingMaterial.SetColor("_BaseColor", c);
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

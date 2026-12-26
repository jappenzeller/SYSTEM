using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// The legacy WorldCircuit visual (a sphere) at each circuit's surface point on the current world,
    /// Unit(direction) × 300, flattened along the outward normal into a low dome, tinted with
    /// the circuit's primary color (Green ±G, Red ±R, Blue ±B).
    /// </summary>
    public sealed class CircuitView : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Legacy WorldCircuit prefab (built-in sphere, URP Lit).")]
        [SerializeField] GameObject circuitPrefab;
        [Tooltip("Old EnergySpireManager: circuitBaseRadius 2, circuitBaseHeight 0.5.")]
        [SerializeField] Vector3 circuitScale = new(4f, 1f, 4f);

        readonly Dictionary<uint, (GameObject go, Material mat)> views = new();

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            foreach (var v in views.Values) Destroy(v.mat);
        }

        void Rebuild()
        {
            foreach (var id in new List<uint>(views.Keys)) Remove(id);
            SyncAll();
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Spire.OnInsert += (_, _) => SyncAll();
            conn.Db.Circuit.OnInsert += (_, row) => Sync(row);
            conn.Db.Circuit.OnDelete += (_, row) => Remove(row.SpireId);
        }

        void SyncAll()
        {
            if (bootstrap.Connection == null || currentWorld.WorldId is not uint world) return;
            foreach (var c in bootstrap.Connection.Db.Circuit.WorldId.Filter(world)) Sync(c);
        }

        void Sync(Circuit circuit)
        {
            if (!currentWorld.IsCurrent(circuit.WorldId) || views.ContainsKey(circuit.SpireId)) return;
            var spire = bootstrap.Connection.Db.Spire.SpireId.Find(circuit.SpireId);
            if (spire == null) return; // spire row not here yet; SyncAll retries on spire insert

            Vector3 up = DirectionInfo.Unit(spire.Direction);
            var go = Instantiate(circuitPrefab, transform);
            go.name = $"Circuit {DirectionInfo.Label(spire.Direction)}";
            go.transform.SetPositionAndRotation(up * WorldConstants.WorldRadius, Quaternion.FromToRotation(Vector3.up, up));
            go.transform.localScale = circuitScale;
            if (go.TryGetComponent<Collider>(out var collider)) Destroy(collider);

            var renderer = go.GetComponent<MeshRenderer>();
            var mat = new Material(renderer.sharedMaterial) { name = $"Circuit {DirectionInfo.Label(spire.Direction)}" };
            mat.SetColor("_BaseColor", DirectionInfo.Color(spire.Direction));
            renderer.sharedMaterial = mat;
            views[circuit.SpireId] = (go, mat);
        }

        void Remove(uint spireId)
        {
            if (!views.Remove(spireId, out var v)) return;
            Destroy(v.go);
            Destroy(v.mat);
        }
    }
}

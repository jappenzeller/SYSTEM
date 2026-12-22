using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// The legacy WorldCircuit visual (a sphere) at each genesis circuit's surface point,
    /// Unit(direction) × 300, flattened along the outward normal into a low dome, tinted with
    /// the circuit's primary color (Green N/S, Red E/W, Blue Forward/Back).
    /// </summary>
    public sealed class CircuitView : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [Tooltip("Legacy WorldCircuit prefab (built-in sphere, URP Lit).")]
        [SerializeField] GameObject circuitPrefab;
        [Tooltip("Old EnergySpireManager: circuitBaseRadius 2, circuitBaseHeight 0.5.")]
        [SerializeField] Vector3 circuitScale = new(4f, 1f, 4f);

        readonly Dictionary<uint, (GameObject go, Material mat)> views = new();
        uint? genesisId;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            foreach (var v in views.Values) Destroy(v.mat);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.World.OnInsert += (_, _) => SyncAll();
            conn.Db.Spire.OnInsert += (_, _) => SyncAll();
            conn.Db.Circuit.OnInsert += (_, row) => Sync(row);
            conn.Db.Circuit.OnDelete += (_, row) => Remove(row.SpireId);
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
            foreach (var c in bootstrap.Connection.Db.Circuit.WorldId.Filter(genesisId.Value)) Sync(c);
        }

        void Sync(Circuit circuit)
        {
            if (!ResolveGenesis() || circuit.WorldId != genesisId.Value || views.ContainsKey(circuit.SpireId)) return;
            var spire = bootstrap.Connection.Db.Spire.SpireId.Find(circuit.SpireId);
            if (spire == null) return; // spire row not here yet; SyncAll retries on spire insert

            Vector3 up = DirectionInfo.Unit(spire.Direction);
            var go = Instantiate(circuitPrefab, transform);
            go.name = $"Circuit {spire.Direction}";
            go.transform.SetPositionAndRotation(up * WorldConstants.WorldRadius, Quaternion.FromToRotation(Vector3.up, up));
            go.transform.localScale = circuitScale;
            if (go.TryGetComponent<Collider>(out var collider)) Destroy(collider);

            var renderer = go.GetComponent<MeshRenderer>();
            var mat = new Material(renderer.sharedMaterial) { name = $"Circuit {spire.Direction}" };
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

using System;
using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One thin line per mining_session row (local and remote): from the front of the miner's probe to the
    /// source's live position, in the color of the miner's crystal. Created on insert, removed on
    /// delete. Hidden while either end is missing (miner offline or on another world, source not
    /// on the current world).
    /// </summary>
    public sealed class MiningBeams : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Unlit material; each beam gets an instance tinted with the crystal color.")]
        [SerializeField] Material beamMaterial;
        [SerializeField] float width = 0.12f;

        sealed class Beam
        {
            public MiningSession Row;
            public LineRenderer Line;
            public Material Material;
            public float ColorFrequency = float.NaN;
        }

        readonly Dictionary<ulong, Beam> beams = new();

        public int Count => beams.Count;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var b in beams.Values) Destroy(b.Material);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.MiningSession.OnInsert += (_, row) => Upsert(row);
            conn.Db.MiningSession.OnUpdate += (_, _, row) => Upsert(row);
            conn.Db.MiningSession.OnDelete += (_, row) => Remove(row.SessionId);
        }

        void Upsert(MiningSession row)
        {
            if (beams.TryGetValue(row.SessionId, out var b)) { b.Row = row; return; }

            var go = new GameObject($"Beam {row.SessionId}");
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.startWidth = line.endWidth = width;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            var material = new Material(beamMaterial);
            line.sharedMaterial = material;
            beams[row.SessionId] = new Beam { Row = row, Line = line, Material = material };
        }

        void Remove(ulong sessionId)
        {
            if (!beams.Remove(sessionId, out var b)) return;
            Destroy(b.Line.gameObject);
            Destroy(b.Material);
        }

        void Update()
        {
            var conn = bootstrap.Connection;
            if (conn == null) return;
            long now = (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
            foreach (var b in beams.Values)
            {
                var origin = registry.BeamOrigin(b.Row.Miner); // the front of the probe's core
                var source = conn.Db.Source.SourceId.Find(b.Row.SourceId);
                bool visible = origin != null && source != null && currentWorld.IsCurrent(source.WorldId);
                if (b.Line.enabled != visible) b.Line.enabled = visible;
                if (!visible) continue;

                b.Line.SetPosition(0, origin.Value);
                b.Line.SetPosition(1, SourceRegistry.LivePosition(source, now));
                UpdateColor(conn, b);
            }
        }

        void UpdateColor(DbConnection conn, Beam b)
        {
            float f = float.NaN;
            foreach (var c in conn.Db.Crystal.Owner.Filter(b.Row.Miner)) { f = c.Frequency; break; }
            if (float.IsNaN(f) || f == b.ColorFrequency) return;
            b.ColorFrequency = f;
            var color = FrequencyInfo.HueColor(f);
            b.Material.SetColor("_BaseColor", color);
            b.Line.startColor = b.Line.endColor = color;
        }
    }
}

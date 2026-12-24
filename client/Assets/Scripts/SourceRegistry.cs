using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws the current world's wave packet sources (rebuilt when the local player's world changes). Position is computed every frame from
    /// the row's state fields and server timestamps (same formula as server/src/geom.rs
    /// `state_position`): s = elapsed / duration clamped to [0, 1]; direction = slerp of the
    /// endpoint directions; radius = lerp of the endpoint radii. Up is the outward normal.
    /// The disc mesh shows the composition (one colored ring per sample); its size follows
    /// TotalPackets; a short scale blip plays when LastDissipation changes. Visuals pass 1: the
    /// disc is drawn with the shared glow material at GlowSettings.discIntensity.
    /// </summary>
    public sealed class SourceRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Legacy WavePacketSource_Prefab (empty root after stripping its old script).")]
        [SerializeField] GameObject sourcePrefab;
        [Tooltip("The shared disc material (SYSTEM/GlowAdditive).")]
        [SerializeField] Material discMaterial;
        [SerializeField] GlowSettings settings;

        [Header("Size (old WavePacketSettings_Source: discRadius 1)")]
        [SerializeField] float baseScale = 1f;
        [Tooltip("Scale = baseScale × clamp(sqrt(TotalPackets / referencePackets), min, max).")]
        [SerializeField] float referencePackets = 100f;
        [SerializeField] float minSizeFactor = 0.5f;
        [SerializeField] float maxSizeFactor = 1.2f;

        [Header("Dissipation blip")]
        [SerializeField] float blipDuration = 0.4f;
        [SerializeField] float blipScale = 0.3f;

        sealed class SourceVisual
        {
            public GameObject Root;
            public Mesh Mesh;
            public Source Row;
            public float BlipStartedAt = float.NegativeInfinity;
        }

        readonly Dictionary<ulong, SourceVisual> visuals = new();
        MaterialPropertyBlock block;

        public int Count => visuals.Count;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            block.SetFloat(Shader.PropertyToID("_Intensity"), settings.discIntensity * settings.IntensityScale);
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            foreach (var v in visuals.Values) Destroy(v.Mesh);
        }

        void Rebuild()
        {
            foreach (var id in new List<ulong>(visuals.Keys)) Remove(id);
            SyncAll();
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Source.OnInsert += (_, row) => Upsert(row);
            conn.Db.Source.OnUpdate += (_, _, row) => Upsert(row);
            conn.Db.Source.OnDelete += (_, row) => Remove(row.SourceId);
        }

        void SyncAll()
        {
            if (bootstrap.Connection == null || currentWorld.WorldId is not uint world) return;
            foreach (var s in bootstrap.Connection.Db.Source.WorldId.Filter(world)) Upsert(s);
        }

        void Upsert(Source row)
        {
            if (!currentWorld.IsCurrent(row.WorldId)) { Remove(row.SourceId); return; }

            if (!visuals.TryGetValue(row.SourceId, out var v))
            {
                var root = Instantiate(sourcePrefab, transform);
                root.name = $"Source {row.SourceId}";
                var mesh = new Mesh { name = $"WavePacketDisc {row.SourceId}" };
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterial = discMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.SetPropertyBlock(block);
                WavePacketDiscMesh.Fill(mesh, row.Composition);
                visuals[row.SourceId] = new SourceVisual { Root = root, Mesh = mesh, Row = row };
                Place(visuals[row.SourceId]);
                return;
            }

            bool compositionChanged = !SameComposition(v.Row.Composition, row.Composition);
            bool dissipated = v.Row.LastDissipation.MicrosecondsSinceUnixEpoch
                              != row.LastDissipation.MicrosecondsSinceUnixEpoch;
            v.Row = row;
            if (compositionChanged) WavePacketDiscMesh.Fill(v.Mesh, row.Composition);
            if (dissipated) v.BlipStartedAt = Time.time;
        }

        void Remove(ulong sourceId)
        {
            if (!visuals.Remove(sourceId, out var v)) return;
            Destroy(v.Root);
            Destroy(v.Mesh);
        }

        void Update()
        {
            foreach (var v in visuals.Values) Place(v);
        }

        void Place(SourceVisual v)
        {
            Vector3 position = LivePosition(v.Row, NowMicros());
            Vector3 up = position.normalized;
            v.Root.transform.SetPositionAndRotation(position, Quaternion.FromToRotation(Vector3.up, up));

            float size = baseScale * Mathf.Clamp(Mathf.Sqrt(v.Row.TotalPackets / referencePackets), minSizeFactor, maxSizeFactor);
            float blip = Time.time - v.BlipStartedAt;
            if (blip >= 0f && blip < blipDuration)
                size *= 1f + blipScale * Mathf.Sin(blip / blipDuration * Mathf.PI);
            v.Root.transform.localScale = Vector3.one * size;
        }

        static long NowMicros() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;

        /// <summary>World-local live position of a source at <paramref name="nowMicros"/>.</summary>
        public static Vector3 LivePosition(Source row, long nowMicros)
        {
            var from = new Vector3(row.FromPosition.X, row.FromPosition.Y, row.FromPosition.Z);
            if (row.StateEndsAt is not SpacetimeDB.Timestamp ends) return from;
            var to = new Vector3(row.ToPosition.X, row.ToPosition.Y, row.ToPosition.Z);

            long start = row.StateStartedAt.MicrosecondsSinceUnixEpoch;
            long duration = ends.MicrosecondsSinceUnixEpoch - start;
            float s = duration > 0 ? Mathf.Clamp01((float)((nowMicros - start) / (double)duration)) : 1f;

            Vector3 dir = Vector3.Slerp(from.normalized, to.normalized, s).normalized;
            float radius = Mathf.Lerp(from.magnitude, to.magnitude, s);
            return dir * radius;
        }

        static bool SameComposition(List<WaveSample> a, List<WaveSample> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Count != b[i].Count || a[i].Frequency != b[i].Frequency) return false;
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One small glowing wave-packet disc per packet_flight row (any owner), on the shared disc
    /// material. Placed at lerp(FromPosition, owner's current position, progress), with
    /// progress from DepartedAt / ArrivesAt (clamped). The owner's position is their capsule, or
    /// their stored row position if they are offline (flights of offline players still land).
    /// Shown only while the owner is on the current world and the source (if it still exists) is too.
    ///
    /// Visuals pass 1: scale by packet count (GlowSettings.DiscScale), a short trail while
    /// moving, a fade in after the row arrives and a fade out where it was when the row is
    /// deleted (landing). Visuals are pooled; disc meshes are cached by composition.
    /// </summary>
    public sealed class FlightRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] GlowSettings settings;
        [Tooltip("The shared disc material (SYSTEM/GlowAdditive).")]
        [SerializeField] Material discMaterial;
        [Tooltip("Trail material (SYSTEM/GlowAdditive, cull off).")]
        [SerializeField] Material trailMaterial;

        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int FadeId = Shader.PropertyToID("_Fade");

        sealed class FlightVisual
        {
            public PacketFlight Row;
            public GameObject Root;
            public Transform T;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public TrailRenderer Trail;
            public readonly Gradient Gradient = new();
            public readonly DiscColors Colors = new();
            public float BornAt;
            public bool Ending;
            public float EndedAt;
        }

        readonly Dictionary<ulong, FlightVisual> flights = new();
        readonly Stack<FlightVisual> pool = new();
        readonly Dictionary<ulong, Mesh> meshes = new();
        readonly List<ulong> ended = new();
        MaterialPropertyBlock block;
        MaterialPropertyBlock trailBlock;

        public int Count => flights.Count;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            trailBlock = new MaterialPropertyBlock();
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var m in meshes.Values) Destroy(m);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.PacketFlight.OnInsert += (_, row) => Add(row);
            conn.Db.PacketFlight.OnDelete += (_, row) => End(row.FlightId);
        }

        void Add(PacketFlight row)
        {
            if (flights.ContainsKey(row.FlightId)) return;
            var v = pool.Count > 0 ? pool.Pop() : Create();
            v.Root.name = $"Flight {row.FlightId}";
            v.Root.SetActive(true);
            v.Row = row;
            v.BornAt = Time.time;
            v.Ending = false;
            v.Colors.Clear();
            foreach (var s in row.Composition) v.Colors.Add(s.Frequency, s.Count);
            v.Filter.sharedMesh = MeshFor(v.Colors);
            v.Colors.FillTrailGradient(v.Gradient);
            v.Trail.colorGradient = v.Gradient;
            v.Trail.time = settings.flightTrailTime;
            float scale = settings.DiscScale(v.Colors.Packets);
            v.T.localScale = Vector3.one * scale;
            v.Trail.widthMultiplier = scale * settings.trailWidthFactor;
            flights[row.FlightId] = v;
            Place(v, NowMicros(), Time.time);
            v.Trail.Clear();
        }

        Mesh MeshFor(DiscColors colors)
        {
            ulong sig = colors.Signature();
            if (meshes.TryGetValue(sig, out var mesh)) return mesh;
            mesh = new Mesh { name = "FlightDisc" };
            WavePacketDiscMesh.Fill(mesh, colors);
            meshes[sig] = mesh;
            return mesh;
        }

        FlightVisual Create()
        {
            var go = new GameObject("Flight");
            go.transform.SetParent(transform, false);
            var filter = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = discMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailMaterial;
            trail.minVertexDistance = settings.trailMinVertexDistance;
            trail.alignment = LineAlignment.View;
            trail.numCapVertices = 2;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.autodestruct = false;
            trail.emitting = false;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trailBlock.SetFloat(IntensityId, settings.trailIntensity * settings.IntensityScale);
            trail.SetPropertyBlock(trailBlock);
            return new FlightVisual { Root = go, T = go.transform, Filter = filter, Renderer = mr, Trail = trail };
        }

        /// <summary>The flight landed (row deleted): fade out where it is, then pool it.</summary>
        void End(ulong flightId)
        {
            if (!flights.TryGetValue(flightId, out var v) || v.Ending) return;
            v.Ending = true;
            v.EndedAt = Time.time;
            v.Trail.emitting = false;
        }

        void Update()
        {
            long now = NowMicros();
            float t = Time.time;
            ended.Clear();
            foreach (var (id, v) in flights)
            {
                if (v.Ending && t - v.EndedAt >= Mathf.Max(settings.fadeOutTime, v.Trail.time)) ended.Add(id);
                else Place(v, now, t);
            }
            foreach (var id in ended)
            {
                var v = flights[id];
                flights.Remove(id);
                v.Trail.Clear();
                v.Root.SetActive(false);
                pool.Push(v);
            }
        }

        void Place(FlightVisual v, long now, float t)
        {
            var row = v.Row;
            bool visible = OnCurrentWorld(row);
            if (!visible)
            {
                if (v.Renderer.enabled) { v.Renderer.enabled = false; v.Trail.emitting = false; v.Trail.Clear(); }
                return;
            }
            if (!v.Renderer.enabled) { v.Renderer.enabled = true; v.Trail.Clear(); }

            float fade;
            if (v.Ending) fade = settings.fadeOutTime > 0f ? Mathf.Clamp01(1f - (t - v.EndedAt) / settings.fadeOutTime) : 0f;
            else
            {
                fade = settings.fadeInTime > 0f ? Mathf.Clamp01((t - v.BornAt) / settings.fadeInTime) : 1f;
                var from = new Vector3(row.FromPosition.X, row.FromPosition.Y, row.FromPosition.Z);
                Vector3 to = OwnerPosition(row) ?? from;
                long start = row.DepartedAt.MicrosecondsSinceUnixEpoch;
                long duration = row.ArrivesAt.MicrosecondsSinceUnixEpoch - start;
                float s = duration > 0 ? Mathf.Clamp01((float)((now - start) / (double)duration)) : 1f;
                Vector3 p = Vector3.Lerp(from, to, s);
                v.T.SetPositionAndRotation(p, Quaternion.FromToRotation(Vector3.up, p.normalized));
                v.Trail.emitting = s > 0f && s < 1f;
            }
            block.SetFloat(IntensityId, settings.discIntensity * settings.IntensityScale);
            block.SetFloat(FadeId, fade);
            v.Renderer.SetPropertyBlock(block);
        }

        bool OnCurrentWorld(PacketFlight row)
        {
            var conn = bootstrap.Connection;
            if (conn == null) return false;
            var owner = conn.Db.Player.Identity.Find(row.Owner);
            if (owner == null || !currentWorld.IsCurrent(owner.World)) return false;
            var source = conn.Db.Source.SourceId.Find(row.SourceId);
            return source == null || currentWorld.IsCurrent(source.WorldId);
        }

        Vector3? OwnerPosition(PacketFlight row)
        {
            var capsule = registry.CapsuleOf(row.Owner);
            if (capsule != null) return capsule.position;
            var player = bootstrap.Connection?.Db.Player.Identity.Find(row.Owner);
            if (player == null) return null;
            return new Vector3(player.Position.X, player.Position.Y, player.Position.Z);
        }

        static long NowMicros() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
    }
}

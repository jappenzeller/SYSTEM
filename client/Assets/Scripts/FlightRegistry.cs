using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One small wave-packet disc per packet_flight row (any owner), reusing the 3a disc mesh
    /// and material. Placed at lerp(FromPosition, owner's current position, progress), with
    /// progress from DepartedAt / ArrivesAt (clamped). The owner's position is their capsule, or
    /// their stored row position if they are offline (flights of offline players still land).
    /// Created on insert, removed on delete (the row is deleted when the flight lands).
    /// </summary>
    public sealed class FlightRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [Tooltip("Material on the legacy SYSTEM/WavePacketDisc shader (vertex colors).")]
        [SerializeField] Material discMaterial;
        [SerializeField] float scale = 0.35f;

        sealed class FlightVisual
        {
            public PacketFlight Row;
            public GameObject Root;
            public Mesh Mesh;
        }

        readonly Dictionary<ulong, FlightVisual> flights = new();

        public int Count => flights.Count;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var f in flights.Values) Destroy(f.Mesh);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.PacketFlight.OnInsert += (_, row) => Add(row);
            conn.Db.PacketFlight.OnDelete += (_, row) => Remove(row.FlightId);
        }

        void Add(PacketFlight row)
        {
            if (flights.ContainsKey(row.FlightId)) return;
            var go = new GameObject($"Flight {row.FlightId}");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * scale;
            var mesh = new Mesh { name = $"FlightDisc {row.FlightId}" };
            WavePacketDiscMesh.Fill(mesh, row.Composition);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = discMaterial;
            var v = new FlightVisual { Row = row, Root = go, Mesh = mesh };
            flights[row.FlightId] = v;
            Place(v, NowMicros());
        }

        void Remove(ulong flightId)
        {
            if (!flights.Remove(flightId, out var v)) return;
            Destroy(v.Root);
            Destroy(v.Mesh);
        }

        void Update()
        {
            long now = NowMicros();
            foreach (var v in flights.Values) Place(v, now);
        }

        void Place(FlightVisual v, long now)
        {
            var row = v.Row;
            var from = new Vector3(row.FromPosition.X, row.FromPosition.Y, row.FromPosition.Z);
            Vector3 to = OwnerPosition(row) ?? from;
            long start = row.DepartedAt.MicrosecondsSinceUnixEpoch;
            long duration = row.ArrivesAt.MicrosecondsSinceUnixEpoch - start;
            float t = duration > 0 ? Mathf.Clamp01((float)((now - start) / (double)duration)) : 1f;
            Vector3 p = Vector3.Lerp(from, to, t);
            v.Root.transform.SetPositionAndRotation(p, Quaternion.FromToRotation(Vector3.up, p.normalized));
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

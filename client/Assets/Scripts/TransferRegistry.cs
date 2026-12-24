using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One small wave-packet disc per network_transfer row (any owner, Storage or Charge),
    /// reusing the 3a disc mesh and material. Motion comes from the row's planned Waypoints,
    /// WaypointWorlds and ArrivalTimes and the clock, never from row updates. A row update (the
    /// transfer reached a sphere and the fee took its share) only refreshes the disc's
    /// composition. Removed when the row is deleted (delivery, or emptied by fees).
    ///
    /// Only the part of the trip on the current world is drawn. A leg between waypoints on the
    /// same world is a straight line. A leg whose worlds differ is a tunnel crossing: for its
    /// first half the packet rises from the sphere into the ring (sphere direction × 320) on the
    /// departing world; for the second half it comes out of the linked ring on the arriving world
    /// and goes down to that world's sphere.
    /// </summary>
    public sealed class TransferRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Material on the legacy SYSTEM/WavePacketDisc shader (vertex colors).")]
        [SerializeField] Material discMaterial;
        [SerializeField] float scale = 0.5f;

        sealed class TransferVisual
        {
            public Vector3[] Waypoints;
            public uint[] Worlds;
            public long[] Times;
            public GameObject Root;
            public MeshRenderer Renderer;
            public Mesh Mesh;
        }

        readonly Dictionary<ulong, TransferVisual> transfers = new();

        public int Count => transfers.Count;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var t in transfers.Values) Destroy(t.Mesh);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.NetworkTransfer.OnInsert += (_, row) => Add(row);
            conn.Db.NetworkTransfer.OnUpdate += (_, _, row) =>
            {
                if (transfers.TryGetValue(row.TransferId, out var v)) WavePacketDiscMesh.Fill(v.Mesh, row.Composition);
            };
            conn.Db.NetworkTransfer.OnDelete += (_, row) => Remove(row.TransferId);
        }

        void Add(NetworkTransfer row)
        {
            if (transfers.ContainsKey(row.TransferId)) return;
            int n = Math.Min(row.Waypoints.Count, Math.Min(row.ArrivalTimes.Count, row.WaypointWorlds.Count));
            if (n == 0) return;
            var wp = new Vector3[n];
            var worlds = new uint[n];
            var times = new long[n];
            for (int i = 0; i < n; i++)
            {
                wp[i] = new Vector3(row.Waypoints[i].X, row.Waypoints[i].Y, row.Waypoints[i].Z);
                worlds[i] = row.WaypointWorlds[i];
                times[i] = row.ArrivalTimes[i].MicrosecondsSinceUnixEpoch;
            }

            var go = new GameObject($"Transfer {row.TransferId} ({row.Kind})");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * scale;
            var mesh = new Mesh { name = $"TransferDisc {row.TransferId}" };
            WavePacketDiscMesh.Fill(mesh, row.Composition);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = discMaterial;
            var v = new TransferVisual { Waypoints = wp, Worlds = worlds, Times = times, Root = go, Renderer = mr, Mesh = mesh };
            transfers[row.TransferId] = v;
            Place(v, NowMicros());
        }

        void Remove(ulong id)
        {
            if (!transfers.Remove(id, out var v)) return;
            Destroy(v.Root);
            Destroy(v.Mesh);
        }

        void Update()
        {
            long now = NowMicros();
            foreach (var v in transfers.Values) Place(v, now);
        }

        void Place(TransferVisual v, long now)
        {
            bool visible = currentWorld.WorldId is uint world
                           && TryPositionAt(v.Waypoints, v.Worlds, v.Times, now, world, out var p)
                           && Apply(v, p);
            if (v.Renderer.enabled != visible) v.Renderer.enabled = visible;
        }

        static bool Apply(TransferVisual v, Vector3 p)
        {
            v.Root.transform.SetPositionAndRotation(p, Quaternion.FromToRotation(Vector3.up, p.normalized));
            return true;
        }

        /// <summary>
        /// Where the packet is at <paramref name="now"/> (µs since the Unix epoch), if that point is
        /// on <paramref name="world"/>. Waypoint i is on worlds[i], reached at times[i]. Same-world
        /// legs are straight lines at constant speed; a crossing leg rises into the departing ring
        /// for its first half and comes down from the arriving ring for its second half. Before
        /// the start the packet is at the first waypoint, after the end at the last.
        /// </summary>
        public static bool TryPositionAt(Vector3[] waypoints, uint[] worlds, long[] times, long now, uint world, out Vector3 p)
        {
            int n = waypoints.Length;
            p = default;
            if (now <= times[0]) { p = waypoints[0]; return worlds[0] == world; }
            for (int i = 0; i + 1 < n; i++)
            {
                if (now >= times[i + 1]) continue;
                long leg = times[i + 1] - times[i];
                float t = leg > 0 ? (float)((now - times[i]) / (double)leg) : 1f;
                Vector3 a = waypoints[i], b = waypoints[i + 1];
                if (worlds[i] == worlds[i + 1])
                {
                    p = Vector3.Lerp(a, b, t);
                    return worlds[i] == world;
                }
                // Tunnel crossing.
                if (t < 0.5f)
                {
                    p = Vector3.Lerp(a, a.normalized * WorldConstants.TunnelRingRadius, t * 2f);
                    return worlds[i] == world;
                }
                p = Vector3.Lerp(b.normalized * WorldConstants.TunnelRingRadius, b, t * 2f - 1f);
                return worlds[i + 1] == world;
            }
            p = waypoints[n - 1];
            return worlds[n - 1] == world;
        }

        static long NowMicros() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
    }
}

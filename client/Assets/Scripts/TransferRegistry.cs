using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One small wave-packet disc per transfer row (any owner), reusing the 3a disc mesh and
    /// material. Motion comes from the row's planned Waypoints and ArrivalTimes and the clock,
    /// never from row updates (the row only changes when a sphere is reached). Removed when the
    /// row is deleted (delivery).
    /// </summary>
    public sealed class TransferRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [Tooltip("Material on the legacy SYSTEM/WavePacketDisc shader (vertex colors).")]
        [SerializeField] Material discMaterial;
        [SerializeField] float scale = 0.5f;

        sealed class TransferVisual
        {
            public Vector3[] Waypoints;
            public long[] Times;
            public GameObject Root;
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
            conn.Db.Transfer.OnInsert += (_, row) => Add(row);
            conn.Db.Transfer.OnDelete += (_, row) => Remove(row.TransferId);
        }

        void Add(Transfer row)
        {
            if (transfers.ContainsKey(row.TransferId)) return;
            int n = Math.Min(row.Waypoints.Count, row.ArrivalTimes.Count);
            if (n == 0) return;
            var wp = new Vector3[n];
            var times = new long[n];
            for (int i = 0; i < n; i++)
            {
                wp[i] = new Vector3(row.Waypoints[i].X, row.Waypoints[i].Y, row.Waypoints[i].Z);
                times[i] = row.ArrivalTimes[i].MicrosecondsSinceUnixEpoch;
            }

            var go = new GameObject($"Transfer {row.TransferId}");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * scale;
            var mesh = new Mesh { name = $"TransferDisc {row.TransferId}" };
            WavePacketDiscMesh.Fill(mesh, row.Composition);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = discMaterial;
            var v = new TransferVisual { Waypoints = wp, Times = times, Root = go, Mesh = mesh };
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

        static void Place(TransferVisual v, long now)
        {
            Vector3 p = PositionAt(v.Waypoints, v.Times, now);
            v.Root.transform.SetPositionAndRotation(p, Quaternion.FromToRotation(Vector3.up, p.normalized));
        }

        /// <summary>
        /// Position at time <paramref name="now"/> (µs since the Unix epoch): waypoint i is
        /// reached at times[i]; between two waypoints the packet moves in a straight line at
        /// constant speed. Before the start it is at the first waypoint, after the end at the last.
        /// </summary>
        public static Vector3 PositionAt(Vector3[] waypoints, long[] times, long now)
        {
            int n = waypoints.Length;
            if (now <= times[0]) return waypoints[0];
            for (int i = 0; i + 1 < n; i++)
            {
                if (now < times[i + 1])
                {
                    long leg = times[i + 1] - times[i];
                    float t = leg > 0 ? (float)((now - times[i]) / (double)leg) : 1f;
                    return Vector3.Lerp(waypoints[i], waypoints[i + 1], t);
                }
            }
            return waypoints[n - 1];
        }

        static long NowMicros() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
    }
}

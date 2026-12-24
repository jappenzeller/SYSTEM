using System;
using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws network transfers (slice 5b): rise / arc at node height / drop, waits at nodes,
    /// crossings, and pooled transfers as one disc.
    ///
    /// Per transfer, from the row's Waypoints, WaypointWorlds and ArrivalTimes and the clock:
    /// leg i (waypoint i → i+1) departs at ArrivalTimes[i+1] − PacketPath.LegMs(i). Before that
    /// the packet waits at waypoint i (a node, or the sender for leg 0); after it, it moves along
    /// PacketPath.PositionOnLeg. A crossing leg (worlds differ) shrinks into the departing node's
    /// halo over its first CrossingFade of the time, is hidden in between, and grows out of the
    /// arriving node's halo over its last CrossingFade. The pulse rule is never mirrored.
    ///
    /// Grouping (pooling is derived, never stored): moving transfers with the same leg start,
    /// next waypoint and departure ms share one disc; transfers waiting at the same node share
    /// one disc. A group's disc carries the combined composition (one ring per color). Groups
    /// split where next waypoints differ, because the key differs. Only the current world is drawn.
    ///
    /// Discs lie flat: always parallel to the surface below them (normal = the local outward
    /// direction), on the rise, the arc, the drop and while waiting, so a disc keeps the same
    /// orientation relative to the world as it moves (Jim, 2026-12-24; a camera-facing
    /// billboard turned as the camera moved).
    /// </summary>
    public sealed class TransferRegistry : MonoBehaviour
    {
        /// <summary>Fraction of a crossing spent shrinking (start) and growing (end).</summary>
        const float CrossingFade = 0.2f;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Material on the legacy SYSTEM/WavePacketDisc shader (vertex colors).")]
        [SerializeField] Material discMaterial;
        [Tooltip("Disc scale (radius 1 mesh). Slice 4/5 used 0.5.")]
        [SerializeField] float scale = 0.75f;

        sealed class Plan
        {
            public ulong Id;
            public string Owner;
            public string EndKey;
            public Vector3[] Waypoints;
            public uint[] Worlds;
            public uint[] Route;
            public long[] Arrivals;
            public long[] LegMs;
            public List<WaveSample> Composition;
        }

        sealed class GroupVisual
        {
            public GameObject Root;
            public Mesh Mesh;
            public string Signature = "";
            public bool Used;
        }

        readonly Dictionary<ulong, Plan> plans = new();
        readonly Dictionary<string, GroupVisual> visuals = new();
        readonly Dictionary<string, (Vector3 pos, float size, List<WaveSample> comp, int members)> frame = new();
        readonly List<string> unused = new();

        /// <summary>Transfers known (any world).</summary>
        public int Count => plans.Count;
        /// <summary>Discs drawn last frame (groups on the current world).</summary>
        public int DiscCount { get; private set; }
        /// <summary>Largest number of transfers in one disc last frame.</summary>
        public int LargestGroup { get; private set; }

        void Awake() => bootstrap.ConnectionBuilt += OnConnectionBuilt;

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var v in visuals.Values) Destroy(v.Mesh);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.NetworkTransfer.OnInsert += (_, row) => Add(row);
            conn.Db.NetworkTransfer.OnUpdate += (_, _, row) =>
            {
                if (plans.TryGetValue(row.TransferId, out var p)) p.Composition = row.Composition;
            };
            conn.Db.NetworkTransfer.OnDelete += (_, row) => plans.Remove(row.TransferId);
        }

        void Add(NetworkTransfer row)
        {
            int n = Math.Min(row.Waypoints.Count, Math.Min(row.ArrivalTimes.Count, row.WaypointWorlds.Count));
            if (n < 2 || row.Route.Count + 2 != n) return;
            var p = new Plan
            {
                Id = row.TransferId,
                Owner = row.Owner.ToString(),
                EndKey = row.Kind == TransferKind.Storage ? $"device:{row.DeviceId}" : $"player:{row.Owner}",
                Waypoints = new Vector3[n],
                Worlds = new uint[n],
                Route = row.Route.ToArray(),
                Arrivals = new long[n],
                LegMs = new long[n - 1],
                Composition = row.Composition,
            };
            for (int i = 0; i < n; i++)
            {
                p.Waypoints[i] = new Vector3(row.Waypoints[i].X, row.Waypoints[i].Y, row.Waypoints[i].Z);
                p.Worlds[i] = row.WaypointWorlds[i];
                p.Arrivals[i] = row.ArrivalTimes[i].MicrosecondsSinceUnixEpoch / 1000;
            }
            for (int i = 0; i + 1 < n; i++)
                p.LegMs[i] = PacketPath.LegMs(p.Worlds[i], ToNum(p.Waypoints[i]), p.Worlds[i + 1], ToNum(p.Waypoints[i + 1]));
            plans[row.TransferId] = p;
        }

        /// <summary>Departure (ms) of leg i, derived from the stored arrivals.</summary>
        static long Departure(Plan p, int i) => p.Arrivals[i + 1] - p.LegMs[i];

        /// <summary>Key of waypoint i: the node's spire id, the sender (leg 0 start), or the end.</summary>
        static string NodeKey(Plan p, int i) =>
            i == 0 ? $"sender:{p.Owner}:{p.Id}" : i == p.Waypoints.Length - 1 ? p.EndKey : $"node:{p.Route[i - 1]}";

        void Update()
        {
            frame.Clear();
            if (currentWorld.WorldId is uint world)
            {
                long now = (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;
                foreach (var p in plans.Values) Place(p, now, world);
            }

            foreach (var v in visuals.Values) v.Used = false;
            int largest = 0;
            foreach (var (key, g) in frame)
            {
                if (!visuals.TryGetValue(key, out var v)) v = visuals[key] = CreateVisual(key);
                v.Used = true;
                string sig = Signature(g.comp);
                if (sig != v.Signature) { WavePacketDiscMesh.Fill(v.Mesh, g.comp); v.Signature = sig; }
                v.Root.transform.SetPositionAndRotation(g.pos, Quaternion.FromToRotation(Vector3.up, g.pos.normalized));
                v.Root.transform.localScale = Vector3.one * (scale * g.size);
                v.Root.name = $"Packet {key} ×{g.members}";
                largest = Math.Max(largest, g.members);
            }
            unused.Clear();
            foreach (var (key, v) in visuals) if (!v.Used) unused.Add(key);
            foreach (var key in unused)
            {
                Destroy(visuals[key].Root);
                Destroy(visuals[key].Mesh);
                visuals.Remove(key);
            }
            DiscCount = frame.Count;
            LargestGroup = largest;
        }

        /// <summary>Adds the transfer to this frame's group on <paramref name="world"/>, if it is visible there.</summary>
        void Place(Plan p, long now, uint world)
        {
            int n = p.Waypoints.Length;
            // The leg in progress: the last waypoint reached (at most n − 2), or the end.
            int i = 0;
            while (i + 1 < n && now >= p.Arrivals[i + 1]) i++;
            if (i >= n - 1)
            {
                // Arrived; the row goes away with the delivery step.
                if (p.Worlds[n - 1] == world) Join($"wait:{NodeKey(p, n - 1)}", p.Waypoints[n - 1], 1f, p);
                return;
            }
            long dep = Departure(p, i);
            if (now < dep)
            {
                if (p.Worlds[i] == world) Join($"wait:{NodeKey(p, i)}", p.Waypoints[i], 1f, p);
                return;
            }
            string moveKey = $"move:{NodeKey(p, i)}>{NodeKey(p, i + 1)}@{dep}";
            float s = p.LegMs[i] > 0 ? Mathf.Clamp01((float)((now - dep) / (double)p.LegMs[i])) : 1f;
            Vector3 a = p.Waypoints[i], b = p.Waypoints[i + 1];
            if (p.Worlds[i] == p.Worlds[i + 1])
            {
                if (p.Worlds[i] == world) Join(moveKey, ToUnity(PacketPath.PositionOnLeg(ToNum(a), ToNum(b), s)), 1f, p);
                return;
            }
            // Crossing: shrink into the departing node's halo, hidden, grow out of the arriving one.
            if (s < CrossingFade && p.Worlds[i] == world) Join(moveKey, a, 1f - s / CrossingFade, p);
            else if (s > 1f - CrossingFade && p.Worlds[i + 1] == world) Join(moveKey, b, (s - (1f - CrossingFade)) / CrossingFade, p);
        }

        void Join(string key, Vector3 pos, float size, Plan p)
        {
            if (frame.TryGetValue(key, out var g))
            {
                g.comp.AddRange(p.Composition);
                frame[key] = (g.pos, g.size, g.comp, g.members + 1);
            }
            else frame[key] = (pos, size, new List<WaveSample>(p.Composition), 1);
        }

        GroupVisual CreateVisual(string key)
        {
            var go = new GameObject($"Packet {key}");
            go.transform.SetParent(transform, false);
            var mesh = new Mesh { name = $"PacketDisc {key}" };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = discMaterial;
            return new GroupVisual { Root = go, Mesh = mesh };
        }

        /// <summary>Combined counts by color, as a cache key for the disc mesh.</summary>
        static string Signature(List<WaveSample> comp)
        {
            var merged = Merge(comp);
            comp.Clear();
            comp.AddRange(merged);
            var parts = new System.Text.StringBuilder();
            foreach (var s in merged) parts.Append(FrequencyInfo.Name(s.Frequency)).Append(s.Count).Append(';');
            return parts.ToString();
        }

        /// <summary>Same-mode samples summed (FrequencyInfo.SameMode), first frequency kept.</summary>
        static List<WaveSample> Merge(List<WaveSample> comp)
        {
            var outList = new List<WaveSample>();
            foreach (var s in comp)
            {
                int k = outList.FindIndex(o => FrequencyInfo.SameMode(o.Frequency, s.Frequency));
                if (k < 0) outList.Add(new WaveSample(s.Frequency, s.Amplitude, s.Phase, s.Count));
                else outList[k] = new WaveSample(outList[k].Frequency, outList[k].Amplitude, outList[k].Phase, outList[k].Count + s.Count);
            }
            outList.Sort((x, y) => x.Frequency.CompareTo(y.Frequency));
            return outList;
        }

        static System.Numerics.Vector3 ToNum(Vector3 v) => new(v.x, v.y, v.z);
        static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    }
}

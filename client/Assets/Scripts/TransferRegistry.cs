using System;
using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Draws network transfers (slice 5b paths, visuals pass 1 look): rise / arc at node height /
    /// drop, waits at nodes, crossings, and pooled transfers as one glowing disc with a trail.
    ///
    /// Timing (unchanged from slice 5b): per transfer, from the row's Waypoints, WaypointWorlds
    /// and ArrivalTimes and the clock, leg i departs at ArrivalTimes[i+1] − PacketPath.LegMs(i).
    /// Before that the packet waits at waypoint i; after it, it moves along
    /// PacketPath.PositionOnLeg. A crossing leg shrinks into the departing node over its first
    /// CrossingFade, is hidden, and grows out of the arriving node over its last CrossingFade.
    ///
    /// Grouping (pooling is derived, never stored): moving transfers with the same leg start,
    /// next waypoint and departure share one disc; transfers waiting at the same node share one
    /// disc. A group's disc carries the combined composition; its scale follows the packet
    /// count (GlowSettings.DiscScale). Only the current world is drawn.
    ///
    /// Visuals pass 1:
    /// - Trails: a moving group's disc emits a trail in its colors; a waiting one does not. A
    ///   group key that ends while moving leaves its disc hidden and its trail fading in place
    ///   (no trail jumps across the map); a new key starts a cleared trail.
    /// - Merge and split pulse: a group whose members came from two or more groups last frame
    ///   (merge), or from one other group with a different member count (split), pulses.
    /// - Fades: a transfer fades in after its row arrives; when its row is deleted it fades
    ///   out where it was (the device or player at delivery, or the node that absorbed it).
    /// - Fee flash: a row update whose composition shrank, or a delete before the end, happened
    ///   at the node the transfer last reached; that node's halo flashes in the absorbed colors.
    /// - Node glow: transfers waiting at a node, or that reached it within nodePassWindow, are
    ///   reported to SpireRegistry, which eases the node's color and brightness.
    ///
    /// Discs lie flat (parallel to the surface below them) everywhere (Jim, 2026-12-24).
    /// Objects are pooled; the per-frame path does not allocate.
    /// </summary>
    public sealed class TransferRegistry : MonoBehaviour
    {
        /// <summary>Fraction of a crossing spent shrinking (start) and growing (end).</summary>
        const float CrossingFade = 0.2f;
        /// <summary>Clock slack when locating where an update or delete happened.</summary>
        const long EventToleranceMs = 250;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] SpireRegistry spires;
        [SerializeField] GlowSettings settings;
        [Tooltip("The shared disc material (SYSTEM/GlowAdditive).")]
        [SerializeField] Material discMaterial;
        [Tooltip("Trail material (SYSTEM/GlowAdditive, cull off).")]
        [SerializeField] Material trailMaterial;

        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int FadeId = Shader.PropertyToID("_Fade");

        enum NodeKind : byte { Sender, Node, Device, Player }

        readonly struct NodeRef : IEquatable<NodeRef>
        {
            public readonly NodeKind Kind;
            public readonly ulong Id;
            public NodeRef(NodeKind kind, ulong id) { Kind = kind; Id = id; }
            public bool Equals(NodeRef o) => Kind == o.Kind && Id == o.Id;
            public override bool Equals(object o) => o is NodeRef r && Equals(r);
            public override int GetHashCode() => HashCode.Combine((int)Kind, Id);
            public override string ToString() => $"{Kind}:{Id}";
        }

        enum GroupKind : byte { Wait, Move, Ending }

        readonly struct GroupKey : IEquatable<GroupKey>
        {
            public readonly GroupKind Kind;
            public readonly NodeRef A;
            public readonly NodeRef B;
            public readonly long Dep;
            public GroupKey(GroupKind kind, NodeRef a, NodeRef b, long dep) { Kind = kind; A = a; B = b; Dep = dep; }
            public bool Equals(GroupKey o) => Kind == o.Kind && A.Equals(o.A) && B.Equals(o.B) && Dep == o.Dep;
            public override bool Equals(object o) => o is GroupKey k && Equals(k);
            public override int GetHashCode() => HashCode.Combine((int)Kind, A, B, Dep);
            public override string ToString() => Kind == GroupKind.Move ? $"move {A}>{B}@{Dep}" : $"{Kind} {A}";
        }

        sealed class Plan
        {
            public ulong Id;
            public NodeRef End;
            public Vector3[] Waypoints;
            public uint[] Worlds;
            public uint[] Route;
            public long[] Arrivals;
            public long[] LegMs;
            public readonly DiscColors Colors = new();
            public Color Rgb;
            public float BornAt;
            public bool Ending;
            public float EndedAt;
            public Vector3 EndPos;
            public uint EndWorld;
            public bool Placed;
            public Vector3 LastPos;
            public uint LastWorld;
            public GroupKey Group, PrevGroup;
            public bool InGroup, HadGroup;
        }

        sealed class Group
        {
            public GroupKey Key;
            public Vector3 Pos;
            public float SizeFactor;
            public float Fade;
            public bool Moving;
            public int Members;
            public readonly DiscColors Colors = new();
            public int PrevKnown;
            public GroupKey FirstPrev;
            public bool PrevMixed;
        }

        sealed class Visual
        {
            public GameObject Root;
            public Transform T;
            public MeshRenderer Disc;
            public Mesh Mesh;
            public TrailRenderer Trail;
            public readonly Gradient Gradient = new();
            public ulong Signature;
            public bool HasSignature;
            public bool Used;
            public bool Moving;
            public float PulseAt;
            public float DyingUntil;
        }

        readonly Dictionary<ulong, Plan> plans = new();
        readonly Dictionary<Identity, ulong> ownerKeys = new();
        readonly Dictionary<GroupKey, Group> frame = new();
        readonly Stack<Group> groupPool = new();
        readonly Dictionary<GroupKey, Visual> visuals = new();
        readonly Stack<Visual> visualPool = new();
        readonly List<Visual> dying = new();
        readonly List<GroupKey> unusedKeys = new();
        readonly List<ulong> endedIds = new();
        Dictionary<GroupKey, int> lastMembers = new();
        Dictionary<GroupKey, int> currentMembers = new();
        MaterialPropertyBlock block;
        MaterialPropertyBlock trailBlock;

        /// <summary>Transfers known (any world).</summary>
        public int Count => plans.Count;
        /// <summary>Discs drawn last frame (groups on the current world).</summary>
        public int DiscCount { get; private set; }
        /// <summary>Largest number of transfers in one disc last frame.</summary>
        public int LargestGroup { get; private set; }

        void Awake()
        {
            block = new MaterialPropertyBlock();
            trailBlock = new MaterialPropertyBlock();
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            foreach (var v in visuals.Values) Destroy(v.Mesh);
            foreach (var v in visualPool) Destroy(v.Mesh);
            foreach (var v in dying) Destroy(v.Mesh);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.NetworkTransfer.OnInsert += (_, row) => Add(row);
            conn.Db.NetworkTransfer.OnUpdate += (_, _, row) => OnRowUpdated(row);
            conn.Db.NetworkTransfer.OnDelete += (_, row) => OnRowDeleted(row.TransferId);
        }

        void Add(NetworkTransfer row)
        {
            int n = Math.Min(row.Waypoints.Count, Math.Min(row.ArrivalTimes.Count, row.WaypointWorlds.Count));
            if (n < 2 || row.Route.Count + 2 != n) return;
            if (!ownerKeys.TryGetValue(row.Owner, out ulong ownerKey)) ownerKeys[row.Owner] = ownerKey = (ulong)ownerKeys.Count;
            var p = new Plan
            {
                Id = row.TransferId,
                // Storage: to the target device. Charge from a device (M1a): there and back to the
                // device. Charge from a player: back to the player.
                End = row.DeviceId is ulong deviceId
                    ? new NodeRef(NodeKind.Device, deviceId)
                    : new NodeRef(NodeKind.Player, ownerKey),
                Waypoints = new Vector3[n],
                Worlds = new uint[n],
                Route = row.Route.ToArray(),
                Arrivals = new long[n],
                LegMs = new long[n - 1],
                BornAt = Time.time,
            };
            for (int i = 0; i < n; i++)
            {
                p.Waypoints[i] = new Vector3(row.Waypoints[i].X, row.Waypoints[i].Y, row.Waypoints[i].Z);
                p.Worlds[i] = row.WaypointWorlds[i];
                p.Arrivals[i] = row.ArrivalTimes[i].MicrosecondsSinceUnixEpoch / 1000;
            }
            for (int i = 0; i + 1 < n; i++)
                p.LegMs[i] = PacketPath.LegMs(p.Worlds[i], ToNum(p.Waypoints[i]), p.Worlds[i + 1], ToNum(p.Waypoints[i + 1]));
            SetComposition(p, row.Composition);
            plans[row.TransferId] = p;
        }

        static void SetComposition(Plan p, List<WaveSample> composition)
        {
            p.Colors.Clear();
            foreach (var s in composition) p.Colors.Add(s.Frequency, s.Count);
            p.Rgb = p.Colors.WeightedRgb();
        }

        /// <summary>A shrunken composition is a fee taken at the node the transfer last reached.</summary>
        void OnRowUpdated(NetworkTransfer row)
        {
            if (!plans.TryGetValue(row.TransferId, out var p)) return;
            Color absorbed = Color.clear;
            for (int k = 0; k < p.Colors.Colors; k++)
            {
                uint after = 0;
                foreach (var s in row.Composition)
                    if (FrequencyInfo.SameMode(s.Frequency, p.Colors.Freqs[k])) after += s.Count;
                if (after < p.Colors.Counts[k])
                    absorbed += FrequencyInfo.HueColor(p.Colors.Freqs[k]) * (p.Colors.Counts[k] - after);
            }
            if (absorbed.maxColorComponent > 0f) FlashAtReachedNode(p, absorbed);
            SetComposition(p, row.Composition);
        }

        /// <summary>
        /// Delivery, or full absorption at a node (the row ends before its end waypoint): the
        /// disc fades out where the transfer is; an absorption also flashes that node's halo.
        /// </summary>
        void OnRowDeleted(ulong transferId)
        {
            if (!plans.TryGetValue(transferId, out var p) || p.Ending) return;
            int n = p.Waypoints.Length;
            int i = Reached(p, NowMs() + EventToleranceMs);
            if (i < n - 1) FlashAtReachedNode(p, p.Rgb);
            if (!p.Placed) { plans.Remove(transferId); return; }
            p.Ending = true;
            p.EndedAt = Time.time;
            if (i >= 1) { p.EndPos = p.Waypoints[i]; p.EndWorld = p.Worlds[i]; }
            else { p.EndPos = p.LastPos; p.EndWorld = p.LastWorld; }
        }

        void FlashAtReachedNode(Plan p, Color weightedRgb)
        {
            int i = Reached(p, NowMs() + EventToleranceMs);
            if (i >= 1 && i <= p.Waypoints.Length - 2)
                spires.Flash(p.Route[i - 1], DiscColors.Normalized(weightedRgb));
        }

        /// <summary>The last waypoint reached at <paramref name="ms"/> (0 = still at the sender).</summary>
        static int Reached(Plan p, long ms)
        {
            int i = 0;
            while (i + 1 < p.Waypoints.Length && ms >= p.Arrivals[i + 1]) i++;
            return i;
        }

        /// <summary>Departure (ms) of leg i, derived from the stored arrivals.</summary>
        static long Departure(Plan p, int i) => p.Arrivals[i + 1] - p.LegMs[i];

        /// <summary>Key of waypoint i: the node's spire id, the sender (per transfer), or the end.</summary>
        static NodeRef NodeKey(Plan p, int i) =>
            i == 0 ? new NodeRef(NodeKind.Sender, p.Id)
            : i == p.Waypoints.Length - 1 ? p.End
            : new NodeRef(NodeKind.Node, p.Route[i - 1]);

        void Update()
        {
            foreach (var g in frame.Values) groupPool.Push(g);
            frame.Clear();
            float t = Time.time;
            long now = NowMs();

            endedIds.Clear();
            foreach (var p in plans.Values)
                if (p.Ending && t - p.EndedAt >= settings.fadeOutTime) endedIds.Add(p.Id);
            foreach (var id in endedIds) plans.Remove(id);

            uint? world = currentWorld.WorldId;
            foreach (var p in plans.Values)
            {
                p.PrevGroup = p.Group;
                p.HadGroup = p.InGroup;
                p.InGroup = false;
                if (world is uint w) Place(p, now, w, t);
            }

            foreach (var v in visuals.Values) v.Used = false;
            int largest = 0;
            currentMembers.Clear();
            foreach (var g in frame.Values)
            {
                Show(g, t);
                currentMembers[g.Key] = g.Members;
                largest = Math.Max(largest, g.Members);
            }

            unusedKeys.Clear();
            foreach (var kv in visuals) if (!kv.Value.Used) unusedKeys.Add(kv.Key);
            foreach (var key in unusedKeys)
            {
                var v = visuals[key];
                visuals.Remove(key);
                Retire(v, t);
            }
            for (int i = dying.Count - 1; i >= 0; i--)
            {
                if (t < dying[i].DyingUntil) continue;
                Release(dying[i]);
                dying[i] = dying[^1];
                dying.RemoveAt(dying.Count - 1);
            }

            (lastMembers, currentMembers) = (currentMembers, lastMembers);
            DiscCount = frame.Count;
            LargestGroup = largest;
        }

        /// <summary>Adds the transfer to this frame's group on <paramref name="world"/>, if it is visible there.</summary>
        void Place(Plan p, long now, uint world, float t)
        {
            if (p.Ending)
            {
                if (p.EndWorld == world)
                {
                    float f = settings.fadeOutTime > 0f ? 1f - (t - p.EndedAt) / settings.fadeOutTime : 0f;
                    var key = new GroupKey(GroupKind.Ending, new NodeRef(NodeKind.Sender, p.Id), default, 0);
                    Join(key, p.EndPos, world, 1f, Mathf.Clamp01(f), false, p);
                }
                return;
            }

            float fade = settings.fadeInTime > 0f ? Mathf.Clamp01((t - p.BornAt) / settings.fadeInTime) : 1f;
            int n = p.Waypoints.Length;
            int i = Reached(p, now);
            if (i >= n - 1)
            {
                // Arrived; the row goes away with the delivery step.
                if (p.Worlds[n - 1] == world)
                    Join(new GroupKey(GroupKind.Wait, NodeKey(p, n - 1), default, 0), p.Waypoints[n - 1], world, 1f, fade, false, p);
                return;
            }

            long dep = Departure(p, i);
            if (i >= 1 && p.Worlds[i] == world && now < Math.Max(dep, p.Arrivals[i] + (long)(settings.nodePassWindow * 1000f)))
                spires.AddNodeLoad(p.Route[i - 1], p.Rgb, p.Colors.Packets);

            if (now < dep)
            {
                if (p.Worlds[i] == world)
                    Join(new GroupKey(GroupKind.Wait, NodeKey(p, i), default, 0), p.Waypoints[i], world, 1f, fade, false, p);
                return;
            }
            var moveKey = new GroupKey(GroupKind.Move, NodeKey(p, i), NodeKey(p, i + 1), dep);
            float s = p.LegMs[i] > 0 ? Mathf.Clamp01((float)((now - dep) / (double)p.LegMs[i])) : 1f;
            Vector3 a = p.Waypoints[i], b = p.Waypoints[i + 1];
            if (p.Worlds[i] == p.Worlds[i + 1])
            {
                if (p.Worlds[i] == world)
                    Join(moveKey, ToUnity(PacketPath.PositionOnLeg(ToNum(a), ToNum(b), s)), world, 1f, fade, true, p);
                return;
            }
            // Crossing: shrink into the departing node's halo, hidden, grow out of the arriving one.
            if (s < CrossingFade && p.Worlds[i] == world)
                Join(moveKey, a, world, 1f - s / CrossingFade, fade, false, p);
            else if (s > 1f - CrossingFade && p.Worlds[i + 1] == world)
                Join(moveKey, b, world, (s - (1f - CrossingFade)) / CrossingFade, fade, false, p);
        }

        void Join(GroupKey key, Vector3 pos, uint world, float sizeFactor, float fade, bool moving, Plan p)
        {
            if (!frame.TryGetValue(key, out var g))
            {
                g = groupPool.Count > 0 ? groupPool.Pop() : new Group();
                g.Key = key;
                g.Pos = pos;
                g.SizeFactor = sizeFactor;
                g.Fade = fade;
                g.Moving = moving;
                g.Members = 0;
                g.Colors.Clear();
                g.PrevKnown = 0;
                g.PrevMixed = false;
                frame[key] = g;
            }
            else g.Fade = Mathf.Max(g.Fade, fade);
            g.Members++;
            g.Colors.Add(p.Colors);
            if (p.HadGroup)
            {
                if (g.PrevKnown == 0) g.FirstPrev = p.PrevGroup;
                else if (!g.FirstPrev.Equals(p.PrevGroup)) g.PrevMixed = true;
                g.PrevKnown++;
            }
            p.Group = key;
            p.InGroup = true;
            p.Placed = true;
            p.LastPos = pos;
            p.LastWorld = world;
        }

        void Show(Group g, float t)
        {
            bool isNew = !visuals.TryGetValue(g.Key, out var v);
            if (isNew)
            {
                v = Acquire(g.Key);
                visuals[g.Key] = v;
            }
            v.Used = true;

            ulong sig = g.Colors.Signature();
            if (!v.HasSignature || sig != v.Signature)
            {
                WavePacketDiscMesh.Fill(v.Mesh, g.Colors);
                g.Colors.FillTrailGradient(v.Gradient);
                v.Trail.colorGradient = v.Gradient;
                v.Signature = sig;
                v.HasSignature = true;
            }

            // Merge: members from two or more groups; split: from one other group of a different size.
            bool merged = g.Key.Kind != GroupKind.Ending && g.PrevMixed;
            bool split = g.Key.Kind != GroupKind.Ending && g.PrevKnown > 0 && !g.PrevMixed && !g.FirstPrev.Equals(g.Key)
                         && lastMembers.TryGetValue(g.FirstPrev, out int before) && before != g.Members;
            if (merged || split) v.PulseAt = t;
            float pulse = 0f;
            float pt = t - v.PulseAt;
            if (settings.pulseTime > 0f && pt >= 0f && pt < settings.pulseTime)
                pulse = Mathf.Sin(pt / settings.pulseTime * Mathf.PI);

            float scale = settings.DiscScale(g.Colors.Packets) * g.SizeFactor * (1f + settings.pulseScale * pulse);
            v.T.SetPositionAndRotation(g.Pos, Quaternion.FromToRotation(Vector3.up, g.Pos.normalized));
            v.T.localScale = Vector3.one * scale;
            v.Disc.enabled = true;
            block.SetFloat(IntensityId, settings.discIntensity * settings.IntensityScale * (1f + settings.pulseBrightness * pulse));
            block.SetFloat(FadeId, g.Fade);
            v.Disc.SetPropertyBlock(block);

            if (isNew) v.Trail.Clear();
            v.Moving = g.Moving;
            v.Trail.emitting = g.Moving;
            v.Trail.time = settings.transferTrailTime;
            v.Trail.widthMultiplier = settings.DiscScale(g.Colors.Packets) * settings.trailWidthFactor;
        }

        Visual Acquire(GroupKey key)
        {
            Visual v;
            if (visualPool.Count > 0)
            {
                v = visualPool.Pop();
                v.Root.SetActive(true);
            }
            else
            {
                var go = new GameObject("Packet");
                go.transform.SetParent(transform, false);
                var mesh = new Mesh { name = "PacketDisc" };
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var disc = go.AddComponent<MeshRenderer>();
                disc.sharedMaterial = discMaterial;
                disc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                disc.receiveShadows = false;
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
                v = new Visual { Root = go, T = go.transform, Disc = disc, Mesh = mesh, Trail = trail };
            }
            v.Root.name = $"Packet {key}";
            v.PulseAt = float.NegativeInfinity;
            v.Moving = false;
            return v;
        }

        /// <summary>A visual whose group ended: a moving one leaves its trail to fade, else it is pooled.</summary>
        void Retire(Visual v, float t)
        {
            if (v.Moving && v.Trail.time > 0f)
            {
                v.Disc.enabled = false;
                v.Trail.emitting = false;
                v.DyingUntil = t + v.Trail.time;
                dying.Add(v);
            }
            else Release(v);
        }

        void Release(Visual v)
        {
            v.Trail.emitting = false;
            v.Trail.Clear();
            v.Root.SetActive(false);
            visualPool.Push(v);
        }

        static long NowMs() => (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;
        static System.Numerics.Vector3 ToNum(Vector3 v) => new(v.x, v.y, v.z);
        static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    }
}

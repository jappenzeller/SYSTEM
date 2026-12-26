using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    public enum SkyEntryKind { Existing, Potential }

    /// <summary>Codes match the LatticeSky shader (entry position .w).</summary>
    public enum SkyEntryState { Linked = 0, Unlinked = 1, Charging = 2, Isolated = 3, Collapsed = 4 }

    /// <summary>Sky: drawn by the LatticeSky shader. Geometry: a real sphere (hybrid pass, not yet).</summary>
    public enum SkyRenderer { Sky, Geometry }

    /// <summary>One world (or empty adjacent slot) of the lattice as seen from the current world.</summary>
    public struct SkyEntry
    {
        /// <summary>Lattice offset V - W.</summary>
        public Vector3Int Offset;
        /// <summary>Render-space center (V - W) · LatticeSpacing; the current world is at the origin.</summary>
        public Vector3 Position;
        /// <summary>Lattice distance |V - W|.</summary>
        public float Distance;
        public SkyEntryKind Kind;
        public SkyEntryState State;
        /// <summary>Tunnel direction color (linked, potential) or the neutral color (unlinked); not scaled.</summary>
        public Color Color;
        /// <summary>Charge fraction 0..1 of the potential slot's tunnel; 0 otherwise.</summary>
        public float Charge;
        /// <summary>Brightness for Isolated and Collapsed entries (applied by the view; the shader uses the color as is).</summary>
        public float Intensity;
        public SkyRenderer Renderer;
        /// <summary>World row id (Existing) or 0 (Potential).</summary>
        public uint WorldId;
    }

    /// <summary>
    /// Visuals pass 2: builds the lattice entries from cache rows (plain C#, no scene lookups).
    /// Existing worlds within settings.maxLatticeDistance (not the current one); Linked when a tunnel
    /// of the current world is Active and connected to it. Potential slots: one per current-world
    /// tunnel that is Charging, or Inactive with charge > 0, at W + signs(direction) when no world
    /// row is there (only cardinal tunnels activate today, so only the 6 cardinal slots appear;
    /// edge and vertex slots assume the same rule). Nearest first, capped at settings.maxEntries.
    /// The renderer flag comes from settings.geometryMaxDistance (0 now: all Sky).
    /// M1a: a world with a world_state row is Isolated (pulsing warning color) or Collapsed (a
    /// grey, broken ring), whatever its link; the statuses come in as a world id → status map.
    /// Lists are reused, so a rebuild allocates only the enumerators of its inputs.
    /// </summary>
    public sealed class SkyModel
    {
        public const int Capacity = 64;

        /// <summary>A current-world tunnel with its spire direction.</summary>
        public struct TunnelInput
        {
            public Direction Direction;
            public Tunnel Tunnel;
        }

        readonly List<SkyEntry> entries = new List<SkyEntry>(Capacity * 2);
        readonly HashSet<Vector3Int> existing = new HashSet<Vector3Int>();
        readonly HashSet<Vector3Int> potential = new HashSet<Vector3Int>();
        readonly Dictionary<uint, Color> linkColor = new Dictionary<uint, Color>();

        static readonly System.Comparison<SkyEntry> ByDistance = (a, b) => a.Distance.CompareTo(b.Distance);

        /// <summary>The entries of the last Build, nearest first.</summary>
        public IReadOnlyList<SkyEntry> Entries => entries;

        public void Build(Vector3Int current, uint currentWorldId, IEnumerable<World> worlds,
                          IReadOnlyList<TunnelInput> tunnels, SkySettings settings,
                          IReadOnlyDictionary<uint, WorldStatus> statuses = null)
        {
            entries.Clear();
            existing.Clear();
            potential.Clear();
            linkColor.Clear();

            for (int i = 0; i < tunnels.Count; i++)
            {
                var t = tunnels[i].Tunnel;
                if (t.Status == TunnelStatus.Active && t.ConnectedWorldId is uint linked)
                    linkColor[linked] = DirectionInfo.Color(tunnels[i].Direction);
            }

            foreach (var w in worlds)
            {
                var coords = new Vector3Int(w.X, w.Y, w.Z);
                existing.Add(coords);
                if (w.WorldId == currentWorldId) continue;
                var offset = coords - current;
                float k = offset.magnitude;
                if (k <= 0f || k > settings.maxLatticeDistance) continue;
                if (statuses != null && statuses.TryGetValue(w.WorldId, out var status))
                {
                    bool collapsed = status == WorldStatus.Collapsed;
                    var e = Make(offset, k, SkyEntryKind.Existing,
                        collapsed ? SkyEntryState.Collapsed : SkyEntryState.Isolated,
                        collapsed ? settings.collapsedColor : settings.isolatedColor,
                        collapsed ? 0f : settings.isolatedPulseHz, w.WorldId, settings);
                    e.Intensity = collapsed ? settings.collapsedIntensity : settings.isolatedIntensity;
                    entries.Add(e);
                    continue;
                }
                bool isLinked = linkColor.TryGetValue(w.WorldId, out var color);
                entries.Add(Make(offset, k, SkyEntryKind.Existing,
                    isLinked ? SkyEntryState.Linked : SkyEntryState.Unlinked,
                    isLinked ? color : settings.unlinkedColor, 0f, w.WorldId, settings));
            }

            for (int i = 0; i < tunnels.Count; i++)
            {
                var t = tunnels[i].Tunnel;
                bool charging = t.Status == TunnelStatus.Charging
                    || (t.Status == TunnelStatus.Inactive && t.Charge > 0f);
                if (!charging) continue;
                var offset = DirectionInfo.Signs(tunnels[i].Direction);
                if (existing.Contains(current + offset) || !potential.Add(offset)) continue;
                entries.Add(Make(offset, offset.magnitude, SkyEntryKind.Potential, SkyEntryState.Charging,
                    DirectionInfo.Color(tunnels[i].Direction),
                    Mathf.Clamp01(t.Charge / WorldConstants.TunnelChargeMax), 0u, settings));
            }

            entries.Sort(ByDistance);
            int cap = Mathf.Clamp(settings.maxEntries, 0, Capacity);
            if (entries.Count > cap) entries.RemoveRange(cap, entries.Count - cap);
        }

        static SkyEntry Make(Vector3Int offset, float k, SkyEntryKind kind, SkyEntryState state,
                             Color color, float charge, uint worldId, SkySettings settings) => new SkyEntry
        {
            Offset = offset,
            Position = (Vector3)offset * WorldConstants.LatticeSpacing,
            Distance = k,
            Kind = kind,
            State = state,
            Color = color,
            Charge = charge,
            Renderer = k <= settings.geometryMaxDistance ? SkyRenderer.Geometry : SkyRenderer.Sky,
            WorldId = worldId,
        };
    }
}

using System.Collections.Generic;
using SpacetimeDB.Types;

namespace SystemClient
{
    /// <summary>
    /// M1a part 2: client mirrors of the living-world rules (pure functions and consts only).
    /// Tuning: the public singleton `tuning` row (id 0); no row means the server's
    /// living_rules::Tuning::default(), mirrored here. Expected charge: the server's
    /// transfer_rules::direct_charge in points: growth (a tunnel that isn't Active) takes only
    /// its own color at 1; maintenance (an Active link) takes any packet at its efficiency;
    /// 5 packets per point at efficiency 1; capped at the tunnel's deficit (100 − charge).
    /// Fees on the way are not counted.
    /// </summary>
    public static class LivingRules
    {
        public const float PacketsPerPoint = 5f;
        public const float DefaultKeeperThreshold = 60f;
        public const float DefaultHarmonicW3 = 0f;
        public const float DefaultCollapsePenalty = 0.25f;

        public static float KeeperThreshold(DbConnection conn) =>
            conn?.Db.Tuning.Id.Find(0)?.Values.KeeperThreshold ?? DefaultKeeperThreshold;

        public static float HarmonicW3(DbConnection conn) =>
            conn?.Db.Tuning.Id.Find(0)?.Values.HarmonicW3 ?? DefaultHarmonicW3;

        public static float CollapsePenalty(DbConnection conn) =>
            conn?.Db.Tuning.Id.Find(0)?.Values.CollapsePenalty ?? DefaultCollapsePenalty;

        /// <summary>Efficiency of one packet frequency for a tunnel (0 when the tunnel wouldn't take it).</summary>
        public static float TakeEfficiency(float packet, float? tunnelFreq, bool active, float w3)
        {
            if (active) return FrequencyInfo.Efficiency(packet, tunnelFreq, w3);
            return tunnelFreq is float t && FrequencyInfo.SameMode(packet, t) ? 1f : 0f;
        }

        /// <summary>Points a charge with <paramref name="held"/> would add (capped at the deficit), and the packets it would use.</summary>
        public static (float points, uint packets) ExpectedCharge(IEnumerable<WaveSample> held, float? tunnelFreq,
                                                                bool active, float charge, float w3)
        {
            float deficit = System.Math.Max(0f, WorldConstants.TunnelChargeMax - charge);
            var usable = new List<(float e, uint n)>();
            foreach (var s in held)
            {
                float e = TakeEfficiency(s.Frequency, tunnelFreq, active, w3);
                if (e > 0f && s.Count > 0) usable.Add((e, s.Count));
            }
            usable.Sort((a, b) => b.e.CompareTo(a.e)); // best efficiency first, like the server
            float points = 0f;
            uint used = 0;
            foreach (var (e, n) in usable)
            {
                if (points >= deficit) break;
                float room = deficit - points;
                uint take = (uint)System.Math.Min(n, System.Math.Ceiling(room * PacketsPerPoint / e));
                points = System.Math.Min(deficit, points + take * e / PacketsPerPoint);
                used += take;
            }
            return (points, used);
        }
    }
}

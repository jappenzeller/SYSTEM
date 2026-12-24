using System;
using V = System.Numerics.Vector3;

namespace SystemClient
{
    /// <summary>
    /// Mirror of server/src/packet_path.rs (slice 5b): the shape and time of one transfer leg.
    /// Pure, no UnityEngine (System.Numerics only), so it can be tested outside Unity.
    ///
    /// A same-world leg rises from a to node height (NodeRadius) along a's direction, follows
    /// the great-circle arc at NodeRadius to b's direction, and drops to b, at TransferSpeed.
    /// A leg between worlds (a tunnel crossing) takes TunnelCrossingMs. The pulse rule is not
    /// mirrored: a leg's departure is ArrivalTimes[i+1] − LegMs(i).
    ///
    /// LegMs keeps the server's float (f32) operation order and rounds half away from zero like
    /// Rust's f32::round, so departures land on the server's pulse grid to the millisecond.
    /// </summary>
    public static class PacketPath
    {
        public const float NodeRadius = 310f;
        public const float TransferSpeed = 5f;
        public const long TunnelCrossingMs = 5000;

        /// <summary>Server: geom::length.</summary>
        public static float Length(V a) => MathF.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);

        /// <summary>Server: geom::normalize (scale by 1 / length; zero stays zero).</summary>
        static V Normalize(V a)
        {
            float l = Length(a);
            if (!(l > 0f)) return a;
            float k = 1f / l;
            return new V(a.X * k, a.Y * k, a.Z * k);
        }

        /// <summary>Server: geom::angle_between = atan2(|â × b̂|, â · b̂).</summary>
        public static float Angle(V a, V b)
        {
            V na = Normalize(a), nb = Normalize(b);
            var c = new V(na.Y * nb.Z - na.Z * nb.Y, na.Z * nb.X - na.X * nb.Z, na.X * nb.Y - na.Y * nb.X);
            float dot = na.X * nb.X + na.Y * nb.Y + na.Z * nb.Z;
            return MathF.Atan2(Length(c), dot);
        }

        /// <summary>Server: packet_path::path_length = |‖a‖ − 310| + 310·θ + |‖b‖ − 310|.</summary>
        public static float PathLength(V a, V b)
        {
            float rise = MathF.Abs(Length(a) - NodeRadius);
            float drop = MathF.Abs(Length(b) - NodeRadius);
            return rise + NodeRadius * Angle(a, b) + drop;
        }

        /// <summary>Server: packet_path::leg_ms. Crossing when the worlds differ.</summary>
        public static long LegMs(uint fromWorld, V a, uint toWorld, V b)
        {
            if (fromWorld != toWorld) return TunnelCrossingMs;
            float ms = PathLength(a, b) / TransferSpeed * 1000f;
            return (long)MathF.Round(ms, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Position at fraction <paramref name="s"/> (0..1, clamped) along a same-world leg:
        /// constant speed over rise, arc and drop, each part taking its share of the length.
        /// </summary>
        public static V PositionOnLeg(V a, V b, float s)
        {
            s = Math.Clamp(s, 0f, 1f);
            float ra = Length(a), rb = Length(b);
            float rise = MathF.Abs(ra - NodeRadius);
            float theta = Angle(a, b);
            float arc = NodeRadius * theta;
            float drop = MathF.Abs(rb - NodeRadius);
            float total = rise + arc + drop;
            V da = Normalize(a), db = Normalize(b);
            if (total <= 0f) return a;
            float d = s * total;
            if (d <= rise && rise > 0f)
                return da * Lerp(ra, NodeRadius, d / rise);
            d -= rise;
            if (d <= arc && arc > 0f)
                return Slerp(da, db, theta, d / arc) * NodeRadius;
            d -= arc;
            return db * Lerp(NodeRadius, rb, drop > 0f ? Math.Clamp(d / drop, 0f, 1f) : 1f);
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>Unit-vector slerp by angle fraction t (theta = angle between them).</summary>
        static V Slerp(V a, V b, float theta, float t)
        {
            float sin = MathF.Sin(theta);
            if (sin < 1e-5f) return Normalize(a + (b - a) * t);
            float wa = MathF.Sin((1f - t) * theta) / sin;
            float wb = MathF.Sin(t * theta) / sin;
            return Normalize(a * wa + b * wb);
        }
    }
}

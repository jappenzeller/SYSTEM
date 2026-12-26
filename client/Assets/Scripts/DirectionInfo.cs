using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    public enum SpireClass { Cardinal, Edge, Vertex }

    /// <summary>
    /// Client-side mirror of the server's Direction helpers (server/src/world.rs).
    /// Axes are colors: X = R, Y = G, Z = B; names list signed axes in R, G, B order (PlusRMinusG).
    /// Class: 1 axis cardinal, 2 edge, 3 vertex. Color: cardinal Y green, X red, Z blue;
    /// edge XY yellow, YZ cyan, XZ magenta; vertex white. Pure functions only.
    /// </summary>
    public static class DirectionInfo
    {
        /// <summary>Axis signs from the variant name: PlusRMinusG = (1, -1, 0).</summary>
        public static Vector3Int Signs(Direction d)
        {
            var name = d.ToString();
            var v = Vector3Int.zero;
            for (int i = 0; i < name.Length;)
            {
                int sign = name.Length - i >= 4 && name[i] == 'P' ? 1 : -1;
                i += sign > 0 ? 4 : 5;
                if (i >= name.Length) break;
                switch (name[i++])
                {
                    case 'R': v.x = sign; break;
                    case 'G': v.y = sign; break;
                    case 'B': v.z = sign; break;
                }
            }
            return v;
        }

        /// <summary>
        /// Signed label in R, G, B order with the real minus sign (U+2212): +G, +R−G,
        /// −R+G+B. Used everywhere a direction is shown.
        /// </summary>
        public static string Label(Direction d)
        {
            var s = Signs(d);
            var sb = new System.Text.StringBuilder(6);
            if (s.x != 0) sb.Append(s.x > 0 ? '+' : '\u2212').Append('R');
            if (s.y != 0) sb.Append(s.y > 0 ? '+' : '\u2212').Append('G');
            if (s.z != 0) sb.Append(s.z > 0 ? '+' : '\u2212').Append('B');
            return sb.ToString();
        }

        /// <summary>The axis, or the normalized sum of two or three axes.</summary>
        public static Vector3 Unit(Direction d) => ((Vector3)Signs(d)).normalized;

        public static SpireClass Class(Direction d)
        {
            var s = Signs(d);
            int axes = (s.x != 0 ? 1 : 0) + (s.y != 0 ? 1 : 0) + (s.z != 0 ? 1 : 0);
            return axes switch { 1 => SpireClass.Cardinal, 2 => SpireClass.Edge, _ => SpireClass.Vertex };
        }

        /// <summary>The tunnel's frequency (its color on the wheel); null for white (vertex) tunnels.</summary>
        public static float? Frequency(Direction d)
        {
            var s = Signs(d);
            bool x = s.x != 0, y = s.y != 0, z = s.z != 0;
            return (x, y, z) switch
            {
                (true, false, false) => FrequencyInfo.Red,
                (true, true, false) => FrequencyInfo.Yellow,
                (false, true, false) => FrequencyInfo.Green,
                (false, true, true) => FrequencyInfo.Cyan,
                (false, false, true) => FrequencyInfo.Blue,
                (true, false, true) => FrequencyInfo.Magenta,
                _ => null,
            };
        }

        public static Color Color(Direction d)
        {
            var s = Signs(d);
            bool x = s.x != 0, y = s.y != 0, z = s.z != 0;
            return (x, y, z) switch
            {
                (false, true, false) => UnityEngine.Color.green,
                (true, false, false) => UnityEngine.Color.red,
                (false, false, true) => UnityEngine.Color.blue,
                (true, true, false) => UnityEngine.Color.yellow,
                (false, true, true) => UnityEngine.Color.cyan,
                (true, false, true) => UnityEngine.Color.magenta,
                _ => UnityEngine.Color.white,
            };
        }
    }
}

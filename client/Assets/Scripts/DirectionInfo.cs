using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    public enum SpireClass { Cardinal, Edge, Vertex }

    /// <summary>
    /// Client-side mirror of the server's Direction helpers (server/src/world.rs).
    /// Axes: North/South = ±Y, East/West = ±X, Forward/Back = ±Z.
    /// Class: 1 axis cardinal, 2 edge, 3 vertex. Color: cardinal Y green, X red, Z blue;
    /// edge XY yellow, YZ cyan, XZ magenta; vertex white. Pure functions only.
    /// </summary>
    public static class DirectionInfo
    {
        public static Vector3Int Signs(Direction d) => d switch
        {
            Direction.North => new(0, 1, 0),
            Direction.South => new(0, -1, 0),
            Direction.East => new(1, 0, 0),
            Direction.West => new(-1, 0, 0),
            Direction.Forward => new(0, 0, 1),
            Direction.Back => new(0, 0, -1),
            Direction.NorthEast => new(1, 1, 0),
            Direction.NorthWest => new(-1, 1, 0),
            Direction.SouthEast => new(1, -1, 0),
            Direction.SouthWest => new(-1, -1, 0),
            Direction.NorthForward => new(0, 1, 1),
            Direction.NorthBack => new(0, 1, -1),
            Direction.SouthForward => new(0, -1, 1),
            Direction.SouthBack => new(0, -1, -1),
            Direction.EastForward => new(1, 0, 1),
            Direction.EastBack => new(1, 0, -1),
            Direction.WestForward => new(-1, 0, 1),
            Direction.WestBack => new(-1, 0, -1),
            Direction.NorthEastForward => new(1, 1, 1),
            Direction.NorthEastBack => new(1, 1, -1),
            Direction.NorthWestForward => new(-1, 1, 1),
            Direction.NorthWestBack => new(-1, 1, -1),
            Direction.SouthEastForward => new(1, -1, 1),
            Direction.SouthEastBack => new(1, -1, -1),
            Direction.SouthWestForward => new(-1, -1, 1),
            Direction.SouthWestBack => new(-1, -1, -1),
            _ => Vector3Int.zero,
        };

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

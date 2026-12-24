using System.Numerics;
using SpacetimeDB;
using SpacetimeDB.Types;

namespace SystemBots;

/// <summary>Helpers for the bot's current world (slice 5: the player row's World coords).</summary>
public static class BotWorld
{
    /// <summary>Surface point a player stands on to use a tunnel (unit × 301), as on the server.</summary>
    public const float PlayerRadius = 301f;
    /// <summary>The server allows 10; bots act within this.</summary>
    public const float UseRange = 6f;

    public static World? Current(DbConnection conn, Identity me)
    {
        if (conn.Db.Player.Identity.Find(me) is not Player p) return null;
        return conn.Db.World.Iter().FirstOrDefault(w => w.X == p.World.X && w.Y == p.World.Y && w.Z == p.World.Z);
    }

    public static string Name(World? w) => w is null ? "?" : $"{w.Name} ({w.X},{w.Y},{w.Z})";

    public static Vector3 Anchor(Spire s) => Vector3.Normalize(Pos(s.SpherePosition)) * PlayerRadius;

    public static Vector3 Pos(Vec3 v) => new(v.X, v.Y, v.Z);

    public static float? TunnelFrequency(Direction d)
    {
        var name = d.ToString();
        bool y = name.Contains("North") || name.Contains("South");
        bool x = name.Contains("East") || name.Contains("West");
        bool z = name.Contains("Forward") || name.Contains("Back");
        return (x, y, z) switch
        {
            (true, false, false) => Frequencies.Parse("Red"),
            (true, true, false) => Frequencies.Parse("Yellow"),
            (false, true, false) => Frequencies.Parse("Green"),
            (false, true, true) => Frequencies.Parse("Cyan"),
            (false, false, true) => Frequencies.Parse("Blue"),
            (true, false, true) => Frequencies.Parse("Magenta"),
            _ => null, // white (vertex)
        };
    }

    public static bool IsCardinal(Direction d) => d is Direction.North or Direction.South or Direction.East
        or Direction.West or Direction.Forward or Direction.Back;
}

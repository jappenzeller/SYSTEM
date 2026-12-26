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

    /// <summary>
    /// Axis signs (x, y, z) of a direction, from its name: axes are colors (X = R, Y = G,
    /// Z = B), e.g. PlusRMinusG = (1, -1, 0).
    /// </summary>
    public static (int x, int y, int z) Signs(Direction d)
    {
        var name = d.ToString();
        int x = 0, y = 0, z = 0;
        for (int i = 0; i < name.Length;)
        {
            int sign = name.AsSpan(i).StartsWith("Plus") ? 1 : -1;
            i += sign > 0 ? 4 : 5;
            switch (name[i++])
            {
                case 'R': x = sign; break;
                case 'G': y = sign; break;
                case 'B': z = sign; break;
            }
        }
        return (x, y, z);
    }

    /// <summary>Signed label in R, G, B order with the real minus sign: +G, +R−G, −R+G+B.</summary>
    public static string Label(Direction d)
    {
        var (x, y, z) = Signs(d);
        var sb = new System.Text.StringBuilder();
        foreach (var (v, a) in new[] { (x, 'R'), (y, 'G'), (z, 'B') })
            if (v != 0) sb.Append(v > 0 ? '+' : '\u2212').Append(a);
        return sb.ToString();
    }

    /// <summary>A direction from its variant name (PlusB) or label (+B, -B, \u2212B); null if none.</summary>
    public static Direction? ParseDirection(string text)
    {
        if (Enum.TryParse<Direction>(text, true, out var d)) return d;
        var norm = text.Replace('\u2212', '-').Replace(" ", "").ToUpperInvariant();
        foreach (var v in Enum.GetValues<Direction>())
            if (Label(v).Replace('\u2212', '-') == norm) return v;
        return null;
    }

    public static float? TunnelFrequency(Direction d)
    {
        var (sx, sy, sz) = Signs(d);
        bool x = sx != 0, y = sy != 0, z = sz != 0;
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

    public static bool IsCardinal(Direction d)
    {
        var (x, y, z) = Signs(d);
        return Math.Abs(x) + Math.Abs(y) + Math.Abs(z) == 1;
    }
}

using SpacetimeDB.Types;

namespace SystemBots;

/// <summary>
/// Mirror of server/src/wave.rs: frequency is an angle on the color wheel in [0, 2π);
/// base colors are exact k·π/3; one matching rule with tolerance 0.01 rad, measured around
/// the circle.
/// </summary>
public static class Frequencies
{
    public const float Tolerance = 0.01f;
    const float Tau = MathF.PI * 2f;

    static readonly (float Frequency, string Name)[] Base =
    {
        (0f, "Red"),
        (MathF.PI / 3f, "Yellow"),
        (2f * MathF.PI / 3f, "Green"),
        (MathF.PI, "Cyan"),
        (4f * MathF.PI / 3f, "Blue"),
        (5f * MathF.PI / 3f, "Magenta"),
    };

    public static float Wrap(float f)
    {
        float w = f % Tau;
        if (w < 0) w += Tau;
        return w >= Tau ? 0f : w;
    }

    public static float Distance(float a, float b)
    {
        float d = MathF.Abs(Wrap(a) - Wrap(b));
        return MathF.Min(d, Tau - d);
    }

    public static bool SameMode(float a, float b) => Distance(a, b) < Tolerance;

    public static string Name(float f)
    {
        foreach (var (bf, name) in Base)
            if (SameMode(bf, f)) return name;
        return $"f={f:F3}";
    }

    /// <summary>Base color by name (case-insensitive), or null.</summary>
    public static float? Parse(string name)
    {
        foreach (var (bf, n) in Base)
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return bf;
        return null;
    }

    public static string Describe(IEnumerable<WaveSample> composition) =>
        string.Join(", ", composition.Select(s => $"{Name(s.Frequency)} {s.Count}"));
}

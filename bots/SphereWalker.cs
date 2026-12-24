using System.Numerics;

namespace SystemBots;

/// <summary>
/// Walks a random path on the surface of a sphere centered at the origin.
/// Keeps the distance from the center it started at. Picks a random target
/// within <see cref="TargetRange"/> units of arc, walks to it along the great
/// circle at a fixed speed, then picks the next target.
/// </summary>
public sealed class SphereWalker
{
    public const float TargetRange = 100f;

    private readonly Random _rng;
    private readonly float _radius;
    private Vector3 _normal;   // unit vector from the center to the walker
    private Vector3 _target;   // unit vector from the center to the target
    private Vector3 _heading;  // unit tangent the walker is facing

    public SphereWalker(Vector3 start, Random rng)
    {
        _rng = rng;
        _radius = start.Length();
        _normal = Vector3.Normalize(start);
        _heading = AnyTangent(_normal);
        PickTarget();
    }

    public Vector3 Position => _normal * _radius;

    /// <summary>Rotation whose up is the surface normal and whose forward (+Z) is the walking direction.</summary>
    public Quaternion Rotation => LookRotation(_heading, _normal);

    public int TargetsReached { get; private set; }

    public void Step(float speed, float dt)
    {
        float stepAngle = speed * dt / _radius;
        float remaining = MathF.Acos(Math.Clamp(Vector3.Dot(_normal, _target), -1f, 1f));
        if (stepAngle >= remaining)
        {
            _normal = _target;
            TargetsReached++;
            PickTarget();
            return;
        }

        Vector3 toward = TangentToward(_normal, _target);
        _normal = Vector3.Normalize(_normal * MathF.Cos(stepAngle) + toward * MathF.Sin(stepAngle));
        _heading = TangentToward(_normal, _target);
    }

    /// <summary>
    /// Walks along the great circle toward the direction of <paramref name="point"/> (any radius)
    /// at <paramref name="speed"/> units of arc per second. Stops on it. Returns the remaining arc.
    /// </summary>
    public float StepToward(Vector3 point, float speed, float dt)
    {
        Vector3 target = Vector3.Normalize(point);
        float remaining = MathF.Acos(Math.Clamp(Vector3.Dot(_normal, target), -1f, 1f));
        float stepAngle = MathF.Min(speed * dt / _radius, remaining);
        if (remaining < 1e-6f) return 0f;
        Vector3 toward = TangentToward(_normal, target);
        _normal = Vector3.Normalize(_normal * MathF.Cos(stepAngle) + toward * MathF.Sin(stepAngle));
        _heading = TangentToward(_normal, target);
        return (remaining - stepAngle) * _radius;
    }

    /// <summary>Jumps to <paramref name="position"/> (e.g. after travel to another world; same radius).</summary>
    public void Teleport(Vector3 position)
    {
        _normal = Vector3.Normalize(position);
        _heading = AnyTangent(_normal);
        PickTarget();
    }

    /// <summary>Walks directly away from the direction of <paramref name="point"/>.</summary>
    public void StepAway(Vector3 point, float speed, float dt)
    {
        Vector3 away = -TangentToward(_normal, Vector3.Normalize(point));
        float stepAngle = speed * dt / _radius;
        _normal = Vector3.Normalize(_normal * MathF.Cos(stepAngle) + away * MathF.Sin(stepAngle));
        _heading = away;
    }

    private void PickTarget()
    {
        // Uniform over the cap of arc radius TargetRange around the current point.
        float maxAngle = TargetRange / _radius;
        float u = (float)_rng.NextDouble();
        float angle = MathF.Acos(1f - u * (1f - MathF.Cos(maxAngle)));
        float bearing = (float)(_rng.NextDouble() * Math.Tau);

        Vector3 e1 = AnyTangent(_normal);
        Vector3 e2 = Vector3.Cross(_normal, e1);
        Vector3 dir = e1 * MathF.Cos(bearing) + e2 * MathF.Sin(bearing);
        _target = Vector3.Normalize(_normal * MathF.Cos(angle) + dir * MathF.Sin(angle));
        _heading = TangentToward(_normal, _target);
    }

    /// <summary>Unit tangent at <paramref name="n"/> pointing along the great circle toward <paramref name="target"/>.</summary>
    private Vector3 TangentToward(Vector3 n, Vector3 target)
    {
        Vector3 t = target - n * Vector3.Dot(n, target);
        return t.LengthSquared() < 1e-12f ? _heading : Vector3.Normalize(t);
    }

    private static Vector3 AnyTangent(Vector3 n)
    {
        Vector3 reference = MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        return Vector3.Normalize(Vector3.Cross(reference, n));
    }

    /// <summary>Same convention as Unity's Quaternion.LookRotation: +Z forward, +Y up, X = up × forward.</summary>
    public static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        Vector3 z = Vector3.Normalize(forward);
        Vector3 x = Vector3.Normalize(Vector3.Cross(up, z));
        Vector3 y = Vector3.Cross(z, x);

        // Rotation matrix with columns x, y, z (m[row][col]).
        float m00 = x.X, m01 = y.X, m02 = z.X;
        float m10 = x.Y, m11 = y.Y, m12 = z.Y;
        float m20 = x.Z, m21 = y.Z, m22 = z.Z;

        float trace = m00 + m11 + m22;
        Quaternion q;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            q = new Quaternion((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            q = new Quaternion(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            q = new Quaternion((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            q = new Quaternion((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
        }
        return Quaternion.Normalize(q);
    }
}

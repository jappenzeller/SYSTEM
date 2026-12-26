using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Mirror of server/src/wave.rs (and bots/Frequencies.cs). Frequency is an angle on the
    /// color wheel in [0, 2π); the six base colors are exact k·π/3; the only matching rule is
    /// a circular distance below Tolerance (0.01 rad). Pure functions and consts only.
    /// </summary>
    public static class FrequencyInfo
    {
        public const float Tolerance = 0.01f;
        public const float Tau = Mathf.PI * 2f;

        // Same f32 arithmetic as the server consts.
        public const float Red = 0f;
        public const float Yellow = Mathf.PI / 3f;
        public const float Green = 2f * Mathf.PI / 3f;
        public const float Cyan = Mathf.PI;
        public const float Blue = 4f * Mathf.PI / 3f;
        public const float Magenta = 5f * Mathf.PI / 3f;

        public static float Wrap(float f)
        {
            float w = f % Tau;
            if (w < 0f) w += Tau;
            return w >= Tau ? 0f : w;
        }

        /// <summary>Shortest distance around the circle, in [0, π].</summary>
        public static float Distance(float a, float b)
        {
            float d = Mathf.Abs(Wrap(a) - Wrap(b));
            return Mathf.Min(d, Tau - d);
        }

        public static bool SameMode(float a, float b) => Distance(a, b) < Tolerance;

        /// <summary>
        /// Mirror of the server's wave::efficiency (M1a harmonics): with Δ the circular distance,
        /// e = w1·(1+cos Δ)/2 + w3·(1+cos 3Δ)/2, w1 = 1 − w3. Same color 1, neighbor 0.75, two
        /// steps 0.25, complement 0 (w3 = 0); white tunnels (null) 0.
        /// </summary>
        public static float Efficiency(float packet, float? tunnel, float w3)
        {
            if (tunnel is not float t) return 0f;
            float d = Distance(packet, t);
            w3 = Mathf.Clamp01(w3);
            float e = (1f - w3) * (1f + Mathf.Cos(d)) / 2f + w3 * (1f + Mathf.Cos(3f * d)) / 2f;
            if (e < 1e-4f) return 0f;
            if (SameMode(packet, t) && w3 == 0f) return 1f;
            return Mathf.Min(e, 1f);
        }

        /// <summary>Base color index 0..5 (Red, Yellow, Green, Cyan, Blue, Magenta), or -1.</summary>
        public static int BaseIndex(float f)
        {
            for (int k = 0; k < 6; k++)
                if (SameMode(k * (Mathf.PI / 3f), f)) return k;
            return -1;
        }

        public static string Name(float f) => BaseIndex(f) switch
        {
            0 => "Red", 1 => "Yellow", 2 => "Green", 3 => "Cyan", 4 => "Blue", 5 => "Magenta",
            _ => $"f={f:F3}",
        };

        /// <summary>Hue color: the angle is the hue. Base angles give the pure RGB primaries
        /// and secondaries (Red 1,0,0 · Yellow 1,1,0 · Green 0,1,0 · …).</summary>
        public static Color HueColor(float f) => Color.HSVToRGB(Wrap(f) / Tau, 1f, 1f);

        /// <summary>
        /// Display color of a composition: hue average weighted by count (vector sum on the
        /// color wheel). Placeholder until mixing is designed. Opposite hues cancel: equal
        /// parts of Green and Magenta give white (no dominant hue).
        /// </summary>
        public static Color DisplayColor(IReadOnlyList<WaveSample> composition)
        {
            float x = 0f, y = 0f, total = 0f;
            foreach (var s in composition)
            {
                float a = Wrap(s.Frequency);
                x += s.Count * Mathf.Cos(a);
                y += s.Count * Mathf.Sin(a);
                total += s.Count;
            }
            if (total <= 0f) return Color.white;
            float strength = Mathf.Sqrt(x * x + y * y) / total; // 1 = single hue, 0 = cancelled
            float hue = Wrap(Mathf.Atan2(y, x));
            return Color.Lerp(Color.white, HueColor(hue), strength);
        }
    }
}

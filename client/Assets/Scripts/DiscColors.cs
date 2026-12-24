using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// A small fixed-capacity composition (frequency, count per color) for the per-frame
    /// paths: no allocation after construction. Samples of the same mode are summed
    /// (FrequencyInfo.SameMode); colors stay sorted by frequency so the signature does not
    /// depend on the order packets joined.
    /// </summary>
    public sealed class DiscColors
    {
        public const int Capacity = 8;

        public readonly float[] Freqs = new float[Capacity];
        public readonly uint[] Counts = new uint[Capacity];
        public int Colors { get; private set; }
        public int Packets { get; private set; }

        public void Clear()
        {
            Colors = 0;
            Packets = 0;
        }

        public void Add(float frequency, uint count)
        {
            if (count == 0) return;
            Packets += (int)count;
            for (int k = 0; k < Colors; k++)
            {
                if (!FrequencyInfo.SameMode(Freqs[k], frequency)) continue;
                Counts[k] += count;
                return;
            }
            if (Colors == Capacity) return;
            int at = Colors;
            float f = FrequencyInfo.Wrap(frequency);
            while (at > 0 && Freqs[at - 1] > f)
            {
                Freqs[at] = Freqs[at - 1];
                Counts[at] = Counts[at - 1];
                at--;
            }
            Freqs[at] = f;
            Counts[at] = count;
            Colors++;
        }

        public void Add(DiscColors other)
        {
            for (int k = 0; k < other.Colors; k++) Add(other.Freqs[k], other.Counts[k]);
        }

        /// <summary>Order-independent hash of colors and counts (cache key for meshes).</summary>
        public ulong Signature()
        {
            ulong h = 1469598103934665603UL;
            for (int k = 0; k < Colors; k++)
            {
                h = (h ^ (ulong)FrequencyInfo.BaseIndex(Freqs[k]) ^ ((ulong)(uint)Mathf.RoundToInt(Freqs[k] * 1000f) << 8)) * 1099511628211UL;
                h = (h ^ Counts[k]) * 1099511628211UL;
            }
            return h;
        }

        /// <summary>Sum of hue colors weighted by packet count (not normalized).</summary>
        public Color WeightedRgb()
        {
            Color sum = Color.clear;
            for (int k = 0; k < Colors; k++) sum += FrequencyInfo.HueColor(Freqs[k]) * Counts[k];
            sum.a = 1f;
            return sum;
        }

        /// <summary>
        /// Additive RGB mix: a count-weighted sum of hue colors scaled so its brightest channel
        /// is 1 (Green + Magenta mixes toward white rather than cancelling).
        /// </summary>
        public static Color Normalized(Color weightedSum)
        {
            float m = Mathf.Max(weightedSum.r, Mathf.Max(weightedSum.g, weightedSum.b));
            if (m <= 0f) return Color.clear;
            return new Color(weightedSum.r / m, weightedSum.g / m, weightedSum.b / m, 1f);
        }

        /// <summary>Trail gradient: the colors spread from head to tail, alpha fading to 0.</summary>
        public void FillTrailGradient(Gradient gradient)
        {
            int n = Mathf.Max(1, Colors);
            var colorKeys = new GradientColorKey[Mathf.Max(2, n)];
            for (int k = 0; k < colorKeys.Length; k++)
            {
                int c = Mathf.Min(k, n - 1);
                Color color = Colors == 0 ? Color.white : FrequencyInfo.HueColor(Freqs[c]);
                float time = colorKeys.Length == 1 ? 0f : k / (float)(colorKeys.Length - 1);
                colorKeys[k] = new GradientColorKey(color, time);
            }
            var alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) };
            gradient.SetKeys(colorKeys, alphaKeys);
        }
    }
}

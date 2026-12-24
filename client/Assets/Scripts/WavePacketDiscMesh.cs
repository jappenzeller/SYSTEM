using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// The wave packet disc, rebuilt from the old client (WavePacketMeshGenerator with the
    /// WavePacketSettings_Source values): a two-sided disc of radius 1 on a 32×32 grid. Each
    /// sample raises a Gaussian ring at a radius set by its hue (Red 0.75 … Magenta 0.125),
    /// height count × 0.00625; each vertex takes the hue color of its nearest ring, brightness
    /// max(0.5, contribution / 5). Vertex colors outside the disc have alpha 0 (the
    /// glow shader adds nothing there). Vertex colors are full hue × brightness; the glow
    /// material sets the intensity. Pure: fills the given mesh.
    /// </summary>
    public static class WavePacketDiscMesh
    {
        public const float DiscRadius = 1f;
        const int Resolution = 32;
        const float OuterRingRadius = 0.75f;  // Red
        const float RingStep = 0.125f;         // per π/3 of hue
        const float RingWidth = 0.03f;
        const float HeightScale = 0.00625f;

        /// <summary>Ring radius for a frequency: Red 0.75, Yellow 0.625 … Magenta 0.125.</summary>
        public static float RingRadius(float frequency) =>
            OuterRingRadius - RingStep * (FrequencyInfo.Wrap(frequency) / (Mathf.PI / 3f));

        public static void Fill(Mesh mesh, IReadOnlyList<WaveSample> composition)
        {
            var colors = new DiscColors();
            foreach (var s in composition) colors.Add(s.Frequency, s.Count);
            Fill(mesh, colors);
        }

        public static void Fill(Mesh mesh, DiscColors composition)
        {
            int grid = Resolution + 1;
            var vertices = new Vector3[grid * grid * 2];
            var colors = new Color[vertices.Length];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[Resolution * Resolution * 12];

            int bottom = grid * grid;
            for (int z = 0; z <= Resolution; z++)
            for (int x = 0; x <= Resolution; x++)
            {
                float u = x / (float)Resolution * 2f - 1f;
                float v = z / (float)Resolution * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                int i = z * grid + x;
                float h = 0f;
                Color c = new Color(0f, 0f, 0f, 0f);
                if (r <= DiscRadius) Sample(r, composition, out h, out c);
                vertices[i] = new Vector3(u * DiscRadius, h, v * DiscRadius);
                vertices[bottom + i] = new Vector3(u * DiscRadius, -h, v * DiscRadius);
                colors[i] = colors[bottom + i] = c;
                normals[i] = Vector3.up;
                normals[bottom + i] = Vector3.down;
            }

            int t = 0;
            for (int z = 0; z < Resolution; z++)
            for (int x = 0; x < Resolution; x++)
            {
                int i = z * grid + x;
                // Top face.
                triangles[t++] = i; triangles[t++] = i + grid; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + grid; triangles[t++] = i + grid + 1;
                // Bottom face, reversed winding.
                int b = bottom + i;
                triangles[t++] = b; triangles[t++] = b + 1; triangles[t++] = b + grid;
                triangles[t++] = b + 1; triangles[t++] = b + grid + 1; triangles[t++] = b + grid;
            }

            mesh.Clear();
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
        }

        static void Sample(float r, DiscColors composition, out float height, out Color color)
        {
            height = 0f;
            color = new Color(0f, 0f, 0f, 0f);
            float closest = float.MaxValue, contribution = 0f;
            for (int k = 0; k < composition.Colors; k++)
            {
                uint count = composition.Counts[k];
                if (count == 0) continue;
                float d = r - RingRadius(composition.Freqs[k]);
                float g = Mathf.Exp(-(d * d) / (2f * RingWidth * RingWidth));
                height += count * HeightScale * g;
                if (Mathf.Abs(d) < closest)
                {
                    closest = Mathf.Abs(d);
                    color = FrequencyInfo.HueColor(composition.Freqs[k]);
                    contribution = count * g;
                }
            }
            float brightness = Mathf.Max(0.5f, Mathf.Clamp01(contribution / 5f));
            color = new Color(color.r * brightness, color.g * brightness, color.b * brightness, 1f);
        }
    }
}

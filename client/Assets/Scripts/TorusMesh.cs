using UnityEngine;

namespace SystemClient
{
    /// <summary>Builds a torus mesh around the local Y axis. Pure: returns a new Mesh each call.</summary>
    public static class TorusMesh
    {
        public static Mesh Build(float ringRadius, float tubeRadius, int segments = 48, int sides = 12)
        {
            var vertices = new Vector3[(segments + 1) * (sides + 1)];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[segments * sides * 6];

            int v = 0;
            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                var center = new Vector3(Mathf.Cos(a) * ringRadius, 0f, Mathf.Sin(a) * ringRadius);
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int j = 0; j <= sides; j++, v++)
                {
                    float b = (float)j / sides * Mathf.PI * 2f;
                    var n = outward * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                    vertices[v] = center + n * tubeRadius;
                    normals[v] = n;
                    uvs[v] = new Vector2((float)i / segments, (float)j / sides);
                }
            }

            int t = 0;
            for (int i = 0; i < segments; i++)
            for (int j = 0; j < sides; j++)
            {
                int a0 = i * (sides + 1) + j, a1 = a0 + 1;
                int b0 = (i + 1) * (sides + 1) + j, b1 = b0 + 1;
                triangles[t++] = a0; triangles[t++] = a1; triangles[t++] = b0;
                triangles[t++] = b0; triangles[t++] = a1; triangles[t++] = b1;
            }

            var mesh = new Mesh { name = "TunnelRing" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            var colors = new Color[vertices.Length];
            for (int c = 0; c < colors.Length; c++) colors[c] = Color.white; // the glow shader multiplies by vertex color
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

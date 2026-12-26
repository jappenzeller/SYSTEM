using System.Collections.Generic;

using UnityEditor;
using UnityEngine;

namespace SystemClient.Editor
{
    /// <summary>
    /// Visuals pass 3: builds the generated assets of the probe and the storage orbital and
    /// their prefabs. Called by SceneBuilder (the source of truth); also from the menu.
    /// - Meshes/ProbeVisor.asset: a partial torus (the visor arc) around local up, centered on
    ///   +forward.
    /// - Meshes/Orbital_l{l}_m{m}.asset: the surface r(θ, φ) = r0 + s·|Y_l^m(θ, φ)| (real
    ///   spherical harmonic, θ from local up), in two submeshes: where Y ≥ 0 (for l=2, m=0 the
    ///   two lobes) and where Y &lt; 0 (the waist ring), so each can take its own color.
    /// - Prefabs/PlayerProbe.prefab (PlayerProbeView) and Prefabs/StorageOrbital.prefab.
    /// </summary>
    public static class ProbeAssets
    {
        const string MeshFolder = "Assets/Meshes";
        const string PrefabFolder = "Assets/Prefabs";
        public const string ProbePrefabPath = PrefabFolder + "/PlayerProbe.prefab";
        public const string StoragePrefabPath = PrefabFolder + "/StorageOrbital.prefab";

        /// <summary>Storage: l = 2, m = 0 (d_z²), about 3 tall.</summary>
        public const int StorageL = 2, StorageM = 0;
        public const float StorageR0 = 0.15f, StorageS = 2.14f;
        public const int OrbitalResolution = 64;

        [MenuItem("SYSTEM/Generate Orbital Mesh (l=2, m=0)")]
        static void GenerateStorageOrbitalMenu() => GetOrbitalMesh(StorageL, StorageM, StorageR0, StorageS, OrbitalResolution);

        // ---- Real spherical harmonics -------------------------------------------------------

        /// <summary>Associated Legendre P_l^m(x), m ≥ 0, without the Condon–Shortley phase.</summary>
        static double Legendre(int l, int m, double x)
        {
            double pmm = 1.0;
            if (m > 0)
            {
                double somx2 = System.Math.Sqrt((1.0 - x) * (1.0 + x));
                double fact = 1.0;
                for (int i = 1; i <= m; i++) { pmm *= fact * somx2; fact += 2.0; }
            }
            if (l == m) return pmm;
            double pmmp1 = x * (2 * m + 1) * pmm;
            if (l == m + 1) return pmmp1;
            double pll = 0;
            for (int ll = m + 2; ll <= l; ll++)
            {
                pll = ((2 * ll - 1) * x * pmmp1 - (ll + m - 1) * pmm) / (ll - m);
                pmm = pmmp1;
                pmmp1 = pll;
            }
            return pll;
        }

        static double Factorial(int n)
        {
            double f = 1;
            for (int i = 2; i <= n; i++) f *= i;
            return f;
        }

        /// <summary>Real spherical harmonic Y_l^m(θ, φ) (orthonormal; m &lt; 0 uses sin).</summary>
        public static double RealY(int l, int m, double theta, double phi)
        {
            int am = System.Math.Abs(m);
            double k = System.Math.Sqrt((2 * l + 1) / (4 * System.Math.PI) * Factorial(l - am) / Factorial(l + am));
            double p = Legendre(l, am, System.Math.Cos(theta));
            if (m == 0) return k * p;
            return System.Math.Sqrt(2) * k * p * (m > 0 ? System.Math.Cos(am * phi) : System.Math.Sin(am * phi));
        }

        // ---- Meshes -------------------------------------------------------------------------

        public static Mesh GetOrbitalMesh(int l, int m, float r0, float s, int resolution)
        {
            EnsureFolder(MeshFolder);
            string path = $"{MeshFolder}/Orbital_l{l}_m{m}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null;
            if (create) mesh = new Mesh();
            mesh.Clear();
            mesh.name = $"Orbital_l{l}_m{m}";

            int rings = resolution / 2, segs = resolution;
            var verts = new List<Vector3>();
            var signs = new List<double>();
            for (int i = 0; i <= rings; i++)
            {
                double theta = System.Math.PI * i / rings;
                for (int j = 0; j <= segs; j++)
                {
                    double phi = 2 * System.Math.PI * j / segs;
                    double y = RealY(l, m, theta, phi);
                    float r = r0 + s * (float)System.Math.Abs(y);
                    var dir = new Vector3(
                        (float)(System.Math.Sin(theta) * System.Math.Cos(phi)),
                        (float)System.Math.Cos(theta),
                        (float)(System.Math.Sin(theta) * System.Math.Sin(phi)));
                    verts.Add(dir * r);
                    signs.Add(y);
                }
            }
            var positive = new List<int>();
            var negative = new List<int>();
            for (int i = 0; i < rings; i++)
            for (int j = 0; j < segs; j++)
            {
                int a = i * (segs + 1) + j, b = a + segs + 1;
                double mid = signs[a] + signs[a + 1] + signs[b] + signs[b + 1];
                var list = mid >= 0 ? positive : negative;
                list.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
            }
            mesh.SetVertices(verts);
            var colors = new Color[verts.Count];
            for (int c = 0; c < colors.Length; c++) colors[c] = Color.white;
            mesh.colors = colors;
            mesh.subMeshCount = 2;
            mesh.SetTriangles(positive, 0);
            mesh.SetTriangles(negative, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh, path);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static Mesh GetVisorMesh(float radius, float thickness, float degrees)
        {
            EnsureFolder(MeshFolder);
            const string path = MeshFolder + "/ProbeVisor.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null;
            if (create) mesh = new Mesh();
            mesh.Clear();
            mesh.name = "ProbeVisor";
            const int segments = 16, sides = 8;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            float half = degrees * 0.5f * Mathf.Deg2Rad;
            for (int i = 0; i <= segments; i++)
            {
                // Around local up, centered on +forward (angle 0 = +Z).
                float a = Mathf.Lerp(-half, half, (float)i / segments);
                var outward = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var center = outward * radius;
                for (int j = 0; j <= sides; j++)
                {
                    float b = (float)j / sides * Mathf.PI * 2f;
                    var n = outward * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                    verts.Add(center + n * thickness);
                    normals.Add(n);
                }
            }
            for (int i = 0; i < segments; i++)
            for (int j = 0; j < sides; j++)
            {
                int a0 = i * (sides + 1) + j, a1 = a0 + 1, b0 = a0 + sides + 1, b1 = b0 + 1;
                tris.AddRange(new[] { a0, a1, b0, b0, a1, b1 });
            }
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            var colors = new Color[verts.Count];
            for (int c = 0; c < colors.Length; c++) colors[c] = Color.white;
            mesh.colors = colors;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh, path);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        // ---- Prefabs ------------------------------------------------------------------------

        /// <summary>Builds (or rebuilds) Prefabs/PlayerProbe.prefab.</summary>
        public static GameObject BuildProbePrefab(ProbeSettings settings, Material solidMat, Material glowMat,
            Material visorMat, Material textMat, Font font)
        {
            EnsureFolder(PrefabFolder);
            var sphereMesh = GetWhiteSphere();
            // The unit sphere has diameter 1; the core transform scales it to coreDiameter.
            var root = new GameObject("PlayerProbe");
            var core = new GameObject("Core");
            core.transform.SetParent(root.transform, false);

            var solid = MeshChild(core.transform, "Solid", sphereMesh, solidMat);
            var glow = MeshChild(core.transform, "Glow", sphereMesh, glowMat);
            // The visor arc sits on the front of the core (unit core: radius 0.5).
            var visor = MeshChild(core.transform, "Visor", GetVisorMesh(0.5f, settings.visorThickness, settings.visorArcDegrees), visorMat);

            var sats = new Transform[6];
            for (int i = 0; i < 6; i++)
                sats[i] = MeshChild(root.transform, $"Satellite {i}", sphereMesh, solidMat).transform;

            var plateGo = new GameObject("Nameplate");
            plateGo.transform.SetParent(root.transform, false);
            var plate = plateGo.AddComponent<TextMesh>();
            plate.font = font;
            plate.fontSize = 48;
            plate.anchor = TextAnchor.MiddleCenter;
            plate.alignment = TextAlignment.Center;
            plate.color = Color.white;
            plateGo.GetComponent<MeshRenderer>().sharedMaterial = textMat;

            var view = root.AddComponent<PlayerProbeView>();
            var so = new SerializedObject(view);
            so.FindProperty("settings").objectReferenceValue = settings;
            so.FindProperty("core").objectReferenceValue = core.transform;
            so.FindProperty("coreSolid").objectReferenceValue = solid;
            so.FindProperty("coreGlow").objectReferenceValue = glow;
            so.FindProperty("visor").objectReferenceValue = visor;
            var satProp = so.FindProperty("satellites");
            satProp.arraySize = 6;
            for (int i = 0; i < 6; i++) satProp.GetArrayElementAtIndex(i).objectReferenceValue = sats[i];
            so.FindProperty("nameplate").objectReferenceValue = plate;
            so.FindProperty("textMaterial").objectReferenceValue = textMat;
            so.ApplyModifiedPropertiesWithoutUndo();

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, ProbePrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>Builds (or rebuilds) Prefabs/StorageOrbital.prefab: Body (two submeshes) and Label.</summary>
        public static GameObject BuildStoragePrefab(Material orbitalMat, Material textMat, Font font)
        {
            EnsureFolder(PrefabFolder);
            var root = new GameObject("StorageOrbital");
            var body = new GameObject("Body");
            body.transform.SetParent(root.transform, false);
            body.AddComponent<MeshFilter>().sharedMesh = GetOrbitalMesh(StorageL, StorageM, StorageR0, StorageS, OrbitalResolution);
            var r = body.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { orbitalMat, orbitalMat };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(root.transform, false);
            var label = labelGo.AddComponent<TextMesh>();
            label.font = font;
            label.fontSize = 48;
            label.characterSize = 0.05f;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = Color.white;
            labelGo.GetComponent<MeshRenderer>().sharedMaterial = textMat;

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, StoragePrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static MeshRenderer MeshChild(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        /// <summary>The built-in sphere with white vertex colors (the glow shader multiplies by them).</summary>
        static Mesh GetWhiteSphere()
        {
            EnsureFolder(MeshFolder);
            const string path = MeshFolder + "/ProbeSphere.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null) return mesh;
            mesh = Object.Instantiate(PrimitiveMesh(PrimitiveType.Sphere));
            mesh.name = "ProbeSphere";
            var colors = new Color[mesh.vertexCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = Color.white;
            mesh.colors = colors;
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        static Mesh PrimitiveMesh(PrimitiveType type)
        {
            var go = GameObject.CreatePrimitive(type);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(go);
            return mesh;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}

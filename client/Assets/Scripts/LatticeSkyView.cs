using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Visuals pass 2: feeds the LatticeSky skybox. Owns a runtime copy of the sky material and
    /// makes it RenderSettings.skybox; rebuilds SkyModel on world change, World insert and Tunnel
    /// insert/update (marked dirty, rebuilt once in LateUpdate) and uploads the Sky entries as two
    /// float4[64] arrays: (position xyz, state code) and (color rgb × 1/k, charge). Geometry entries
    /// (hybrid pass) are not uploaded. Arrays and settings are set again every frame (no
    /// allocation): a shader reimport drops the arrays, and SkySettings can be tuned live.
    /// </summary>
    public sealed class LatticeSkyView : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] SkySettings settings;
        [Tooltip("Template LatticeSky material (also the edit-time skybox).")]
        [SerializeField] Material skyMaterial;
        [Tooltip("Optional background cubemap; replaces the procedural stars when set.")]
        [SerializeField] Cubemap backgroundCubemap;

        static readonly int EntryPosId = Shader.PropertyToID("_EntryPos");
        static readonly int EntryColorId = Shader.PropertyToID("_EntryColor");
        static readonly int EntryCountId = Shader.PropertyToID("_EntryCount");
        static readonly int WorldRadiusId = Shader.PropertyToID("_WorldRadius");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int CubemapId = Shader.PropertyToID("_Cubemap");
        static readonly int UseCubemapId = Shader.PropertyToID("_UseCubemap");
        static readonly int CubemapIntensityId = Shader.PropertyToID("_CubemapIntensity");
        static readonly int StarDensityId = Shader.PropertyToID("_StarDensity");
        static readonly int StarProbabilityId = Shader.PropertyToID("_StarProbability");
        static readonly int StarBrightnessId = Shader.PropertyToID("_StarBrightness");
        static readonly int StarSizeId = Shader.PropertyToID("_StarSize");
        static readonly int RingWidthId = Shader.PropertyToID("_RingWidth");
        static readonly int RingMinPixelsId = Shader.PropertyToID("_RingMinPixels");
        static readonly int DiscOcclusionId = Shader.PropertyToID("_DiscOcclusion");
        static readonly int LinkedIntensityId = Shader.PropertyToID("_LinkedIntensity");
        static readonly int LinkedGlowIntensityId = Shader.PropertyToID("_LinkedGlowIntensity");
        static readonly int LinkedGlowFalloffId = Shader.PropertyToID("_LinkedGlowFalloff");
        static readonly int UnlinkedIntensityId = Shader.PropertyToID("_UnlinkedIntensity");
        static readonly int DashIntensityId = Shader.PropertyToID("_DashIntensity");
        static readonly int ArcIntensityId = Shader.PropertyToID("_ArcIntensity");
        static readonly int DashCountId = Shader.PropertyToID("_DashCount");

        readonly SkyModel model = new SkyModel();
        readonly List<SkyModel.TunnelInput> tunnels = new List<SkyModel.TunnelInput>(26);
        readonly Dictionary<uint, WorldStatus> statuses = new Dictionary<uint, WorldStatus>();
        readonly Vector4[] positions = new Vector4[SkyModel.Capacity];
        readonly Vector4[] colors = new Vector4[SkyModel.Capacity];
        Material instance;
        int uploaded;
        bool dirty = true;

        /// <summary>The model of the last rebuild (for checks and the hybrid pass).</summary>
        public SkyModel Model => model;

        void Awake()
        {
            instance = new Material(skyMaterial) { name = skyMaterial.name + " (runtime)" };
            RenderSettings.skybox = instance;
            ApplySettings();
            Upload(0);

            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += MarkDirty;
            currentWorld.WorldChanged += MarkDirty;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= MarkDirty;
            currentWorld.WorldChanged -= MarkDirty;
            if (RenderSettings.skybox == instance) RenderSettings.skybox = skyMaterial;
            if (instance != null) Destroy(instance);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.World.OnInsert += (_, _) => MarkDirty();
            conn.Db.Tunnel.OnInsert += (_, _) => MarkDirty();
            conn.Db.Tunnel.OnUpdate += (_, _, _) => MarkDirty();
            conn.Db.WorldState.OnInsert += (_, _) => MarkDirty();
            conn.Db.WorldState.OnUpdate += (_, _, _) => MarkDirty();
            conn.Db.WorldState.OnDelete += (_, _) => MarkDirty();
        }

        void MarkDirty() => dirty = true;

        void LateUpdate()
        {
            ApplySettings();
            if (dirty) Rebuild();
            // Arrays are set again every frame (no allocation): a shader reimport drops them.
            SetArrays();
        }

        void Rebuild()
        {
            dirty = false;
            var conn = bootstrap.Connection;
            if (conn == null || !bootstrap.SubscriptionApplied || currentWorld.WorldId is not uint worldId)
            {
                Upload(0);
                return;
            }

            tunnels.Clear();
            foreach (var spire in conn.Db.Spire.WorldId.Filter(worldId))
            {
                var t = conn.Db.Tunnel.SpireId.Find(spire.SpireId);
                if (t != null) tunnels.Add(new SkyModel.TunnelInput { Direction = spire.Direction, Tunnel = t });
            }
            statuses.Clear();
            foreach (var ws in conn.Db.WorldState.Iter()) statuses[ws.WorldId] = ws.State;
            var c = currentWorld.Coords;
            model.Build(new Vector3Int(c.X, c.Y, c.Z), worldId, conn.Db.World.Iter(), tunnels, settings, statuses);

            int n = 0;
            var entries = model.Entries;
            for (int i = 0; i < entries.Count && n < SkyModel.Capacity; i++)
            {
                var e = entries[i];
                if (e.Renderer != SkyRenderer.Sky) continue;
                float fade = 1f / Mathf.Max(1f, e.Distance);
                if (e.State == SkyEntryState.Isolated || e.State == SkyEntryState.Collapsed) fade *= e.Intensity;
                positions[n] = new Vector4(e.Position.x, e.Position.y, e.Position.z, (float)e.State);
                colors[n] = new Vector4(e.Color.r * fade, e.Color.g * fade, e.Color.b * fade, e.Charge);
                n++;
            }
            Upload(n);
        }

        void Upload(int count)
        {
            for (int i = count; i < SkyModel.Capacity; i++) { positions[i] = Vector4.zero; colors[i] = Vector4.zero; }
            uploaded = count;
            SetArrays();
        }

        void SetArrays()
        {
            int count = uploaded;
            instance.SetVectorArray(EntryPosId, positions);
            instance.SetVectorArray(EntryColorId, colors);
            instance.SetFloat(EntryCountId, count);
        }

        void ApplySettings()
        {
            var s = settings;
            instance.SetFloat(WorldRadiusId, WorldConstants.WorldRadius);
            instance.SetColor(BaseColorId, s.baseColor);
            bool cube = backgroundCubemap != null;
            if (cube) instance.SetTexture(CubemapId, backgroundCubemap);
            instance.SetFloat(UseCubemapId, cube ? 1f : 0f);
            instance.SetFloat(CubemapIntensityId, s.cubemapIntensity);
            instance.SetFloat(StarDensityId, s.starDensity);
            instance.SetFloat(StarProbabilityId, s.starProbability);
            instance.SetFloat(StarBrightnessId, s.starBrightness);
            instance.SetFloat(StarSizeId, s.starSize);
            instance.SetFloat(RingWidthId, s.ringWidth);
            instance.SetFloat(RingMinPixelsId, s.ringMinPixels);
            instance.SetFloat(DiscOcclusionId, s.discOcclusion);
            instance.SetFloat(LinkedIntensityId, s.linkedIntensity);
            instance.SetFloat(LinkedGlowIntensityId, s.linkedGlowIntensity);
            instance.SetFloat(LinkedGlowFalloffId, s.linkedGlowFalloff);
            instance.SetFloat(UnlinkedIntensityId, s.unlinkedIntensity);
            instance.SetFloat(DashIntensityId, s.potentialDashIntensity);
            instance.SetFloat(ArcIntensityId, s.potentialArcIntensity);
            instance.SetFloat(DashCountId, s.dashCount);
        }
    }
}

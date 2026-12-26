using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One visual per storage_device row on the current world (any owner). Visuals pass 3: an
    /// orbital (prefab Prefabs/StorageOrbital.prefab: the d_z² surface r = r0 + s·|Y_2^0|, two
    /// lobes along the surface normal and a ring around the waist, about 3 tall, standing on the
    /// ground) on the semi-opaque disc material (SYSTEM/DiscBody). The lobes take the color with
    /// the most packets, the ring the second color if there is one; the glow grows with the
    /// fill (the fullest color's count / 1000) and a full device sits just above bloom; reserved
    /// packets add a faint pulse. Owner label (name and landed total, "+reserved"), depth-tested
    /// (SYSTEM/TextWorld) so the planet hides it, fading with distance. Tunables: GlowSettings.
    /// </summary>
    public sealed class StorageRegistry : MonoBehaviour
    {
        public const uint Capacity = 1000;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] GlowSettings settings;
        [Tooltip("Prefabs/StorageOrbital.prefab: children Body (two submeshes) and Label.")]
        [SerializeField] GameObject devicePrefab;
        [Tooltip("SYSTEM/TextWorld material; its font texture is set at runtime.")]
        [SerializeField] Material textMaterial;
        [Tooltip("Orbital center above the device position (the position is 1 above the surface; lobes reach 1.5 from the center).")]
        [SerializeField] float centerLift = 0.5f;
        [SerializeField] float labelHeight = 2.4f;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        sealed class DeviceVisual
        {
            public GameObject Root;
            public MeshRenderer Body;
            public TextMesh Label;
            public Color Lobes, Ring;
            public float Fill;
            public bool Reserved;
        }

        readonly Dictionary<ulong, DeviceVisual> devices = new();
        MaterialPropertyBlock block;
        Material labelMaterial;

        public int Count => devices.Count;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            if (labelMaterial != null) Destroy(labelMaterial);
        }

        void Rebuild()
        {
            foreach (var id in new List<ulong>(devices.Keys)) Remove(id);
            SyncAll();
        }

        void SyncAll()
        {
            if (bootstrap.Connection == null || currentWorld.WorldId is not uint world) return;
            foreach (var d in bootstrap.Connection.Db.StorageDevice.Iter())
                if (d.WorldId == world) Upsert(d);
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.StorageDevice.OnInsert += (_, row) => Upsert(row);
            conn.Db.StorageDevice.OnUpdate += (_, _, row) => Upsert(row);
            conn.Db.StorageDevice.OnDelete += (_, row) => Remove(row.DeviceId);
            conn.Db.Player.OnUpdate += (_, o, n) => { if (o.Name != n.Name) SyncAll(); };
        }

        void Upsert(StorageDevice row)
        {
            if (!currentWorld.IsCurrent(row.WorldId)) { Remove(row.DeviceId); return; }
            if (!devices.TryGetValue(row.DeviceId, out var v)) v = devices[row.DeviceId] = Create(row);

            var p = new Vector3(row.Position.X, row.Position.Y, row.Position.Z);
            v.Root.transform.SetPositionAndRotation(p + p.normalized * centerLift, Quaternion.FromToRotation(Vector3.up, p.normalized));

            uint landed = Total(row.Composition), reserved = Total(row.Reserved);
            string owner = bootstrap.Connection?.Db.Player.Identity.Find(row.Owner)?.Name ?? "device";
            v.Label.text = reserved > 0 ? $"{owner}\n{landed}  +{reserved}" : $"{owner}\n{landed}";

            // Lobes: the color with the most packets; ring: the second (else the same).
            WaveSample first = null, second = null;
            foreach (var s in row.Composition)
            {
                if (s.Count == 0) continue;
                if (first == null || s.Count > first.Count) { second = first; first = s; }
                else if (second == null || s.Count > second.Count) second = s;
            }
            v.Lobes = first != null ? FrequencyInfo.HueColor(first.Frequency) : settings.storageEmptyColor;
            v.Ring = second != null ? FrequencyInfo.HueColor(second.Frequency) : v.Lobes;
            v.Fill = first != null ? Mathf.Clamp01((float)first.Count / Capacity) : 0f;
            v.Reserved = reserved > 0;
        }

        DeviceVisual Create(StorageDevice row)
        {
            var root = Instantiate(devicePrefab, transform);
            root.name = $"Storage {row.DeviceId}";
            var label = root.transform.Find("Label").GetComponent<TextMesh>();
            label.transform.localPosition = Vector3.up * labelHeight;
            if (labelMaterial == null && textMaterial != null)
                labelMaterial = new Material(textMaterial) { mainTexture = label.font.material.mainTexture };
            if (labelMaterial != null) label.GetComponent<MeshRenderer>().sharedMaterial = labelMaterial;
            return new DeviceVisual
            {
                Root = root,
                Body = root.transform.Find("Body").GetComponent<MeshRenderer>(),
                Label = label,
            };
        }

        void Remove(ulong id)
        {
            if (!devices.Remove(id, out var v)) return;
            Destroy(v.Root);
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 2f * Mathf.PI / Mathf.Max(0.1f, settings.storagePulsePeriod));
            foreach (var v in devices.Values)
            {
                float glow = Mathf.Lerp(settings.storageGlowEmpty, settings.storageGlowFull, v.Fill)
                             + (v.Reserved ? settings.storageReservedPulse * pulse : 0f);
                block.Clear();
                block.SetColor(ColorId, v.Lobes);
                block.SetFloat(IntensityId, glow);
                v.Body.SetPropertyBlock(block, 0);
                block.Clear();
                block.SetColor(ColorId, v.Ring);
                block.SetFloat(IntensityId, glow);
                v.Body.SetPropertyBlock(block, 1);

                if (cam == null) continue;
                var t = v.Label.transform;
                t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, cam.transform.up);
                float d = Vector3.Distance(cam.transform.position, t.position);
                var c = Color.white;
                c.a = 1f - Mathf.InverseLerp(settings.storageLabelFadeStart, settings.storageLabelFadeEnd, d);
                v.Label.color = c;
            }
        }

        static uint Total(List<WaveSample> c)
        {
            uint n = 0;
            foreach (var s in c) n += s.Count;
            return n;
        }
    }
}

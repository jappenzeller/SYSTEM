using System.Collections.Generic;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// One visual per storage_device row on the current world (any owner): a short code-built
    /// cylinder (about 2 units tall) standing on the surface at the device's Position, tinted
    /// by the color it holds most of (grey when empty), with a billboard label of the landed
    /// total and "+reserved". Updated on row changes, removed on delete.
    /// </summary>
    public sealed class StorageRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [Tooltip("Base material (URP Lit); each device gets an instance tinted by its main color.")]
        [SerializeField] Material deviceMaterial;
        [SerializeField] Font labelFont;
        [SerializeField] Vector3 size = new(1.4f, 1f, 1.4f);
        [SerializeField] float labelHeight = 2.6f;

        sealed class DeviceVisual
        {
            public GameObject Root;
            public Material Material;
            public TextMesh Label;
        }

        readonly Dictionary<ulong, DeviceVisual> devices = new();

        public int Count => devices.Count;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += Rebuild;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= Rebuild;
            foreach (var d in devices.Values) Destroy(d.Material);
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
        }

        void Upsert(StorageDevice row)
        {
            if (!currentWorld.IsCurrent(row.WorldId)) { Remove(row.DeviceId); return; }
            if (!devices.TryGetValue(row.DeviceId, out var v)) v = devices[row.DeviceId] = Create(row);

            var landed = Total(row.Composition);
            var reserved = Total(row.Reserved);
            v.Label.text = reserved > 0 ? $"{landed}  +{reserved}" : $"{landed}";
            v.Material.SetColor("_BaseColor", MainColor(row.Composition, row.Reserved));
        }

        DeviceVisual Create(StorageDevice row)
        {
            var p = new Vector3(row.Position.X, row.Position.Y, row.Position.Z);
            var up = p.normalized;
            var rotation = Quaternion.FromToRotation(Vector3.up, up);

            var root = new GameObject($"Storage {row.DeviceId}");
            root.transform.SetParent(transform, false);
            // The player's position is 1 unit above the surface, so a 2-unit cylinder centered
            // there stands on the ground.
            root.transform.SetPositionAndRotation(p, rotation);

            var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            body.name = "Body";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = size;
            var mat = new Material(deviceMaterial) { name = $"Storage {row.DeviceId}" };
            body.GetComponent<MeshRenderer>().sharedMaterial = mat;

            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.localPosition = Vector3.up * labelHeight;
            var label = labelGo.AddComponent<TextMesh>();
            label.font = labelFont;
            label.GetComponent<MeshRenderer>().sharedMaterial = labelFont.material;
            label.fontSize = 48;
            label.characterSize = 0.06f;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = Color.white;

            return new DeviceVisual { Root = root, Material = mat, Label = label };
        }

        void Remove(ulong id)
        {
            if (!devices.Remove(id, out var v)) return;
            Destroy(v.Root);
            Destroy(v.Material);
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var v in devices.Values)
            {
                var t = v.Label.transform;
                t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, cam.transform.up);
            }
        }

        static uint Total(List<WaveSample> c)
        {
            uint n = 0;
            foreach (var s in c) n += s.Count;
            return n;
        }

        /// <summary>Hue of the landed color with the most packets; reserved if nothing landed; grey if empty.</summary>
        static Color MainColor(List<WaveSample> landed, List<WaveSample> reserved)
        {
            var src = landed.Count > 0 ? landed : reserved;
            WaveSample best = null;
            foreach (var s in src) if (best == null || s.Count > best.Count) best = s;
            return best == null ? new Color(0.5f, 0.5f, 0.5f) : FrequencyInfo.HueColor(best.Frequency);
        }
    }
}

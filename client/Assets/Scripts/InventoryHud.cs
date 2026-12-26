using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// The local player's crystal and inventory: one row per color (swatch, name, count),
    /// then total / 300 and reserved packets as "incoming". Rebuilt when the local inventory
    /// or crystal rows change. Hidden until the local player has an inventory row.
    /// Slice 4: the local storage device's contents (per color, total, +reserved), and the
    /// nearest tunnel's color, status and charge (refreshed a few times a second).
    /// Slice 5: the nearest tunnel is on the current world; Active tunnels show their linked world.
    /// M1a: the tunnel line warns below tuning.keeper_threshold and shows what a charge would do:
    /// points for the inventory (C) and, if it's on this world, the device (V), packets ×
    /// efficiency / 5 capped at the deficit (LivingRules.ExpectedCharge). C and V open the
    /// charge menu (ChargeMenu), which can charge any tunnel on the world. A device stream line: "Shipping N of M to ...".
    /// </summary>
    public sealed class InventoryHud : MonoBehaviour
    {
        public const uint Cap = 300;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] GameObject panelRoot;
        [SerializeField] Text headerText;
        [SerializeField] Text totalText;
        [Tooltip("Parent of the per-color rows (vertical layout).")]
        [SerializeField] RectTransform rowsParent;
        [SerializeField] Font font;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] Text storageText;
        [SerializeField] Text tunnelText;
        [Tooltip("Slice 5b: the local outbound stream.")]
        [SerializeField] Text outboundText;
        [Tooltip("M1a: the local device stream.")]
        [SerializeField] Text deviceStreamText;
        [SerializeField] float tunnelRefreshSeconds = 0.25f;

        readonly List<GameObject> rows = new();
        bool dirty = true;
        bool storageDirty = true;
        float nextTunnelRefresh;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += MarkDirty;
            panelRoot.SetActive(false);
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= MarkDirty;
        }

        void MarkDirty() => dirty = storageDirty = true;

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Inventory.OnInsert += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Inventory.OnUpdate += (_, _, row) => MarkIfLocal(row.Owner);
            conn.Db.Inventory.OnDelete += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Crystal.OnInsert += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Crystal.OnDelete += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.StorageDevice.OnInsert += (_, row) => MarkStorageIfLocal(row.Owner);
            conn.Db.StorageDevice.OnUpdate += (_, _, row) => MarkStorageIfLocal(row.Owner);
            conn.Db.StorageDevice.OnDelete += (_, row) => MarkStorageIfLocal(row.Owner);
            conn.Db.Tunnel.OnUpdate += (_, _, _) => nextTunnelRefresh = 0f;
        }

        void MarkStorageIfLocal(Identity owner)
        {
            if (bootstrap.LocalIdentity == owner) storageDirty = true;
        }

        void MarkIfLocal(Identity owner)
        {
            if (bootstrap.LocalIdentity == owner) dirty = true;
        }

        void Update()
        {
            if (bootstrap.Connection == null || bootstrap.LocalIdentity is not Identity me) return;
            if (storageDirty) { storageDirty = false; UpdateStorage(me); }
            if (Time.unscaledTime >= nextTunnelRefresh)
            {
                nextTunnelRefresh = Time.unscaledTime + tunnelRefreshSeconds;
                UpdateTunnel(me);
                UpdateOutbound(me);
                UpdateDeviceStream(me);
                if (panelRoot.activeSelf) UpdateTotal(me);
            }
            if (!dirty) return;
            dirty = false;

            var inv = bootstrap.Connection.Db.Inventory.Owner.Find(me);
            panelRoot.SetActive(inv != null);
            if (inv == null) return;

            var crystals = new List<string>();
            foreach (var c in bootstrap.Connection.Db.Crystal.Owner.Filter(me)) crystals.Add(FrequencyInfo.Name(c.Frequency));
            headerText.text = crystals.Count == 0 ? "Crystal: none" : $"Crystal: {string.Join(", ", crystals)}";

            foreach (var r in rows) Destroy(r);
            rows.Clear();
            foreach (var s in inv.Composition) rows.Add(MakeRow(s));

            UpdateTotal(me);
        }

        /// <summary>
        /// Visuals pass 3: "total / 300", then "+N arriving" (your mining flights in the air) and
        /// "N sending" (your outbound stream's remainder plus your transfers in flight from the
        /// inventory: storage sends and your own charges; a device's sends are not counted).
        /// inventory.reserved_packets mixes both, so it isn't shown.
        /// </summary>
        void UpdateTotal(Identity me)
        {
            var conn = bootstrap.Connection;
            var inv = conn.Db.Inventory.Owner.Find(me);
            if (inv == null) return;
            uint arriving = 0, sending = 0;
            foreach (var f in conn.Db.PacketFlight.Iter())
                if (f.Owner == me) foreach (var s in f.Composition) arriving += s.Count;
            if (conn.Db.OutboundStream.Owner.Find(me) is OutboundStream st)
                foreach (var s in st.Remaining) sending += s.Count;
            foreach (var t in conn.Db.NetworkTransfer.Owner.Filter(me))
                if (!(t.Kind == TransferKind.Charge && t.DeviceId != null))
                    foreach (var s in t.Composition) sending += s.Count;
            var text = $"{inv.TotalPackets} / {Cap}";
            if (arriving > 0) text += $"   +{arriving} arriving";
            if (sending > 0) text += $"   {sending} sending";
            totalText.text = text;
        }

        void UpdateStorage(Identity me)
        {
            var d = bootstrap.Connection.Db.StorageDevice.Owner.Find(me);
            if (d == null) { storageText.text = "Storage: none (P to place)"; return; }
            uint landed = 0, reserved = 0;
            var parts = new List<string>();
            foreach (var s in d.Composition) { landed += s.Count; parts.Add($"{FrequencyInfo.Name(s.Frequency)} {s.Count}"); }
            foreach (var s in d.Reserved) reserved += s.Count;
            string colors = parts.Count > 0 ? string.Join(", ", parts) : "empty";
            storageText.text = reserved > 0
                ? $"Storage: {colors}\n{landed} stored   +{reserved} in transit"
                : $"Storage: {colors}\n{landed} stored";
        }

        void UpdateTunnel(Identity me)
        {
            var avatar = registry.AvatarOf(me);
            if (avatar == null || currentWorld.WorldId is not uint world) { tunnelText.text = ""; return; }
            Spire best = null;
            float bestD = float.MaxValue;
            foreach (var sp in bootstrap.Connection.Db.Spire.WorldId.Filter(world))
            {
                var p = new Vector3(sp.SpherePosition.X, sp.SpherePosition.Y, sp.SpherePosition.Z);
                float d = Vector3.Distance(p, avatar.position);
                if (d < bestD) { bestD = d; best = sp; }
            }
            if (best == null) { tunnelText.text = ""; return; }
            var t = bootstrap.Connection.Db.Tunnel.SpireId.Find(best.SpireId);
            string color = ColorName(DirectionInfo.Color(best.Direction));
            if (t == null) { tunnelText.text = $"Tunnel {DirectionInfo.Label(best.Direction)} ({color}): ?"; return; }
            var conn = bootstrap.Connection;
            bool active = t.Status == TunnelStatus.Active;
            float threshold = LivingRules.KeeperThreshold(conn);
            string linked = active && t.ConnectedWorldId is uint to ? $"\nLinked to {currentWorld.Describe(to)}" : "";
            string warning = active && t.Charge < threshold ? $"  <color=#ff8c1a>below {threshold:0}, decaying</color>" : "";
            string expect = "";
            if (t.Charge < WorldConstants.TunnelChargeMax && DirectionInfo.Frequency(best.Direction) is float f)
            {
                float w3 = LivingRules.HarmonicW3(conn);
                var inv = conn.Db.Inventory.Owner.Find(me);
                var dev = conn.Db.StorageDevice.Owner.Find(me);
                var (ip, iu) = inv == null ? (0f, 0u) : LivingRules.ExpectedCharge(inv.Composition, f, active, t.Charge, w3);
                expect = $"\nC (inventory): +{ip:0.#} pts ({iu} packets)";
                // A device charges tunnels on its own world only (M1a final).
                if (dev != null && currentWorld.IsCurrent(dev.WorldId))
                {
                    var (dp, du) = LivingRules.ExpectedCharge(dev.Composition, f, active, t.Charge, w3);
                    expect += $"\nV (device): +{dp:0.#} pts ({du} packets)";
                }
            }
            tunnelText.text = $"Tunnel {DirectionInfo.Label(best.Direction)} ({color}): {t.Charge:0.#} / 100, {t.Status}{warning}{linked}{expect}";
        }

        void UpdateDeviceStream(Identity me)
        {
            var conn = bootstrap.Connection;
            var d = conn.Db.StorageDevice.Owner.Find(me);
            var ds = d == null ? null : conn.Db.DeviceStream.DeviceId.Find(d.DeviceId);
            if (ds == null) { deviceStreamText.text = ""; return; }
            uint n = 0;
            foreach (var s in ds.Remaining) n += s.Count;
            string target = ds.Target switch
            {
                DeviceTarget.Tunnel(var id) when conn.Db.Spire.SpireId.Find(id) is Spire sp => $"{DirectionInfo.Label(sp.Direction)} tunnel",
                DeviceTarget.Device(var id) => $"device {id}",
                _ => "?",
            };
            deviceStreamText.text = $"Shipping {n} of {ds.TotalPackets} to {target}, B cancels";
        }

        void UpdateOutbound(Identity me)
        {
            var st = bootstrap.Connection.Db.OutboundStream.Owner.Find(me);
            if (st == null) { outboundText.text = ""; return; }
            uint n = 0;
            foreach (var s in st.Remaining) n += s.Count;
            string target = st.Kind == TransferKind.Storage
                ? $"to storage {st.DeviceId}"
                : st.SpireId is uint id && bootstrap.Connection.Db.Spire.SpireId.Find(id) is Spire sp
                    ? $"charging {DirectionInfo.Label(sp.Direction)}"
                    : "charging";
            outboundText.text = $"Outbound {n} of {st.TotalPackets} ({target}), X cancels";
        }

        static string ColorName(Color c)
        {
            if (c == Color.red) return "Red";
            if (c == Color.green) return "Green";
            if (c == Color.blue) return "Blue";
            if (c == Color.yellow) return "Yellow";
            if (c == Color.cyan) return "Cyan";
            if (c == Color.magenta) return "Magenta";
            return "White";
        }

        GameObject MakeRow(WaveSample s)
        {
            var row = new GameObject($"Row {FrequencyInfo.Name(s.Frequency)}", typeof(RectTransform));
            row.transform.SetParent(rowsParent, false);
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            row.AddComponent<LayoutElement>().preferredHeight = 30f;

            var swatch = new GameObject("Swatch", typeof(RectTransform));
            swatch.transform.SetParent(row.transform, false);
            swatch.AddComponent<Image>().color = FrequencyInfo.HueColor(s.Frequency);
            var se = swatch.AddComponent<LayoutElement>();
            se.preferredWidth = se.preferredHeight = 24f;

            var label = new GameObject("Label", typeof(RectTransform));
            label.transform.SetParent(row.transform, false);
            var text = label.AddComponent<Text>();
            text.font = font;
            text.fontSize = 24;
            text.color = Color.white;
            text.text = $"{FrequencyInfo.Name(s.Frequency)}  {s.Count}";
            label.AddComponent<LayoutElement>().preferredWidth = 220f;
            return row;
        }
    }
}

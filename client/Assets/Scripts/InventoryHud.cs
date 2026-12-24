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

        readonly List<GameObject> rows = new();
        bool dirty = true;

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

        void MarkDirty() => dirty = true;

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Inventory.OnInsert += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Inventory.OnUpdate += (_, _, row) => MarkIfLocal(row.Owner);
            conn.Db.Inventory.OnDelete += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Crystal.OnInsert += (_, row) => MarkIfLocal(row.Owner);
            conn.Db.Crystal.OnDelete += (_, row) => MarkIfLocal(row.Owner);
        }

        void MarkIfLocal(Identity owner)
        {
            if (bootstrap.LocalIdentity == owner) dirty = true;
        }

        void Update()
        {
            if (!dirty || bootstrap.Connection == null || bootstrap.LocalIdentity is not Identity me) return;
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

            totalText.text = inv.ReservedPackets > 0
                ? $"{inv.TotalPackets} / {Cap}   +{inv.ReservedPackets} incoming"
                : $"{inv.TotalPackets} / {Cap}";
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

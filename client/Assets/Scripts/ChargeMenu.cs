using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// M1a final: the charge menu (remote charging, no proximity). C opens it with the
    /// inventory as the source (tunnels on the player's current world); V opens it with the
    /// player's storage device (tunnels on the device's world). Esc or the same key closes it;
    /// the cursor is unlocked while it's open. One row per tunnel of the source's world, under
    /// a world header: signed label, color, status, charge, and what a send would do (the
    /// packets the tunnel would take and the points they add, LivingRules.ExpectedCharge; a
    /// device send also carries a fee margin, computed by the server from the route). Rows
    /// that can't be charged are disabled with the reason. Send calls charge_tunnel
    /// (inventory) or send_from_storage with every eligible stored packet (device); the server
    /// sends only what's needed. Running sends show on the HUD; X and B cancel them.
    /// Device → device sends are not offered (one device per player).
    /// </summary>
    public sealed class ChargeMenu : MonoBehaviour
    {
        public enum Source { Inventory, Device }

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] HudMessage message;
        [SerializeField] GameObject panelRoot;
        [SerializeField] Text titleText;
        [SerializeField] Text headerText;
        [SerializeField] Button inventoryButton;
        [SerializeField] Button deviceButton;
        [Tooltip("Content of the scroll view (vertical layout); rows are built here.")]
        [SerializeField] RectTransform rowsParent;
        [SerializeField] Font font;
        [SerializeField] float refreshSeconds = 0.5f;

        static readonly Color EnabledText = Color.white;
        static readonly Color DisabledText = new(0.6f, 0.6f, 0.6f, 1f);

        Source source;
        float nextRefresh;

        public bool IsOpen => panelRoot.activeSelf;

        void Awake()
        {
            panelRoot.SetActive(false);
            inventoryButton.onClick.AddListener(() => { source = Source.Inventory; Rebuild(); });
            deviceButton.onClick.AddListener(() => { source = Source.Device; Rebuild(); });
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Reducers.OnChargeTunnel += (ctx, spireId) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    message.Show($"Can't charge: {reason}");
                    Debug.LogWarning($"charge_tunnel({spireId}) failed: {reason}");
                }
                else message.Show($"Charging {SpireLabel(spireId)} from your inventory (X cancels).");
                nextRefresh = 0f;
            };
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && bootstrap.Connection != null && bootstrap.LocalIdentity is Identity
                && registry.LocalController != null)
            {
                if (keyboard.cKey.wasPressedThisFrame) Toggle(Source.Inventory);
                else if (keyboard.vKey.wasPressedThisFrame) Toggle(Source.Device);
                else if (IsOpen && keyboard.escapeKey.wasPressedThisFrame) Close();
            }
            if (!IsOpen) return;
            if (registry.LocalController != null) registry.LocalController.CursorLockAllowed = false;
            if (Time.unscaledTime >= nextRefresh) Rebuild();
        }

        void Toggle(Source s)
        {
            if (IsOpen && source == s) { Close(); return; }
            source = s;
            panelRoot.transform.SetAsLastSibling(); // above the HUD
            panelRoot.SetActive(true);
            Rebuild();
        }

        void Close()
        {
            panelRoot.SetActive(false);
            // Closing by any means re-locks and hides the cursor (visuals pass 3).
            if (registry.LocalController != null) registry.LocalController.RequestLock();
        }

        /// <summary>One row's widgets; built once per (source, world), then updated in place.</summary>
        sealed class Row
        {
            public GameObject Go;
            public uint SpireId;
            public Image Swatch;
            public Text Label, Charge, What;
            public Button Button;
            public Image ButtonImage;
        }

        readonly List<Row> rowViews = new();
        (Source, uint)? builtFor;

        void Rebuild()
        {
            nextRefresh = Time.unscaledTime + refreshSeconds;
            var conn = bootstrap.Connection;
            if (conn == null || bootstrap.LocalIdentity is not Identity me) return;

            var device = conn.Db.StorageDevice.Owner.Find(me);
            inventoryButton.interactable = source != Source.Inventory;
            deviceButton.interactable = source != Source.Device && device != null;

            uint? worldId;
            List<WaveSample> held;
            string busy = null;
            if (source == Source.Inventory)
            {
                worldId = currentWorld.WorldId;
                held = conn.Db.Inventory.Owner.Find(me)?.Composition ?? new List<WaveSample>();
                if (conn.Db.OutboundStream.Owner.Find(me) != null) busy = "already sending (X cancels)";
                titleText.text = $"Charge from your inventory ({Total(held)} packets)";
            }
            else
            {
                if (device == null)
                {
                    ClearRows();
                    titleText.text = "Charge from your storage device";
                    headerText.text = "You have no storage device (P places one).";
                    return;
                }
                worldId = device.WorldId;
                held = device.Composition;
                if (conn.Db.DeviceStream.DeviceId.Find(device.DeviceId) != null) busy = "device already sending (B cancels)";
                titleText.text = $"Charge from storage device {device.DeviceId} ({Total(held)} packets)";
            }
            if (worldId is not uint wid) { ClearRows(); headerText.text = ""; return; }
            headerText.text = $"Tunnels on {currentWorld.Describe(wid)}" +
                (source == Source.Device ? "   (a device send adds a margin for fees on the way)" : "");

            // Rows are built once per source and world, then only updated (no flicker).
            if (builtFor != (source, wid))
            {
                ClearRows();
                builtFor = (source, wid);
                var spires = new List<Spire>(conn.Db.Spire.WorldId.Filter(wid));
                spires.Sort((a, b) => a.SpireId.CompareTo(b.SpireId));
                foreach (var sp in spires) rowViews.Add(MakeRow(sp));
            }
            float w3 = LivingRules.HarmonicW3(conn);
            foreach (var r in rowViews) UpdateRow(conn, r, held, w3, busy);
        }

        void ClearRows()
        {
            foreach (var r in rowViews) Destroy(r.Go);
            rowViews.Clear();
            builtFor = null;
        }

        /// <summary>The row's reason it can't be charged (null if it can), its points and packets.</summary>
        (string reason, float points, uint packets, bool active, float? freq) Evaluate(DbConnection conn, uint spireId, List<WaveSample> held, float w3, string busy)
        {
            var sp = conn.Db.Spire.SpireId.Find(spireId);
            var t = conn.Db.Tunnel.SpireId.Find(spireId);
            if (sp == null || t == null) return ("unknown tunnel", 0f, 0u, false, null);
            bool active = t.Status == TunnelStatus.Active;
            float? f = DirectionInfo.Frequency(sp.Direction);
            var (points, packets) = f == null ? (0f, 0u) : LivingRules.ExpectedCharge(held, f, active, t.Charge, w3);
            string reason = null;
            if (f == null) reason = "white: can't be charged yet";
            else if (t.Charge >= WorldConstants.TunnelChargeMax) reason = "full";
            else if (Total(held) == 0) reason = "nothing to send";
            else if (packets == 0) reason = active ? "complement-only: nothing here charges it" : "wrong color for growth (own color only)";
            else if (busy != null) reason = busy;
            return (reason, points, packets, active, f);
        }

        void UpdateRow(DbConnection conn, Row r, List<WaveSample> held, float w3, string busy)
        {
            var t = conn.Db.Tunnel.SpireId.Find(r.SpireId);
            var (reason, points, packets, active, _) = Evaluate(conn, r.SpireId, held, w3, busy);
            bool on = reason == null;
            r.Charge.text = t == null ? "?" : $"{t.Charge:0.#} / 100  {(active ? "Active" : t.Status.ToString())}";
            r.What.text = reason ?? $"+{points:0.#} pts ({packets} packets)";
            r.Label.color = r.Charge.color = r.What.color = on ? EnabledText : DisabledText;
            r.Button.interactable = on;
            r.ButtonImage.color = on ? new Color(0.25f, 0.45f, 0.8f, 1f) : new Color(0.3f, 0.3f, 0.3f, 0.6f);
        }

        Row MakeRow(Spire sp)
        {
            var go = new GameObject($"Row {DirectionInfo.Label(sp.Direction)}", typeof(RectTransform));
            go.transform.SetParent(rowsParent, false);
            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            go.AddComponent<LayoutElement>().preferredHeight = 30f;

            var swatch = new GameObject("Swatch", typeof(RectTransform));
            swatch.transform.SetParent(go.transform, false);
            var swatchImg = swatch.AddComponent<Image>();
            swatchImg.color = DirectionInfo.Color(sp.Direction);
            var se = swatch.AddComponent<LayoutElement>();
            se.preferredWidth = se.preferredHeight = 20f;

            var row = new Row
            {
                Go = go,
                SpireId = sp.SpireId,
                Swatch = swatchImg,
                Label = AddText(go.transform, DirectionInfo.Label(sp.Direction), 90f),
                Charge = AddText(go.transform, "", 210f),
                What = AddText(go.transform, "", 330f),
            };

            var b = new GameObject("Send", typeof(RectTransform));
            b.transform.SetParent(go.transform, false);
            row.ButtonImage = b.AddComponent<Image>();
            row.Button = b.AddComponent<Button>();
            row.Button.targetGraphic = row.ButtonImage;
            var be = b.AddComponent<LayoutElement>();
            be.preferredWidth = 80f;
            be.preferredHeight = 26f;
            var bt = new GameObject("Text", typeof(RectTransform));
            bt.transform.SetParent(b.transform, false);
            var btr = bt.GetComponent<RectTransform>();
            btr.anchorMin = Vector2.zero; btr.anchorMax = Vector2.one; btr.offsetMin = btr.offsetMax = Vector2.zero;
            var btxt = bt.AddComponent<Text>();
            btxt.font = font; btxt.fontSize = 18; btxt.alignment = TextAnchor.MiddleCenter;
            btxt.color = Color.white; btxt.text = "Send";
            row.Button.onClick.AddListener(() => Send(row.SpireId));
            return row;
        }

        /// <summary>Re-evaluates the row at click time and sends from the current source.</summary>
        void Send(uint spireId)
        {
            var conn = bootstrap.Connection;
            if (conn == null || bootstrap.LocalIdentity is not Identity me) return;
            float w3 = LivingRules.HarmonicW3(conn);
            if (source == Source.Inventory)
            {
                conn.Reducers.ChargeTunnel(spireId);
            }
            else if (conn.Db.StorageDevice.Owner.Find(me) is StorageDevice device)
            {
                var (reason, _, _, active, f) = Evaluate(conn, spireId, device.Composition, w3, null);
                if (reason != null) { message.Show(reason); return; }
                var send = new List<WaveSample>();
                foreach (var s in device.Composition)
                    if (s.Count > 0 && LivingRules.TakeEfficiency(s.Frequency, f, active, w3) > 0f) send.Add(s);
                conn.Reducers.SendFromStorage(device.DeviceId, send, new DeviceTarget.Tunnel(spireId));
            }
            nextRefresh = 0f;
        }

        Text AddText(Transform parent, string text, float width)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = 18;
            t.color = EnabledText;
            t.text = text;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            go.AddComponent<LayoutElement>().preferredWidth = width;
            return t;
        }

        string SpireLabel(uint spireId) =>
            bootstrap.Connection?.Db.Spire.SpireId.Find(spireId) is Spire sp ? DirectionInfo.Label(sp.Direction) : spireId.ToString();

        static uint Total(List<WaveSample> c)
        {
            uint n = 0;
            foreach (var s in c) n += s.Count;
            return n;
        }
    }
}

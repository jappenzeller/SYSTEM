using System;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// M1a: the current world's living state. On an Isolated world (a world_state row) a banner
    /// counts down to collapse_at. When a world the local player was on collapses, the server
    /// moves the player row to Genesis (handled like travel by PlayerRegistry) and this shows a
    /// message with the penalty and how many packets the inventory lost. Re-form (the row
    /// deleted) clears the banner; sources come back through SourceRegistry.
    /// </summary>
    public sealed class WorldStatusHud : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] HudMessage message;
        [SerializeField] Text bannerText;
        [Tooltip("A collapse within this many seconds after leaving a world still counts as 'you were there'.")]
        [SerializeField] float leftWorldGraceSeconds = 10f;

        uint? lastWorldId;
        uint? previousWorldId;
        float leftAt = float.NegativeInfinity;
        float collapseMessageAt = float.NegativeInfinity;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            currentWorld.WorldChanged += OnWorldChanged;
            bannerText.text = "";
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            currentWorld.WorldChanged -= OnWorldChanged;
        }

        void OnWorldChanged()
        {
            previousWorldId = lastWorldId;
            lastWorldId = currentWorld.WorldId;
            leftAt = Time.unscaledTime;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.WorldState.OnInsert += (_, row) => OnState(conn, row);
            conn.Db.WorldState.OnUpdate += (_, _, row) => OnState(conn, row);
            conn.Db.Inventory.OnUpdate += (_, oldRow, newRow) =>
            {
                if (newRow.Owner != bootstrap.LocalIdentity) return;
                // The penalty lands in the same transaction as the collapse; report the loss.
                if (Time.unscaledTime - collapseMessageAt < 2f && newRow.TotalPackets < oldRow.TotalPackets)
                    message.Show($"Your world collapsed: you were moved to Genesis and your inventory lost {oldRow.TotalPackets - newRow.TotalPackets} packets ({LivingRules.CollapsePenalty(conn):P0}).");
            };
        }

        void OnState(DbConnection conn, WorldState row)
        {
            if (row.State != WorldStatus.Collapsed) return;
            bool wasHere = currentWorld.WorldId == row.WorldId
                || previousWorldId == row.WorldId && Time.unscaledTime - leftAt < leftWorldGraceSeconds;
            if (!wasHere) return;
            collapseMessageAt = Time.unscaledTime;
            message.Show($"{currentWorld.Describe(row.WorldId)} collapsed: you were moved to Genesis ({LivingRules.CollapsePenalty(conn):P0} penalty).");
            Debug.Log($"WorldStatusHud: world {row.WorldId} collapsed while the local player was on it.");
        }

        void Update()
        {
            var conn = bootstrap.Connection;
            if (conn == null || currentWorld.WorldId is not uint world) { bannerText.text = ""; return; }
            var ws = conn.Db.WorldState.WorldId.Find(world);
            if (ws == null || ws.State != WorldStatus.Isolated) { bannerText.text = ""; return; }
            if (ws.CollapseAt is not Timestamp at) { bannerText.text = "ISOLATED: no path to Genesis"; return; }
            long ms = at.MicrosecondsSinceUnixEpoch / 1000 - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var left = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            string clock = left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}" : $"{left.Minutes:00}:{left.Seconds:00}";
            bannerText.text = $"ISOLATED: no path to Genesis. Collapse in {clock}";
        }
    }
}

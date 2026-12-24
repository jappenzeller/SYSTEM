using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SystemClient
{
    /// <summary>
    /// Local storage input. P places the local player's storage device where they stand (if
    /// they have none); T starts a stream of the whole landed inventory to it (slice 5b: 5
    /// packets leave per 2 s pulse); X cancels the local stream (storage or charge; the rest
    /// returns to the inventory). The server checks everything; failures show the server's text.
    /// </summary>
    public sealed class StorageController : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] HudMessage message;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Reducers.OnPlaceStorage += ctx =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    message.Show($"Can't place storage: {reason}");
                    Debug.LogWarning($"place_storage failed: {reason}");
                }
                else message.Show("Storage placed.");
            };
            conn.Reducers.OnSendToStorage += (ctx, composition) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    message.Show(reason);
                    Debug.LogWarning($"send_to_storage failed: {reason}");
                }
                else
                {
                    uint n = 0;
                    foreach (var s in composition) n += s.Count;
                    message.Show($"Streaming {n} packets to storage.");
                }
            };
            conn.Reducers.OnCancelStream += ctx =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason)) message.Show(reason);
                else message.Show("Stream cancelled; the rest is back in your inventory.");
            };
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool place = keyboard.pKey.wasPressedThisFrame;
            bool send = keyboard.tKey.wasPressedThisFrame;
            bool cancel = keyboard.xKey.wasPressedThisFrame;
            if (!place && !send && !cancel) return;
            if (bootstrap.Connection == null || bootstrap.LocalIdentity is not Identity me) return;
            var conn = bootstrap.Connection;
            if (conn.Db.Player.Identity.Find(me) == null) return;

            if (cancel)
            {
                if (conn.Db.OutboundStream.Owner.Find(me) == null) message.Show("Nothing is streaming.");
                else conn.Reducers.CancelStream();
                return;
            }

            if (place)
            {
                if (conn.Db.StorageDevice.Owner.Find(me) != null) message.Show("You already have a storage device.");
                else conn.Reducers.PlaceStorage();
                return;
            }

            var inv = conn.Db.Inventory.Owner.Find(me);
            if (inv == null || inv.TotalPackets == 0) { message.Show("Nothing to send."); return; }
            conn.Reducers.SendToStorage(inv.Composition);
        }
    }
}

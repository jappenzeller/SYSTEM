using System.Collections.Generic;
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
    /// returns to the inventory). M1a: V ships from the device to the tunnel the player stands
    /// under (within TravelController.TravelRange of its anchor): for an Active link every
    /// stored packet with efficiency above 0, for any other tunnel its own color only (growth);
    /// the server returns what the tunnel doesn't take. B cancels the device stream. The server
    /// checks everything; failures show the server's text.
    /// </summary>
    public sealed class StorageController : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] HudMessage message;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;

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
                else message.Show($"Streaming {Total(composition)} packets to storage.");
            };
            conn.Reducers.OnCancelStream += ctx =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason)) message.Show(reason);
                else message.Show("Stream cancelled; the rest is back in your inventory.");
            };
            conn.Reducers.OnSendFromStorage += (ctx, deviceId, composition, target) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    message.Show($"Can't ship: {reason}");
                    Debug.LogWarning($"send_from_storage failed: {reason}");
                }
                else message.Show($"Shipping {Total(composition)} packets from your device (B cancels).");
            };
            conn.Reducers.OnCancelDeviceStream += (ctx, deviceId) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason)) message.Show(reason);
                else message.Show("Device stream cancelled; the rest stays in your device.");
            };
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool place = keyboard.pKey.wasPressedThisFrame;
            bool send = keyboard.tKey.wasPressedThisFrame;
            bool cancel = keyboard.xKey.wasPressedThisFrame;
            bool ship = keyboard.vKey.wasPressedThisFrame;
            bool cancelShip = keyboard.bKey.wasPressedThisFrame;
            if (!place && !send && !cancel && !ship && !cancelShip) return;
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

            if (ship || cancelShip)
            {
                var device = conn.Db.StorageDevice.Owner.Find(me);
                if (device == null) { message.Show("You have no storage device (P places one)."); return; }
                if (cancelShip)
                {
                    if (conn.Db.DeviceStream.DeviceId.Find(device.DeviceId) == null) message.Show("Your device isn't shipping.");
                    else conn.Reducers.CancelDeviceStream(device.DeviceId);
                    return;
                }
                Ship(conn, me, device);
                return;
            }

            var inv = conn.Db.Inventory.Owner.Find(me);
            if (inv == null || inv.TotalPackets == 0) { message.Show("Nothing to send."); return; }
            conn.Reducers.SendToStorage(inv.Composition);
        }

        void Ship(DbConnection conn, Identity me, StorageDevice device)
        {
            var capsule = registry.CapsuleOf(me);
            if (capsule == null || currentWorld.WorldId is not uint world) return;
            var spire = TravelController.NearestSpire(conn, world, capsule.position, out float distance);
            if (spire == null) return;
            if (distance > TravelController.TravelRange)
            {
                message.Show($"Stand under a tunnel to ship to it (within {TravelController.TravelRange:0}); nearest is {spire.Direction}, {distance:0.0} away.");
                return;
            }
            var tunnel = conn.Db.Tunnel.SpireId.Find(spire.SpireId);
            if (tunnel == null) return;
            bool active = tunnel.Status == TunnelStatus.Active;
            float? f = DirectionInfo.Frequency(spire.Direction);
            float w3 = LivingRules.HarmonicW3(conn);
            var send = new List<WaveSample>();
            foreach (var s in device.Composition)
                if (s.Count > 0 && LivingRules.TakeEfficiency(s.Frequency, f, active, w3) > 0f)
                    send.Add(s);
            if (send.Count == 0)
            {
                message.Show(active
                    ? $"Your device holds nothing that charges {spire.Direction}."
                    : $"Your device holds none of {spire.Direction}'s color.");
                return;
            }
            conn.Reducers.SendFromStorage(device.DeviceId, send, new DeviceTarget.Tunnel(spire.SpireId));
        }

        static uint Total(List<WaveSample> composition)
        {
            uint n = 0;
            foreach (var s in composition) n += s.Count;
            return n;
        }
    }
}

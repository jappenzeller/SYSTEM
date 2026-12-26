using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SystemClient
{
    /// <summary>
    /// Tunnel input. F travels through the tunnel the local player stands under; C charges it
    /// with the player's matching packets. "Under" = within TravelRange of the anchor
    /// normalize(SpherePosition) × 301 of the nearest spire on the current world (same rule as
    /// the server). The server checks status, links, color and packets; its errors show on the
    /// HUD message line. Travel holds the local capsule until the player row arrives on the new
    /// world (see LocalPlayerController.BeginHold).
    /// </summary>
    public sealed class TravelController : MonoBehaviour
    {
        /// <summary>Same as the server's world_rules::TRAVEL_RANGE.</summary>
        public const float TravelRange = 10f;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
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
            conn.Reducers.OnTravel += (ctx, spireId) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    if (registry.LocalController != null) registry.LocalController.EndHold();
                    message.Show($"Can't travel: {reason}");
                    Debug.LogWarning($"travel({spireId}) failed: {reason}");
                }
                else message.Show("Travelled through the tunnel.");
            };
            conn.Reducers.OnChargeTunnel += (ctx, spireId) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    message.Show($"Can't charge: {reason}");
                    Debug.LogWarning($"charge_tunnel({spireId}) failed: {reason}");
                }
                else message.Show("Charging stream started (X cancels).");
            };
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool travel = keyboard.fKey.wasPressedThisFrame;
            bool charge = keyboard.cKey.wasPressedThisFrame;
            if (!travel && !charge) return;
            if (bootstrap.Connection == null || bootstrap.LocalIdentity is not Identity me) return;
            var controller = registry.LocalController;
            var capsule = registry.CapsuleOf(me);
            if (controller == null || capsule == null || controller.Holding) return;

            if (currentWorld.WorldId is not uint world) return;
            var spire = NearestSpire(bootstrap.Connection, world, capsule.position, out float distance);
            if (spire == null) return;
            if (distance > TravelRange)
            {
                message.Show($"Stand under a tunnel (within {TravelRange:0}); nearest is {spire.Direction}, {distance:0.0} away.");
                return;
            }

            if (travel)
            {
                controller.BeginHold();
                bootstrap.Connection.Reducers.Travel(spire.SpireId);
            }
            else bootstrap.Connection.Reducers.ChargeTunnel(spire.SpireId);
        }

        /// <summary>Spire on <paramref name="world"/> whose anchor is nearest to <paramref name="p"/>.</summary>
        public static Spire NearestSpire(DbConnection conn, uint world, Vector3 p, out float distance)
        {
            distance = float.MaxValue;
            Spire best = null;
            foreach (var sp in conn.Db.Spire.WorldId.Filter(world))
            {
                float d = Vector3.Distance(p, Anchor(sp));
                if (d < distance) { distance = d; best = sp; }
            }
            return best;
        }

        /// <summary>The surface point under a spire's tunnel, at player height.</summary>
        public static Vector3 Anchor(Spire sp) =>
            new Vector3(sp.SpherePosition.X, sp.SpherePosition.Y, sp.SpherePosition.Z).normalized
            * WorldConstants.PlayerRadius;
    }
}

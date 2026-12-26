using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Keeps one probe (visuals pass 3: prefab PlayerProbe, PlayerProbeView) per online player
    /// row. The local player's probe gets LocalPlayerController, the others RemotePlayerView.
    /// Each frame it feeds every probe its kind (bot_account: Qai, TestSpawn, else Player), its
    /// crystal (Crystal rows), whether it mines (MiningSession rows); the probe measures its own
    /// speed. A network transfer leaving a player's stream pulses that probe's satellites. Offline rows and players on another
    /// world are hidden, deleted rows removed. When the local row's World changes (travel), the
    /// local avatar is placed at the row's position and rotation (no client-side prediction).
    /// </summary>
    public sealed class PlayerRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] CameraFollow cameraFollow;
        [Tooltip("Prefabs/PlayerProbe.prefab.")]
        [SerializeField] PlayerProbeView probePrefab;

        readonly Dictionary<Identity, GameObject> views = new();
        (int x, int y, int z)? localWorld;

        public int OnlineCount { get; private set; }

        /// <summary>The local player's controller, once the local avatar exists.</summary>
        public LocalPlayerController LocalController { get; private set; }

        /// <summary>The avatar (probe root, at the player's position) of an online player, or null.</summary>
        public Transform AvatarOf(Identity identity) =>
            views.TryGetValue(identity, out var go) && go.activeSelf ? go.transform : null;

        /// <summary>Where a player's mining beam starts: the front of the probe's core.</summary>
        public Vector3? BeamOrigin(Identity identity) =>
            views.TryGetValue(identity, out var go) && go.activeSelf && go.TryGetComponent<PlayerProbeView>(out var v)
                ? v.FrontPoint
                : null;

        /// <summary>The local player's row, or null if the local identity has not joined.</summary>
        public Player LocalRow =>
            bootstrap.Connection != null && bootstrap.LocalIdentity is Identity me
                ? bootstrap.Connection.Db.Player.Identity.Find(me)
                : null;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += SyncAll;
            currentWorld.WorldChanged += SyncAll;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= SyncAll;
            currentWorld.WorldChanged -= SyncAll;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.Player.OnInsert += (_, row) => Sync(row);
            conn.Db.Player.OnUpdate += (_, _, row) => Sync(row);
            conn.Db.Player.OnDelete += (_, row) => Remove(row.Identity);
            conn.Db.NetworkTransfer.OnInsert += (_, row) =>
            {
                // A batch leaving a player's own stream (not a device's): pulse that probe.
                if (row.Kind == TransferKind.Charge && row.DeviceId != null) return;
                if (!views.TryGetValue(row.Owner, out var go) || !go.activeSelf) return;
                if (go.TryGetComponent<PlayerProbeView>(out var v)) v.Pulse(FrequencyInfo.DisplayColor(row.Composition));
            };
        }

        void Update()
        {
            var conn = bootstrap.Connection;
            if (conn == null) return;
            foreach (var (identity, go) in views)
            {
                if (!go.activeSelf || !go.TryGetComponent<PlayerProbeView>(out var v)) continue;
                var row = conn.Db.Player.Identity.Find(identity);
                var bot = conn.Db.BotAccount.Identity.Find(identity);
                var kind = bot == null ? ProbeKind.Player : bot.Kind is BotKind.Qai ? ProbeKind.Qai : ProbeKind.TestSpawn;
                bool isLocal = bootstrap.LocalIdentity is Identity me && identity == me;
                v.SetIdentity(row?.Name ?? identity.ToString()[..8], kind, isLocal);
                float? crystal = null;
                foreach (var c in conn.Db.Crystal.Owner.Filter(identity)) { crystal = c.Frequency; break; }
                v.SetCrystal(crystal);
                v.SetMining(conn.Db.MiningSession.Miner.Find(identity) != null);
            }
        }

        void SyncAll()
        {
            if (bootstrap.Connection == null) return;
            foreach (var row in bootstrap.Connection.Db.Player.Iter()) Sync(row);
        }

        void Sync(Player row)
        {
            bool isLocal = bootstrap.LocalIdentity is Identity me && row.Identity == me;
            var position = new Vector3(row.Position.X, row.Position.Y, row.Position.Z);
            var rotation = new Quaternion(row.Rotation.X, row.Rotation.Y, row.Rotation.Z, row.Rotation.W);
            // The local probe follows its own world; others show only on the local player's world.
            bool visible = row.Online && (isLocal || currentWorld.IsCurrent(row.World));

            if (!views.TryGetValue(row.Identity, out var go))
            {
                if (!visible) { RecountOnline(); return; }
                go = CreateProbe(row, isLocal);
                views[row.Identity] = go;

                if (isLocal)
                {
                    var controller = go.AddComponent<LocalPlayerController>();
                    controller.Init(bootstrap.Connection, position, rotation);
                    LocalController = controller;
                    localWorld = (row.World.X, row.World.Y, row.World.Z);
                    if (cameraFollow != null) cameraFollow.Target = go.transform;
                }
                else
                {
                    go.AddComponent<RemotePlayerView>().SetTarget(position, rotation, snap: true);
                }
            }
            else
            {
                bool wasVisible = go.activeSelf;
                go.SetActive(visible);
                go.name = ProbeName(row, isLocal);
                if (isLocal)
                {
                    // The local probe is driven by input; the server echoes its own positions
                    // back. Only a world change (travel) moves it to the row's pose.
                    var world = (row.World.X, row.World.Y, row.World.Z);
                    if (localWorld != world)
                    {
                        localWorld = world;
                        if (LocalController != null) LocalController.ArriveAt(position, rotation);
                        if (cameraFollow != null) cameraFollow.Snap();
                    }
                }
                else if (go.TryGetComponent<RemotePlayerView>(out var view))
                    view.SetTarget(position, rotation, snap: !wasVisible);
            }
            RecountOnline();
        }

        void Remove(Identity identity)
        {
            if (views.Remove(identity, out var go)) Destroy(go);
            RecountOnline();
        }

        void RecountOnline()
        {
            int count = 0;
            if (bootstrap.Connection != null)
                foreach (var row in bootstrap.Connection.Db.Player.Iter())
                    if (row.Online) count++;
            OnlineCount = count;
        }

        GameObject CreateProbe(Player row, bool isLocal)
        {
            var view = Instantiate(probePrefab, transform);
            view.name = ProbeName(row, isLocal);
            return view.gameObject;
        }

        static string ProbeName(Player row, bool isLocal) =>
            $"{(isLocal ? "Local" : "Remote")} {row.Name ?? row.Identity.ToString()[..8]}";
    }
}

using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Keeps one capsule per online player row. The local player's capsule gets
    /// LocalPlayerController, the others RemotePlayerView. Offline rows and players on another
    /// world are hidden, deleted rows removed. When the local row's World changes (travel), the
    /// local capsule is placed at the row's position and rotation (no client-side prediction).
    /// </summary>
    public sealed class PlayerRegistry : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] CameraFollow cameraFollow;
        [SerializeField] Material localMaterial;
        [SerializeField] Material remoteMaterial;

        readonly Dictionary<Identity, GameObject> views = new();
        (int x, int y, int z)? localWorld;

        public int OnlineCount { get; private set; }

        /// <summary>The local player's controller, once the local capsule exists.</summary>
        public LocalPlayerController LocalController { get; private set; }

        /// <summary>The capsule of an online player, or null.</summary>
        public Transform CapsuleOf(Identity identity) =>
            views.TryGetValue(identity, out var go) && go.activeSelf ? go.transform : null;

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
            // The local capsule follows its own world; others show only on the local player's world.
            bool visible = row.Online && (isLocal || currentWorld.IsCurrent(row.World));

            if (!views.TryGetValue(row.Identity, out var go))
            {
                if (!visible) { RecountOnline(); return; }
                go = CreateCapsule(row, isLocal);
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
                go.name = CapsuleName(row, isLocal);
                if (isLocal)
                {
                    // The local capsule is driven by input; the server echoes its own positions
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

        GameObject CreateCapsule(Player row, bool isLocal)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(go.GetComponent<Collider>());
            go.name = CapsuleName(row, isLocal);
            go.transform.SetParent(transform, worldPositionStays: false);
            var material = isLocal ? localMaterial : remoteMaterial;
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static string CapsuleName(Player row, bool isLocal) =>
            $"{(isLocal ? "Local" : "Remote")} {row.Name ?? row.Identity.ToString()[..8]}";
    }
}

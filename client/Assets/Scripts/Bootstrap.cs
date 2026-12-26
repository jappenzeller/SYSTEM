using System;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    public enum ConnectionState { Connecting, Connected, Disconnected, Failed }

    /// <summary>
    /// Owns the SpacetimeDB connection. The one object in the scene that talks to the network.
    /// Other components get a reference to this through serialized fields (set by SceneBuilder)
    /// and listen to its events. No static state.
    /// </summary>
    public sealed class Bootstrap : MonoBehaviour
    {
        const string TokenKey = "spacetime.token";

        [SerializeField] string serverUrl = "http://127.0.0.1:3000";
        [SerializeField] string database = "system";

        [Tooltip("Required in WebGL builds: the SDK parses messages in a coroutine on this component.")]
        [SerializeField] SpacetimeDBNetworkManager networkManager;

        public DbConnection Connection { get; private set; }
        public Identity? LocalIdentity { get; private set; }
        public bool SubscriptionApplied { get; private set; }
        public ConnectionState State { get; private set; } = ConnectionState.Connecting;
        public string LastError { get; private set; }

        /// <summary>Raised once, right after the connection is built and before the first FrameTick.
        /// Register row and reducer callbacks here.</summary>
        public event Action<DbConnection> ConnectionBuilt;

        /// <summary>Raised when the player subscription has been applied.</summary>
        public event Action SubscriptionReady;

        bool disconnectRequested;

        // Start, not Awake: every Awake (including SpacetimeDBNetworkManager's and the
        // listeners' event subscriptions) has run before the connection is built.
        void Start()
        {
            if (networkManager == null)
                Debug.LogError("Bootstrap: no SpacetimeDBNetworkManager assigned. WebGL builds will not receive messages.");

            string savedToken = PlayerPrefs.GetString(TokenKey, "");
            bool hasSavedToken = !string.IsNullOrEmpty(savedToken);
            Debug.Log(hasSavedToken
                ? "Bootstrap: connecting with saved token."
                : "Bootstrap: no saved token; connecting as a new identity.");

            Connection = DbConnection.Builder()
                .WithUri(serverUrl)
                .WithDatabaseName(database)
                .WithToken(hasSavedToken ? savedToken : null)
                .OnConnect((conn, identity, token) =>
                {
                    LocalIdentity = identity;
                    State = ConnectionState.Connected;
                    // Save only the first token. In WebGL without automatic reconnect, a connection
                    // made with a saved token may hand back a short-lived token (2.19 unity guide).
                    if (!hasSavedToken)
                    {
                        PlayerPrefs.SetString(TokenKey, token);
                        PlayerPrefs.Save();
                    }
                    Debug.Log($"Bootstrap: connected as {identity}.");

                    // Everything, all worlds (slice 5 design decision 4); registries filter by
                    // CurrentWorld. A nearby-worlds cache would change only this list.
                    conn.SubscriptionBuilder()
                        .OnApplied(_ =>
                        {
                            SubscriptionApplied = true;
                            SubscriptionReady?.Invoke();
                        })
                        .OnError((_, e) =>
                        {
                            LastError = $"Subscription error: {e.Message}";
                            Debug.LogError(LastError);
                        })
                        .AddQuery(q => q.From.ServerConfig())
                        .AddQuery(q => q.From.Player())
                        .AddQuery(q => q.From.World())
                        .AddQuery(q => q.From.Spire())
                        .AddQuery(q => q.From.Tunnel())
                        .AddQuery(q => q.From.Circuit())
                        .AddQuery(q => q.From.Source())
                        .AddQuery(q => q.From.Crystal())
                        .AddQuery(q => q.From.Inventory())
                        .AddQuery(q => q.From.MiningSession())
                        .AddQuery(q => q.From.PacketFlight())
                        .AddQuery(q => q.From.StorageDevice())
                        .AddQuery(q => q.From.NetworkTransfer())
                        .AddQuery(q => q.From.OutboundStream())
                        .AddQuery(q => q.From.DeviceStream())
                        .AddQuery(q => q.From.WorldState())
                        .AddQuery(q => q.From.Tuning())
                        .AddQuery(q => q.From.BotAccount())
                        .Subscribe();
                })
                .OnConnectError(e =>
                {
                    State = ConnectionState.Failed;
                    LastError = $"Connection failed: {e.Message}";
                    Debug.LogError(LastError);
                })
                .OnDisconnect((_, e) =>
                {
                    State = ConnectionState.Disconnected;
                    if (e != null)
                    {
                        LastError = $"Disconnected: {e.Message}";
                        Debug.LogError(LastError);
                    }
                })
                .Build();

            // This component ticks the connection itself; keep the SDK manager from ticking it twice.
            // The manager still runs the WebGL message-parsing coroutine started in the constructor.
            if (networkManager != null) networkManager.RemoveConnection(Connection);

            Connection.Reducers.OnUpdatePosition += (ctx, _, _) =>
            {
                if (ctx.Event.CallerIdentity == LocalIdentity && ctx.Event.Status is Status.Failed(var reason))
                    Debug.LogWarning($"update_position failed: {reason}");
            };

            ConnectionBuilt?.Invoke(Connection);
        }

        void Update()
        {
            Connection?.FrameTick();
        }

        void OnApplicationQuit() => DisconnectOnce();
        void OnDestroy() => DisconnectOnce();

        void DisconnectOnce()
        {
            if (disconnectRequested || Connection == null) return;
            disconnectRequested = true;
            Connection.Disconnect();
        }
    }
}

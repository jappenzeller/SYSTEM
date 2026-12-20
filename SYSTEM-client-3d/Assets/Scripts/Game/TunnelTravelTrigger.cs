using UnityEngine;
using SpacetimeDB.Types;

namespace SYSTEM.Game
{
    /// <summary>
    /// Trigger component attached to active quantum tunnel GameObjects.
    /// When the local player enters the trigger volume and the tunnel is active,
    /// calls the TravelToWorld reducer to teleport the player to the connected world.
    /// </summary>
    [RequireComponent(typeof(SphereCollider))]
    public class TunnelTravelTrigger : MonoBehaviour
    {
        [Header("Trigger Settings")]
        [SerializeField] private float triggerRadius = 10f;
        [SerializeField] private bool requireKeyPress = false;
        [SerializeField] private KeyCode activationKey = KeyCode.E;
        [SerializeField] private float cooldownSeconds = 2f;

        [Header("Visual Feedback")]
        [SerializeField] private bool showPromptUI = true;
        [SerializeField] private GameObject promptPrefab;

        [Header("Debug")]
        [SerializeField] private bool showDebugGizmos = false;

        // Tunnel data
        private ulong tunnelId;
        private WorldCoords connectedWorld;
        private string tunnelStatus;
        private bool isActive => tunnelStatus == "Active";

        // State
        private bool playerInRange = false;
        private float lastTravelTime = -100f;
        private GameObject promptInstance;
        private SphereCollider triggerCollider;

        public void Initialize(QuantumTunnel tunnel)
        {
            tunnelId = tunnel.TunnelId;
            tunnelStatus = tunnel.TunnelStatus;

            if (tunnel.ConnectedToWorld.HasValue)
            {
                connectedWorld = tunnel.ConnectedToWorld.Value;
            }

            // Setup trigger collider
            triggerCollider = GetComponent<SphereCollider>();
            if (triggerCollider == null)
            {
                triggerCollider = gameObject.AddComponent<SphereCollider>();
            }
            triggerCollider.isTrigger = true;
            triggerCollider.radius = triggerRadius;

            // Ensure we have a Rigidbody for trigger detection (kinematic so physics doesn't move it)
            var rb = GetComponent<Rigidbody>();
            if (rb == null)
            {
                rb = gameObject.AddComponent<Rigidbody>();
            }
            rb.isKinematic = true;
            rb.useGravity = false;

            SystemDebug.Log(SystemDebug.Category.WorldSystem,
                $"[TunnelTravelTrigger] Initialized tunnel {tunnelId} status={tunnelStatus} connected=({connectedWorld.X},{connectedWorld.Y},{connectedWorld.Z})");
        }

        public void UpdateTunnelData(QuantumTunnel tunnel)
        {
            var previousStatus = tunnelStatus;
            tunnelStatus = tunnel.TunnelStatus;

            if (tunnel.ConnectedToWorld.HasValue)
            {
                connectedWorld = tunnel.ConnectedToWorld.Value;
            }

            if (previousStatus != tunnelStatus)
            {
                SystemDebug.Log(SystemDebug.Category.WorldSystem,
                    $"[TunnelTravelTrigger] Tunnel {tunnelId} status changed: {previousStatus} -> {tunnelStatus}");
            }
        }

        void Update()
        {
            if (!playerInRange || !isActive) return;

            // Show travel prompt
            if (showPromptUI && promptInstance == null && promptPrefab != null)
            {
                promptInstance = Instantiate(promptPrefab, transform.position + Vector3.up * 5f, Quaternion.identity);
            }

            // Handle key press activation
            if (requireKeyPress)
            {
                if (Input.GetKeyDown(activationKey))
                {
                    TryTravel();
                }
            }
        }

        void OnTriggerEnter(Collider other)
        {
            // Only respond to local player
            var playerController = other.GetComponent<PlayerController>();
            if (playerController == null) return;

            // Check if this is the local player
            if (!IsLocalPlayer(other.gameObject)) return;

            playerInRange = true;

            SystemDebug.Log(SystemDebug.Category.WorldSystem,
                $"[TunnelTravelTrigger] Player entered tunnel {tunnelId} trigger (active={isActive})");

            // Auto-travel if not requiring key press and tunnel is active
            if (!requireKeyPress && isActive)
            {
                TryTravel();
            }
        }

        void OnTriggerExit(Collider other)
        {
            var playerController = other.GetComponent<PlayerController>();
            if (playerController == null) return;

            if (!IsLocalPlayer(other.gameObject)) return;

            playerInRange = false;

            // Destroy prompt
            if (promptInstance != null)
            {
                Destroy(promptInstance);
                promptInstance = null;
            }

            SystemDebug.Log(SystemDebug.Category.WorldSystem,
                $"[TunnelTravelTrigger] Player exited tunnel {tunnelId} trigger");
        }

        void TryTravel()
        {
            // Check cooldown
            if (Time.time - lastTravelTime < cooldownSeconds)
            {
                SystemDebug.Log(SystemDebug.Category.WorldSystem,
                    $"[TunnelTravelTrigger] Travel on cooldown ({Time.time - lastTravelTime:F1}s / {cooldownSeconds}s)");
                return;
            }

            // Check tunnel is active
            if (!isActive)
            {
                SystemDebug.Log(SystemDebug.Category.WorldSystem,
                    $"[TunnelTravelTrigger] Cannot travel - tunnel {tunnelId} is not active (status={tunnelStatus})");
                return;
            }

            // Check we have a destination
            if (connectedWorld.X == 0 && connectedWorld.Y == 0 && connectedWorld.Z == 0)
            {
                // Could be center world, or could be unset - check if we're already in center
                var currentWorld = GameData.Instance?.GetCurrentWorldCoords();
                if (currentWorld.HasValue && currentWorld.Value.X == 0 && currentWorld.Value.Y == 0 && currentWorld.Value.Z == 0)
                {
                    // We're in center and destination is center - no travel needed
                    SystemDebug.LogWarning(SystemDebug.Category.WorldSystem,
                        $"[TunnelTravelTrigger] Already in destination world (0,0,0)");
                    return;
                }
            }

            lastTravelTime = Time.time;

            SystemDebug.Log(SystemDebug.Category.WorldSystem,
                $"[TunnelTravelTrigger] Initiating travel to world ({connectedWorld.X},{connectedWorld.Y},{connectedWorld.Z})");

            // Call the travel reducer
            var conn = GameManager.Conn;
            if (conn != null)
            {
                conn.Reducer.TravelToWorld(connectedWorld);

                // Update GameData immediately for client-side prediction
                GameData.Instance?.SetCurrentWorldCoords(connectedWorld);

                // Publish world transition event for UI/effects
                GameEventBus.Instance?.Publish(new WorldTransitionStartedEvent
                {
                    FromWorld = GameData.Instance?.GetCurrentWorldCoords() ?? new WorldCoords { X = 0, Y = 0, Z = 0 },
                    ToWorld = connectedWorld
                });
            }
            else
            {
                SystemDebug.LogError(SystemDebug.Category.WorldSystem,
                    "[TunnelTravelTrigger] Cannot travel - no SpacetimeDB connection");
            }
        }

        bool IsLocalPlayer(GameObject obj)
        {
            // Check against GameData's player identity
            var playerComponent = obj.GetComponent<PlayerController>();
            if (playerComponent == null) return false;

            // The local player is the one with PlayerController attached and matching identity
            // For simplicity, assume any PlayerController in trigger is local player
            // (Other players' PlayerControllers shouldn't be in local scene in typical setup)
            return playerComponent.enabled && playerComponent.isActiveAndEnabled;
        }

        void OnDestroy()
        {
            if (promptInstance != null)
            {
                Destroy(promptInstance);
            }
        }

        void OnDrawGizmos()
        {
            if (!showDebugGizmos) return;

            // Draw trigger sphere
            Gizmos.color = isActive ? new Color(0, 1, 0, 0.3f) : new Color(1, 0, 0, 0.3f);
            Gizmos.DrawSphere(transform.position, triggerRadius);

            // Draw wire sphere
            Gizmos.color = isActive ? Color.green : Color.red;
            Gizmos.DrawWireSphere(transform.position, triggerRadius);

            // Draw direction to connected world if active
            if (isActive)
            {
                Vector3 worldDir = new Vector3(connectedWorld.X, connectedWorld.Y, connectedWorld.Z).normalized;
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position, transform.position + worldDir * 50f);
            }
        }
    }
}

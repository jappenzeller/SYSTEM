using System.Collections.Generic;
using UnityEngine;
using SpacetimeDB.Types;
using SYSTEM.Circuits;

namespace SYSTEM.Game
{
    /// <summary>
    /// Renders neighboring worlds as small spheres in the sky, visible from the current world.
    /// Active tunnel connections show destination worlds with visual highlighting.
    /// Uses scaled-down positions for sky visibility while preserving relative directions.
    /// </summary>
    public class NeighborWorldRenderer : MonoBehaviour
    {
        [Header("Rendering Settings")]
        [SerializeField] private float neighborWorldRadius = 30f;
        [SerializeField] private float displayDistance = 500f;  // Distance from center to display neighbors
        [SerializeField] private Material neighborWorldMaterial;
        [SerializeField] private Material connectedWorldMaterial;
        [SerializeField] private Material inactiveWorldMaterial;

        [Header("Visual Settings")]
        [SerializeField] private Color defaultWorldColor = new Color(0.3f, 0.4f, 0.6f, 0.5f);
        [SerializeField] private Color connectedWorldColor = new Color(0.2f, 1f, 0.4f, 0.8f);
        [SerializeField] private Color inactiveWorldColor = new Color(0.2f, 0.2f, 0.3f, 0.3f);
        [SerializeField] private bool showLabels = true;
        [SerializeField] private bool pulseConnectedWorlds = true;
        [SerializeField] private float pulseSpeed = 2f;
        [SerializeField] private float pulseAmplitude = 0.2f;

        [Header("Debug")]
        [SerializeField] private bool showDebugGizmos = false;

        // Track neighbor world objects
        private Dictionary<WorldCoords, GameObject> neighborWorldObjects = new Dictionary<WorldCoords, GameObject>();
        private Dictionary<WorldCoords, bool> connectedWorlds = new Dictionary<WorldCoords, bool>();

        // Current world reference
        private WorldCoords currentWorldCoords;
        private Transform parentContainer;

        // Pulse animation state
        private float pulseTimer = 0f;

        void Awake()
        {
            // Create container for neighbor world objects
            GameObject container = new GameObject("NeighborWorlds");
            parentContainer = container.transform;
            parentContainer.SetParent(transform);
            parentContainer.localPosition = Vector3.zero;
        }

        void OnEnable()
        {
            // Subscribe to world and tunnel events
            GameEventBus.Instance.Subscribe<WorldLoadedEvent>(OnWorldLoaded);
            GameEventBus.Instance.Subscribe<WorldTransitionStartedEvent>(OnWorldTransitionStarted);
            GameEventBus.Instance.Subscribe<QuantumTunnelUpdatedEvent>(OnQuantumTunnelUpdated);
            GameEventBus.Instance.Subscribe<QuantumTunnelInsertedEvent>(OnQuantumTunnelInserted);

            SystemDebug.Log(SystemDebug.Category.WorldSystem, "[NeighborWorldRenderer] Subscribed to events");
        }

        void OnDisable()
        {
            GameEventBus.Instance.Unsubscribe<WorldLoadedEvent>(OnWorldLoaded);
            GameEventBus.Instance.Unsubscribe<WorldTransitionStartedEvent>(OnWorldTransitionStarted);
            GameEventBus.Instance.Unsubscribe<QuantumTunnelUpdatedEvent>(OnQuantumTunnelUpdated);
            GameEventBus.Instance.Unsubscribe<QuantumTunnelInsertedEvent>(OnQuantumTunnelInserted);
        }

        void Update()
        {
            if (pulseConnectedWorlds)
            {
                pulseTimer += Time.deltaTime * pulseSpeed;
                UpdateConnectedWorldPulse();
            }
        }

        #region Event Handlers

        void OnWorldLoaded(WorldLoadedEvent evt)
        {
            if (evt.World != null)
            {
                currentWorldCoords = evt.World.WorldCoords;
                SystemDebug.Log(SystemDebug.Category.WorldSystem,
                    $"[NeighborWorldRenderer] World loaded: ({currentWorldCoords.X},{currentWorldCoords.Y},{currentWorldCoords.Z})");

                RefreshNeighborWorlds();
            }
        }

        void OnWorldTransitionStarted(WorldTransitionStartedEvent evt)
        {
            // Clear current neighbors when transitioning
            ClearAllNeighborWorlds();
        }

        void OnQuantumTunnelInserted(QuantumTunnelInsertedEvent evt)
        {
            UpdateTunnelConnection(evt.Tunnel);
        }

        void OnQuantumTunnelUpdated(QuantumTunnelUpdatedEvent evt)
        {
            UpdateTunnelConnection(evt.NewTunnel);
        }

        void UpdateTunnelConnection(QuantumTunnel tunnel)
        {
            // Only care about tunnels in our current world
            if (currentWorldCoords == null) return;
            if (tunnel.WorldCoords.X != currentWorldCoords.X ||
                tunnel.WorldCoords.Y != currentWorldCoords.Y ||
                tunnel.WorldCoords.Z != currentWorldCoords.Z)
            {
                return;
            }

            // Check if tunnel is active and has a connection
            bool isActive = tunnel.TunnelStatus == "Active" && tunnel.ConnectedToWorld.HasValue;

            if (isActive)
            {
                WorldCoords connectedWorld = tunnel.ConnectedToWorld.Value;
                connectedWorlds[connectedWorld] = true;

                // Update or create the connected world visualization
                UpdateNeighborWorldVisual(connectedWorld, true);

                SystemDebug.Log(SystemDebug.Category.WorldSystem,
                    $"[NeighborWorldRenderer] Tunnel active to ({connectedWorld.X},{connectedWorld.Y},{connectedWorld.Z})");
            }
        }

        #endregion

        #region World Rendering

        void RefreshNeighborWorlds()
        {
            ClearAllNeighborWorlds();

            if (currentWorldCoords == null) return;

            // Generate all 26 neighboring world coordinates
            List<WorldCoords> neighbors = GetNeighborCoordinates(currentWorldCoords);

            foreach (var neighbor in neighbors)
            {
                CreateNeighborWorldVisual(neighbor);
            }

            // Update connections from existing tunnels
            UpdateTunnelConnections();

            SystemDebug.Log(SystemDebug.Category.WorldSystem,
                $"[NeighborWorldRenderer] Created {neighbors.Count} neighbor world visuals");
        }

        List<WorldCoords> GetNeighborCoordinates(WorldCoords center)
        {
            List<WorldCoords> neighbors = new List<WorldCoords>();

            // 26 neighbors in a 3x3x3 cube (excluding center)
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dy == 0 && dz == 0) continue; // Skip center

                        WorldCoords neighbor = new WorldCoords
                        {
                            X = (sbyte)(center.X + dx),
                            Y = (sbyte)(center.Y + dy),
                            Z = (sbyte)(center.Z + dz)
                        };

                        neighbors.Add(neighbor);
                    }
                }
            }

            return neighbors;
        }

        void CreateNeighborWorldVisual(WorldCoords coords)
        {
            if (neighborWorldObjects.ContainsKey(coords)) return;

            // Create sphere primitive
            GameObject worldObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            worldObj.name = $"NeighborWorld_{coords.X}_{coords.Y}_{coords.Z}";
            worldObj.transform.SetParent(parentContainer);
            worldObj.transform.localScale = Vector3.one * neighborWorldRadius;

            // Remove collider (visual only)
            var collider = worldObj.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            // Calculate relative position and scale for display
            Vector3 relativeDir = new Vector3(
                coords.X - currentWorldCoords.X,
                coords.Y - currentWorldCoords.Y,
                coords.Z - currentWorldCoords.Z
            );

            // Position at display distance in the correct direction
            worldObj.transform.localPosition = relativeDir.normalized * displayDistance;

            // Apply material
            var renderer = worldObj.GetComponent<Renderer>();
            if (renderer != null)
            {
                Material mat = CreateWorldMaterial(false);
                if (mat != null)
                {
                    renderer.material = mat;
                }
            }

            // Add label if enabled
            if (showLabels)
            {
                AddWorldLabel(worldObj, coords);
            }

            neighborWorldObjects[coords] = worldObj;
        }

        void UpdateNeighborWorldVisual(WorldCoords coords, bool isConnected)
        {
            if (!neighborWorldObjects.TryGetValue(coords, out GameObject worldObj))
            {
                // Create if doesn't exist
                CreateNeighborWorldVisual(coords);
                if (!neighborWorldObjects.TryGetValue(coords, out worldObj))
                {
                    return;
                }
            }

            // Update material for connected state
            var renderer = worldObj.GetComponent<Renderer>();
            if (renderer != null)
            {
                Material mat = CreateWorldMaterial(isConnected);
                if (mat != null)
                {
                    renderer.material = mat;
                }
            }

            // Scale up connected worlds
            float targetScale = isConnected ? neighborWorldRadius * 1.5f : neighborWorldRadius;
            worldObj.transform.localScale = Vector3.one * targetScale;
        }

        Material CreateWorldMaterial(bool isConnected)
        {
            // Use provided materials if available
            if (isConnected && connectedWorldMaterial != null)
            {
                return connectedWorldMaterial;
            }
            if (!isConnected && neighborWorldMaterial != null)
            {
                return neighborWorldMaterial;
            }

            // Create material dynamically
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Unlit/Color");

            if (shader == null)
            {
                SystemDebug.LogError(SystemDebug.Category.WorldSystem,
                    "[NeighborWorldRenderer] Could not find suitable shader");
                return null;
            }

            Material mat = new Material(shader);

            Color color = isConnected ? connectedWorldColor : defaultWorldColor;
            mat.color = color;

            // Enable transparency
            if (mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1); // Transparent
            }

            // Enable emission for connected worlds
            if (isConnected && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", connectedWorldColor * 0.5f);
            }

            return mat;
        }

        void AddWorldLabel(GameObject worldObj, WorldCoords coords)
        {
            // Create a simple text label (using TextMesh for simplicity)
            GameObject labelObj = new GameObject("Label");
            labelObj.transform.SetParent(worldObj.transform);
            labelObj.transform.localPosition = Vector3.up * (neighborWorldRadius + 5f);
            labelObj.transform.localScale = Vector3.one * 0.1f;

            var textMesh = labelObj.AddComponent<TextMesh>();
            textMesh.text = $"({coords.X},{coords.Y},{coords.Z})";
            textMesh.characterSize = 50f;
            textMesh.fontSize = 100;
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.color = Color.white;

            // Add billboard behavior
            var billboard = labelObj.AddComponent<BillboardLabel>();
        }

        void UpdateTunnelConnections()
        {
            if (!GameManager.IsConnected()) return;

            // Check all tunnels in current world for active connections
            foreach (var tunnel in GameManager.Conn.Db.QuantumTunnel.Iter())
            {
                if (tunnel.WorldCoords.X == currentWorldCoords.X &&
                    tunnel.WorldCoords.Y == currentWorldCoords.Y &&
                    tunnel.WorldCoords.Z == currentWorldCoords.Z)
                {
                    UpdateTunnelConnection(tunnel);
                }
            }
        }

        void ClearAllNeighborWorlds()
        {
            foreach (var worldObj in neighborWorldObjects.Values)
            {
                if (worldObj != null)
                {
                    Destroy(worldObj);
                }
            }
            neighborWorldObjects.Clear();
            connectedWorlds.Clear();
        }

        void UpdateConnectedWorldPulse()
        {
            float pulse = Mathf.Sin(pulseTimer * Mathf.PI * 2f) * pulseAmplitude;

            foreach (var kvp in connectedWorlds)
            {
                if (!kvp.Value) continue; // Not connected

                if (neighborWorldObjects.TryGetValue(kvp.Key, out GameObject worldObj))
                {
                    if (worldObj == null) continue;

                    // Pulse scale
                    float baseScale = neighborWorldRadius * 1.5f;
                    float scaledSize = baseScale * (1f + pulse);
                    worldObj.transform.localScale = Vector3.one * scaledSize;

                    // Pulse emission
                    var renderer = worldObj.GetComponent<Renderer>();
                    if (renderer != null && renderer.material != null)
                    {
                        if (renderer.material.HasProperty("_EmissionColor"))
                        {
                            float emissionIntensity = 0.5f + pulse * 0.5f;
                            renderer.material.SetColor("_EmissionColor", connectedWorldColor * emissionIntensity);
                        }
                    }
                }
            }
        }

        #endregion

        #region Debug

        void OnDrawGizmos()
        {
            if (!showDebugGizmos) return;

            // Draw display distance sphere
            Gizmos.color = new Color(0.5f, 0.5f, 1f, 0.2f);
            Gizmos.DrawWireSphere(transform.position, displayDistance);

            // Draw neighbor positions
            if (currentWorldCoords != null)
            {
                foreach (var neighbor in neighborWorldObjects)
                {
                    if (neighbor.Value != null)
                    {
                        bool isConnected = connectedWorlds.ContainsKey(neighbor.Key) && connectedWorlds[neighbor.Key];
                        Gizmos.color = isConnected ? Color.green : Color.gray;
                        Gizmos.DrawWireSphere(neighbor.Value.transform.position, neighborWorldRadius);

                        // Draw line to center
                        Gizmos.color = new Color(1f, 1f, 1f, 0.3f);
                        Gizmos.DrawLine(transform.position, neighbor.Value.transform.position);
                    }
                }
            }
        }

        #endregion
    }

    /// <summary>
    /// Simple billboard component to make labels always face the camera.
    /// </summary>
    public class BillboardLabel : MonoBehaviour
    {
        private Camera mainCamera;

        void Start()
        {
            mainCamera = Camera.main;
        }

        void LateUpdate()
        {
            if (mainCamera == null)
            {
                mainCamera = Camera.main;
                if (mainCamera == null) return;
            }

            transform.LookAt(mainCamera.transform);
            transform.Rotate(0, 180, 0); // Face towards camera
        }
    }
}

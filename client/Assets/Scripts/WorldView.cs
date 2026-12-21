using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// The genesis world sphere: a radius-1 mesh scaled to the world radius, drawn with the
    /// WorldSphereEnergy shader (Bloch grid + six state markers). Falls back to a plain
    /// material if that shader isn't supported on the current platform.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class WorldView : MonoBehaviour
    {
        [SerializeField] Material worldMaterial;
        [SerializeField] Material fallbackMaterial;

        void Awake()
        {
            transform.localScale = Vector3.one * WorldConstants.WorldRadius;
            var meshRenderer = GetComponent<MeshRenderer>();
            bool supported = worldMaterial != null && worldMaterial.shader != null && worldMaterial.shader.isSupported;
            meshRenderer.sharedMaterial = supported ? worldMaterial : fallbackMaterial;
            if (!supported)
                Debug.LogWarning("WorldView: world shader not supported here; using the fallback material.");
        }
    }
}

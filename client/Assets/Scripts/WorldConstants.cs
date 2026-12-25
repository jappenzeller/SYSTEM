namespace SystemClient
{
    /// <summary>Geometry constants. Mirror of `consts` in server/src/lib.rs; keep in step.</summary>
    public static class WorldConstants
    {
        /// <summary>World sphere radius.</summary>
        public const float WorldRadius = 300f;
        /// <summary>Players walk at the surface plus SPAWN_HEIGHT (1).</summary>
        public const float PlayerRadius = WorldRadius + 1f;
        /// <summary>Distribution spheres (nodes) and their halo rings: surface + 10 (stored by the
        /// server in spire.sphere_position; PacketPath.NodeRadius).</summary>
        public const float SpireSphereRadius = WorldRadius + 10f;
        /// <summary>Tunnel charge range is 0..TunnelChargeMax.</summary>
        public const float TunnelChargeMax = 100f;
        /// <summary>Client-only render constant (not on the server): distance in render units
        /// between neighboring lattice worlds, so world V seen from W sits at (V - W) ·
        /// LatticeSpacing. Used by the sky (visuals pass 2) and the future hybrid spheres.</summary>
        public const float LatticeSpacing = 3000f;
    }
}

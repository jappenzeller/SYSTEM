namespace SystemClient
{
    /// <summary>Geometry constants. Mirror of `consts` in server/src/lib.rs; keep in step.</summary>
    public static class WorldConstants
    {
        /// <summary>World sphere radius.</summary>
        public const float WorldRadius = 300f;
        /// <summary>Players walk at the surface plus SPAWN_HEIGHT (1).</summary>
        public const float PlayerRadius = WorldRadius + 1f;
        /// <summary>Distribution spheres: surface + 10 (stored by the server in spire.sphere_position).</summary>
        public const float SpireSphereRadius = WorldRadius + 10f;
        /// <summary>Tunnel rings: surface + 20 (not stored; computed from the direction).</summary>
        public const float TunnelRingRadius = WorldRadius + 20f;
        /// <summary>Tunnel charge range is 0..TunnelChargeMax.</summary>
        public const float TunnelChargeMax = 100f;
    }
}

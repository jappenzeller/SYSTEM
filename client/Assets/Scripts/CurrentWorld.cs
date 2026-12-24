using System;
using SpacetimeDB.Types;
using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// The world the local player is on: their player row's World coords, resolved to a WorldId
    /// through World.ByCoords. Genesis (0,0,0) until the local player has a row. Raises
    /// WorldChanged when the resolved world changes (travel, first join, world row arriving).
    /// Registries draw only rows of this world and rebuild from the client cache on change.
    /// </summary>
    public sealed class CurrentWorld : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;

        /// <summary>The current world's row id, or null until it is known.</summary>
        public uint? WorldId { get; private set; }
        public WorldCoords Coords { get; private set; } = new WorldCoords(0, 0, 0);
        public string Name { get; private set; } = "";

        /// <summary>Raised after WorldId changes.</summary>
        public event Action WorldChanged;

        public bool IsCurrent(uint worldId) => WorldId == worldId;

        public bool IsCurrent(WorldCoords c) =>
            WorldId.HasValue && c.X == Coords.X && c.Y == Coords.Y && c.Z == Coords.Z;

        /// <summary>Name and coords of the current world (see Label).</summary>
        public string Label => WorldId.HasValue ? LabelOf(Name, Coords.X, Coords.Y, Coords.Z) : "";

        /// <summary>Name and coords of any world id, or "?" if unknown.</summary>
        public string Describe(uint worldId)
        {
            var w = bootstrap.Connection?.Db.World.WorldId.Find(worldId);
            return w == null ? "?" : LabelOf(w.Name, w.X, w.Y, w.Z);
        }

        /// <summary>"Genesis (0, 0, 0)"; seeded worlds are named "World (x,y,z)" already, so their
        /// name is shown alone.</summary>
        static string LabelOf(string name, int x, int y, int z) =>
            name == $"World ({x},{y},{z})" ? name : $"{name} ({x}, {y}, {z})";

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            bootstrap.SubscriptionReady += Resolve;
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
            bootstrap.SubscriptionReady -= Resolve;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Db.World.OnInsert += (_, _) => Resolve();
            conn.Db.Player.OnInsert += (_, row) => { if (row.Identity == bootstrap.LocalIdentity) Resolve(); };
            conn.Db.Player.OnUpdate += (_, _, row) => { if (row.Identity == bootstrap.LocalIdentity) Resolve(); };
        }

        void Resolve()
        {
            var conn = bootstrap.Connection;
            if (conn == null) return;
            var local = bootstrap.LocalIdentity is SpacetimeDB.Identity me ? conn.Db.Player.Identity.Find(me) : null;
            var coords = local != null ? local.World : new WorldCoords(0, 0, 0);

            World world = null;
            foreach (var w in conn.Db.World.ByCoords.Filter((coords.X, coords.Y, coords.Z))) { world = w; break; }
            uint? id = world?.WorldId;
            if (id == WorldId) return;

            WorldId = id;
            Coords = coords;
            Name = world?.Name ?? "";
            Debug.Log($"CurrentWorld: {Name} ({coords.X}, {coords.Y}, {coords.Z}), id {id?.ToString() ?? "unknown"}.");
            WorldChanged?.Invoke();
        }
    }
}

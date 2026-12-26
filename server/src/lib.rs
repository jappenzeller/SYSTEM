//! SYSTEM server module. Slice 1: identity and position. Slice 2: world, spires
//! and tunnels (see `world`). Slice 3a: wave packet sources (see `sources`; pure math
//! in `wave` and `geom`). Slice 3b: crystals, inventory and mining (see `mining`; pure
//! rules in `mining_rules`). Slice 4: storage devices, transfers, routing and tunnel
//! charging (see `transfers`; pure rules in `transfer_rules`). Slice 5: the network fee,
//! direct tunnel charging, tunnel activation and new worlds (`world`), travel (`travel`) and
//! cross-world transfers (pure rules in `world_rules`). M0: admins, the environment flag
//! and bot accounts (`admin`; pure rule in `account_rules`).
//!
//! The SpacetimeDB identity is the account. A `player` row is keyed by identity,
//! is created only by the `join` reducer, and is never deleted: offline players
//! are kept (persistent world).
//! Rows are only ever changed with primary-key updates.

use spacetimedb::{Identity, ReducerContext, SpacetimeType, Table, Timestamp};

/// World geometry and spawn rule constants. Positions are world-local.
pub mod consts {
    /// Radius of a world sphere, in units.
    pub const WORLD_RADIUS: f32 = 300.0;
    /// New players spawn within this arc distance (units) of the north pole (+Y).
    pub const SPAWN_CAP_ARC: f32 = 30.0;
    /// Spawn height above the sphere surface, in units.
    pub const SPAWN_HEIGHT: f32 = 1.0;
    /// Player names: allowed length in characters, after trimming.
    pub const NAME_MIN_CHARS: usize = 3;
    pub const NAME_MAX_CHARS: usize = 20;
    /// Distribution sphere height above the surface: spheres sit at radius 310.
    pub const SPIRE_SPHERE_HEIGHT: f32 = 10.0;
    /// Tunnel ring height above the surface: rings sit at radius 320.
    /// Not stored; clients compute `Direction::unit() * TUNNEL_RING_RADIUS`.
    pub const TUNNEL_RING_HEIGHT: f32 = 20.0;
    pub const SPIRE_SPHERE_RADIUS: f32 = WORLD_RADIUS + SPIRE_SPHERE_HEIGHT;
    pub const TUNNEL_RING_RADIUS: f32 = WORLD_RADIUS + TUNNEL_RING_HEIGHT;
    /// Tunnel charge range.
    pub const TUNNEL_CHARGE_MAX: f32 = 100.0;
}

use consts::*;

pub mod account_rules;
pub mod admin;
pub mod geom;
pub mod living;
pub mod living_rules;
pub mod mining;
pub mod mining_rules;
pub mod packet_path;
pub mod sources;
pub mod transfer_rules;
pub mod transfers;
pub mod travel;
pub mod wave;
pub mod world;
pub mod world_rules;

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub struct WorldCoords {
    pub x: i32,
    pub y: i32,
    pub z: i32,
}

impl WorldCoords {
    pub const GENESIS: WorldCoords = WorldCoords { x: 0, y: 0, z: 0 };
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq)]
pub struct Vec3 {
    pub x: f32,
    pub y: f32,
    pub z: f32,
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq)]
pub struct Quat {
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub w: f32,
}

#[spacetimedb::table(accessor = player, public)]
pub struct Player {
    #[primary_key]
    pub identity: Identity,
    pub name: Option<String>,
    /// Always genesis (0,0,0) in slice 1.
    pub world: WorldCoords,
    /// World-local: relative to the center of `world`.
    pub position: Vec3,
    pub rotation: Quat,
    pub online: bool,
    pub last_seen: Timestamp,
}

/// Runs once, when the database is first created: makes the caller (the owner) an admin
/// and seeds genesis.
#[spacetimedb::reducer(init)]
pub fn init(ctx: &ReducerContext) {
    admin::add_init_admin(ctx);
    world::seed_genesis(ctx);
}

/// A connection alone never creates a player row: only `join` does. Unknown
/// identities (the CLI, non-playing connections) are ignored here.
/// Seeds genesis if it is missing (idempotent; see `world`).
#[spacetimedb::reducer(client_connected)]
pub fn client_connected(ctx: &ReducerContext) {
    world::seed_genesis(ctx);
    let sender = ctx.sender();
    if let Some(existing) = ctx.db.player().identity().find(sender) {
        ctx.db.player().identity().update(Player { online: true, ..existing });
        log::info!("player {sender} reconnected");
    }
}

#[spacetimedb::reducer(client_disconnected)]
pub fn client_disconnected(ctx: &ReducerContext) {
    let sender = ctx.sender();
    mining::on_disconnect(ctx, sender);
    if let Some(existing) = ctx.db.player().identity().find(sender) {
        ctx.db.player().identity().update(Player {
            online: false,
            last_seen: ctx.timestamp,
            ..existing
        });
    }
}

/// Creates the caller's player row. The only way a row is created.
#[spacetimedb::reducer]
pub fn join(ctx: &ReducerContext, name: String) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    world::seed_genesis(ctx);
    let sender = ctx.sender();
    if ctx.db.player().identity().find(sender).is_some() {
        return Err("already joined".to_string());
    }
    let name = validate_name(ctx, sender, &name)?;

    let (position, rotation) = spawn_pose(ctx);
    ctx.db.player().insert(Player {
        identity: sender,
        name: Some(name.clone()),
        world: WorldCoords::GENESIS,
        position,
        rotation,
        online: true,
        last_seen: ctx.timestamp,
    });
    log::info!(
        "player {sender} joined as '{name}' at ({:.2}, {:.2}, {:.2})",
        position.x, position.y, position.z
    );
    Ok(())
}

/// Renames the caller. Requires an existing row (see `join`).
#[spacetimedb::reducer]
pub fn set_name(ctx: &ReducerContext, name: String) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let name = validate_name(ctx, sender, &name)?;
    let existing = ctx
        .db
        .player()
        .identity()
        .find(sender)
        .ok_or("No player row for this identity")?;
    ctx.db.player().identity().update(Player { name: Some(name), ..existing });
    Ok(())
}

/// Shared name rules for `join` and `set_name`: trimmed, 3 to 20 characters,
/// unique case-insensitively among other players. Returns the trimmed name.
fn validate_name(ctx: &ReducerContext, sender: Identity, name: &str) -> Result<String, String> {
    let name = name.trim().to_string();
    let chars = name.chars().count();
    if !(NAME_MIN_CHARS..=NAME_MAX_CHARS).contains(&chars) {
        return Err(format!(
            "Name must be {NAME_MIN_CHARS} to {NAME_MAX_CHARS} characters, got {chars}"
        ));
    }
    let lowered = name.to_lowercase();
    let taken = ctx.db.player().iter().any(|p| {
        p.identity != sender && p.name.as_deref().is_some_and(|n| n.to_lowercase() == lowered)
    });
    if taken {
        return Err(format!("Name '{name}' is already taken"));
    }
    Ok(name)
}

#[spacetimedb::reducer]
pub fn update_position(ctx: &ReducerContext, position: Vec3, rotation: Quat) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let existing = ctx
        .db
        .player()
        .identity()
        .find(ctx.sender())
        .ok_or("No player row for this identity")?;
    ctx.db.player().identity().update(Player { position, rotation, ..existing });
    Ok(())
}

/// A random spawn point, uniform over the spherical cap of arc length
/// `SPAWN_CAP_ARC` around the north pole (+Y), `SPAWN_HEIGHT` above the surface.
/// The rotation turns +Y onto the surface normal.
pub(crate) fn spawn_pose(ctx: &ReducerContext) -> (Vec3, Quat) {
    let u: f32 = ctx.random();
    let v: f32 = ctx.random();
    let theta_max = SPAWN_CAP_ARC / WORLD_RADIUS;
    let theta = (1.0 - u * (1.0 - theta_max.cos())).acos();
    let phi = core::f32::consts::TAU * v;

    let normal = Vec3 {
        x: theta.sin() * phi.cos(),
        y: theta.cos(),
        z: theta.sin() * phi.sin(),
    };
    let r = WORLD_RADIUS + SPAWN_HEIGHT;
    let position = Vec3 { x: r * normal.x, y: r * normal.y, z: r * normal.z };
    (position, rotation_from_up(normal))
}

/// Shortest-arc rotation taking +Y to the unit vector `n`.
/// `n` is never -Y here, because spawns are within 0.1 rad of +Y.
fn rotation_from_up(n: Vec3) -> Quat {
    // cross((0,1,0), n) = (n.z, 0, -n.x); w = 1 + dot((0,1,0), n)
    let (x, y, z, w) = (n.z, 0.0, -n.x, 1.0 + n.y);
    let len = (x * x + y * y + z * z + w * w).sqrt();
    Quat { x: x / len, y: y / len, z: z / len, w: w / len }
}

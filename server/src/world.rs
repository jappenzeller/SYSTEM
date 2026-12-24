//! Slice 2: the genesis world, its 26 spires and their quantum tunnels.
//!
//! `spire` holds what never changes (direction, position); `tunnel` holds what does
//! (charge, status, link). Direction is an enum; class, color and the unit vector are
//! derived in code and never stored.
//!
//! Only genesis exists. Neighbor worlds are created when a tunnel first activates
//! (slice 5).
//!
//! Seeding: `seed_genesis` is idempotent (creates missing rows, never changes or
//! deletes). SpacetimeDB 2.19 gives a reducer no way to recognize the database owner
//! outside `init`, so there is no owner-only `seed_world` reducer; `init`,
//! `client_connected` and `join` call `seed_genesis` instead (design decision 2, fallback).

use spacetimedb::{ReducerContext, SpacetimeType, Table, Timestamp};

use crate::consts::*;
use crate::{Vec3, WorldCoords};

/// The 26 spire directions, in the order of `spec/00-overview.md` §1.4.
/// Names: Y North(+)/South(-), X East(+)/West(-), Z Forward(+)/Back(-), compounds in Y, X, Z order.
#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum Direction {
    North,
    South,
    East,
    West,
    Forward,
    Back,
    NorthEast,
    NorthWest,
    SouthEast,
    SouthWest,
    NorthForward,
    NorthBack,
    SouthForward,
    SouthBack,
    EastForward,
    EastBack,
    WestForward,
    WestBack,
    NorthEastForward,
    NorthEastBack,
    NorthWestForward,
    NorthWestBack,
    SouthEastForward,
    SouthEastBack,
    SouthWestForward,
    SouthWestBack,
}

/// Cardinal: cube face centre. Edge: cube edge midpoint. Vertex: cube corner.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SpireClass {
    Cardinal,
    Edge,
    Vertex,
}

/// Tunnel color by class: cardinal = axis primary, edge = plane secondary, vertex = white.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SpireColor {
    Red,
    Green,
    Blue,
    Yellow,
    Cyan,
    Magenta,
    White,
}

impl Direction {
    pub const ALL: [Direction; 26] = {
        use Direction::*;
        [
            North, South, East, West, Forward, Back,
            NorthEast, NorthWest, SouthEast, SouthWest,
            NorthForward, NorthBack, SouthForward, SouthBack,
            EastForward, EastBack, WestForward, WestBack,
            NorthEastForward, NorthEastBack, NorthWestForward, NorthWestBack,
            SouthEastForward, SouthEastBack, SouthWestForward, SouthWestBack,
        ]
    };

    /// Axis signs (x, y, z), each -1, 0 or 1.
    pub fn signs(self) -> (i8, i8, i8) {
        use Direction::*;
        match self {
            North => (0, 1, 0),
            South => (0, -1, 0),
            East => (1, 0, 0),
            West => (-1, 0, 0),
            Forward => (0, 0, 1),
            Back => (0, 0, -1),
            NorthEast => (1, 1, 0),
            NorthWest => (-1, 1, 0),
            SouthEast => (1, -1, 0),
            SouthWest => (-1, -1, 0),
            NorthForward => (0, 1, 1),
            NorthBack => (0, 1, -1),
            SouthForward => (0, -1, 1),
            SouthBack => (0, -1, -1),
            EastForward => (1, 0, 1),
            EastBack => (1, 0, -1),
            WestForward => (-1, 0, 1),
            WestBack => (-1, 0, -1),
            NorthEastForward => (1, 1, 1),
            NorthEastBack => (1, 1, -1),
            NorthWestForward => (-1, 1, 1),
            NorthWestBack => (-1, 1, -1),
            SouthEastForward => (1, -1, 1),
            SouthEastBack => (1, -1, -1),
            SouthWestForward => (-1, -1, 1),
            SouthWestBack => (-1, -1, -1),
        }
    }

    pub fn class(self) -> SpireClass {
        let (x, y, z) = self.signs();
        match (x != 0) as u8 + (y != 0) as u8 + (z != 0) as u8 {
            1 => SpireClass::Cardinal,
            2 => SpireClass::Edge,
            _ => SpireClass::Vertex,
        }
    }

    pub fn color(self) -> SpireColor {
        let (x, y, z) = self.signs();
        match (x != 0, y != 0, z != 0) {
            (false, true, false) => SpireColor::Green,
            (true, false, false) => SpireColor::Red,
            (false, false, true) => SpireColor::Blue,
            (true, true, false) => SpireColor::Yellow,
            (false, true, true) => SpireColor::Cyan,
            (true, false, true) => SpireColor::Magenta,
            _ => SpireColor::White,
        }
    }

    /// The tunnel's frequency: its color as a hue angle. `None` for white (vertex)
    /// tunnels, which don't charge yet.
    pub fn tunnel_frequency(self) -> Option<f32> {
        use crate::wave::*;
        match self.color() {
            SpireColor::Red => Some(FREQ_RED),
            SpireColor::Yellow => Some(FREQ_YELLOW),
            SpireColor::Green => Some(FREQ_GREEN),
            SpireColor::Cyan => Some(FREQ_CYAN),
            SpireColor::Blue => Some(FREQ_BLUE),
            SpireColor::Magenta => Some(FREQ_MAGENTA),
            SpireColor::White => None,
        }
    }

    /// Unit vector: the axis, or the normalized sum of two or three axes.
    pub fn unit(self) -> Vec3 {
        let (x, y, z) = self.signs();
        let (x, y, z) = (x as f32, y as f32, z as f32);
        let len = (x * x + y * y + z * z).sqrt();
        Vec3 { x: x / len, y: y / len, z: z / len }
    }
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum TunnelStatus {
    Inactive,
    Charging,
    Active,
}

/// A world sphere. Coordinates are separate columns: 2.19 can't index a struct
/// column, and has no multi-column unique constraint, so `by_coords` is a plain
/// btree index and `seed_genesis` enforces uniqueness.
#[spacetimedb::table(accessor = world, public, index(accessor = by_coords, btree(columns = [x, y, z])))]
pub struct World {
    #[primary_key]
    #[auto_inc]
    pub world_id: u32,
    pub x: i32,
    pub y: i32,
    pub z: i32,
    pub name: String,
    pub created_at: Timestamp,
}

impl World {
    pub fn coords(&self) -> WorldCoords {
        WorldCoords { x: self.x, y: self.y, z: self.z }
    }
}

/// What never changes about a spire. (world_id, direction) is unique in practice:
/// 2.19 has no multi-column unique constraint, so `seed_genesis` enforces it.
#[spacetimedb::table(
    accessor = spire,
    public,
    index(accessor = by_world_direction, btree(columns = [world_id, direction]))
)]
pub struct Spire {
    #[primary_key]
    #[auto_inc]
    pub spire_id: u32,
    #[index(btree)]
    pub world_id: u32,
    pub direction: Direction,
    /// World-local: `direction.unit() * SPIRE_SPHERE_RADIUS` (310).
    pub sphere_position: Vec3,
}

/// What changes about a spire: its quantum tunnel. One per spire.
#[spacetimedb::table(accessor = tunnel, public)]
pub struct Tunnel {
    #[primary_key]
    pub spire_id: u32,
    /// 0..=TUNNEL_CHARGE_MAX.
    pub charge: f32,
    pub status: TunnelStatus,
    pub connected_world_id: Option<u32>,
    pub formed_at: Option<Timestamp>,
}

pub const GENESIS_NAME: &str = "Genesis";

/// Idempotent: creates the genesis world if missing, then any missing spire and
/// tunnel rows for its 26 directions. Never duplicates, changes or deletes a row.
pub fn seed_genesis(ctx: &ReducerContext) {
    let g = WorldCoords::GENESIS;
    let (mut new_worlds, mut new_spires, mut new_tunnels) = (0, 0, 0);

    let world_id = match ctx.db.world().by_coords().filter((g.x, g.y, g.z)).next() {
        Some(w) => w.world_id,
        None => {
            new_worlds += 1;
            ctx.db
                .world()
                .insert(World {
                    world_id: 0,
                    x: g.x,
                    y: g.y,
                    z: g.z,
                    name: GENESIS_NAME.to_string(),
                    created_at: ctx.timestamp,
                })
                .world_id
        }
    };

    for direction in Direction::ALL {
        let spire_id = match ctx.db.spire().by_world_direction().filter((world_id, direction)).next() {
            Some(s) => s.spire_id,
            None => {
                new_spires += 1;
                let u = direction.unit();
                ctx.db
                    .spire()
                    .insert(Spire {
                        spire_id: 0,
                        world_id,
                        direction,
                        sphere_position: Vec3 {
                            x: u.x * SPIRE_SPHERE_RADIUS,
                            y: u.y * SPIRE_SPHERE_RADIUS,
                            z: u.z * SPIRE_SPHERE_RADIUS,
                        },
                    })
                    .spire_id
            }
        };
        if ctx.db.tunnel().spire_id().find(spire_id).is_none() {
            new_tunnels += 1;
            ctx.db.tunnel().insert(Tunnel {
                spire_id,
                charge: 0.0,
                status: TunnelStatus::Inactive,
                connected_world_id: None,
                formed_at: None,
            });
        }
    }

    crate::sources::seed_circuits_and_schedules(ctx, world_id);

    if new_worlds + new_spires + new_tunnels > 0 {
        log::info!(
            "seed_genesis: created {new_worlds} world, {new_spires} spires, {new_tunnels} tunnels (world_id {world_id})"
        );
    }
}

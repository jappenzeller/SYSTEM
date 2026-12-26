//! Slice 2: the genesis world, its 26 spires and their quantum tunnels.
//!
//! `spire` holds what never changes (direction, position); `tunnel` holds what does
//! (charge, status, link). Direction is an enum; class, color and the unit vector are
//! derived in code and never stored.
//!
//! Neighbor worlds are created when a cardinal tunnel first reaches full charge
//! (`activate_tunnel`, slice 5): the world along its axis is seeded with `seed_world` and the
//! two tunnels are linked both ways.
//!
//! Seeding: `seed_genesis` is idempotent (creates missing rows, never changes or
//! deletes). SpacetimeDB 2.19 gives a reducer no way to recognize the database owner
//! outside `init`, so there is no owner-only `seed_world` reducer; `init`,
//! `client_connected` and `join` call `seed_genesis` instead (design decision 2, fallback).

use spacetimedb::{ReducerContext, SpacetimeType, Table, Timestamp};

use crate::consts::*;
use crate::world_rules;
use crate::{Vec3, WorldCoords};

/// The 26 spire directions, in the order of `spec/00-overview.md` §1.4.
/// Names by axis color (X = R, Y = G, Z = B): `PlusG` is +Y, `MinusR` is −X, and compounds
/// list their axes in R, G, B order (`PlusRMinusGPlusB`). `label()` gives the signed form (`+R−G+B`).
#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum Direction {
    PlusG,
    MinusG,
    PlusR,
    MinusR,
    PlusB,
    MinusB,
    PlusRPlusG,
    MinusRPlusG,
    PlusRMinusG,
    MinusRMinusG,
    PlusGPlusB,
    PlusGMinusB,
    MinusGPlusB,
    MinusGMinusB,
    PlusRPlusB,
    PlusRMinusB,
    MinusRPlusB,
    MinusRMinusB,
    PlusRPlusGPlusB,
    PlusRPlusGMinusB,
    MinusRPlusGPlusB,
    MinusRPlusGMinusB,
    PlusRMinusGPlusB,
    PlusRMinusGMinusB,
    MinusRMinusGPlusB,
    MinusRMinusGMinusB,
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

impl std::fmt::Display for Direction {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(&self.label())
    }
}

impl Direction {
    pub const ALL: [Direction; 26] = {
        use Direction::*;
        [
            PlusG, MinusG, PlusR, MinusR, PlusB, MinusB,
            PlusRPlusG, MinusRPlusG, PlusRMinusG, MinusRMinusG,
            PlusGPlusB, PlusGMinusB, MinusGPlusB, MinusGMinusB,
            PlusRPlusB, PlusRMinusB, MinusRPlusB, MinusRMinusB,
            PlusRPlusGPlusB, PlusRPlusGMinusB, MinusRPlusGPlusB, MinusRPlusGMinusB,
            PlusRMinusGPlusB, PlusRMinusGMinusB, MinusRMinusGPlusB, MinusRMinusGMinusB,
        ]
    };

    /// Axis signs (x, y, z), each -1, 0 or 1.
    pub fn signs(self) -> (i8, i8, i8) {
        use Direction::*;
        match self {
            PlusG => (0, 1, 0),
            MinusG => (0, -1, 0),
            PlusR => (1, 0, 0),
            MinusR => (-1, 0, 0),
            PlusB => (0, 0, 1),
            MinusB => (0, 0, -1),
            PlusRPlusG => (1, 1, 0),
            MinusRPlusG => (-1, 1, 0),
            PlusRMinusG => (1, -1, 0),
            MinusRMinusG => (-1, -1, 0),
            PlusGPlusB => (0, 1, 1),
            PlusGMinusB => (0, 1, -1),
            MinusGPlusB => (0, -1, 1),
            MinusGMinusB => (0, -1, -1),
            PlusRPlusB => (1, 0, 1),
            PlusRMinusB => (1, 0, -1),
            MinusRPlusB => (-1, 0, 1),
            MinusRMinusB => (-1, 0, -1),
            PlusRPlusGPlusB => (1, 1, 1),
            PlusRPlusGMinusB => (1, 1, -1),
            MinusRPlusGPlusB => (-1, 1, 1),
            MinusRPlusGMinusB => (-1, 1, -1),
            PlusRMinusGPlusB => (1, -1, 1),
            PlusRMinusGMinusB => (1, -1, -1),
            MinusRMinusGPlusB => (-1, -1, 1),
            MinusRMinusGMinusB => (-1, -1, -1),
        }
    }

    /// Display label: the signed axis colors in R, G, B order (X = R, Y = G, Z = B), with the
    /// real minus sign, e.g. `+G`, `+R−G`, `−R+G+B`. Used in every log line and message.
    pub fn label(self) -> String {
        let (x, y, z) = self.signs();
        let mut out = String::new();
        for (v, axis) in [(x, 'R'), (y, 'G'), (z, 'B')] {
            if v != 0 {
                out.push(if v > 0 { '+' } else { '\u{2212}' });
                out.push(axis);
            }
        }
        out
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

    /// The direction with these axis signs, if any.
    pub fn from_signs(s: (i8, i8, i8)) -> Option<Direction> {
        Direction::ALL.into_iter().find(|d| d.signs() == s)
    }

    /// The opposite direction (all signs negated).
    pub fn opposite(self) -> Direction {
        Direction::from_signs(world_rules::opposite(self.signs())).expect("every direction has an opposite")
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

/// Display name of the world at `c`.
pub fn world_name(c: WorldCoords) -> String {
    if c == WorldCoords::GENESIS { GENESIS_NAME.to_string() } else { format!("World ({},{},{})", c.x, c.y, c.z) }
}

/// The idempotent seed path run from `init`, `client_connected` and `join`: seeds genesis,
/// then activates any cardinal tunnel at 100 that isn't Active (opening its world).
pub fn seed_genesis(ctx: &ReducerContext) {
    seed_world(ctx, WorldCoords::GENESIS);
    activate_full_tunnels(ctx);
    crate::living::ensure_schedules(ctx);
}

/// Idempotent, for any coords: creates the world if missing, then any missing spire and
/// tunnel rows for its 26 directions, then its circuits (and the shared schedules). Never
/// duplicates, changes or deletes a row. Returns the world id.
pub fn seed_world(ctx: &ReducerContext, g: WorldCoords) -> u32 {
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
                    name: world_name(g),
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
            "seed: created {new_worlds} world, {new_spires} spires, {new_tunnels} tunnels for {} (world_id {world_id})",
            world_name(g)
        );
    }
    world_id
}

/// Activates every cardinal tunnel at full charge that isn't Active yet (idempotent).
pub fn activate_full_tunnels(ctx: &ReducerContext) {
    let full: Vec<u32> = ctx
        .db
        .tunnel()
        .iter()
        .filter(|t| t.charge >= TUNNEL_CHARGE_MAX && t.status != TunnelStatus::Active)
        .map(|t| t.spire_id)
        .collect();
    for spire_id in full {
        activate_tunnel(ctx, spire_id);
    }
}

/// If the tunnel of `spire_id` is a cardinal tunnel at full charge and not Active: makes it
/// Active, creates the neighbor world along its axis if missing (`seed_world`), and links both
/// ways (the opposite tunnel on the neighbor is set to charge 100, Active, linked back).
/// Edge and vertex tunnels never activate in this slice. Returns the neighbor world id if it
/// activated.
pub fn activate_tunnel(ctx: &ReducerContext, spire_id: u32) -> Option<u32> {
    let s = ctx.db.spire().spire_id().find(spire_id)?;
    let t = ctx.db.tunnel().spire_id().find(spire_id)?;
    if t.status == TunnelStatus::Active || t.charge < TUNNEL_CHARGE_MAX || !world_rules::is_cardinal(s.direction.signs()) {
        return None;
    }
    let here = ctx.db.world().world_id().find(s.world_id)?;
    let hc = here.coords();
    let (x, y, z) = world_rules::neighbor_coords((hc.x, hc.y, hc.z), s.direction.signs());
    let nc = WorldCoords { x, y, z };
    let neighbor_id = seed_world(ctx, nc);
    let back_dir = s.direction.opposite();
    let Some(back) = ctx.db.spire().by_world_direction().filter((neighbor_id, back_dir)).next() else {
        log::error!("activate: world {neighbor_id} has no {back_dir} spire");
        return None;
    };
    ctx.db.tunnel().spire_id().update(Tunnel {
        status: TunnelStatus::Active,
        formed_at: Some(ctx.timestamp),
        connected_world_id: Some(neighbor_id),
        ..t
    });
    if let Some(bt) = ctx.db.tunnel().spire_id().find(back.spire_id) {
        ctx.db.tunnel().spire_id().update(Tunnel {
            charge: TUNNEL_CHARGE_MAX,
            status: TunnelStatus::Active,
            formed_at: Some(ctx.timestamp),
            connected_world_id: Some(s.world_id),
            ..bt
        });
    }
    // Both ends of the new link hold the same charge (M1a): written through the one helper.
    set_charge(ctx, spire_id, TUNNEL_CHARGE_MAX, None);
    log::info!(
        "activate: {}({spire_id}) on {} is Active, linked to {} ({back_dir}({}) linked back)",
        s.direction,
        world_name(hc),
        world_name(nc),
        back.spire_id
    );
    crate::living::update_reachability(ctx);
    Some(neighbor_id)
}

/// The other end of an Active linked tunnel: the opposite-direction tunnel on the linked world.
pub fn partner_of(ctx: &ReducerContext, t: &Tunnel) -> Option<u32> {
    if t.status != TunnelStatus::Active {
        return None;
    }
    let w = t.connected_world_id?;
    let s = ctx.db.spire().spire_id().find(t.spire_id)?;
    ctx.db.spire().by_world_direction().filter((w, s.direction.opposite())).next().map(|p| p.spire_id)
}

/// M1a: the one place a tunnel's charge is written. An Active link is two tunnel rows that
/// hold the same charge, so writing one end writes both. `status`, if given, is set on this
/// row only (links keep their status; breaking uses `break_link`).
pub fn set_charge(ctx: &ReducerContext, spire_id: u32, charge: f32, status: Option<TunnelStatus>) {
    let Some(t) = ctx.db.tunnel().spire_id().find(spire_id) else { return };
    let charge = charge.clamp(0.0, TUNNEL_CHARGE_MAX);
    let partner = partner_of(ctx, &t);
    let status = status.unwrap_or(t.status);
    ctx.db.tunnel().spire_id().update(Tunnel { charge, status, ..t });
    if let Some(p) = partner.and_then(|id| ctx.db.tunnel().spire_id().find(id)) {
        ctx.db.tunnel().spire_id().update(Tunnel { charge, ..p });
    }
}

/// M1a: breaks the link of an Active tunnel: both rows become Inactive, charge 0, unlinked.
/// A tunnel that isn't linked is just reset. Returns the two spire ids touched.
pub fn break_link(ctx: &ReducerContext, spire_id: u32) -> Vec<u32> {
    let Some(t) = ctx.db.tunnel().spire_id().find(spire_id) else { return Vec::new() };
    let mut ids = vec![spire_id];
    ids.extend(partner_of(ctx, &t));
    for id in &ids {
        if let Some(x) = ctx.db.tunnel().spire_id().find(*id) {
            ctx.db.tunnel().spire_id().update(Tunnel {
                charge: 0.0,
                status: TunnelStatus::Inactive,
                connected_world_id: None,
                formed_at: None,
                ..x
            });
        }
    }
    ids
}

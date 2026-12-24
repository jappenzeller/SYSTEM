//! Slice 5: world and travel rules. Pure: no SpacetimeDB types, so `cargo test` runs these
//! on the host. The tables and reducers that use them are in `world` and `travel`.
//!
//! - `neighbor_coords`, `opposite`: which world a cardinal tunnel opens, and which tunnel on
//!   that world links back.
//! - `travel_anchor`, `in_travel_range`: where a player must stand to use a tunnel.
//! - `arrival_pose`: where a traveller appears on the linked world.

use crate::geom::{self, V3};

// ---- Constants (placeholders until the dynamics analysis; keep them here) -------------

/// A player must be within this distance of the surface point under a tunnel to use it
/// (`travel`, `charge_tunnel`).
pub const TRAVEL_RANGE: f32 = 10.0;
/// A traveller appears this far (along the surface) from the point under the linked tunnel.
pub const ARRIVAL_OFFSET: f32 = 6.0;
/// Player height: positions are at radius WORLD_RADIUS + this.
pub const PLAYER_RADIUS: f32 = 301.0;

pub type Signs = (i8, i8, i8);
pub type Coords = (i32, i32, i32);

/// True for the six cardinal directions (one non-zero axis).
pub fn is_cardinal(s: Signs) -> bool {
    (s.0 != 0) as u8 + (s.1 != 0) as u8 + (s.2 != 0) as u8 == 1
}

/// The world a tunnel of direction `s` on world `c` opens: one step along its axis.
/// Only meaningful for cardinal directions.
pub fn neighbor_coords(c: Coords, s: Signs) -> Coords {
    (c.0 + s.0 as i32, c.1 + s.1 as i32, c.2 + s.2 as i32)
}

/// The opposite direction: the tunnel on the neighbor world that links back.
pub fn opposite(s: Signs) -> Signs {
    (-s.0, -s.1, -s.2)
}

/// The surface point a player stands on to use the tunnel of direction `s`.
pub fn travel_anchor(s: Signs) -> V3 {
    geom::scale(geom::signs_unit(s), PLAYER_RADIUS)
}

/// Whether `player` is close enough to the tunnel of direction `s` to use it.
pub fn in_travel_range(player: V3, s: Signs) -> bool {
    geom::length(geom::sub(player, travel_anchor(s))) <= TRAVEL_RANGE
}

/// Where a traveller arriving through the tunnel of direction `s` appears: the point under
/// the tunnel, moved `ARRIVAL_OFFSET` along the surface in a fixed tangent direction, at
/// player radius. Returns the position and the rotation (x, y, z, w) that faces away from the
/// tunnel with the surface normal as up.
pub fn arrival_pose(s: Signs) -> (V3, [f32; 4]) {
    let n = geom::signs_unit(s);
    let (t, _) = geom::tangent_basis(n);
    let p = geom::travel(geom::scale(n, PLAYER_RADIUS), t, ARRIVAL_OFFSET);
    let up = geom::normalize(p);
    // Forward: the tangent at p pointing away from n.
    let away = geom::sub(up, geom::scale(n, 1.0));
    let fwd = geom::normalize(geom::sub(away, geom::scale(up, geom::dot(away, up))));
    (p, look_rotation(fwd, up))
}

/// Quaternion (x, y, z, w) whose +Z is `forward` and +Y is `up` (orthonormalized).
pub fn look_rotation(forward: V3, up: V3) -> [f32; 4] {
    let f = geom::normalize(forward);
    let r = geom::normalize(geom::cross(up, f));
    let u = geom::cross(f, r);
    // Rotation matrix columns: r (x), u (y), f (z).
    let (m00, m01, m02) = (r[0], u[0], f[0]);
    let (m10, m11, m12) = (r[1], u[1], f[1]);
    let (m20, m21, m22) = (r[2], u[2], f[2]);
    let trace = m00 + m11 + m22;
    let q = if trace > 0.0 {
        let s = (trace + 1.0).sqrt() * 2.0;
        [(m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25 * s]
    } else if m00 > m11 && m00 > m22 {
        let s = (1.0 + m00 - m11 - m22).sqrt() * 2.0;
        [0.25 * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s]
    } else if m11 > m22 {
        let s = (1.0 + m11 - m00 - m22).sqrt() * 2.0;
        [(m01 + m10) / s, 0.25 * s, (m12 + m21) / s, (m02 - m20) / s]
    } else {
        let s = (1.0 + m22 - m00 - m11).sqrt() * 2.0;
        [(m02 + m20) / s, (m12 + m21) / s, 0.25 * s, (m10 - m01) / s]
    };
    let len = (q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]).sqrt();
    [q[0] / len, q[1] / len, q[2] / len, q[3] / len]
}

#[cfg(test)]
mod tests {
    use super::*;

    const CARDINALS: [Signs; 6] = [(0, 1, 0), (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)];

    #[test]
    fn neighbor_and_opposite_for_cardinals() {
        assert_eq!(neighbor_coords((0, 0, 0), (0, 1, 0)), (0, 1, 0));
        assert_eq!(neighbor_coords((0, 0, 0), (-1, 0, 0)), (-1, 0, 0));
        assert_eq!(neighbor_coords((0, 0, 0), (0, 0, -1)), (0, 0, -1));
        assert_eq!(neighbor_coords((2, -1, 3), (1, 0, 0)), (3, -1, 3));
        for s in CARDINALS {
            assert!(is_cardinal(s));
            let o = opposite(s);
            assert_eq!(opposite(o), s);
            // Going out and back through the opposite tunnel returns home.
            let c = (5, -2, 7);
            assert_eq!(neighbor_coords(neighbor_coords(c, s), o), c);
        }
        assert!(!is_cardinal((1, 1, 0)));
        assert!(!is_cardinal((1, 1, 1)));
    }

    #[test]
    fn travel_range_boundary() {
        let s = (0, 1, 0);
        let a = travel_anchor(s);
        assert!((geom::length(a) - PLAYER_RADIUS).abs() < 1e-3);
        assert!(in_travel_range(a, s));
        // 10 units away along the surface tangent: in range (just), and just beyond: out.
        assert!(in_travel_range([9.99, a[1], 0.0], s));
        assert!(!in_travel_range([10.05, a[1], 0.0], s));
    }

    #[test]
    fn arrival_is_six_from_the_anchor_at_player_radius() {
        for s in CARDINALS {
            let (p, q) = arrival_pose(s);
            assert!((geom::length(p) - PLAYER_RADIUS).abs() < 1e-2, "{s:?} radius");
            let d = geom::length(geom::sub(p, travel_anchor(s)));
            assert!((d - ARRIVAL_OFFSET).abs() < 0.05, "{s:?} distance {d}");
            assert!(d <= TRAVEL_RANGE);
            let len = (q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]).sqrt();
            assert!((len - 1.0).abs() < 1e-4);
        }
    }
}

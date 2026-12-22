//! Sphere geometry for sources: great-circle interpolation, arc length, emission
//! directions and the 26-direction lattice. Pure: vectors are `[f32; 3]`, no SpacetimeDB
//! types, so `cargo test` runs these on the host.

use crate::wave;

pub type V3 = [f32; 3];

pub fn add(a: V3, b: V3) -> V3 { [a[0] + b[0], a[1] + b[1], a[2] + b[2]] }
pub fn sub(a: V3, b: V3) -> V3 { [a[0] - b[0], a[1] - b[1], a[2] - b[2]] }
pub fn scale(a: V3, k: f32) -> V3 { [a[0] * k, a[1] * k, a[2] * k] }
pub fn dot(a: V3, b: V3) -> f32 { a[0] * b[0] + a[1] * b[1] + a[2] * b[2] }
pub fn cross(a: V3, b: V3) -> V3 {
    [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]
}
pub fn length(a: V3) -> f32 { dot(a, a).sqrt() }
pub fn normalize(a: V3) -> V3 {
    let l = length(a);
    if l > 0.0 { scale(a, 1.0 / l) } else { a }
}

/// Angle between two vectors, in radians.
pub fn angle_between(a: V3, b: V3) -> f32 {
    let (na, nb) = (normalize(a), normalize(b));
    // atan2 of |cross| and dot is accurate for small and large angles.
    length(cross(na, nb)).atan2(dot(na, nb))
}

/// Great-circle arc length between the directions of `a` and `b` on a sphere of `radius`.
pub fn arc_length(a: V3, b: V3, radius: f32) -> f32 {
    radius * angle_between(a, b)
}

/// Live position within a state, at fraction `s` of its duration (clamped to [0, 1]):
/// the direction is spherically interpolated between the endpoints' directions, and the
/// radius linearly between their radii. Moving keeps radius 300 throughout; Rising keeps
/// the direction and goes 300 → 301. Server, bots and client use this same formula.
pub fn state_position(from: V3, to: V3, s: f32) -> V3 {
    let s = s.clamp(0.0, 1.0);
    let (ra, rb) = (length(from), length(to));
    let (ua, ub) = (normalize(from), normalize(to));
    let omega = angle_between(ua, ub);
    let dir = if omega < 1e-6 {
        ua
    } else {
        let so = omega.sin();
        let wa = ((1.0 - s) * omega).sin() / so;
        let wb = (s * omega).sin() / so;
        normalize(add(scale(ua, wa), scale(ub, wb)))
    };
    scale(dir, ra + (rb - ra) * s)
}

/// Live position of a source-like row at `now_us`: `state_position` at the fraction of
/// the state that has elapsed. Times are microseconds since the Unix epoch; `ends_us` is
/// None while resting (then the position is `from`). Used by the source and the mining
/// range check alike.
pub fn live_position(from: V3, to: V3, started_us: i64, ends_us: Option<i64>, now_us: i64) -> V3 {
    let Some(ends_us) = ends_us else { return from };
    let total = (ends_us - started_us) as f64;
    let frac = if total > 0.0 { ((now_us - started_us) as f64 / total) as f32 } else { 1.0 };
    state_position(from, to, frac)
}

/// Rotates `v` around the unit axis `k` by `angle` (Rodrigues).
pub fn rotate_around(v: V3, k: V3, angle: f32) -> V3 {
    let (c, s) = (angle.cos(), angle.sin());
    add(add(scale(v, c), scale(cross(k, v), s)), scale(k, dot(k, v) * (1.0 - c)))
}

/// Tangent basis at unit normal `n` (spec 03 §2.3 step 2).
pub fn tangent_basis(n: V3) -> (V3, V3) {
    let helper = if n[1].abs() < 0.9 { [0.0, 1.0, 0.0] } else { [1.0, 0.0, 0.0] };
    let t1 = normalize(cross(n, helper));
    let t2 = cross(n, t1);
    (t1, t2)
}

/// Travel direction for emission slot `k` (0..8, 45° apart) with angular variance
/// `delta` (radians) around the normal. Unit tangent at `n`.
pub fn emission_direction(n: V3, k: u32, delta: f32) -> V3 {
    let (t1, t2) = tangent_basis(n);
    let theta = k as f32 * core::f32::consts::FRAC_PI_4;
    let d0 = normalize(add(scale(t1, theta.cos()), scale(t2, theta.sin())));
    normalize(rotate_around(d0, n, delta))
}

/// Point reached by travelling `arc` units of great-circle arc from `p0` in the tangent
/// direction `d`, at the radius of `p0`.
pub fn travel(p0: V3, d: V3, arc: f32) -> V3 {
    let r = length(p0);
    let n = normalize(p0);
    let axis = normalize(cross(n, d));
    scale(normalize(rotate_around(n, axis, arc / r)), r)
}

/// The 26 lattice directions as axis signs (x, y, z), in spec §1.4 order.
pub const LATTICE: [(i8, i8, i8); 26] = [
    (0, 1, 0), (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1),
    (1, 1, 0), (-1, 1, 0), (1, -1, 0), (-1, -1, 0),
    (0, 1, 1), (0, 1, -1), (0, -1, 1), (0, -1, -1),
    (1, 0, 1), (1, 0, -1), (-1, 0, 1), (-1, 0, -1),
    (1, 1, 1), (1, 1, -1), (-1, 1, 1), (-1, 1, -1),
    (1, -1, 1), (1, -1, -1), (-1, -1, 1), (-1, -1, -1),
];

pub fn signs_unit(s: (i8, i8, i8)) -> V3 {
    normalize([s.0 as f32, s.1 as f32, s.2 as f32])
}

/// The lattice direction with the largest dot product with `v` (ties keep the earlier).
pub fn closest_lattice(v: V3) -> (i8, i8, i8) {
    let v = normalize(v);
    let mut best = LATTICE[0];
    let mut best_dot = f32::NEG_INFINITY;
    for s in LATTICE {
        let d = dot(v, signs_unit(s));
        if d > best_dot {
            best_dot = d;
            best = s;
        }
    }
    best
}

/// Frequency of a lattice direction: cardinal Y Green, X Red, Z Blue; edge XY Yellow,
/// YZ Cyan, XZ Magenta. Vertices have no frequency of their own yet and fall back to Red
/// (as in the old server); no emission reaches a vertex.
pub fn direction_frequency(s: (i8, i8, i8)) -> f32 {
    match (s.0 != 0, s.1 != 0, s.2 != 0) {
        (false, true, false) => wave::FREQ_GREEN,
        (true, false, false) => wave::FREQ_RED,
        (false, false, true) => wave::FREQ_BLUE,
        (true, true, false) => wave::FREQ_YELLOW,
        (false, true, true) => wave::FREQ_CYAN,
        (true, false, true) => wave::FREQ_MAGENTA,
        _ => wave::FREQ_RED,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wave::{emission_composition, same_mode, FREQ_BLUE, FREQ_CYAN, FREQ_GREEN, FREQ_MAGENTA, FREQ_RED, FREQ_YELLOW};

    fn close(a: V3, b: V3, eps: f32) -> bool {
        (0..3).all(|i| (a[i] - b[i]).abs() < eps)
    }

    #[test]
    fn interpolation_endpoints_and_radius() {
        let from = [0.0, 300.0, 0.0];
        let to = travel(from, [1.0, 0.0, 0.0], 25.0);
        assert!(close(state_position(from, to, 0.0), from, 1e-3));
        assert!(close(state_position(from, to, 1.0), to, 1e-3));
        assert!(close(state_position(from, to, -1.0), from, 1e-3), "clamped below");
        assert!(close(state_position(from, to, 2.0), to, 1e-3), "clamped above");
        for i in 0..=10 {
            let p = state_position(from, to, i as f32 / 10.0);
            assert!((length(p) - 300.0).abs() < 1e-3, "stays on the 300 sphere");
        }
        // Rising: same direction, radius 300 -> 301.
        let up = scale(normalize(to), 301.0);
        let mid = state_position(to, up, 0.5);
        assert!((length(mid) - 300.5).abs() < 1e-3);
        assert!(close(normalize(mid), normalize(to), 1e-5));
    }

    #[test]
    fn arc_length_matches_travel() {
        let p0 = [0.0, 0.0, 300.0];
        for d in [20.0f32, 25.0, 30.0] {
            let q = travel(p0, [0.0, 1.0, 0.0], d);
            assert!((arc_length(p0, q, 300.0) - d).abs() < 1e-3, "arc {d}");
            assert!((length(q) - 300.0).abs() < 1e-3);
        }
        assert!((arc_length([300.0, 0.0, 0.0], [0.0, 300.0, 0.0], 300.0) - 300.0 * core::f32::consts::FRAC_PI_2).abs() < 1e-2);
    }

    #[test]
    fn emission_directions_are_tangent_and_45_degrees_apart() {
        for s in &LATTICE[..6] {
            let n = signs_unit(*s);
            for k in 0..8 {
                let d = emission_direction(n, k, 0.0);
                assert!(dot(d, n).abs() < 1e-5, "tangent");
                assert!((length(d) - 1.0).abs() < 1e-5);
                let d_next = emission_direction(n, (k + 1) % 8, 0.0);
                assert!((angle_between(d, d_next) - core::f32::consts::FRAC_PI_4).abs() < 1e-4);
            }
        }
    }

    /// Spec 03 §2.3 step 6: per circuit, the 8 directions give 4 cardinal and 4 edge
    /// secondary colors, never a vertex, and never the primary color.
    #[test]
    fn emission_secondary_colors_per_circuit() {
        let cases = [
            ((0, 1, 0), FREQ_GREEN, [FREQ_RED, FREQ_BLUE, FREQ_MAGENTA]),
            ((0, -1, 0), FREQ_GREEN, [FREQ_RED, FREQ_BLUE, FREQ_MAGENTA]),
            ((1, 0, 0), FREQ_RED, [FREQ_GREEN, FREQ_BLUE, FREQ_CYAN]),
            ((-1, 0, 0), FREQ_RED, [FREQ_GREEN, FREQ_BLUE, FREQ_CYAN]),
            ((0, 0, 1), FREQ_BLUE, [FREQ_GREEN, FREQ_RED, FREQ_YELLOW]),
            ((0, 0, -1), FREQ_BLUE, [FREQ_GREEN, FREQ_RED, FREQ_YELLOW]),
        ];
        for (signs, primary, allowed) in cases {
            assert_eq!(direction_frequency(signs), primary);
            let n = signs_unit(signs);
            let mut edge_secondaries = 0;
            for k in 0..8 {
                for delta in [-0.196f32, 0.0, 0.195] {
                    let d = emission_direction(n, k, delta);
                    let lat = closest_lattice(d);
                    let axes = (lat.0 != 0) as u8 + (lat.1 != 0) as u8 + (lat.2 != 0) as u8;
                    assert!(axes <= 2, "never a vertex");
                    let sec = direction_frequency(lat);
                    assert!(allowed.iter().any(|a| same_mode(*a, sec)), "{signs:?} k={k} got {sec}");
                    assert!(!same_mode(sec, primary));
                    if delta == 0.0 && axes == 2 { edge_secondaries += 1; }
                    // The composition is 80/20 primary/secondary with 2 samples.
                    let c = emission_composition(primary, sec, 100);
                    assert_eq!(c.len(), 2);
                    let p = c.iter().find(|x| same_mode(x.frequency, primary)).unwrap();
                    assert_eq!(p.count, 80);
                }
            }
            assert_eq!(edge_secondaries, 4, "4 of 8 slots point at edges");
        }
    }
}

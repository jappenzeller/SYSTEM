//! Slice 4: transfer rules. Pure: no SpacetimeDB types, so `cargo test` runs these on the
//! host. The tables and reducers that use them are in `transfers`.
//!
//! - `neighbors`, `shortest_path`: the distribution-sphere graph (spheres within
//!   `NEIGHBOR_DISTANCE` are linked), built per transfer from the world's spire positions.
//! - `arrival_offsets_ms`: when each waypoint is reached, at `TRANSFER_SPEED`.
//! - `charge_for`, `apply_charge`: tunnel charging by matching packets only.
//! - `subtract`, `count_of`, `fits_capacity`: covering a send from the inventory and the
//!   device capacity with reservations.

use crate::geom::{self, V3};
use crate::wave::{self, Sample};

// ---- Constants (placeholders until the dynamics analysis; keep them here) -------------

/// Tunnel charge added per matching packet that reaches the tunnel's sphere.
pub const CHARGE_PER_PACKET: f32 = 0.2;
/// Tunnel charge cap (same value as `consts::TUNNEL_CHARGE_MAX`).
pub const CHARGE_MAX: f32 = 100.0;
/// Transfer packets travel at this many units per second along straight legs.
pub const TRANSFER_SPEED: f32 = 5.0;
/// Spheres closer than this (straight line) are linked. At radius 310 it gives
/// cardinal 4, edge 4 and vertex 3 neighbors.
pub const NEIGHBOR_DISTANCE: f32 = 250.0;
/// Optional wait at each sphere before the next leg.
pub const SPHERE_DWELL_MS: u64 = 0;
/// A storage device holds at most this many packets per color (landed + reserved).
pub const DEVICE_CAPACITY_PER_COLOR: u32 = 1000;

// ---- Graph and routing ----------------------------------------------------------------

/// Neighbor lists by index into `spheres`.
pub fn neighbors(spheres: &[V3]) -> Vec<Vec<usize>> {
    (0..spheres.len())
        .map(|i| {
            (0..spheres.len())
                .filter(|&j| j != i && geom::length(geom::sub(spheres[i], spheres[j])) < NEIGHBOR_DISTANCE)
                .collect()
        })
        .collect()
}

/// Index of the sphere nearest to `p` (ties keep the earlier). `None` if `spheres` is empty.
pub fn nearest(spheres: &[V3], p: V3) -> Option<usize> {
    let mut best: Option<(usize, f32)> = None;
    for (i, s) in spheres.iter().enumerate() {
        let d = geom::length(geom::sub(*s, p));
        if best.is_none_or(|(_, bd)| d < bd) {
            best = Some((i, d));
        }
    }
    best.map(|(i, _)| i)
}

/// Shortest path from `from` to `to` (indices), by straight-line leg length over the
/// neighbor graph (Dijkstra; 26 nodes). Includes both ends; `[from]` if they are equal.
/// `None` if unreachable.
pub fn shortest_path(spheres: &[V3], from: usize, to: usize) -> Option<Vec<usize>> {
    let n = spheres.len();
    if from >= n || to >= n {
        return None;
    }
    let adj = neighbors(spheres);
    let mut dist = vec![f32::INFINITY; n];
    let mut prev: Vec<Option<usize>> = vec![None; n];
    let mut done = vec![false; n];
    dist[from] = 0.0;
    loop {
        let mut u = None;
        for i in 0..n {
            if !done[i] && dist[i].is_finite() && u.is_none_or(|b: usize| dist[i] < dist[b]) {
                u = Some(i);
            }
        }
        let Some(u) = u else { break };
        if u == to {
            break;
        }
        done[u] = true;
        for &v in &adj[u] {
            let d = dist[u] + geom::length(geom::sub(spheres[u], spheres[v]));
            if d < dist[v] {
                dist[v] = d;
                prev[v] = Some(u);
            }
        }
    }
    if !dist[to].is_finite() {
        return None;
    }
    let mut path = vec![to];
    let mut cur = to;
    while let Some(p) = prev[cur] {
        path.push(p);
        cur = p;
    }
    path.reverse();
    Some(path)
}

/// Time offset (ms from the start) at which each waypoint is reached: the first is 0;
/// legs are straight lines at `TRANSFER_SPEED`; after each intermediate waypoint (a
/// sphere) the packet waits `dwell_ms`.
pub fn arrival_offsets_ms(waypoints: &[V3], dwell_ms: u64) -> Vec<u64> {
    let mut out = Vec::with_capacity(waypoints.len());
    let mut t = 0u64;
    for (i, w) in waypoints.iter().enumerate() {
        if i > 0 {
            if i > 1 {
                t += dwell_ms;
            }
            let d = geom::length(geom::sub(*w, waypoints[i - 1]));
            t += (d / TRANSFER_SPEED * 1000.0).round() as u64;
        }
        out.push(t);
    }
    out
}

// ---- Charging -------------------------------------------------------------------------

/// Charge a composition adds to a tunnel of `tunnel_freq` (`None` = white: no charge):
/// `CHARGE_PER_PACKET` per packet whose frequency is the same mode as the tunnel's.
pub fn charge_for(composition: &[Sample], tunnel_freq: Option<f32>) -> f32 {
    let Some(tf) = tunnel_freq else { return 0.0 };
    let n: u32 = composition.iter().filter(|s| wave::same_mode(s.frequency, tf)).map(|s| s.count).sum();
    n as f32 * CHARGE_PER_PACKET
}

/// New charge after adding `add`, capped at `CHARGE_MAX`.
pub fn apply_charge(current: f32, add: f32) -> f32 {
    (current + add).min(CHARGE_MAX)
}

// ---- Compositions and capacity --------------------------------------------------------

/// Packets of the same mode as `f` in `samples`.
pub fn count_of(samples: &[Sample], f: f32) -> u32 {
    samples.iter().filter(|s| wave::same_mode(s.frequency, f)).map(|s| s.count).sum()
}

/// `from` minus `take`, normalized. Every sample of `take` must be covered by a same-mode
/// sample of `from` with enough count; otherwise `Err` names the first one that isn't.
pub fn subtract(from: &[Sample], take: &[Sample]) -> Result<Vec<Sample>, String> {
    let mut out = wave::normalize(from);
    for t in wave::normalize(take) {
        let have = count_of(&out, t.frequency);
        if have < t.count {
            let name = wave::base_name(t.frequency).map(str::to_string).unwrap_or_else(|| format!("f={:.3}", t.frequency));
            return Err(format!("not enough {name}: have {have}, need {}", t.count));
        }
        let s = out.iter_mut().find(|s| wave::same_mode(s.frequency, t.frequency)).expect("covered above");
        s.count -= t.count;
    }
    Ok(wave::normalize(&out))
}

/// Whether every color of `send` stays within `DEVICE_CAPACITY_PER_COLOR` counting the
/// device's landed and reserved packets. `Err` names the first color that would not.
pub fn fits_capacity(landed: &[Sample], reserved: &[Sample], send: &[Sample]) -> Result<(), String> {
    for s in wave::normalize(send) {
        let after = count_of(landed, s.frequency) + count_of(reserved, s.frequency) + s.count;
        if after > DEVICE_CAPACITY_PER_COLOR {
            let name = wave::base_name(s.frequency).map(str::to_string).unwrap_or_else(|| format!("f={:.3}", s.frequency));
            return Err(format!(
                "storage would hold {after} {name} (landed + reserved + sent), over {DEVICE_CAPACITY_PER_COLOR}"
            ));
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::geom::{LATTICE, signs_unit};
    use crate::wave::{FREQ_BLUE, FREQ_CYAN, FREQ_GREEN, FREQ_MAGENTA, FREQ_RED, FREQ_YELLOW};

    const R: f32 = 310.0;

    fn s(f: f32, c: u32) -> Sample {
        Sample { frequency: f, amplitude: 1.0, phase: 0.0, count: c }
    }

    fn spheres() -> Vec<V3> {
        LATTICE.iter().map(|&d| geom::scale(signs_unit(d), R)).collect()
    }

    fn idx(d: (i8, i8, i8)) -> usize {
        LATTICE.iter().position(|&x| x == d).unwrap()
    }

    fn nonzero(d: (i8, i8, i8)) -> usize {
        (d.0 != 0) as usize + (d.1 != 0) as usize + (d.2 != 0) as usize
    }

    #[test]
    fn neighbor_degrees_at_310() {
        let sp = spheres();
        let adj = neighbors(&sp);
        for (i, d) in LATTICE.iter().enumerate() {
            let want = match nonzero(*d) {
                1 => 4,
                2 => 4,
                _ => 3,
            };
            assert_eq!(adj[i].len(), want, "degree of {d:?}");
        }
        // Symmetric.
        for i in 0..sp.len() {
            for &j in &adj[i] {
                assert!(adj[j].contains(&i));
            }
        }
        // Cardinals link only to edges; vertices only to edges.
        for (i, d) in LATTICE.iter().enumerate() {
            if nonzero(*d) != 2 {
                assert!(adj[i].iter().all(|&j| nonzero(LATTICE[j]) == 2), "{d:?}");
            }
        }
    }

    #[test]
    fn path_same_sphere() {
        let sp = spheres();
        let n = idx((0, 1, 0));
        assert_eq!(shortest_path(&sp, n, n), Some(vec![n]));
    }

    #[test]
    fn path_to_neighbor() {
        let sp = spheres();
        let (n, ne) = (idx((0, 1, 0)), idx((1, 1, 0)));
        assert_eq!(shortest_path(&sp, n, ne), Some(vec![n, ne]));
    }

    #[test]
    fn path_north_to_east_goes_through_the_edge() {
        let sp = spheres();
        let (n, ne, e) = (idx((0, 1, 0)), idx((1, 1, 0)), idx((1, 0, 0)));
        assert_eq!(shortest_path(&sp, n, e), Some(vec![n, ne, e]));
    }

    #[test]
    fn path_across_the_sphere() {
        let sp = spheres();
        let (n, s_) = (idx((0, 1, 0)), idx((0, -1, 0)));
        let p = shortest_path(&sp, n, s_).unwrap();
        // North → edge → cardinal on the equator → edge → South: 5 spheres.
        assert_eq!(p.len(), 5, "{:?}", p.iter().map(|&i| LATTICE[i]).collect::<Vec<_>>());
        assert_eq!(p[0], n);
        assert_eq!(*p.last().unwrap(), s_);
        let adj = neighbors(&sp);
        for w in p.windows(2) {
            assert!(adj[w[0]].contains(&w[1]));
        }
    }

    #[test]
    fn nearest_sphere() {
        let sp = spheres();
        assert_eq!(nearest(&sp, [3.0, 301.0, -2.0]), Some(idx((0, 1, 0))));
        assert_eq!(nearest(&[], [0.0, 0.0, 0.0]), None);
    }

    #[test]
    fn leg_times_at_5_per_second() {
        let w = [[0.0, 0.0, 0.0], [10.0, 0.0, 0.0], [10.0, 25.0, 0.0]];
        assert_eq!(arrival_offsets_ms(&w, 0), vec![0, 2000, 7000]);
        // Dwell after the intermediate waypoint only.
        assert_eq!(arrival_offsets_ms(&w, 500), vec![0, 2000, 7500]);
        assert_eq!(arrival_offsets_ms(&[[1.0, 2.0, 3.0]], 0), vec![0]);
    }

    #[test]
    fn charge_matching_only() {
        let c = vec![s(FREQ_GREEN, 300), s(FREQ_RED, 20)];
        assert!((charge_for(&c, Some(FREQ_GREEN)) - 60.0).abs() < 1e-4);
        assert!((charge_for(&c, Some(FREQ_RED)) - 4.0).abs() < 1e-4);
        for f in [FREQ_BLUE, FREQ_YELLOW, FREQ_CYAN, FREQ_MAGENTA] {
            assert_eq!(charge_for(&c, Some(f)), 0.0);
        }
        // White tunnel: no charge.
        assert_eq!(charge_for(&c, None), 0.0);
        // Within tolerance matches; outside doesn't.
        assert!(charge_for(&[s(FREQ_GREEN + 0.005, 5)], Some(FREQ_GREEN)) > 0.0);
        assert_eq!(charge_for(&[s(FREQ_GREEN + 0.02, 5)], Some(FREQ_GREEN)), 0.0);
    }

    #[test]
    fn charge_caps_at_100() {
        assert_eq!(apply_charge(90.0, 60.0), 100.0);
        assert!((apply_charge(0.0, 60.0) - 60.0).abs() < 1e-4);
        assert_eq!(apply_charge(100.0, 0.0), 100.0);
    }

    #[test]
    fn subtract_covers_or_fails() {
        let inv = vec![s(FREQ_GREEN, 300), s(FREQ_RED, 5)];
        assert_eq!(subtract(&inv, &[s(FREQ_GREEN, 300)]).unwrap(), vec![s(FREQ_RED, 5)]);
        assert_eq!(subtract(&inv, &inv).unwrap(), vec![]);
        assert!(subtract(&inv, &[s(FREQ_GREEN, 301)]).is_err());
        assert!(subtract(&inv, &[s(FREQ_BLUE, 1)]).is_err());
    }

    #[test]
    fn device_capacity_counts_landed_reserved_and_new() {
        let landed = vec![s(FREQ_GREEN, 600)];
        let reserved = vec![s(FREQ_GREEN, 300)];
        assert!(fits_capacity(&landed, &reserved, &[s(FREQ_GREEN, 100)]).is_ok());
        assert!(fits_capacity(&landed, &reserved, &[s(FREQ_GREEN, 101)]).is_err());
        // Other colors are counted separately.
        assert!(fits_capacity(&landed, &reserved, &[s(FREQ_RED, 1000)]).is_ok());
        assert!(fits_capacity(&[], &[], &[s(FREQ_RED, 1001)]).is_err());
    }
}

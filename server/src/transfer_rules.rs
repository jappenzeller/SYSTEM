//! Slice 4: transfer rules. Pure: no SpacetimeDB types, so `cargo test` runs these on the
//! host. The tables and reducers that use them are in `transfers`.
//!
//! - `neighbors`, `shortest_path`: the distribution-sphere graph of one world (spheres within
//!   `NEIGHBOR_DISTANCE` are linked).
//! - `route`: the cross-world graph (slice 5): nodes are (world, sphere); spheres of one world
//!   within `NEIGHBOR_DISTANCE` are linked by leg time, linked Active tunnels by
//!   `TUNNEL_CROSSING_MS`. Built per transfer from the spire and tunnel rows.
//! - `arrival_offsets_ms`: when each waypoint is reached.
//! - `network_fee`: the one absorption rule (slice 5). Every sphere a transfer reaches, and
//!   every direct charge, takes its tunnel's matching packets through it.
//! - `subtract`, `count_of`, `fits_capacity`: covering a send from the inventory and the
//!   device capacity with reservations.

use crate::geom::{self, V3};
use crate::wave::{self, Sample};

// ---- Constants (placeholders until the dynamics analysis; keep them here) -------------

/// Packets a tunnel absorbs per charge point: 500 fill an empty tunnel.
pub const FEE_PACKETS_PER_POINT: u32 = 5;
/// Tunnel charge cap (same value as `consts::TUNNEL_CHARGE_MAX`).
pub const CHARGE_MAX: f32 = 100.0;
/// Transfer packets travel at this many units per second along straight legs.
pub const TRANSFER_SPEED: f32 = 5.0;
/// Spheres closer than this (straight line) are linked. At radius 310 it gives
/// cardinal 4, edge 4 and vertex 3 neighbors.
pub const NEIGHBOR_DISTANCE: f32 = 250.0;
/// Optional wait at each sphere before the next leg.
pub const SPHERE_DWELL_MS: u64 = 0;
/// Time for a transfer to cross a linked tunnel pair to the other world.
pub const TUNNEL_CROSSING_MS: u64 = 5_000;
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

/// Time offset (ms from the start) at which each waypoint is reached. Waypoints carry their
/// world: a leg between two waypoints on the same world is a straight line at
/// `TRANSFER_SPEED`; a leg between worlds (a tunnel crossing) takes `TUNNEL_CROSSING_MS`.
/// After each intermediate waypoint the packet waits `dwell_ms`. The first offset is 0.
pub fn arrival_offsets_ms(waypoints: &[(u32, V3)], dwell_ms: u64) -> Vec<u64> {
    let mut out = Vec::with_capacity(waypoints.len());
    let mut t = 0u64;
    for (i, (w, p)) in waypoints.iter().enumerate() {
        if i > 0 {
            if i > 1 {
                t += dwell_ms;
            }
            let (pw, pp) = waypoints[i - 1];
            t += if pw == *w {
                (geom::length(geom::sub(*p, pp)) / TRANSFER_SPEED * 1000.0).round() as u64
            } else {
                TUNNEL_CROSSING_MS
            };
        }
        out.push(t);
    }
    out
}

/// A sphere in the cross-world graph.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Node {
    pub world: u32,
    pub pos: V3,
}

/// Shortest path (by time, ms) from node `from` to node `to`. Edges: nodes on the same world
/// closer than `NEIGHBOR_DISTANCE` (cost: leg time at `TRANSFER_SPEED`), and each `links`
/// pair (a linked Active tunnel pair; cost `TUNNEL_CROSSING_MS`, both ways). Includes both
/// ends; `[from]` if equal. `None` if unreachable (e.g. no Active tunnel to that world).
pub fn route(nodes: &[Node], links: &[(usize, usize)], from: usize, to: usize) -> Option<Vec<usize>> {
    let n = nodes.len();
    if from >= n || to >= n {
        return None;
    }
    let mut adj: Vec<Vec<(usize, f64)>> = vec![Vec::new(); n];
    for i in 0..n {
        for j in (i + 1)..n {
            if nodes[i].world == nodes[j].world {
                let d = geom::length(geom::sub(nodes[i].pos, nodes[j].pos));
                if d < NEIGHBOR_DISTANCE {
                    let ms = (d / TRANSFER_SPEED * 1000.0) as f64;
                    adj[i].push((j, ms));
                    adj[j].push((i, ms));
                }
            }
        }
    }
    for &(a, b) in links {
        if a < n && b < n {
            adj[a].push((b, TUNNEL_CROSSING_MS as f64));
            adj[b].push((a, TUNNEL_CROSSING_MS as f64));
        }
    }
    let mut dist = vec![f64::INFINITY; n];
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
        for &(v, c) in &adj[u] {
            if dist[u] + c < dist[v] {
                dist[v] = dist[u] + c;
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

// ---- The network fee ------------------------------------------------------------------

/// Result of `network_fee`.
#[derive(Clone, Debug, PartialEq)]
pub struct Fee {
    /// Packets the tunnel takes (normalized; empty if none).
    pub absorbed: Vec<Sample>,
    /// What continues (normalized; empty means the transfer is used up).
    pub remaining: Vec<Sample>,
    /// The tunnel's charge afterwards (capped at `CHARGE_MAX`).
    pub new_charge: f32,
}

/// The one absorption rule. A tunnel of color `tunnel_freq` (`None` = white: matches
/// nothing) at `charge` takes the matching packets it still needs: need =
/// (100 − charge) × `FEE_PACKETS_PER_POINT`, absorbed = min(matching, need), new charge =
/// charge + absorbed / `FEE_PACKETS_PER_POINT`, capped at 100 (exactly 100 when the need is
/// met). Matching is `same_mode` only. A full tunnel absorbs nothing.
///
/// This is the tax on automatic network transport (and the price of direct charging); the
/// rule is expected to change, so it lives only here.
pub fn network_fee(composition: &[Sample], tunnel_freq: Option<f32>, charge: f32) -> Fee {
    let mut remaining = wave::normalize(composition);
    let unchanged = |remaining: Vec<Sample>| Fee { absorbed: Vec::new(), remaining, new_charge: charge.min(CHARGE_MAX) };
    let Some(tf) = tunnel_freq else { return unchanged(remaining) };
    if charge >= CHARGE_MAX {
        return unchanged(remaining);
    }
    // Round the need up from tiny float error (e.g. 95.6 × 5 = 477.99997).
    let need = (((CHARGE_MAX - charge) * FEE_PACKETS_PER_POINT as f32) + 1e-3).floor().max(0.0) as u32;
    let mut left = need;
    let mut absorbed: Vec<Sample> = Vec::new();
    for s in remaining.iter_mut() {
        if left == 0 {
            break;
        }
        if !wave::same_mode(s.frequency, tf) {
            continue;
        }
        let take = s.count.min(left);
        if take > 0 {
            absorbed.push(Sample { count: take, ..*s });
            s.count -= take;
            left -= take;
        }
    }
    let n = need - left;
    let new_charge = if n == 0 {
        charge
    } else if n >= need {
        CHARGE_MAX
    } else {
        (charge + n as f32 / FEE_PACKETS_PER_POINT as f32).min(CHARGE_MAX)
    };
    Fee { absorbed: wave::normalize(&absorbed), remaining: wave::normalize(&remaining), new_charge }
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

    fn w(p: V3) -> (u32, V3) {
        (1, p)
    }

    #[test]
    fn leg_times_at_5_per_second() {
        let wp = [w([0.0, 0.0, 0.0]), w([10.0, 0.0, 0.0]), w([10.0, 25.0, 0.0])];
        assert_eq!(arrival_offsets_ms(&wp, 0), vec![0, 2000, 7000]);
        // Dwell after the intermediate waypoint only.
        assert_eq!(arrival_offsets_ms(&wp, 500), vec![0, 2000, 7500]);
        assert_eq!(arrival_offsets_ms(&[w([1.0, 2.0, 3.0])], 0), vec![0]);
    }

    #[test]
    fn crossing_leg_takes_the_crossing_time() {
        let wp = [(1, [0.0, 300.0, 0.0]), (1, [0.0, 310.0, 0.0]), (2, [0.0, -310.0, 0.0]), (2, [0.0, -300.0, 5.0])];
        let t = arrival_offsets_ms(&wp, 0);
        assert_eq!(t[1], 2000);
        assert_eq!(t[2], 2000 + TUNNEL_CROSSING_MS);
        assert_eq!(t[3], 2000 + TUNNEL_CROSSING_MS + 2236);
    }

    fn two_worlds() -> (Vec<Node>, usize, usize) {
        // World 1 and world 2, each with all 26 spheres; world 1's North (+Y) is linked to
        // world 2's South (-Y).
        let sp = spheres();
        let mut nodes: Vec<Node> = sp.iter().map(|&p| Node { world: 1, pos: p }).collect();
        nodes.extend(sp.iter().map(|&p| Node { world: 2, pos: p }));
        let north1 = idx((0, 1, 0));
        let south2 = 26 + idx((0, -1, 0));
        (nodes, north1, south2)
    }

    #[test]
    fn cross_world_path_uses_the_link() {
        let (nodes, north1, south2) = two_worlds();
        let links = [(north1, south2)];
        // From world 1's East to world 2's NorthEast... via North(1) → South(2).
        let east1 = idx((1, 0, 0));
        let east2 = 26 + idx((1, 0, 0));
        let p = route(&nodes, &links, east1, east2).unwrap();
        assert_eq!(p.first(), Some(&east1));
        assert_eq!(p.last(), Some(&east2));
        let cross = p.windows(2).filter(|w| nodes[w[0]].world != nodes[w[1]].world).count();
        assert_eq!(cross, 1);
        let at = p.iter().position(|&i| i == north1).unwrap();
        assert_eq!(p[at + 1], south2);
        // East(1) → NorthEast(1) → North(1) ⇒ South(2) → SouthEast(2) → East(2).
        assert_eq!(p.len(), 6);
        // Same world still uses the plain graph.
        let n = idx((0, 1, 0));
        assert_eq!(route(&nodes, &links, east1, n).unwrap().len(), 3);
    }

    #[test]
    fn cross_world_no_path_without_a_link() {
        let (nodes, _, _) = two_worlds();
        assert_eq!(route(&nodes, &[], idx((1, 0, 0)), 26 + idx((1, 0, 0))), None);
        let n = idx((0, 1, 0));
        assert_eq!(route(&nodes, &[], n, n), Some(vec![n]));
    }

    #[test]
    fn fee_takes_matching_only() {
        let c = vec![s(FREQ_GREEN, 300), s(FREQ_RED, 20)];
        let f = network_fee(&c, Some(FREQ_GREEN), 0.0);
        assert_eq!(f.absorbed, vec![s(FREQ_GREEN, 300)]);
        assert_eq!(f.remaining, vec![s(FREQ_RED, 20)]);
        assert!((f.new_charge - 60.0).abs() < 1e-4);
        for col in [FREQ_BLUE, FREQ_YELLOW, FREQ_CYAN, FREQ_MAGENTA] {
            let f = network_fee(&c, Some(col), 0.0);
            assert!(f.absorbed.is_empty());
            assert_eq!(f.remaining, wave::normalize(&c));
            assert_eq!(f.new_charge, 0.0);
        }
        // Within tolerance matches; outside doesn't.
        assert_eq!(network_fee(&[s(FREQ_GREEN + 0.005, 5)], Some(FREQ_GREEN), 0.0).absorbed.len(), 1);
        assert!(network_fee(&[s(FREQ_GREEN + 0.02, 5)], Some(FREQ_GREEN), 0.0).absorbed.is_empty());
    }

    #[test]
    fn fee_is_limited_by_need_and_caps_at_100() {
        // Charge 90 needs 50 packets.
        let f = network_fee(&[s(FREQ_BLUE, 80)], Some(FREQ_BLUE), 90.0);
        assert_eq!(f.absorbed, vec![s(FREQ_BLUE, 50)]);
        assert_eq!(f.remaining, vec![s(FREQ_BLUE, 30)]);
        assert_eq!(f.new_charge, 100.0);
        // Float charge from 0.2 steps: 4.4 needs 478 (not 477).
        let f = network_fee(&[s(FREQ_GREEN, 900)], Some(FREQ_GREEN), 4.4);
        assert_eq!(wave::total(&f.absorbed), 478);
        assert_eq!(f.new_charge, 100.0);
        // Full tunnel absorbs nothing.
        let f = network_fee(&[s(FREQ_GREEN, 10)], Some(FREQ_GREEN), 100.0);
        assert!(f.absorbed.is_empty());
        assert_eq!(f.new_charge, 100.0);
        // Partial: 16 + 80/5 = 32.
        let f = network_fee(&[s(FREQ_BLUE, 80)], Some(FREQ_BLUE), 16.0);
        assert!((f.new_charge - 32.0).abs() < 1e-4);
    }

    #[test]
    fn fee_white_takes_nothing_and_can_empty_a_transfer() {
        let c = vec![s(FREQ_GREEN, 10)];
        let f = network_fee(&c, None, 0.0);
        assert!(f.absorbed.is_empty());
        assert_eq!(f.remaining, c);
        // A single-color transfer smaller than the need is used up.
        let f = network_fee(&c, Some(FREQ_GREEN), 0.0);
        assert!(f.remaining.is_empty());
        assert_eq!(wave::total(&f.absorbed), 10);
        assert!((f.new_charge - 2.0).abs() < 1e-4);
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

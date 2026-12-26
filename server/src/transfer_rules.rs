//! Slice 4: transfer rules. Pure: no SpacetimeDB types, so `cargo test` runs these on the
//! host. The tables and reducers that use them are in `transfers`.
//!
//! - `neighbors`, `shortest_path`: the distribution-sphere graph of one world (spheres within
//!   `NEIGHBOR_DISTANCE` are linked).
//! - `route`: the cross-world graph (slice 5): nodes are (world, sphere); spheres of one world
//!   within `NEIGHBOR_DISTANCE` are linked, weighted by the arc leg time at node height
//!   (slice 5b, `packet_path::leg_ms`), linked Active tunnels by `TUNNEL_CROSSING_MS`. Built
//!   per transfer from the spire and tunnel rows.
//! - Timing (path shape, pulses, streams) is in `packet_path`.
//! - `network_fee` (M1a): the one fee rule at a node (rate, stochastic quota, harmonics; only
//!   Active links below 100 take it). `direct_charge`: a Charge transfer at its target (growth:
//!   matching only; maintenance: any non-complement at its efficiency).
//! - `subtract`, `count_of`, `fits_capacity`: covering a send from the inventory and the
//!   device capacity with reservations.

use crate::geom::{self, V3};
use crate::packet_path;
use crate::wave::{self, Sample};

pub use crate::packet_path::{TRANSFER_SPEED, TUNNEL_CROSSING_MS};

// ---- Constants (placeholders until the dynamics analysis; keep them here) -------------

/// Packets a tunnel absorbs per charge point: 500 fill an empty tunnel.
pub const FEE_PACKETS_PER_POINT: u32 = 5;
/// Tunnel charge cap (same value as `consts::TUNNEL_CHARGE_MAX`).
pub const CHARGE_MAX: f32 = 100.0;
/// Spheres closer than this (straight line) are linked. At radius 310 it gives
/// cardinal 4, edge 4 and vertex 3 neighbors.
pub const NEIGHBOR_DISTANCE: f32 = 250.0;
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

/// A sphere in the cross-world graph.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Node {
    pub world: u32,
    pub pos: V3,
}

/// Shortest path (by time, ms) from node `from` to node `to`. Edges: nodes on the same world
/// closer than `NEIGHBOR_DISTANCE` (cost: the arc leg time, `packet_path::leg_ms`), and each `links`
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
                    let ms = packet_path::leg_ms(nodes[i].world, nodes[i].pos, nodes[j].world, nodes[j].pos) as f64;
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

/// Result of `network_fee` and `direct_charge`.
#[derive(Clone, Debug, PartialEq)]
pub struct Fee {
    /// Packets the tunnel takes (normalized; empty if none).
    pub absorbed: Vec<Sample>,
    /// What continues (normalized; empty means the transfer is used up).
    pub remaining: Vec<Sample>,
    /// The tunnel's charge afterwards (capped at `CHARGE_MAX`).
    pub new_charge: f32,
}

fn unchanged(remaining: Vec<Sample>, charge: f32) -> Fee {
    Fee { absorbed: Vec::new(), remaining, new_charge: charge.min(CHARGE_MAX) }
}

/// `x` rounded to a whole number stochastically: ⌊x⌋, plus 1 when `draw` (uniform in [0, 1))
/// is below the fraction. The mean is `x`.
pub fn stochastic_round(x: f32, draw: f32) -> u32 {
    let x = x.max(0.0);
    let base = x.floor();
    base as u32 + u32::from(draw < x - base)
}

/// The fee rate at a node: `first` at the route's first node, `later` after it, plus
/// `crossing` when the transfer has just crossed into another world.
pub fn fee_rate(first_node: bool, crossed: bool, first: f32, later: f32, crossing: f32) -> f32 {
    (if first_node { first } else { later }) + if crossed { crossing } else { 0.0 }
}

/// Takes packets for a tunnel, best efficiency first, skipping efficiency 0, until `max`
/// packets are taken or the charge reaches `CHARGE_MAX`. Each packet adds
/// e / `FEE_PACKETS_PER_POINT` points.
fn take_best(composition: &[Sample], tunnel_freq: f32, charge: f32, max: u32, w3: f32) -> Fee {
    let mut remaining = wave::normalize(composition);
    let mut order: Vec<(usize, f32)> = remaining
        .iter()
        .enumerate()
        .map(|(i, s)| (i, wave::efficiency(s.frequency, Some(tunnel_freq), w3)))
        .filter(|(_, e)| *e > 0.0)
        .collect();
    order.sort_by(|a, b| b.1.partial_cmp(&a.1).unwrap_or(std::cmp::Ordering::Equal));
    let per_point = FEE_PACKETS_PER_POINT as f32;
    let mut points = 0.0f32;
    let deficit = (CHARGE_MAX - charge).max(0.0);
    let mut left = max;
    let mut absorbed: Vec<Sample> = Vec::new();
    for (i, e) in order {
        let s = &mut remaining[i];
        let mut take = 0;
        while take < s.count && left > 0 && points < deficit - 1e-4 {
            take += 1;
            left -= 1;
            points += e / per_point;
        }
        if take > 0 {
            absorbed.push(Sample { count: take, ..*s });
            s.count -= take;
        }
    }
    let new_charge = if points >= deficit - 1e-4 && !absorbed.is_empty() { CHARGE_MAX } else { (charge + points).min(CHARGE_MAX) };
    Fee { absorbed: wave::normalize(&absorbed), remaining: wave::normalize(&remaining), new_charge }
}

/// M1a: the one network fee (maintenance paid by traffic), at a node a transfer reaches.
/// The node's tunnel must be Active and below 100; otherwise nothing is taken. The quota is
/// n × `rate` packets (n = packets in the transfer), rounded stochastically with `draw`
/// (uniform in [0, 1)) and never above n. Up to the quota, the tunnel takes packets best
/// efficiency first (`wave::efficiency` with weight `w3`), skipping complements, and stops
/// when its deficit is covered. Each packet adds e / `FEE_PACKETS_PER_POINT` points. White
/// tunnels (`None`) take nothing. The rule is expected to change, so it lives only here.
pub fn network_fee(composition: &[Sample], tunnel_freq: Option<f32>, active: bool, charge: f32, rate: f32, w3: f32, draw: f32) -> Fee {
    let remaining = wave::normalize(composition);
    let Some(tf) = tunnel_freq else { return unchanged(remaining, charge) };
    if !active || charge >= CHARGE_MAX {
        return unchanged(remaining, charge);
    }
    let n = wave::total(&remaining);
    let quota = stochastic_round(n as f32 * rate, draw).min(n);
    if quota == 0 {
        return unchanged(remaining, charge);
    }
    take_best(&remaining, tf, charge, quota, w3)
}

/// M1a: direct charging of a tunnel (a player's or a device's Charge transfer at its target).
/// - Growth (`active` false, Charging or Inactive): matching packets only (`same_mode`),
///   need = (100 − charge) × `FEE_PACKETS_PER_POINT`; reaching 100 is what activates.
/// - Maintenance (`active` true): any color except complements, best efficiency first, at
///   e / `FEE_PACKETS_PER_POINT` points each, up to 100.
///
/// White tunnels (`None`) take nothing. A full tunnel takes nothing.
pub fn direct_charge(composition: &[Sample], tunnel_freq: Option<f32>, active: bool, charge: f32, w3: f32) -> Fee {
    let mut remaining = wave::normalize(composition);
    let Some(tf) = tunnel_freq else { return unchanged(remaining, charge) };
    if charge >= CHARGE_MAX {
        return unchanged(remaining, charge);
    }
    if active {
        return take_best(&remaining, tf, charge, u32::MAX, w3);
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
    fn arc_weights_pick_the_same_routes_as_straight_legs() {
        // Every pair on one world: the arc-weighted route visits the same number of spheres
        // as the old straight-line shortest path, and is the same path unless there is a tie.
        let sp = spheres();
        let nodes: Vec<Node> = sp.iter().map(|&p| Node { world: 1, pos: p }).collect();
        let mut same = 0;
        for a in 0..sp.len() {
            for b in 0..sp.len() {
                let old = shortest_path(&sp, a, b).unwrap();
                let new = route(&nodes, &[], a, b).unwrap();
                assert_eq!(old.len(), new.len(), "{:?} → {:?}", LATTICE[a], LATTICE[b]);
                if old == new {
                    same += 1;
                }
            }
        }
        // The standard cases: neighbor, North → East through the edge, North → South.
        let (n, ne, e, s_) = (idx((0, 1, 0)), idx((1, 1, 0)), idx((1, 0, 0)), idx((0, -1, 0)));
        assert_eq!(route(&nodes, &[], n, ne), Some(vec![n, ne]));
        assert_eq!(route(&nodes, &[], n, e), Some(vec![n, ne, e]));
        assert_eq!(route(&nodes, &[], n, s_), shortest_path(&sp, n, s_));
        assert!(same * 10 >= 26 * 26 * 9, "only {same} of 676 identical");
    }

    #[test]
    fn cross_world_no_path_without_a_link() {
        let (nodes, _, _) = two_worlds();
        assert_eq!(route(&nodes, &[], idx((1, 0, 0)), 26 + idx((1, 0, 0))), None);
        let n = idx((0, 1, 0));
        assert_eq!(route(&nodes, &[], n, n), Some(vec![n]));
    }

    #[test]
    fn growth_takes_matching_only() {
        let c = vec![s(FREQ_GREEN, 300), s(FREQ_RED, 20)];
        let f = direct_charge(&c, Some(FREQ_GREEN), false, 0.0, 0.0);
        assert_eq!(f.absorbed, vec![s(FREQ_GREEN, 300)]);
        assert_eq!(f.remaining, vec![s(FREQ_RED, 20)]);
        assert!((f.new_charge - 60.0).abs() < 1e-4);
        for col in [FREQ_BLUE, FREQ_YELLOW, FREQ_CYAN, FREQ_MAGENTA] {
            let f = direct_charge(&c, Some(col), false, 0.0, 0.0);
            assert!(f.absorbed.is_empty());
            assert_eq!(f.remaining, wave::normalize(&c));
            assert_eq!(f.new_charge, 0.0);
        }
        // Within tolerance matches; outside doesn't.
        assert_eq!(direct_charge(&[s(FREQ_GREEN + 0.005, 5)], Some(FREQ_GREEN), false, 0.0, 0.0).absorbed.len(), 1);
        assert!(direct_charge(&[s(FREQ_GREEN + 0.02, 5)], Some(FREQ_GREEN), false, 0.0, 0.0).absorbed.is_empty());
    }

    #[test]
    fn growth_is_limited_by_need_and_caps_at_100() {
        // Charge 90 needs 50 packets.
        let f = direct_charge(&[s(FREQ_BLUE, 80)], Some(FREQ_BLUE), false, 90.0, 0.0);
        assert_eq!(f.absorbed, vec![s(FREQ_BLUE, 50)]);
        assert_eq!(f.remaining, vec![s(FREQ_BLUE, 30)]);
        assert_eq!(f.new_charge, 100.0);
        // Float charge from 0.2 steps: 4.4 needs 478 (not 477).
        let f = direct_charge(&[s(FREQ_GREEN, 900)], Some(FREQ_GREEN), false, 4.4, 0.0);
        assert_eq!(wave::total(&f.absorbed), 478);
        assert_eq!(f.new_charge, 100.0);
        // Full tunnel absorbs nothing.
        let f = direct_charge(&[s(FREQ_GREEN, 10)], Some(FREQ_GREEN), false, 100.0, 0.0);
        assert!(f.absorbed.is_empty());
        assert_eq!(f.new_charge, 100.0);
        // Partial: 16 + 80/5 = 32.
        let f = direct_charge(&[s(FREQ_BLUE, 80)], Some(FREQ_BLUE), false, 16.0, 0.0);
        assert!((f.new_charge - 32.0).abs() < 1e-4);
    }

    #[test]
    fn growth_white_takes_nothing_and_can_empty_a_transfer() {
        let c = vec![s(FREQ_GREEN, 10)];
        let f = direct_charge(&c, None, false, 0.0, 0.0);
        assert!(f.absorbed.is_empty());
        assert_eq!(f.remaining, c);
        // A single-color transfer smaller than the need is used up.
        let f = direct_charge(&c, Some(FREQ_GREEN), false, 0.0, 0.0);
        assert!(f.remaining.is_empty());
        assert_eq!(wave::total(&f.absorbed), 10);
        assert!((f.new_charge - 2.0).abs() < 1e-4);
    }

    #[test]
    fn stochastic_rounding_has_the_right_mean() {
        assert_eq!(stochastic_round(0.1, 0.05), 1);
        assert_eq!(stochastic_round(0.1, 0.15), 0);
        assert_eq!(stochastic_round(2.0, 0.0), 2);
        let mean: f32 = (0..1000).map(|k| stochastic_round(0.25, k as f32 / 1000.0) as f32).sum::<f32>() / 1000.0;
        assert!((mean - 0.25).abs() < 0.01);
    }

    #[test]
    fn fee_rate_by_position_and_crossing() {
        assert_eq!(fee_rate(true, false, 0.01, 0.02, 0.05), 0.01);
        assert_eq!(fee_rate(false, false, 0.01, 0.02, 0.05), 0.02);
        assert!((fee_rate(false, true, 0.01, 0.02, 0.05) - 0.07).abs() < 1e-6);
    }

    #[test]
    fn fee_only_on_active_links_below_100() {
        let c = vec![s(FREQ_GREEN, 50)];
        // Rate 0.1 → quota 5.
        assert!(network_fee(&c, Some(FREQ_GREEN), false, 50.0, 0.1, 0.0, 0.0).absorbed.is_empty());
        assert!(network_fee(&c, Some(FREQ_GREEN), true, 100.0, 0.1, 0.0, 0.0).absorbed.is_empty());
        assert!(network_fee(&c, None, true, 50.0, 0.1, 0.0, 0.0).absorbed.is_empty());
        let f = network_fee(&c, Some(FREQ_GREEN), true, 50.0, 0.1, 0.0, 0.99);
        assert_eq!(f.absorbed, vec![s(FREQ_GREEN, 5)]);
        assert_eq!(f.remaining, vec![s(FREQ_GREEN, 45)]);
        assert!((f.new_charge - 51.0).abs() < 1e-4);
    }

    #[test]
    fn fee_best_efficiency_first_and_complements_pass_free() {
        // Green tunnel: Magenta is the complement (0), Blue 0.25, Cyan 0.75.
        let c = vec![s(FREQ_MAGENTA, 40), s(FREQ_BLUE, 5), s(FREQ_CYAN, 5)];
        let f = network_fee(&c, Some(FREQ_GREEN), true, 50.0, 0.2, 0.0, 0.99);
        // Quota 10: 5 Cyan (0.75 each), then 5 Blue (0.25 each); no Magenta.
        assert_eq!(f.absorbed, wave::normalize(&[s(FREQ_BLUE, 5), s(FREQ_CYAN, 5)]));
        assert!((f.new_charge - (50.0 + (5.0 * 0.75 + 5.0 * 0.25) / 5.0)).abs() < 1e-4);
        assert_eq!(rules_count(&f.remaining, FREQ_MAGENTA), 40);
        let f = network_fee(&[s(FREQ_MAGENTA, 40)], Some(FREQ_GREEN), true, 50.0, 1.0, 0.0, 0.0);
        assert!(f.absorbed.is_empty());
    }

    #[test]
    fn fee_stops_when_the_deficit_is_covered() {
        // 99.5 needs 0.5 points: 3 Green packets reach 100.6 → capped at 100.
        let f = network_fee(&[s(FREQ_GREEN, 50)], Some(FREQ_GREEN), true, 99.5, 1.0, 0.0, 0.0);
        assert_eq!(wave::total(&f.absorbed), 3);
        assert_eq!(f.new_charge, 100.0);
    }

    #[test]
    fn maintenance_charge_takes_any_non_complement() {
        // Active Green link at 90 needs 10 points = 50 packets at e = 1.
        let c = vec![s(FREQ_RED, 100), s(FREQ_MAGENTA, 30)];
        let f = direct_charge(&c, Some(FREQ_GREEN), true, 90.0, 0.0);
        // Red is 0.25: 200 packets would be needed; only 100 → +5.
        assert_eq!(f.absorbed, vec![s(FREQ_RED, 100)]);
        assert!((f.new_charge - 95.0).abs() < 1e-3);
        assert_eq!(f.remaining, vec![s(FREQ_MAGENTA, 30)]);
        // Growth refuses off-color.
        let g = direct_charge(&c, Some(FREQ_GREEN), false, 30.0, 0.0);
        assert!(g.absorbed.is_empty());
        // Maintenance stops at 100.
        let f = direct_charge(&[s(FREQ_GREEN, 100)], Some(FREQ_GREEN), true, 90.0, 0.0);
        assert_eq!(wave::total(&f.absorbed), 50);
        assert_eq!(f.new_charge, 100.0);
    }

    fn rules_count(c: &[Sample], f: f32) -> u32 {
        count_of(c, f)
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

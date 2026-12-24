//! Slice 5b: how transfer packets move. Pure: no SpacetimeDB types, so `cargo test` runs these
//! on the host. All movement constants live here.
//!
//! Path shape (one for every transfer): straight up from the start to node height
//! (`NODE_RADIUS`), along a great-circle arc at node height through each node on the route,
//! then straight down to the end. A leg between nodes on different worlds is a tunnel
//! crossing (`TUNNEL_CROSSING_MS`). Mining flights are not affected.
//!
//! Pulses, on one clock (ms since the Unix epoch): a packet leaves its sender at the next
//! `PULSE_SHORT_MS` pulse; leaves a node toward another node (same world or crossing) at the
//! next `PULSE_LONG_MS` pulse at or after it arrived; leaves its last node toward the end at the
//! next `PULSE_SHORT_MS` pulse. Departure of a leg = arrival at its end − `leg_ms`, so clients
//! mirror only `leg_ms`, never the pulse rule.
//!
//! Streams: a player's send leaves at `STREAM_PACKETS_PER_PULSE` per short pulse
//! (`stream_batch`).

use crate::geom::{self, V3};
use crate::wave::{self, Sample};

// ---- Constants ------------------------------------------------------------------------

/// Node (distribution sphere) height: the radius of every arc.
pub const NODE_RADIUS: f32 = 310.0;
/// Transfer packets move at this many units per second (vertical and arc).
pub const TRANSFER_SPEED: f32 = 5.0;
/// A crossing between linked tunnels on two worlds takes this long.
pub const TUNNEL_CROSSING_MS: u64 = 5_000;
/// Senders and last-node departures happen on this pulse.
pub const PULSE_SHORT_MS: u64 = 2_000;
/// Node-to-node departures (including crossings) happen on this pulse (a multiple of the short one).
pub const PULSE_LONG_MS: u64 = 10_000;
/// A player's stream emits at most this many packets per short pulse.
pub const STREAM_PACKETS_PER_PULSE: u32 = 5;

// ---- Legs -----------------------------------------------------------------------------

/// Which pulse a leg departs on.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum LegKind {
    /// Sender → first node: rise + arc. Short pulse.
    First,
    /// Node → node on the same world: arc. Long pulse.
    Arc,
    /// Node → linked node on another world. Long pulse.
    Crossing,
    /// Last node → end: arc + drop. Short pulse.
    Last,
}

impl LegKind {
    pub fn pulse_ms(self) -> u64 {
        match self {
            LegKind::First | LegKind::Last => PULSE_SHORT_MS,
            LegKind::Arc | LegKind::Crossing => PULSE_LONG_MS,
        }
    }
}

/// Kind of leg `i` (from waypoint i to i + 1) of a trip with `n` waypoints (start, nodes, end).
/// Leg 0 is the first, leg n − 2 the last; between them, a crossing when the worlds differ.
pub fn leg_kind(i: usize, n: usize, from_world: u32, to_world: u32) -> LegKind {
    if i == 0 {
        LegKind::First
    } else if i + 2 == n {
        LegKind::Last
    } else if from_world != to_world {
        LegKind::Crossing
    } else {
        LegKind::Arc
    }
}

/// Path length between two points on one world: from `a` vertically to node height, the arc
/// at `NODE_RADIUS` between their directions, vertically down (or up) to `b`. Nodes are at
/// node height, so for them the vertical parts are 0.
pub fn path_length(a: V3, b: V3) -> f32 {
    let rise = (geom::length(a) - NODE_RADIUS).abs();
    let drop = (geom::length(b) - NODE_RADIUS).abs();
    rise + geom::arc_length(a, b, NODE_RADIUS) + drop
}

/// Time of one leg in ms: `TUNNEL_CROSSING_MS` between worlds, else `path_length` at
/// `TRANSFER_SPEED`, rounded to the ms.
pub fn leg_ms(from_world: u32, a: V3, to_world: u32, b: V3) -> u64 {
    if from_world != to_world {
        TUNNEL_CROSSING_MS
    } else {
        (path_length(a, b) / TRANSFER_SPEED * 1000.0).round() as u64
    }
}

/// The next multiple of `period` at or after `t` (both ms).
pub fn next_pulse(t: u64, period: u64) -> u64 {
    t.div_ceil(period) * period
}

/// Arrival time (ms since the epoch) at each waypoint of a trip emitted at `emit_ms`. The first
/// entry is `emit_ms`. For each leg: departure = next pulse of the leg's kind at or after the
/// arrival at its start; arrival at its end = departure + `leg_ms`. At least two waypoints.
pub fn timeline(waypoints: &[(u32, V3)], emit_ms: u64) -> Vec<u64> {
    let n = waypoints.len();
    let mut out = Vec::with_capacity(n);
    out.push(emit_ms);
    for i in 0..n.saturating_sub(1) {
        let ((wa, a), (wb, b)) = (waypoints[i], waypoints[i + 1]);
        let depart = next_pulse(out[i], leg_kind(i, n, wa, wb).pulse_ms());
        out.push(depart + leg_ms(wa, a, wb, b));
    }
    out
}

/// Departure time of leg `i` (from waypoint i), as a client derives it from stored arrivals.
pub fn departure_ms(waypoints: &[(u32, V3)], arrivals: &[u64], i: usize) -> u64 {
    let ((wa, a), (wb, b)) = (waypoints[i], waypoints[i + 1]);
    arrivals[i + 1] - leg_ms(wa, a, wb, b)
}

// ---- Streams --------------------------------------------------------------------------

/// The next batch of a stream: up to `max` packets taken from `remaining` in a fixed color order
/// (normalized order: by frequency, Red first). Returns (batch, rest), both normalized.
pub fn stream_batch(remaining: &[Sample], max: u32) -> (Vec<Sample>, Vec<Sample>) {
    let mut rest = wave::normalize(remaining);
    let mut batch = Vec::new();
    let mut left = max;
    for s in rest.iter_mut() {
        if left == 0 {
            break;
        }
        let take = s.count.min(left);
        if take > 0 {
            batch.push(Sample { count: take, ..*s });
            s.count -= take;
            left -= take;
        }
    }
    (wave::normalize(&batch), wave::normalize(&rest))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wave::{FREQ_BLUE, FREQ_GREEN, FREQ_RED};

    fn s(f: f32, c: u32) -> Sample {
        Sample { frequency: f, amplitude: 1.0, phase: 0.0, count: c }
    }

    const QUARTER: f32 = std::f32::consts::FRAC_PI_2;

    #[test]
    fn leg_lengths_per_kind() {
        let north = [0.0, NODE_RADIUS, 0.0];
        let east = [NODE_RADIUS, 0.0, 0.0];
        let player = [0.0, 0.0, 301.0]; // Forward, at player height
        let forward_node = [0.0, 0.0, NODE_RADIUS];
        // Rise + arc: 9 up, then a quarter circle at 310 from Forward to North.
        let first = path_length(player, north);
        assert!((first - (9.0 + NODE_RADIUS * QUARTER)).abs() < 1e-2, "{first}");
        // Arc only, node to node.
        let arc = path_length(north, east);
        assert!((arc - NODE_RADIUS * QUARTER).abs() < 1e-2, "{arc}");
        // Arc + drop.
        let last = path_length(north, player);
        assert!((last - first).abs() < 1e-3);
        // Straight up / down when the directions match.
        assert!((path_length(player, forward_node) - 9.0).abs() < 1e-3);
        // At 5 u/s: 9 units = 1800 ms; quarter arc 486.95 = 97389 ms.
        assert_eq!(leg_ms(1, player, 1, forward_node), 1800);
        assert_eq!(leg_ms(1, north, 1, east), (NODE_RADIUS * QUARTER / TRANSFER_SPEED * 1000.0).round() as u64);
        // Crossing: fixed, whatever the geometry.
        assert_eq!(leg_ms(1, north, 2, [0.0, -NODE_RADIUS, 0.0]), TUNNEL_CROSSING_MS);
    }

    #[test]
    fn leg_kinds() {
        // start, A@1, B@1, C@2, end@2 (5 waypoints, 4 legs).
        assert_eq!(leg_kind(0, 5, 1, 1), LegKind::First);
        assert_eq!(leg_kind(1, 5, 1, 1), LegKind::Arc);
        assert_eq!(leg_kind(2, 5, 1, 2), LegKind::Crossing);
        assert_eq!(leg_kind(3, 5, 2, 2), LegKind::Last);
        // One node: first then last.
        assert_eq!(leg_kind(0, 3, 1, 1), LegKind::First);
        assert_eq!(leg_kind(1, 3, 1, 1), LegKind::Last);
    }

    #[test]
    fn snapping_on_just_after_just_before() {
        assert_eq!(next_pulse(1_000_000, PULSE_SHORT_MS), 1_000_000);
        assert_eq!(next_pulse(1_000_001, PULSE_SHORT_MS), 1_002_000);
        assert_eq!(next_pulse(999_999, PULSE_SHORT_MS), 1_000_000);
        assert_eq!(next_pulse(1_000_000, PULSE_LONG_MS), 1_000_000);
        assert_eq!(next_pulse(1_000_001, PULSE_LONG_MS), 1_010_000);
        assert_eq!(next_pulse(999_999, PULSE_LONG_MS), 1_000_000);
        assert_eq!(next_pulse(0, PULSE_LONG_MS), 0);
        // The long pulse is on the short grid.
        assert_eq!(PULSE_LONG_MS % PULSE_SHORT_MS, 0);
    }

    #[test]
    fn full_timeline_with_waits_and_a_crossing() {
        // Player under world 1's North, two nodes on world 1 (North, NorthEast at 310), a
        // crossing to world 2's South... and down to a device under it.
        let r = NODE_RADIUS;
        let h = r / 2f32.sqrt();
        let wp = [
            (1, [0.0, 301.0, 0.0]),  // start: player under North
            (1, [0.0, r, 0.0]),      // North
            (1, [h, h, 0.0]),        // NorthEast: an eighth circle
            (2, [h, -h, 0.0]),       // SouthEast on world 2 (crossing)
            (2, [301.0 * 0.6, -301.0 * 0.8, 0.0]), // device near SouthEast on world 2
        ];
        let emit = 1_000_500; // between short pulses
        let t = timeline(&wp, emit);
        assert_eq!(t.len(), 5);
        assert_eq!(t[0], emit);
        // Leg 0 (first): departs on the next 2 s pulse, 9 up = 1800 ms.
        let d0 = 1_002_000;
        assert_eq!(t[1], d0 + 1800);
        // Leg 1 (arc): waits at North for the next 10 s pulse.
        let d1 = next_pulse(t[1], PULSE_LONG_MS);
        assert_eq!(d1, 1_010_000);
        let eighth = (r * std::f32::consts::FRAC_PI_4 / TRANSFER_SPEED * 1000.0).round() as u64;
        assert_eq!(t[2], d1 + eighth);
        // Leg 2 (crossing): waits at NorthEast for the next 10 s pulse, 5 s across.
        let d2 = next_pulse(t[2], PULSE_LONG_MS);
        assert!(d2 > t[2] && d2 % PULSE_LONG_MS == 0);
        assert_eq!(t[3], d2 + TUNNEL_CROSSING_MS);
        // Leg 3 (last): next 2 s pulse after arriving on world 2, then arc + drop.
        let d3 = next_pulse(t[3], PULSE_SHORT_MS);
        assert_eq!(t[4], d3 + leg_ms(2, wp[3].1, 2, wp[4].1));
        // Clients recover each departure from the stored arrivals.
        for (i, d) in [d0, d1, d2, d3].into_iter().enumerate() {
            assert_eq!(departure_ms(&wp, &t, i), d, "leg {i}");
        }
    }

    #[test]
    fn charge_timeline_up_and_back() {
        let node = [0.0, NODE_RADIUS, 0.0];
        let p = [0.0, 301.0, 0.0];
        let t = timeline(&[(1, p), (1, node), (1, p)], 4_000);
        // Emitted on a pulse: leaves at once, 1.8 s up, back on the next 2 s pulse.
        assert_eq!(t, vec![4_000, 5_800, 6_000 + 1_800]);
    }

    #[test]
    fn stream_of_13_in_two_colors_is_5_5_3() {
        let mut rest = vec![s(FREQ_BLUE, 5), s(FREQ_GREEN, 8)];
        let mut sizes = Vec::new();
        let mut batches = Vec::new();
        while wave::total(&rest) > 0 {
            let (b, r) = stream_batch(&rest, STREAM_PACKETS_PER_PULSE);
            sizes.push(wave::total(&b));
            batches.push(b);
            rest = r;
        }
        assert_eq!(sizes, vec![5, 5, 3]);
        // Fixed color order: Green (2π/3) before Blue (4π/3).
        assert_eq!(batches[0], vec![s(FREQ_GREEN, 5)]);
        assert_eq!(batches[1], vec![s(FREQ_GREEN, 3), s(FREQ_BLUE, 2)]);
        assert_eq!(batches[2], vec![s(FREQ_BLUE, 3)]);
        // Red first when present.
        let (b, _) = stream_batch(&[s(FREQ_GREEN, 9), s(FREQ_RED, 2)], 5);
        assert_eq!(b, vec![s(FREQ_RED, 2), s(FREQ_GREEN, 3)]);
        // Empty stays empty.
        assert_eq!(stream_batch(&[], 5), (vec![], vec![]));
    }
}

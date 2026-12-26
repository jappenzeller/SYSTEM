//! Slice 3b: mining rules. Pure: no SpacetimeDB types, so `cargo test` runs these on the
//! host. The tables and reducers that use them are in `mining`.
//!
//! - `take_packets`: what one extraction tick takes from a source for a crystal set.
//! - `free_capacity`, `reserve`, `land`: the inventory cap. Packets are reserved when they
//!   leave the source and moved from reserved into the total when they land, so
//!   total + reserved never exceeds `INVENTORY_CAP` and an arrival never fails on capacity.
//! - `in_range`: the mining range check, against a source's live position
//!   (`geom::live_position`, the same interpolation as slice 3a).

use crate::geom::{self, V3};
use crate::wave::{self, Sample};

// ---- Constants (tuning is later; keep them here) --------------------------------------

/// Extraction runs every this many ms per session.
pub const EXTRACTION_INTERVAL_MS: u64 = 2_000;
/// Packets taken per held crystal color per extraction tick.
pub const PACKETS_PER_CRYSTAL_PER_TICK: u32 = 1;
/// A packet flight lands this long after it leaves the source.
pub const FLIGHT_TIME_MS: u64 = 3_000;
/// Maximum straight-line distance from the player to the source's live position.
pub const MINING_RANGE: f32 = 20.0;
/// Inventory cap: total + reserved never exceeds this.
pub const INVENTORY_CAP: u32 = 300;

// ---- Extraction -----------------------------------------------------------------------

/// Result of one extraction tick.
#[derive(Clone, Debug, PartialEq)]
pub struct Take {
    /// What leaves the source (normalized; empty if nothing was taken).
    pub taken: Vec<Sample>,
    /// The source's composition afterwards (normalized).
    pub remaining: Vec<Sample>,
}

/// One extraction tick: for each held crystal color (crystals of the same mode count once),
/// up to `PACKETS_PER_CRYSTAL_PER_TICK` packets from the source sample of that mode, while
/// `free` capacity lasts. Taken samples keep the source sample's frequency, amplitude and
/// phase. Matching is `wave::same_mode` only.
pub fn take_packets(crystals: &[f32], source: &[Sample], free: u32) -> Take {
    let mut remaining = wave::normalize(source);
    let mut taken: Vec<Sample> = Vec::new();
    let mut free = free;
    let mut seen: Vec<f32> = Vec::new();
    for &c in crystals {
        if free == 0 {
            break;
        }
        if seen.iter().any(|&f| wave::same_mode(f, c)) {
            continue;
        }
        seen.push(c);
        let Some(s) = remaining.iter_mut().find(|s| wave::same_mode(s.frequency, c)) else {
            continue;
        };
        let n = PACKETS_PER_CRYSTAL_PER_TICK.min(s.count).min(free);
        if n == 0 {
            continue;
        }
        s.count -= n;
        free -= n;
        taken.push(Sample { count: n, ..*s });
    }
    Take { taken: wave::normalize(&taken), remaining: wave::normalize(&remaining) }
}

/// True if the source has a sample matching one of the crystals.
pub fn has_match(crystals: &[f32], source: &[Sample]) -> bool {
    source.iter().any(|s| s.count > 0 && crystals.iter().any(|&c| wave::same_mode(s.frequency, c)))
}

// ---- Capacity -------------------------------------------------------------------------

/// Room left for new extractions.
pub fn free_capacity(total: u32, reserved: u32) -> u32 {
    INVENTORY_CAP.saturating_sub(total.saturating_add(reserved))
}

/// Reserves `n` packets for a flight. Callers cap `n` by `free_capacity`; this clamps too,
/// so total + reserved can never pass the cap. Returns the new reserved count and how many
/// were actually reserved.
pub fn reserve(total: u32, reserved: u32, n: u32) -> (u32, u32) {
    let n = n.min(free_capacity(total, reserved));
    (reserved + n, n)
}

/// A flight of `n` packets lands: moves them from reserved into the total. Returns
/// (total, reserved). Never fails on capacity (the room was reserved).
pub fn land(total: u32, reserved: u32, n: u32) -> (u32, u32) {
    (total.saturating_add(n), reserved.saturating_sub(n))
}

// ---- Range ----------------------------------------------------------------------------

/// Straight-line distance check from the player to a source position, both world-local.
pub fn in_range(player: V3, source: V3) -> bool {
    geom::length(geom::sub(player, source)) <= MINING_RANGE
}

/// The primaries a player may start with (Jim, 2026-12-26): Red, Green, Blue. Secondaries
/// come later through mixing or construction.
pub const STARTING_CRYSTALS: [(f32, &str); 3] = [(wave::FREQ_RED, "Red"), (wave::FREQ_GREEN, "Green"), (wave::FREQ_BLUE, "Blue")];

/// The starting crystal for a requested frequency: the primary of the same mode (exact
/// frequency and name), or an error for anything else.
pub fn starting_crystal(frequency: f32) -> Result<(f32, &'static str), String> {
    STARTING_CRYSTALS
        .iter()
        .find(|(f, _)| wave::same_mode(*f, frequency))
        .copied()
        .ok_or_else(|| format!("Frequency {frequency} is not a starting color (Red, Green or Blue)"))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wave::{FREQ_BLUE, FREQ_CYAN, FREQ_GREEN, FREQ_MAGENTA, FREQ_RED, FREQ_YELLOW, total};

    #[test]
    fn starting_crystals_are_the_primaries() {
        assert_eq!(starting_crystal(FREQ_RED).unwrap(), (FREQ_RED, "Red"));
        assert_eq!(starting_crystal(FREQ_GREEN + 0.005).unwrap(), (FREQ_GREEN, "Green"));
        assert_eq!(starting_crystal(FREQ_BLUE).unwrap().1, "Blue");
        for f in [FREQ_YELLOW, FREQ_CYAN, FREQ_MAGENTA, 0.5] {
            assert!(starting_crystal(f).is_err(), "{f}");
        }
    }

    fn s(f: f32, c: u32) -> Sample {
        Sample { frequency: f, amplitude: 1.0, phase: 0.0, count: c }
    }

    #[test]
    fn take_matching_color() {
        let src = vec![s(FREQ_GREEN, 76), s(FREQ_RED, 19)];
        let t = take_packets(&[FREQ_GREEN], &src, 300);
        assert_eq!(t.taken, vec![s(FREQ_GREEN, 1)]);
        assert_eq!(t.remaining, vec![s(FREQ_RED, 19), s(FREQ_GREEN, 75)]);
        assert_eq!(total(&t.taken) + total(&t.remaining), total(&src));
    }

    #[test]
    fn take_non_matching_is_empty() {
        let src = vec![s(FREQ_GREEN, 76), s(FREQ_RED, 19)];
        let t = take_packets(&[FREQ_BLUE], &src, 300);
        assert!(t.taken.is_empty());
        assert_eq!(t.remaining, wave::normalize(&src));
        assert!(!has_match(&[FREQ_BLUE], &src));
        assert!(has_match(&[FREQ_BLUE, FREQ_RED], &src));
    }

    #[test]
    fn take_two_crystals_and_same_mode_counts_once() {
        let src = vec![s(FREQ_GREEN, 5), s(FREQ_RED, 5)];
        let t = take_packets(&[FREQ_GREEN, FREQ_RED, FREQ_GREEN + 0.005], &src, 300);
        assert_eq!(total(&t.taken), 2, "one per color; the near-Green crystal is the same mode");
        assert_eq!(total(&t.remaining), 8);
    }

    #[test]
    fn take_capped_by_free_capacity() {
        let src = vec![s(FREQ_GREEN, 5), s(FREQ_RED, 5)];
        let t = take_packets(&[FREQ_GREEN, FREQ_RED], &src, 1);
        assert_eq!(total(&t.taken), 1);
        let t = take_packets(&[FREQ_GREEN], &src, 0);
        assert!(t.taken.is_empty());
        assert_eq!(total(&t.remaining), 10);
    }

    #[test]
    fn take_last_packet_empties_sample_and_source() {
        let t = take_packets(&[FREQ_GREEN], &[s(FREQ_GREEN, 1)], 300);
        assert_eq!(t.taken, vec![s(FREQ_GREEN, 1)]);
        assert!(t.remaining.is_empty());
        let t = take_packets(&[FREQ_GREEN], &[], 300);
        assert!(t.taken.is_empty() && t.remaining.is_empty());
    }

    #[test]
    fn reservation_never_exceeds_cap() {
        // Many ticks of 3 packets with flights landing two ticks later.
        let (mut total_p, mut reserved) = (290u32, 0u32);
        let mut in_air: Vec<u32> = Vec::new();
        for _ in 0..50 {
            let want = 3u32.min(free_capacity(total_p, reserved));
            let (r, n) = reserve(total_p, reserved, want);
            reserved = r;
            in_air.push(n);
            assert!(total_p + reserved <= INVENTORY_CAP);
            if in_air.len() > 2 {
                let n = in_air.remove(0);
                (total_p, reserved) = land(total_p, reserved, n);
                assert!(total_p + reserved <= INVENTORY_CAP);
            }
        }
        for n in in_air.drain(..) {
            (total_p, reserved) = land(total_p, reserved, n);
        }
        assert_eq!((total_p, reserved), (INVENTORY_CAP, 0));
        assert_eq!(free_capacity(total_p, reserved), 0);
        // Reserving past the cap clamps.
        assert_eq!(reserve(299, 0, 5), (1, 1));
        assert_eq!(reserve(300, 0, 5), (0, 0));
    }

    #[test]
    fn arrival_moves_reserved_into_total() {
        assert_eq!(land(10, 3, 1), (11, 2));
        assert_eq!(land(299, 1, 1), (300, 0));
    }

    #[test]
    fn range_boundary_with_live_position() {
        // A resting source at radius 301 on +Y; the player on the surface 20 units away.
        let src = geom::live_position([0.0, 301.0, 0.0], [0.0, 301.0, 0.0], 0, None, 5_000_000);
        assert!(in_range([20.0, 301.0, 0.0], src));
        assert!(!in_range([20.01, 301.0, 0.0], src));
        // A moving source halfway through its state, measured at the live position.
        let from = [0.0, 300.0, 0.0];
        let to = geom::travel(from, [1.0, 0.0, 0.0], 30.0);
        let mid = geom::live_position(from, to, 0, Some(2_000_000), 1_000_000);
        assert!((geom::arc_length(from, mid, 300.0) - 15.0).abs() < 1e-3);
        let near = geom::add(mid, [0.0, 0.0, 20.0]);
        assert!(in_range(near, mid));
        assert!(!in_range(geom::add(mid, [0.0, 0.0, 20.01]), mid));
        assert!(!in_range(near, from), "measured from the start it would be out of range");
    }
}

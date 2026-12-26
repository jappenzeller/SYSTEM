//! Wave samples: frequencies, matching and compositions. Pure: no SpacetimeDB types,
//! so `cargo test` runs these on the host.
//!
//! Frequency is an angle in radians on the color wheel, kept in [0, 2π). The six base
//! colors are exact multiples of π/3. Two frequencies are the same mode when their
//! circular distance is below `FREQ_TOLERANCE`; `same_mode` is the only matching rule.

use core::f32::consts::{PI, TAU};

pub const FREQ_RED: f32 = 0.0;
pub const FREQ_YELLOW: f32 = PI / 3.0;
pub const FREQ_GREEN: f32 = 2.0 * PI / 3.0;
pub const FREQ_CYAN: f32 = PI;
pub const FREQ_BLUE: f32 = 4.0 * PI / 3.0;
pub const FREQ_MAGENTA: f32 = 5.0 * PI / 3.0;

/// The six base colors, by hue order.
pub const BASE_FREQUENCIES: [(f32, &str); 6] = [
    (FREQ_RED, "Red"),
    (FREQ_YELLOW, "Yellow"),
    (FREQ_GREEN, "Green"),
    (FREQ_CYAN, "Cyan"),
    (FREQ_BLUE, "Blue"),
    (FREQ_MAGENTA, "Magenta"),
];

/// The one tolerance for matching frequencies, in radians, measured around the circle.
pub const FREQ_TOLERANCE: f32 = 0.01;

/// Plain wave sample. The SpacetimeDB column type converts to and from this.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Sample {
    pub frequency: f32,
    pub amplitude: f32,
    pub phase: f32,
    pub count: u32,
}

/// Wraps an angle into [0, 2π).
pub fn wrap(f: f32) -> f32 {
    let w = f.rem_euclid(TAU);
    // rem_euclid can return TAU itself for tiny negative inputs because of rounding.
    if w >= TAU { 0.0 } else { w }
}

/// Shortest distance between two frequencies around the circle, in [0, π].
pub fn freq_distance(a: f32, b: f32) -> f32 {
    let d = (wrap(a) - wrap(b)).abs();
    d.min(TAU - d)
}

/// The only frequency matching rule.
pub fn same_mode(a: f32, b: f32) -> bool {
    freq_distance(a, b) < FREQ_TOLERANCE
}

/// M1a color harmonics: how much of a packet of frequency `packet` counts toward a tunnel of
/// frequency `tunnel` (`None` = white: 0 for every color until mixing). With Δ the circular
/// difference in [0, π]: e = w1·(1+cos Δ)/2 + w3·(1+cos 3Δ)/2, w1 = 1 − w3. With w3 = 0: same
/// color 1, neighbor 0.75, two steps 0.25, complement 0. Complements are 0 for any w3.
pub fn efficiency(packet: f32, tunnel: Option<f32>, w3: f32) -> f32 {
    let Some(t) = tunnel else { return 0.0 };
    let d = freq_distance(packet, t);
    let w3 = w3.clamp(0.0, 1.0);
    let e = (1.0 - w3) * (1.0 + d.cos()) / 2.0 + w3 * (1.0 + (3.0 * d).cos()) / 2.0;
    // Snap float noise: exact 0 for complements, exact 1 for the same mode.
    if e < 1e-4 { 0.0 } else if same_mode(packet, t) && w3 == 0.0 { 1.0 } else { e.min(1.0) }
}

/// Name of a base color within tolerance, if any.
pub fn base_name(f: f32) -> Option<&'static str> {
    BASE_FREQUENCIES.iter().find(|(bf, _)| same_mode(*bf, f)).map(|(_, n)| *n)
}

/// Normalized composition: frequencies wrapped; same-mode samples merged (counts add, the
/// first sample's frequency, amplitude and phase are kept: placeholder until mixing is
/// designed); zero counts removed; sorted by frequency.
pub fn normalize(samples: &[Sample]) -> Vec<Sample> {
    let mut out: Vec<Sample> = Vec::with_capacity(samples.len());
    for s in samples {
        if s.count == 0 {
            continue;
        }
        let f = wrap(s.frequency);
        match out.iter_mut().find(|o| same_mode(o.frequency, f)) {
            Some(o) => o.count = o.count.saturating_add(s.count),
            None => out.push(Sample { frequency: f, ..*s }),
        }
    }
    out.sort_by(|a, b| a.frequency.total_cmp(&b.frequency));
    out
}

pub fn total(samples: &[Sample]) -> u32 {
    samples.iter().fold(0u32, |acc, s| acc.saturating_add(s.count))
}

/// An emitted source's composition: `total` packets split 80/20 between the primary and
/// secondary frequencies (amplitude 1, phase 0), normalized.
pub fn emission_composition(primary: f32, secondary: f32, total_packets: u32) -> Vec<Sample> {
    let n_primary = (total_packets as f32 * 0.8).floor() as u32;
    let n_secondary = total_packets - n_primary;
    normalize(&[
        Sample { frequency: primary, amplitude: 1.0, phase: 0.0, count: n_primary },
        Sample { frequency: secondary, amplitude: 1.0, phase: 0.0, count: n_secondary },
    ])
}

/// One dissipation step: removes exactly one packet from the `pick`-th non-empty sample
/// (`pick` is taken modulo the number of non-empty samples). Returns the new normalized
/// composition and whether it is now empty. An empty input stays empty.
pub fn dissipate_one(samples: &[Sample], pick: usize) -> (Vec<Sample>, bool) {
    let mut out = normalize(samples);
    if out.is_empty() {
        return (out, true);
    }
    let i = pick % out.len();
    out[i].count -= 1;
    let out = normalize(&out);
    let empty = out.is_empty();
    (out, empty)
}

/// Short human-readable composition, e.g. "Green 76, Red 19".
pub fn describe(samples: &[Sample]) -> String {
    samples
        .iter()
        .map(|s| match base_name(s.frequency) {
            Some(n) => format!("{n} {}", s.count),
            None => format!("f={:.3} {}", s.frequency, s.count),
        })
        .collect::<Vec<_>>()
        .join(", ")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn s(f: f32, c: u32) -> Sample {
        Sample { frequency: f, amplitude: 1.0, phase: 0.0, count: c }
    }

    #[test]
    fn harmonics_pure_distance() {
        let e = |p: f32| efficiency(p, Some(FREQ_GREEN), 0.0);
        assert_eq!(e(FREQ_GREEN), 1.0);
        assert!((e(FREQ_YELLOW) - 0.75).abs() < 1e-5);
        assert!((e(FREQ_CYAN) - 0.75).abs() < 1e-5);
        assert!((e(FREQ_RED) - 0.25).abs() < 1e-5);
        assert!((e(FREQ_BLUE) - 0.25).abs() < 1e-5);
        assert_eq!(e(FREQ_MAGENTA), 0.0);
        assert_eq!(efficiency(FREQ_GREEN, None, 0.0), 0.0);
    }

    #[test]
    fn harmonics_w3_makes_primaries_resonate() {
        // w3 = 1: Δ = 2π/3 (Green → Red, Blue) resonates fully; neighbors and complements are 0.
        let e = |p: f32| efficiency(p, Some(FREQ_GREEN), 1.0);
        assert!((e(FREQ_RED) - 1.0).abs() < 1e-4);
        assert!((e(FREQ_BLUE) - 1.0).abs() < 1e-4);
        assert!(e(FREQ_YELLOW) < 1e-4);
        assert_eq!(e(FREQ_MAGENTA), 0.0);
        // Half and half: Red = 0.5·0.25 + 0.5·1.
        assert!((efficiency(FREQ_RED, Some(FREQ_GREEN), 0.5) - 0.625).abs() < 1e-4);
    }

    #[test]
    fn base_frequencies_are_exact_multiples_of_pi_over_3() {
        for (k, (f, _)) in BASE_FREQUENCIES.iter().enumerate() {
            assert_eq!(*f, k as f32 * PI / 3.0);
        }
    }

    #[test]
    fn wrap_into_range() {
        assert_eq!(wrap(0.0), 0.0);
        assert!((wrap(TAU + 1.0) - 1.0).abs() < 1e-5);
        assert!((wrap(-0.5) - (TAU - 0.5)).abs() < 1e-5);
        for f in [-100.0, -TAU, -1e-9, 0.0, 3.0, TAU, 50.0] {
            let w = wrap(f);
            assert!((0.0..TAU).contains(&w), "wrap({f}) = {w}");
        }
    }

    #[test]
    fn matching_across_zero() {
        assert!(same_mode(6.28, 0.0), "6.28 is within 0.01 of 2π ≡ 0");
        assert!(same_mode(0.0, 6.28));
        assert!(same_mode(TAU - 0.005, 0.004));
        assert!(!same_mode(TAU - 0.006, 0.006), "0.012 apart around the circle");
        assert!(same_mode(1.047, FREQ_YELLOW), "old 3-decimal value matches exact π/3");
        assert!(!same_mode(FREQ_RED, FREQ_YELLOW));
        assert!((freq_distance(0.1, TAU - 0.1) - 0.2).abs() < 1e-5);
    }

    #[test]
    fn normalize_merges_drops_and_sorts() {
        let out = normalize(&[s(FREQ_BLUE, 3), s(FREQ_RED, 0), s(1.047, 4), s(FREQ_YELLOW, 6), s(6.279, 2)]);
        // Red 0 dropped; 6.279 is Red's mode but Red had count 0, so it stands alone.
        assert_eq!(out.len(), 3);
        assert_eq!(out[0].count, 10, "1.047 and π/3 merged");
        assert_eq!(out[0].frequency, 1.047, "first sample's frequency kept");
        assert_eq!(out[1].frequency, FREQ_BLUE);
        assert!(same_mode(out[2].frequency, 0.0));
        assert!(out.windows(2).all(|w| w[0].frequency <= w[1].frequency));
        assert_eq!(total(&out), 15);
    }

    #[test]
    fn normalize_merge_keeps_first_amplitude_and_phase() {
        let a = Sample { frequency: FREQ_GREEN, amplitude: 0.5, phase: 1.0, count: 2 };
        let b = Sample { frequency: FREQ_GREEN + 0.005, amplitude: 1.0, phase: 0.0, count: 3 };
        let out = normalize(&[a, b]);
        assert_eq!(out, vec![Sample { count: 5, ..a }]);
    }

    #[test]
    fn emission_composition_is_80_20() {
        for t in 80..120u32 {
            let c = emission_composition(FREQ_GREEN, FREQ_RED, t);
            assert_eq!(c.len(), 2);
            assert_eq!(total(&c), t);
            let green = c.iter().find(|x| same_mode(x.frequency, FREQ_GREEN)).unwrap();
            let red = c.iter().find(|x| same_mode(x.frequency, FREQ_RED)).unwrap();
            assert_eq!(green.count, (t as f32 * 0.8).floor() as u32);
            assert_eq!(red.count, t - green.count);
            assert!(c.iter().all(|x| x.amplitude == 1.0 && x.phase == 0.0));
        }
    }

    #[test]
    fn dissipation_removes_exactly_one() {
        let c = vec![s(FREQ_GREEN, 3), s(FREQ_RED, 1)];
        for pick in 0..4 {
            let (out, empty) = dissipate_one(&c, pick);
            assert!(!empty);
            assert_eq!(total(&out), 3);
        }
        // Normalized order is by frequency: Red (0) is index 0. Picking its single
        // packet removes that sample entirely.
        let (out, _) = dissipate_one(&c, 0);
        assert_eq!(out, vec![s(FREQ_GREEN, 3)]);
    }

    #[test]
    fn dissipation_reports_empty_at_zero() {
        let (out, empty) = dissipate_one(&[s(FREQ_BLUE, 1)], 0);
        assert!(out.is_empty() && empty);
        let (out, empty) = dissipate_one(&[], 7);
        assert!(out.is_empty() && empty);
    }
}

//! M1a: pure rules for the living world (no SpacetimeDB dependency). Tunnel decay,
//! reachability from Genesis, the collapse penalty and capacity fits for refunds, and the
//! tuning defaults. The tables and reducers are in `living`; the fee and direct-charge rules
//! are in `transfer_rules`, the harmonics in `wave::efficiency`.

use std::collections::{HashMap, HashSet, VecDeque};

use crate::transfer_rules::{count_of, DEVICE_CAPACITY_PER_COLOR};
use crate::wave::{self, Sample};

/// Every tunable of M1a, with the design's defaults. The `tuning` table holds one row; a
/// missing row means these values.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Tuning {
    /// Decay of an Active link, charge points per hour.
    pub decay_active_per_hour: f32,
    /// Decay of a Charging tunnel (or Inactive with charge > 0), points per hour.
    pub decay_charging_per_hour: f32,
    /// Countdown from Isolated to Collapsed, seconds.
    pub isolation_seconds: u32,
    /// Fraction lost per color at a collapse (devices, inventories, refunds).
    pub collapse_penalty: f32,
    /// Fee rate at a route's first node.
    pub fee_first_node: f32,
    /// Fee rate at each later node.
    pub fee_later_node: f32,
    /// Extra fee rate right after crossing into another world.
    pub fee_world_crossing: f32,
    /// Harmonic weight w3 (`wave::efficiency`).
    pub harmonic_w3: f32,
    /// Packets per 2 s pulse of a device stream.
    pub device_stream_per_pulse: u32,
    /// Bots: a keeper charges an Active link below this charge.
    pub keeper_threshold: f32,
}

impl Default for Tuning {
    fn default() -> Self {
        Tuning {
            decay_active_per_hour: 10.0,
            decay_charging_per_hour: 1.0,
            isolation_seconds: 12 * 3600,
            collapse_penalty: 0.25,
            fee_first_node: 0.01,
            fee_later_node: 0.02,
            fee_world_crossing: 0.05,
            harmonic_w3: 0.0,
            device_stream_per_pulse: 50,
            keeper_threshold: 60.0,
        }
    }
}

/// Checks a tuning before it is stored.
pub fn validate(t: &Tuning) -> Result<(), String> {
    let rate = |x: f32| (0.0..=1.0).contains(&x);
    if !(t.decay_active_per_hour >= 0.0 && t.decay_charging_per_hour >= 0.0) {
        return Err("decay rates must be ≥ 0".into());
    }
    if !(rate(t.collapse_penalty) && rate(t.fee_first_node) && rate(t.fee_later_node) && rate(t.fee_world_crossing) && rate(t.harmonic_w3)) {
        return Err("penalty, fee rates and w3 must be in [0, 1]".into());
    }
    if t.device_stream_per_pulse == 0 {
        return Err("device_stream_per_pulse must be ≥ 1".into());
    }
    if !(0.0..=100.0).contains(&t.keeper_threshold) {
        return Err("keeper_threshold must be in [0, 100]".into());
    }
    Ok(())
}

/// Charge after `elapsed_seconds` of decay at `per_hour`, never below 0.
pub fn decay_step(charge: f32, per_hour: f32, elapsed_seconds: f32) -> f32 {
    (charge - per_hour * elapsed_seconds.max(0.0) / 3600.0).max(0.0)
}

/// Worlds connected to `genesis` through `links` (pairs of world ids, either direction).
/// Always contains `genesis`.
pub fn reachable(genesis: u32, links: &[(u32, u32)]) -> HashSet<u32> {
    let mut adj: HashMap<u32, Vec<u32>> = HashMap::new();
    for &(a, b) in links {
        adj.entry(a).or_default().push(b);
        adj.entry(b).or_default().push(a);
    }
    let mut seen = HashSet::from([genesis]);
    let mut queue = VecDeque::from([genesis]);
    while let Some(w) = queue.pop_front() {
        for &n in adj.get(&w).map(Vec::as_slice).unwrap_or(&[]) {
            if seen.insert(n) {
                queue.push_back(n);
            }
        }
    }
    seen
}

/// The collapse penalty, per color: kept = ⌊count × (1 − penalty)⌋, so the owner loses the
/// rounding. Returns (kept, lost), both normalized.
pub fn apply_penalty(samples: &[Sample], penalty: f32) -> (Vec<Sample>, Vec<Sample>) {
    let keep_frac = (1.0 - penalty).clamp(0.0, 1.0);
    let mut kept = Vec::new();
    let mut lost = Vec::new();
    for s in wave::normalize(samples) {
        let k = ((s.count as f32 * keep_frac) + 1e-4).floor() as u32;
        let k = k.min(s.count);
        kept.push(Sample { count: k, ..s });
        lost.push(Sample { count: s.count - k, ..s });
    }
    (wave::normalize(&kept), wave::normalize(&lost))
}

/// How much of `add` fits a device holding `landed` with `reserved` in transit, per color up
/// to `DEVICE_CAPACITY_PER_COLOR`. Returns (accepted, overflow).
pub fn fit_device(landed: &[Sample], reserved: &[Sample], add: &[Sample]) -> (Vec<Sample>, Vec<Sample>) {
    let mut accepted = Vec::new();
    let mut overflow = Vec::new();
    for s in wave::normalize(add) {
        let used = count_of(landed, s.frequency) + count_of(reserved, s.frequency);
        let room = DEVICE_CAPACITY_PER_COLOR.saturating_sub(used);
        let a = s.count.min(room);
        accepted.push(Sample { count: a, ..s });
        overflow.push(Sample { count: s.count - a, ..s });
    }
    (wave::normalize(&accepted), wave::normalize(&overflow))
}

/// How much of `add` fits an inventory with `room` packets free, taken in normalized order.
/// Returns (accepted, overflow).
pub fn fit_inventory(room: u32, add: &[Sample]) -> (Vec<Sample>, Vec<Sample>) {
    let mut left = room;
    let mut accepted = Vec::new();
    let mut overflow = Vec::new();
    for s in wave::normalize(add) {
        let a = s.count.min(left);
        left -= a;
        accepted.push(Sample { count: a, ..s });
        overflow.push(Sample { count: s.count - a, ..s });
    }
    (wave::normalize(&accepted), wave::normalize(&overflow))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wave::{FREQ_BLUE, FREQ_GREEN, FREQ_RED};

    fn s(f: f32, c: u32) -> Sample {
        Sample { frequency: f, amplitude: 1.0, phase: 0.0, count: c }
    }

    #[test]
    fn defaults_validate() {
        assert!(validate(&Tuning::default()).is_ok());
        assert!(validate(&Tuning { collapse_penalty: 1.5, ..Tuning::default() }).is_err());
        assert!(validate(&Tuning { device_stream_per_pulse: 0, ..Tuning::default() }).is_err());
    }

    #[test]
    fn decay_by_elapsed_time() {
        assert!((decay_step(100.0, 10.0, 60.0) - (100.0 - 10.0 / 60.0)).abs() < 1e-4);
        assert!((decay_step(50.0, 10.0, 3600.0) - 40.0).abs() < 1e-4);
        assert_eq!(decay_step(0.1, 600.0, 60.0), 0.0);
        assert_eq!(decay_step(30.0, 1.0, -5.0), 30.0);
    }

    #[test]
    fn reachability_from_genesis() {
        // 1 = Genesis; 1–2, 2–8, 1–6; 7 alone.
        let r = reachable(1, &[(1, 2), (8, 2), (1, 6)]);
        assert_eq!(r, HashSet::from([1, 2, 6, 8]));
        // Break 1–2: the branch 2–8 is cut off.
        let r = reachable(1, &[(8, 2), (1, 6)]);
        assert_eq!(r, HashSet::from([1, 6]));
        assert_eq!(reachable(1, &[]), HashSet::from([1]));
    }

    #[test]
    fn penalty_rounds_to_the_owners_loss() {
        let (kept, lost) = apply_penalty(&[s(FREQ_GREEN, 10), s(FREQ_RED, 3)], 0.25);
        // Green: 7.5 → 7 kept, 3 lost; Red: 2.25 → 2 kept, 1 lost.
        assert_eq!(count_of(&kept, FREQ_GREEN), 7);
        assert_eq!(count_of(&lost, FREQ_GREEN), 3);
        assert_eq!(count_of(&kept, FREQ_RED), 2);
        assert_eq!(count_of(&lost, FREQ_RED), 1);
        let (kept, lost) = apply_penalty(&[s(FREQ_BLUE, 100)], 0.0);
        assert_eq!(count_of(&kept, FREQ_BLUE), 100);
        assert!(lost.is_empty());
        let (kept, _) = apply_penalty(&[s(FREQ_BLUE, 100)], 0.25);
        assert_eq!(count_of(&kept, FREQ_BLUE), 75);
    }

    #[test]
    fn refunds_are_capped() {
        let (a, o) = fit_device(&[s(FREQ_GREEN, 950)], &[s(FREQ_GREEN, 30)], &[s(FREQ_GREEN, 40), s(FREQ_RED, 5)]);
        assert_eq!(count_of(&a, FREQ_GREEN), 20);
        assert_eq!(count_of(&o, FREQ_GREEN), 20);
        assert_eq!(count_of(&a, FREQ_RED), 5);
        let (a, o) = fit_inventory(7, &[s(FREQ_GREEN, 5), s(FREQ_BLUE, 5)]);
        assert_eq!(wave::total(&a), 7);
        assert_eq!(wave::total(&o), 3);
    }
}

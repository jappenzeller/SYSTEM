//! Slice 3a: circuits emit wave packet sources; sources move, rise and rest; they
//! dissipate and are deleted at 0 packets (through `mining::delete_source`, which also
//! ends the sessions mining them).
//!
//! Scheduling model (no global game loop):
//! - `source_transition`: one-shot rows. When a source enters Moving or Rising its end
//!   time is computed and a row is scheduled for it; the row's reducer advances the
//!   source and schedules the next one.
//! - `emission_schedule` and `dissipation_schedule`: one repeating row each (10 s).
//! Scheduled reducers never return `Err` because of one bad item: they log and skip it.
//! Rows are written only on state changes and packet changes; clients compute the live
//! position from `from_position`, `to_position`, `state_started_at` and `state_ends_at`.

use std::time::Duration;

use spacetimedb::rand::Rng;
use spacetimedb::{ReducerContext, ScheduleAt, SpacetimeType, Table, TimeDuration, Timestamp};

use crate::consts::WORLD_RADIUS;
use crate::geom::{self, V3};
use crate::wave::{self, Sample};
use crate::world::{spire, Direction, Spire};
use crate::Vec3;

// ---- Constants ------------------------------------------------------------------------

pub const SOURCES_PER_EMISSION: u32 = 8;
pub const EMISSION_INTERVAL_MS: u32 = 10_000;
/// A circuit counts as due when this close to its interval, so a schedule tick that
/// fires a few ms early doesn't skip it (old bug: real cadence 10 s or 20 s).
pub const EMISSION_SLACK_MS: u32 = 1_000;
pub const DISSIPATION_INTERVAL_MS: u64 = 10_000;
pub const DISSIPATION_PROBABILITY: f32 = 0.5;

/// Moving: along the surface (radius 300) at this arc speed, units/s.
pub const SOURCE_MOVE_SPEED: f32 = 6.0;
/// Travel arc length is uniform in [MIN, MAX).
pub const SOURCE_TRAVEL_MIN: f32 = 20.0;
pub const SOURCE_TRAVEL_MAX: f32 = 30.0;
/// Rising: from the surface straight out by SOURCE_REST_HEIGHT at this speed, units/s.
pub const SOURCE_RISE_SPEED: f32 = 2.0;
pub const SOURCE_REST_HEIGHT: f32 = 1.0;
/// ± angular variance of the 8 emission directions, radians (about 11.25°).
pub const DIRECTION_VARIANCE: f32 = 0.196;
/// Packets per new source, uniform in [MIN, MAX).
pub const PACKETS_MIN: u32 = 80;
pub const PACKETS_MAX: u32 = 120;

// ---- Types and tables -----------------------------------------------------------------

/// One wave mode of a composition. See `wave` for the rules.
#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq)]
pub struct WaveSample {
    /// Angle on the color wheel, radians, in [0, 2π).
    pub frequency: f32,
    pub amplitude: f32,
    pub phase: f32,
    pub count: u32,
}

impl From<&WaveSample> for Sample {
    fn from(w: &WaveSample) -> Self {
        Sample { frequency: w.frequency, amplitude: w.amplitude, phase: w.phase, count: w.count }
    }
}
impl From<&Sample> for WaveSample {
    fn from(s: &Sample) -> Self {
        WaveSample { frequency: s.frequency, amplitude: s.amplitude, phase: s.phase, count: s.count }
    }
}
fn to_samples(c: &[WaveSample]) -> Vec<Sample> { c.iter().map(Sample::from).collect() }
fn to_wave(c: &[Sample]) -> Vec<WaveSample> { c.iter().map(WaveSample::from).collect() }

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum SourceState {
    Moving,
    Rising,
    Resting,
}

/// One emitting circuit per cardinal spire. Position (spire direction at radius 300)
/// and primary frequency (Green N/S, Red E/W, Blue Forward/Back) are derived.
#[spacetimedb::table(accessor = circuit, public)]
pub struct Circuit {
    #[primary_key]
    pub spire_id: u32,
    #[index(btree)]
    pub world_id: u32,
    pub sources_per_emission: u32,
    pub emission_interval_ms: u32,
    pub last_emission: Timestamp,
}

#[spacetimedb::table(accessor = source, public)]
pub struct Source {
    #[primary_key]
    #[auto_inc]
    pub source_id: u64,
    #[index(btree)]
    pub world_id: u32,
    #[index(btree)]
    pub circuit_spire_id: u32,
    /// Normalized (see `wave::normalize`).
    pub composition: Vec<WaveSample>,
    /// Sum of the counts; kept in sync by `write_composition`.
    pub total_packets: u32,
    pub state: SourceState,
    /// World-local start of the current state.
    pub from_position: Vec3,
    /// World-local end of the current state (equals `from_position` when Resting).
    pub to_position: Vec3,
    pub state_started_at: Timestamp,
    /// None when Resting.
    pub state_ends_at: Option<Timestamp>,
    pub created_at: Timestamp,
    pub last_dissipation: Timestamp,
}

/// One-shot: advances `source_id` to its next state at `scheduled_at`.
#[spacetimedb::table(accessor = source_transition, scheduled(advance_source))]
pub struct SourceTransition {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub source_id: u64,
}

/// Repeating every 10 s: tops circuits up to `sources_per_emission`.
#[spacetimedb::table(accessor = emission_schedule, scheduled(emit_sources))]
pub struct EmissionSchedule {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
}

/// Repeating every 10 s: each source may lose one packet.
#[spacetimedb::table(accessor = dissipation_schedule, scheduled(dissipate_sources))]
pub struct DissipationSchedule {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
}

// ---- Helpers --------------------------------------------------------------------------

fn v3(v: V3) -> Vec3 { Vec3 { x: v[0], y: v[1], z: v[2] } }
fn arr(v: &Vec3) -> V3 { [v.x, v.y, v.z] }

fn signs(d: Direction) -> (i8, i8, i8) { d.signs() }

fn is_cardinal(d: Direction) -> bool {
    let (x, y, z) = d.signs();
    (x != 0) as u8 + (y != 0) as u8 + (z != 0) as u8 == 1
}

fn after(t: Timestamp, seconds: f32) -> Timestamp {
    t + TimeDuration::from_micros((seconds as f64 * 1_000_000.0).round() as i64)
}

fn schedule_transition(ctx: &ReducerContext, source_id: u64, at: Timestamp) {
    ctx.db.source_transition().insert(SourceTransition {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Time(at),
        source_id,
    });
}

/// Rejects calls that don't come from the scheduler (clients can't call these
/// private reducers in 2.x anyway; this also keeps the owner from calling them by hand).
fn from_scheduler(ctx: &ReducerContext, name: &str) -> bool {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("{name}: ignored call from {} (scheduler only)", ctx.sender());
        return false;
    }
    true
}

// ---- Seeding --------------------------------------------------------------------------

/// Idempotent, called from `world::seed_genesis`: a circuit under each cardinal spire of
/// `world_id`, and the two repeating schedule rows. Creates only what is missing.
pub fn seed_circuits_and_schedules(ctx: &ReducerContext, world_id: u32) {
    let mut new_circuits = 0;
    for s in ctx.db.spire().world_id().filter(world_id) {
        if !is_cardinal(s.direction) || ctx.db.circuit().spire_id().find(s.spire_id).is_some() {
            continue;
        }
        ctx.db.circuit().insert(Circuit {
            spire_id: s.spire_id,
            world_id,
            sources_per_emission: SOURCES_PER_EMISSION,
            emission_interval_ms: EMISSION_INTERVAL_MS,
            // Due at the first emission tick.
            last_emission: Timestamp::UNIX_EPOCH,
        });
        new_circuits += 1;
    }

    let interval = |ms: u64| ScheduleAt::Interval(TimeDuration::from(Duration::from_millis(ms)));
    let mut new_schedules = 0;
    if ctx.db.emission_schedule().count() == 0 {
        ctx.db.emission_schedule().insert(EmissionSchedule {
            scheduled_id: 0,
            scheduled_at: interval(EMISSION_INTERVAL_MS as u64),
        });
        new_schedules += 1;
    }
    if ctx.db.dissipation_schedule().count() == 0 {
        ctx.db.dissipation_schedule().insert(DissipationSchedule {
            scheduled_id: 0,
            scheduled_at: interval(DISSIPATION_INTERVAL_MS),
        });
        new_schedules += 1;
    }
    if new_circuits + new_schedules > 0 {
        log::info!("seed: created {new_circuits} circuits, {new_schedules} schedule rows (world {world_id})");
    }
}

// ---- Emission -------------------------------------------------------------------------

#[spacetimedb::reducer]
pub fn emit_sources(ctx: &ReducerContext, _tick: EmissionSchedule) {
    if !from_scheduler(ctx, "emit_sources") {
        return;
    }
    let circuits: Vec<Circuit> = ctx.db.circuit().iter().collect();
    for c in circuits {
        let id = c.spire_id;
        if let Err(e) = emit_for_circuit(ctx, c) {
            log::error!("emit_sources: circuit {id} skipped: {e}");
        }
    }
}

fn emit_for_circuit(ctx: &ReducerContext, c: Circuit) -> Result<(), String> {
    let elapsed_ms = ctx
        .timestamp
        .duration_since(c.last_emission)
        .map(|d| d.as_millis())
        .unwrap_or(0);
    if elapsed_ms + (EMISSION_SLACK_MS as u128) < c.emission_interval_ms as u128 {
        return Ok(());
    }

    // M1a: a collapsed world emits nothing (its sources come back when it re-forms).
    if crate::living::world_status(ctx, c.world_id) == crate::living::WorldStatus::Collapsed {
        return Ok(());
    }
    let spire: Spire = ctx
        .db
        .spire()
        .spire_id()
        .find(c.spire_id)
        .ok_or_else(|| format!("no spire {}", c.spire_id))?;
    let live = ctx
        .db
        .source()
        .circuit_spire_id()
        .filter(c.spire_id)
        .filter(|s| s.total_packets > 0)
        .count() as u32;
    let shortfall = c.sources_per_emission.saturating_sub(live);

    let n = geom::signs_unit(signs(spire.direction));
    let primary = geom::direction_frequency(signs(spire.direction));
    for _ in 0..shortfall {
        emit_one(ctx, &c, n, primary);
    }
    let (circuit_id, direction) = (c.spire_id, spire.direction);
    ctx.db.circuit().spire_id().update(Circuit { last_emission: ctx.timestamp, ..c });
    if shortfall > 0 {
        log::info!(
            "emit_sources: circuit {circuit_id} ({direction:?}) had {live} live, emitted {shortfall}"
        );
    }
    Ok(())
}

fn emit_one(ctx: &ReducerContext, c: &Circuit, n: V3, primary: f32) {
    let mut rng = ctx.rng();
    let k: u32 = rng.gen_range(0..8);
    let delta: f32 = rng.gen_range(-DIRECTION_VARIANCE..DIRECTION_VARIANCE);
    let arc: f32 = rng.gen_range(SOURCE_TRAVEL_MIN..SOURCE_TRAVEL_MAX);
    let packets: u32 = rng.gen_range(PACKETS_MIN..PACKETS_MAX);

    let d = geom::emission_direction(n, k, delta);
    let secondary = geom::direction_frequency(geom::closest_lattice(d));
    let composition = wave::emission_composition(primary, secondary, packets);

    let p0 = geom::scale(n, WORLD_RADIUS);
    let q = geom::travel(p0, d, arc);
    let ends = after(ctx.timestamp, arc / SOURCE_MOVE_SPEED);

    let row = ctx.db.source().insert(Source {
        source_id: 0,
        world_id: c.world_id,
        circuit_spire_id: c.spire_id,
        total_packets: wave::total(&composition),
        composition: to_wave(&composition),
        state: SourceState::Moving,
        from_position: v3(p0),
        to_position: v3(q),
        state_started_at: ctx.timestamp,
        state_ends_at: Some(ends),
        created_at: ctx.timestamp,
        last_dissipation: ctx.timestamp,
    });
    schedule_transition(ctx, row.source_id, ends);
}

// ---- Movement -------------------------------------------------------------------------

/// Moving → Rising → Resting. The next state starts at the previous state's end time,
/// not at the (possibly late) moment this runs, so the timeline stays continuous.
#[spacetimedb::reducer]
pub fn advance_source(ctx: &ReducerContext, t: SourceTransition) {
    if !from_scheduler(ctx, "advance_source") {
        return;
    }
    let Some(s) = ctx.db.source().source_id().find(t.source_id) else {
        return; // deleted meanwhile (dissipated to 0): nothing to do
    };
    let start = s.state_ends_at.unwrap_or(ctx.timestamp);
    match s.state {
        SourceState::Moving => {
            let surface = arr(&s.to_position);
            let up = geom::scale(geom::normalize(surface), WORLD_RADIUS + SOURCE_REST_HEIGHT);
            let ends = after(start, SOURCE_REST_HEIGHT / SOURCE_RISE_SPEED);
            let id = s.source_id;
            ctx.db.source().source_id().update(Source {
                state: SourceState::Rising,
                from_position: v3(surface),
                to_position: v3(up),
                state_started_at: start,
                state_ends_at: Some(ends),
                ..s
            });
            schedule_transition(ctx, id, ends);
        }
        SourceState::Rising => {
            let rest = s.to_position;
            ctx.db.source().source_id().update(Source {
                state: SourceState::Resting,
                from_position: rest,
                to_position: rest,
                state_started_at: start,
                state_ends_at: None,
                ..s
            });
        }
        SourceState::Resting => {
            log::warn!("advance_source: source {} already resting", s.source_id);
        }
    }
}

// ---- Dissipation ----------------------------------------------------------------------

#[spacetimedb::reducer]
pub fn dissipate_sources(ctx: &ReducerContext, _tick: DissipationSchedule) {
    if !from_scheduler(ctx, "dissipate_sources") {
        return;
    }
    let ids: Vec<u64> = ctx.db.source().iter().filter(|s| s.total_packets > 0).map(|s| s.source_id).collect();
    let (mut lost, mut deleted) = (0u32, 0u32);
    for id in ids {
        let Some(s) = ctx.db.source().source_id().find(id) else { continue };
        let mut rng = ctx.rng();
        if rng.r#gen::<f32>() >= DISSIPATION_PROBABILITY {
            continue; // failed roll: nothing written
        }
        let pick: usize = rng.gen_range(0..usize::MAX);
        let (composition, empty) = wave::dissipate_one(&to_samples(&s.composition), pick);
        lost += 1;
        if empty {
            crate::mining::delete_source(ctx, id, "dissipated");
            deleted += 1;
        } else {
            ctx.db.source().source_id().update(Source {
                total_packets: wave::total(&composition),
                composition: to_wave(&composition),
                last_dissipation: ctx.timestamp,
                ..s
            });
        }
    }
    if lost > 0 {
        log::info!("dissipate_sources: {lost} packets lost, {deleted} sources deleted");
    }
}

// ---- Shared with tests and logs --------------------------------------------------------

/// Live position of a source at `now` (see `geom::live_position`).
pub fn live_position(s: &Source, now: Timestamp) -> V3 {
    geom::live_position(
        arr(&s.from_position),
        arr(&s.to_position),
        s.state_started_at.to_micros_since_unix_epoch(),
        s.state_ends_at.map(|t| t.to_micros_since_unix_epoch()),
        now.to_micros_since_unix_epoch(),
    )
}

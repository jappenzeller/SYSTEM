//! M1a: the living world. Tuning, tunnel decay, isolation and collapse. Pure rules are in
//! `living_rules`; the fee and direct charging are in `transfers` (rules in `transfer_rules`).
//!
//! - `tuning` (public singleton, `id` 0): every M1a tunable. A missing row means the defaults
//!   (`living_rules::Tuning::default`). `set_tuning` is admin-only and refused unless the
//!   environment is `Local` or `Test`.
//! - `decay_tick`: one one-shot row, every 60 s, rescheduling itself. Active links lose
//!   `decay_active_per_hour` (once per link: both ends share the charge, `world::set_charge`);
//!   Charging tunnels (and Inactive with charge > 0) lose `decay_charging_per_hour`. A link at 0
//!   breaks (`world::break_link`); a charging tunnel at 0 becomes Inactive. Then reachability.
//! - `world_state` (public): a missing row means Active. `update_reachability` marks worlds
//!   with no path of Active links to Genesis Isolated (with `collapse_at` and a
//!   `collapse_timer` one-shot), and Isolated or Collapsed worlds that have a path again
//!   Active (a Collapsed world reactivates; emission resumes, so its sources come back).
//! - `collapse`: the one place a world collapses (design §6).

use spacetimedb::{ReducerContext, ScheduleAt, SpacetimeType, Table, TimeDuration, Timestamp};

use crate::living_rules::{self as rules, Tuning};
use crate::mining::{self, inventory, Inventory};
use crate::mining_rules::INVENTORY_CAP;
use crate::sources::{source, WaveSample};
use crate::transfers;
use crate::wave::{self, Sample};
use crate::world::{self as worlds, spire, tunnel, world, TunnelStatus};
use crate::{player, Player, WorldCoords};

// ---- Tables ---------------------------------------------------------------------------

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq)]
pub struct TuningValues {
    pub decay_active_per_hour: f32,
    pub decay_charging_per_hour: f32,
    pub isolation_seconds: u32,
    pub collapse_penalty: f32,
    pub fee_first_node: f32,
    pub fee_later_node: f32,
    pub fee_world_crossing: f32,
    pub harmonic_w3: f32,
    pub device_stream_per_pulse: u32,
    pub keeper_threshold: f32,
}

impl From<Tuning> for TuningValues {
    fn from(t: Tuning) -> Self {
        TuningValues {
            decay_active_per_hour: t.decay_active_per_hour,
            decay_charging_per_hour: t.decay_charging_per_hour,
            isolation_seconds: t.isolation_seconds,
            collapse_penalty: t.collapse_penalty,
            fee_first_node: t.fee_first_node,
            fee_later_node: t.fee_later_node,
            fee_world_crossing: t.fee_world_crossing,
            harmonic_w3: t.harmonic_w3,
            device_stream_per_pulse: t.device_stream_per_pulse,
            keeper_threshold: t.keeper_threshold,
        }
    }
}

impl From<TuningValues> for Tuning {
    fn from(t: TuningValues) -> Self {
        Tuning {
            decay_active_per_hour: t.decay_active_per_hour,
            decay_charging_per_hour: t.decay_charging_per_hour,
            isolation_seconds: t.isolation_seconds,
            collapse_penalty: t.collapse_penalty,
            fee_first_node: t.fee_first_node,
            fee_later_node: t.fee_later_node,
            fee_world_crossing: t.fee_world_crossing,
            harmonic_w3: t.harmonic_w3,
            device_stream_per_pulse: t.device_stream_per_pulse,
            keeper_threshold: t.keeper_threshold,
        }
    }
}

/// Singleton: the only row has `id` 0.
#[spacetimedb::table(accessor = tuning, public)]
pub struct TuningRow {
    #[primary_key]
    pub id: u32,
    pub values: TuningValues,
}

#[spacetimedb::table(accessor = decay_tick, scheduled(decay_tunnels))]
pub struct DecayTick {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    /// When the previous decay ran (elapsed time is measured from here).
    pub last_at: Timestamp,
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum WorldStatus {
    Active,
    Isolated,
    Collapsed,
}

/// A missing row means Active. Genesis is never Isolated.
#[spacetimedb::table(accessor = world_state, public)]
pub struct WorldState {
    #[primary_key]
    pub world_id: u32,
    pub state: WorldStatus,
    pub isolated_at: Option<Timestamp>,
    pub collapse_at: Option<Timestamp>,
}

#[spacetimedb::table(accessor = collapse_timer, scheduled(collapse_due))]
pub struct CollapseTimer {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub world_id: u32,
}

pub const DECAY_INTERVAL_MS: u64 = 60_000;
const TUNING_ID: u32 = 0;

// ---- Tuning ---------------------------------------------------------------------------

/// The current tuning; a missing row means the defaults.
pub fn tuning(ctx: &ReducerContext) -> Tuning {
    ctx.db.tuning().id().find(TUNING_ID).map(|r| r.values.into()).unwrap_or_default()
}

#[spacetimedb::reducer]
pub fn set_tuning(ctx: &ReducerContext, values: TuningValues) -> Result<(), String> {
    crate::admin::require_admin_in_test_env(ctx)?;
    let t: Tuning = values.into();
    rules::validate(&t)?;
    let row = TuningRow { id: TUNING_ID, values };
    if ctx.db.tuning().id().find(TUNING_ID).is_some() {
        ctx.db.tuning().id().update(row);
    } else {
        ctx.db.tuning().insert(row);
    }
    log::info!("tuning: set by {} to {t:?}", ctx.sender());
    Ok(())
}

// ---- Decay ----------------------------------------------------------------------------

fn after_ms(t: Timestamp, ms: u64) -> Timestamp {
    t + TimeDuration::from_micros(ms as i64 * 1000)
}

/// Idempotent, from the seed path: the decay schedule exists.
pub fn ensure_schedules(ctx: &ReducerContext) {
    if ctx.db.decay_tick().count() == 0 {
        ctx.db.decay_tick().insert(DecayTick {
            scheduled_id: 0,
            scheduled_at: ScheduleAt::Time(after_ms(ctx.timestamp, DECAY_INTERVAL_MS)),
            last_at: ctx.timestamp,
        });
        log::info!("seed: decay schedule created");
    }
}

#[spacetimedb::reducer]
pub fn decay_tunnels(ctx: &ReducerContext, tick: DecayTick) {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("decay_tunnels: ignored call from {} (scheduler only)", ctx.sender());
        return;
    }
    let t = tuning(ctx);
    let elapsed = ctx
        .timestamp
        .duration_since(tick.last_at)
        .map(|d| d.as_secs_f32())
        .unwrap_or(0.0);
    let mut done: Vec<u32> = Vec::new();
    let (mut links, mut charging, mut broken, mut emptied) = (0, 0, 0, 0);
    let tunnels: Vec<_> = ctx.db.tunnel().iter().filter(|x| x.charge > 0.0).collect();
    for tn in tunnels {
        if done.contains(&tn.spire_id) {
            continue;
        }
        // Re-read: an earlier link in this loop may have written this row.
        let Some(tn) = ctx.db.tunnel().spire_id().find(tn.spire_id) else { continue };
        let linked = tn.status == TunnelStatus::Active;
        let rate = if linked { t.decay_active_per_hour } else { t.decay_charging_per_hour };
        let new = rules::decay_step(tn.charge, rate, elapsed);
        done.push(tn.spire_id);
        if let Some(p) = worlds::partner_of(ctx, &tn) {
            done.push(p);
        }
        if linked {
            links += 1;
            if new <= 0.0 {
                let ids = worlds::break_link(ctx, tn.spire_id);
                broken += 1;
                log::info!("decay: link {} broke at 0", ids.iter().map(|id| spire_label(ctx, *id)).collect::<Vec<_>>().join(" ↔ "));
            } else {
                worlds::set_charge(ctx, tn.spire_id, new, None);
            }
        } else {
            charging += 1;
            if new <= 0.0 {
                worlds::set_charge(ctx, tn.spire_id, 0.0, Some(TunnelStatus::Inactive));
                emptied += 1;
            } else {
                worlds::set_charge(ctx, tn.spire_id, new, None);
            }
        }
    }
    if broken + emptied > 0 {
        log::info!("decay: {elapsed:.0} s; {links} links, {charging} charging tunnels; {broken} links broke, {emptied} tunnels emptied");
    }
    update_reachability(ctx);
    ctx.db.decay_tick().insert(DecayTick {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Time(after_ms(ctx.timestamp, DECAY_INTERVAL_MS)),
        last_at: ctx.timestamp,
    });
}

fn spire_label(ctx: &ReducerContext, spire_id: u32) -> String {
    match ctx.db.spire().spire_id().find(spire_id) {
        Some(s) => format!("{:?}({spire_id})@w{}", s.direction, s.world_id),
        None => format!("?({spire_id})"),
    }
}

// ---- Reachability and isolation -------------------------------------------------------

fn genesis_id(ctx: &ReducerContext) -> Option<u32> {
    ctx.db.world().by_coords().filter((0, 0, 0)).next().map(|w| w.world_id)
}

/// The state of a world (a missing row means Active).
pub fn world_status(ctx: &ReducerContext, world_id: u32) -> WorldStatus {
    ctx.db.world_state().world_id().find(world_id).map(|s| s.state).unwrap_or(WorldStatus::Active)
}

/// Recomputes which worlds have a path of Active links to Genesis: unreachable Active worlds
/// become Isolated with a countdown; Isolated or Collapsed worlds with a path again become
/// Active. Called after any link breaks or forms.
pub fn update_reachability(ctx: &ReducerContext) {
    let Some(genesis) = genesis_id(ctx) else { return };
    let mut links: Vec<(u32, u32)> = Vec::new();
    for tn in ctx.db.tunnel().iter() {
        if tn.status != TunnelStatus::Active {
            continue;
        }
        let (Some(w), Some(s)) = (tn.connected_world_id, ctx.db.spire().spire_id().find(tn.spire_id)) else { continue };
        links.push((s.world_id, w));
    }
    let reach = rules::reachable(genesis, &links);
    let isolation = tuning(ctx).isolation_seconds;
    for w in ctx.db.world().iter() {
        if w.world_id == genesis {
            continue;
        }
        let name = worlds::world_name(w.coords());
        let row = ctx.db.world_state().world_id().find(w.world_id);
        let state = row.as_ref().map(|r| r.state).unwrap_or(WorldStatus::Active);
        match (reach.contains(&w.world_id), state) {
            (true, WorldStatus::Isolated) => {
                ctx.db.world_state().world_id().delete(w.world_id);
                log::info!("world: {name} has a path to Genesis again; Active");
            }
            (true, WorldStatus::Collapsed) => {
                ctx.db.world_state().world_id().delete(w.world_id);
                log::info!("world: {name} re-formed; Active again (emission resumes)");
            }
            (false, WorldStatus::Active) => {
                let at = after_ms(ctx.timestamp, isolation as u64 * 1000);
                let r = WorldState { world_id: w.world_id, state: WorldStatus::Isolated, isolated_at: Some(ctx.timestamp), collapse_at: Some(at) };
                if row.is_some() {
                    ctx.db.world_state().world_id().update(r);
                } else {
                    ctx.db.world_state().insert(r);
                }
                ctx.db.collapse_timer().insert(CollapseTimer { scheduled_id: 0, scheduled_at: ScheduleAt::Time(at), world_id: w.world_id });
                log::info!("world: {name} lost its path to Genesis; Isolated, collapses in {isolation} s");
            }
            _ => {}
        }
    }
}

#[spacetimedb::reducer]
pub fn collapse_due(ctx: &ReducerContext, timer: CollapseTimer) {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("collapse_due: ignored call from {} (scheduler only)", ctx.sender());
        return;
    }
    // Stale if the world went back to Active, or was isolated again later (a newer timer).
    let Some(st) = ctx.db.world_state().world_id().find(timer.world_id) else { return };
    let ScheduleAt::Time(at) = timer.scheduled_at else { return };
    if st.state != WorldStatus::Isolated || st.collapse_at != Some(at) {
        return;
    }
    collapse(ctx, timer.world_id);
}

// ---- Collapse -------------------------------------------------------------------------

/// The one collapse (design §6). Streams and transfers touching the world end with the
/// penalty; devices and players on it move to Genesis with the penalty; refunds go to the
/// owner's device (or inventory), capped; sources are deleted; tunnels reset; the world row
/// stays, Collapsed.
pub fn collapse(ctx: &ReducerContext, world_id: u32) {
    let Some(w) = ctx.db.world().world_id().find(world_id) else { return };
    let Some(genesis) = genesis_id(ctx) else { return };
    let name = worlds::world_name(w.coords());
    let penalty = tuning(ctx).collapse_penalty;

    // Streams and transfers first (their packets come back as refunds, applied last).
    let mut c = transfers::collapse_traffic(ctx, world_id, penalty);
    // Devices on the world move to Genesis with the penalty.
    let d = transfers::move_devices_to(ctx, world_id, genesis, penalty);

    // Players on the world move to Genesis; their inventory loses the penalty.
    let coords = w.coords();
    let (mut players, mut inv_lost) = (0, 0u32);
    let on_world: Vec<Player> = ctx.db.player().iter().filter(|p| p.world == coords).collect();
    for p in on_world {
        mining::end_session_of(ctx, p.identity, "world collapsed");
        let (position, rotation) = crate::spawn_pose(ctx);
        if let Some(inv) = ctx.db.inventory().owner().find(p.identity) {
            let (kept, lost) = rules::apply_penalty(&to_samples(&inv.composition), penalty);
            inv_lost += wave::total(&lost);
            ctx.db.inventory().owner().update(Inventory { total_packets: wave::total(&kept), composition: to_wave(&kept), ..inv });
        }
        ctx.db.player().identity().update(Player { world: WorldCoords::GENESIS, position, rotation, ..p });
        players += 1;
    }

    // Refunds, now that devices and players have moved.
    let r = transfers::apply_refunds(ctx, std::mem::take(&mut c.refunds));

    // Sources.
    let ids: Vec<u64> = ctx.db.source().world_id().filter(world_id).map(|s| s.source_id).collect();
    for id in &ids {
        mining::delete_source(ctx, *id, "world collapsed");
    }
    // Tunnels: break any link (both ends), then reset every tunnel on the world.
    let spires: Vec<u32> = ctx.db.spire().world_id().filter(world_id).map(|s| s.spire_id).collect();
    let mut links_broken = 0;
    for id in &spires {
        if ctx.db.tunnel().spire_id().find(*id).is_some_and(|t| t.status == TunnelStatus::Active) {
            worlds::break_link(ctx, *id);
            links_broken += 1;
        }
        worlds::set_charge(ctx, *id, 0.0, Some(TunnelStatus::Inactive));
    }
    ctx.db.world_state().world_id().update(WorldState { world_id, state: WorldStatus::Collapsed, isolated_at: None, collapse_at: None });

    log::info!(
        "collapse: {name}: {} streams and {} transfers ended ({} packets lost to the penalty); {} devices moved to Genesis ({} lost); {players} players moved ({inv_lost} lost from inventories); refunds {} accepted, {} overflow lost; {} sources deleted; {links_broken} links broken",
        c.streams,
        c.transfers,
        c.lost,
        d.devices,
        d.lost,
        r.accepted,
        r.overflow,
        ids.len()
    );
    update_reachability(ctx);
}

fn to_wave(c: &[Sample]) -> Vec<WaveSample> {
    c.iter().map(WaveSample::from).collect()
}

fn to_samples(c: &[WaveSample]) -> Vec<Sample> {
    c.iter().map(Sample::from).collect()
}

/// Packets an inventory can still take (the 300 cap counts landed and in-flight packets).
pub fn inventory_room(inv: &Inventory) -> u32 {
    INVENTORY_CAP.saturating_sub(inv.total_packets + inv.reserved_packets)
}

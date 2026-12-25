//! Slice 3b: crystals, inventory and mining. Server-driven: clients only start and stop
//! mining; every 2 s a scheduled tick extracts packets, which fly to the player and land
//! in the inventory at a scheduled arrival. Pure rules are in `mining_rules`.
//!
//! Scheduling (no global game loop, as in 3a):
//! - `extraction_tick`: one repeating row (every 2 s) per session, carrying `session_id`.
//! - `flight_arrival`: one one-shot row per flight, at its `arrives_at`.
//!
//! Single paths:
//! - `end_session` is the only way a session ends: it deletes the session's
//!   `extraction_tick` rows, then the session. In-flight packets are not cancelled.
//! - `delete_source` is the only way a source is deleted by the module: it ends every
//!   session on that source, then deletes the source. (Owner SQL deletes bypass it; the
//!   next extraction tick then finds the source missing and ends the session.)
//!
//! Capacity: packets are reserved in the inventory when they leave the source and move
//! into the total when they land, so total + reserved never exceeds `INVENTORY_CAP`.

use std::time::Duration;

use spacetimedb::{Identity, ReducerContext, ScheduleAt, Table, TimeDuration, Timestamp};

use crate::mining_rules::{self as rules, EXTRACTION_INTERVAL_MS, FLIGHT_TIME_MS};
use crate::sources::{self, source, Source, WaveSample};
use crate::wave::{self, Sample};
use crate::world::world;
use crate::{player, Player, Vec3};

// ---- Tables ---------------------------------------------------------------------------

/// A crystal lets its owner mine packets of its frequency. One starting crystal per
/// player for now (`choose_starting_crystal`).
#[spacetimedb::table(accessor = crystal, public)]
pub struct Crystal {
    #[primary_key]
    #[auto_inc]
    pub crystal_id: u64,
    #[index(btree)]
    pub owner: Identity,
    /// Hue angle, wrapped; a base color for now.
    pub frequency: f32,
    pub created_at: Timestamp,
}

#[spacetimedb::table(accessor = inventory, public)]
pub struct Inventory {
    #[primary_key]
    pub owner: Identity,
    /// Landed packets, normalized.
    pub composition: Vec<WaveSample>,
    /// Sum of `composition` counts.
    pub total_packets: u32,
    /// Packets in flight to this player.
    pub reserved_packets: u32,
}

/// An active mining session. Ended sessions are deleted (`end_session`).
#[spacetimedb::table(accessor = mining_session, public)]
pub struct MiningSession {
    #[primary_key]
    #[auto_inc]
    pub session_id: u64,
    #[unique]
    pub miner: Identity,
    #[index(btree)]
    pub source_id: u64,
    pub started_at: Timestamp,
    pub packets_extracted: u32,
}

/// Packets flying from a source to their owner. Clients draw it moving from
/// `from_position` to the owner's live position, landing at `arrives_at`.
#[spacetimedb::table(accessor = packet_flight, public)]
pub struct PacketFlight {
    #[primary_key]
    #[auto_inc]
    pub flight_id: u64,
    #[index(btree)]
    pub owner: Identity,
    pub source_id: u64,
    pub composition: Vec<WaveSample>,
    /// The source's live position at departure (world-local).
    pub from_position: Vec3,
    pub departed_at: Timestamp,
    pub arrives_at: Timestamp,
}

/// Repeating every `EXTRACTION_INTERVAL_MS`: one row per session.
#[spacetimedb::table(accessor = extraction_tick, scheduled(extract_packets))]
pub struct ExtractionTick {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    #[index(btree)]
    pub session_id: u64,
}

/// One-shot at a flight's `arrives_at`.
#[spacetimedb::table(accessor = flight_arrival, scheduled(land_flight))]
pub struct FlightArrival {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub flight_id: u64,
}

// ---- Helpers --------------------------------------------------------------------------

fn v3(v: [f32; 3]) -> Vec3 { Vec3 { x: v[0], y: v[1], z: v[2] } }
fn arr(v: &Vec3) -> [f32; 3] { [v.x, v.y, v.z] }
fn to_samples(c: &[WaveSample]) -> Vec<Sample> { c.iter().map(Sample::from).collect() }
fn to_wave(c: &[Sample]) -> Vec<WaveSample> { c.iter().map(WaveSample::from).collect() }

fn from_scheduler(ctx: &ReducerContext, name: &str) -> bool {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("{name}: ignored call from {} (scheduler only)", ctx.sender());
        return false;
    }
    true
}

fn crystal_frequencies(ctx: &ReducerContext, owner: Identity) -> Vec<f32> {
    ctx.db.crystal().owner().filter(owner).map(|c| c.frequency).collect()
}

/// The world id of a player's world coordinates, if that world exists.
fn player_world_id(ctx: &ReducerContext, p: &Player) -> Option<u32> {
    ctx.db.world().by_coords().filter((p.world.x, p.world.y, p.world.z)).next().map(|w| w.world_id)
}

fn name_of(ctx: &ReducerContext, id: Identity) -> String {
    ctx.db
        .player()
        .identity()
        .find(id)
        .and_then(|p| p.name)
        .unwrap_or_else(|| id.to_string())
}

/// The mining checks shared by `start_mining` and every extraction tick, in order:
/// source exists, same world as the player, live position within range, and a sample
/// matching a held crystal. Returns the source or the reason it fails.
fn check_source(
    ctx: &ReducerContext,
    p: &Player,
    crystals: &[f32],
    source_id: u64,
) -> Result<Source, String> {
    let s = ctx
        .db
        .source()
        .source_id()
        .find(source_id)
        .ok_or_else(|| format!("source {source_id} not found"))?;
    if player_world_id(ctx, p) != Some(s.world_id) {
        return Err(format!("source {source_id} is in another world"));
    }
    let at = sources::live_position(&s, ctx.timestamp);
    if !rules::in_range(arr(&p.position), at) {
        let d = crate::geom::length(crate::geom::sub(arr(&p.position), at));
        return Err(format!("source {source_id} out of range ({d:.1} > {})", rules::MINING_RANGE));
    }
    if !rules::has_match(crystals, &to_samples(&s.composition)) {
        return Err(format!("source {source_id} has no packets matching your crystals"));
    }
    Ok(s)
}

/// The one way a session ends: deletes its `extraction_tick` rows, then the session row.
/// In-flight packets are not cancelled.
pub fn end_session(ctx: &ReducerContext, session: &MiningSession, reason: &str) {
    for t in ctx.db.extraction_tick().session_id().filter(session.session_id) {
        ctx.db.extraction_tick().scheduled_id().delete(t.scheduled_id);
    }
    ctx.db.mining_session().session_id().delete(session.session_id);
    log::info!(
        "mining: session {} of {} on source {} ended after {} packets: {reason}",
        session.session_id,
        name_of(ctx, session.miner),
        session.source_id,
        session.packets_extracted
    );
}

/// The one way the module deletes a source: ends every session on it, then deletes it.
pub fn delete_source(ctx: &ReducerContext, source_id: u64, reason: &str) {
    let sessions: Vec<MiningSession> = ctx.db.mining_session().source_id().filter(source_id).collect();
    for s in &sessions {
        end_session(ctx, s, &format!("source {source_id} deleted ({reason})"));
    }
    ctx.db.source().source_id().delete(source_id);
}

// ---- Reducers -------------------------------------------------------------------------

/// Gives the caller their starting crystal, of one of the six base colors. Once only.
/// Also creates the caller's empty inventory if missing.
#[spacetimedb::reducer]
pub fn choose_starting_crystal(ctx: &ReducerContext, frequency: f32) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    if ctx.db.player().identity().find(sender).is_none() {
        return Err("No player row for this identity (join first)".into());
    }
    if ctx.db.crystal().owner().filter(sender).next().is_some() {
        return Err("You already have a starting crystal".into());
    }
    let Some(&(base, name)) = wave::BASE_FREQUENCIES.iter().find(|(f, _)| wave::same_mode(*f, frequency))
    else {
        return Err(format!("Frequency {frequency} is not one of the six base colors"));
    };
    ctx.db.crystal().insert(Crystal { crystal_id: 0, owner: sender, frequency: base, created_at: ctx.timestamp });
    if ctx.db.inventory().owner().find(sender).is_none() {
        ctx.db.inventory().insert(Inventory {
            owner: sender,
            composition: Vec::new(),
            total_packets: 0,
            reserved_packets: 0,
        });
    }
    log::info!("mining: {} chose a {name} crystal", name_of(ctx, sender));
    Ok(())
}

/// Starts mining `source_id`. Ends the caller's current session first.
#[spacetimedb::reducer]
pub fn start_mining(ctx: &ReducerContext, source_id: u64) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let p = ctx.db.player().identity().find(sender).ok_or("No player row for this identity")?;
    let crystals = crystal_frequencies(ctx, sender);
    if crystals.is_empty() {
        return Err("You have no crystal (choose a starting crystal first)".into());
    }
    check_source(ctx, &p, &crystals, source_id)?;
    let inv = ctx.db.inventory().owner().find(sender).ok_or("No inventory row")?;
    if rules::free_capacity(inv.total_packets, inv.reserved_packets) == 0 {
        return Err(format!("Inventory full ({} / {})", inv.total_packets + inv.reserved_packets, rules::INVENTORY_CAP));
    }

    if let Some(old) = ctx.db.mining_session().miner().find(sender) {
        end_session(ctx, &old, "replaced by a new session");
    }
    let session = ctx.db.mining_session().insert(MiningSession {
        session_id: 0,
        miner: sender,
        source_id,
        started_at: ctx.timestamp,
        packets_extracted: 0,
    });
    ctx.db.extraction_tick().insert(ExtractionTick {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Interval(TimeDuration::from(Duration::from_millis(EXTRACTION_INTERVAL_MS))),
        session_id: session.session_id,
    });
    log::info!("mining: session {} of {} started on source {source_id}", session.session_id, name_of(ctx, sender));
    Ok(())
}

/// Ends the caller's session, if any. Not an error when there is none.
#[spacetimedb::reducer]
pub fn stop_mining(ctx: &ReducerContext) {
    if let Some(s) = ctx.db.mining_session().miner().find(ctx.sender()) {
        end_session(ctx, &s, "stopped by the player");
    }
}

/// Called from `client_disconnected`: ends the caller's session.
pub fn on_disconnect(ctx: &ReducerContext, who: Identity) {
    end_session_of(ctx, who, "miner disconnected");
}

/// Ends `who`'s session, if any, through `end_session` (disconnect, travel).
pub fn end_session_of(ctx: &ReducerContext, who: Identity, reason: &str) {
    if let Some(s) = ctx.db.mining_session().miner().find(who) {
        end_session(ctx, &s, reason);
    }
}

// ---- Extraction -----------------------------------------------------------------------

#[spacetimedb::reducer]
pub fn extract_packets(ctx: &ReducerContext, tick: ExtractionTick) {
    if !from_scheduler(ctx, "extract_packets") {
        return;
    }
    let Some(session) = ctx.db.mining_session().session_id().find(tick.session_id) else {
        // Orphan tick (should not happen: end_session deletes ticks first). Remove it.
        log::warn!("extract_packets: no session {}; removing its tick", tick.session_id);
        ctx.db.extraction_tick().scheduled_id().delete(tick.scheduled_id);
        return;
    };
    if let Err(reason) = extract_once(ctx, &session) {
        end_session(ctx, &session, &reason);
    }
}

/// One tick of one session. `Err(reason)` means the session must end.
fn extract_once(ctx: &ReducerContext, session: &MiningSession) -> Result<(), String> {
    let p = ctx.db.player().identity().find(session.miner).ok_or("player row missing")?;
    let crystals = crystal_frequencies(ctx, session.miner);
    if crystals.is_empty() {
        return Err("no crystal".into());
    }
    let s = check_source(ctx, &p, &crystals, session.source_id)?;
    let inv = ctx.db.inventory().owner().find(session.miner).ok_or("inventory row missing")?;
    let free = rules::free_capacity(inv.total_packets, inv.reserved_packets);
    if free == 0 {
        return Err("inventory full".into());
    }

    let take = rules::take_packets(&crystals, &to_samples(&s.composition), free);
    let n = wave::total(&take.taken);
    if n == 0 {
        return Err("no matching packets".into());
    }

    // Source loses exactly what was taken.
    let from = sources::live_position(&s, ctx.timestamp);
    let source_id = s.source_id;
    let source_empty = take.remaining.is_empty();
    if !source_empty {
        ctx.db.source().source_id().update(Source {
            total_packets: wave::total(&take.remaining),
            composition: to_wave(&take.remaining),
            ..s
        });
    }

    // Reserve, then fly.
    let (reserved, n) = rules::reserve(inv.total_packets, inv.reserved_packets, n);
    let total_after = inv.total_packets;
    ctx.db.inventory().owner().update(Inventory { reserved_packets: reserved, ..inv });
    let arrives = ctx.timestamp + TimeDuration::from(Duration::from_millis(FLIGHT_TIME_MS));
    let flight = ctx.db.packet_flight().insert(PacketFlight {
        flight_id: 0,
        owner: session.miner,
        source_id,
        composition: to_wave(&take.taken),
        from_position: v3(from),
        departed_at: ctx.timestamp,
        arrives_at: arrives,
    });
    ctx.db.flight_arrival().insert(FlightArrival {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Time(arrives),
        flight_id: flight.flight_id,
    });
    let extracted = session.packets_extracted + n;
    ctx.db.mining_session().session_id().update(MiningSession {
        session_id: session.session_id,
        miner: session.miner,
        source_id: session.source_id,
        started_at: session.started_at,
        packets_extracted: extracted,
    });
    log::info!(
        "mining: session {} took {} from source {source_id} (flight {}), inventory {} + {} reserved",
        session.session_id,
        wave::describe(&take.taken),
        flight.flight_id,
        total_after,
        reserved
    );

    if source_empty {
        delete_source(ctx, source_id, "mined out");
    } else if rules::free_capacity(total_after, reserved) == 0 {
        if let Some(cur) = ctx.db.mining_session().session_id().find(session.session_id) {
            end_session(ctx, &cur, "inventory full");
        }
    }
    Ok(())
}

// ---- Arrival --------------------------------------------------------------------------

#[spacetimedb::reducer]
pub fn land_flight(ctx: &ReducerContext, arrival: FlightArrival) {
    if !from_scheduler(ctx, "land_flight") {
        return;
    }
    let Some(f) = ctx.db.packet_flight().flight_id().find(arrival.flight_id) else {
        log::warn!("land_flight: flight {} not found; skipped", arrival.flight_id);
        return;
    };
    let n = f.composition.iter().map(|w| w.count).sum::<u32>();
    match ctx.db.inventory().owner().find(f.owner) {
        Some(inv) => {
            let mut merged = to_samples(&inv.composition);
            merged.extend(to_samples(&f.composition));
            let merged = wave::normalize(&merged);
            let (total, reserved) = rules::land(inv.total_packets, inv.reserved_packets, n);
            if total != wave::total(&merged) {
                log::warn!(
                    "land_flight: inventory of {} total {total} != composition sum {}",
                    f.owner,
                    wave::total(&merged)
                );
            }
            ctx.db.inventory().owner().update(Inventory {
                composition: to_wave(&merged),
                total_packets: total,
                reserved_packets: reserved,
                ..inv
            });
            log::info!(
                "mining: flight {} landed {} for {}, inventory {total} + {reserved} reserved",
                f.flight_id,
                wave::describe(&to_samples(&f.composition)),
                name_of(ctx, f.owner)
            );
        }
        None => log::error!("land_flight: flight {} owner {} has no inventory; packets lost", f.flight_id, f.owner),
    }
    ctx.db.packet_flight().flight_id().delete(f.flight_id);
}

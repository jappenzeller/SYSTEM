//! Slice 4: storage devices, transfers, routing and tunnel charging. Pure rules are in
//! `transfer_rules`.
//!
//! A transfer is planned in full when it is sent: the route (spire ids), the waypoints
//! (start, each sphere, the device) and the arrival time at each. One `transfer_step`
//! one-shot row is pending per transfer, at the next waypoint's arrival time; each step
//! schedules the following one.
//!
//! - At a sphere: its tunnel gains `CHARGE_PER_PACKET` per packet of the tunnel's color
//!   (`same_mode`); white tunnels gain nothing. Capped at 100; `Inactive` → `Charging`
//!   when any charge was added.
//! - At the device: the composition moves from `reserved` into `composition`, and the
//!   transfer row is deleted.
//!
//! Capacity is reserved at send: the inventory loses the composition at once, and the
//! device's `reserved` gains it, so landed + reserved per color never exceeds 1000.
//! Routing is built per transfer from the world's `spire` rows; nothing is cached.

use std::time::Duration;

use spacetimedb::{Identity, ReducerContext, ScheduleAt, Table, TimeDuration, Timestamp};

use crate::geom::V3;
use crate::mining::{inventory, Inventory};
use crate::sources::WaveSample;
use crate::transfer_rules::{self as rules, SPHERE_DWELL_MS};
use crate::wave::{self, Sample};
use crate::world::{spire, tunnel, world, Spire, Tunnel, TunnelStatus};
use crate::{player, Vec3};

// ---- Tables ---------------------------------------------------------------------------

/// A player's storage device. One per player, placed at the player's position.
#[spacetimedb::table(accessor = storage_device, public)]
pub struct StorageDevice {
    #[primary_key]
    #[auto_inc]
    pub device_id: u64,
    #[unique]
    pub owner: Identity,
    #[index(btree)]
    pub world_id: u32,
    /// World-local, the player's position when placed (radius 301).
    pub position: Vec3,
    /// Landed packets, normalized.
    pub composition: Vec<WaveSample>,
    /// Packets in transit to this device, normalized.
    pub reserved: Vec<WaveSample>,
    pub capacity_per_color: u32,
    pub created_at: Timestamp,
}

/// Packets on their way to a storage device. Planned in full at send; deleted on delivery.
/// Clients draw it moving along `waypoints`, reaching waypoint i at `arrival_times[i]`.
#[spacetimedb::table(accessor = transfer, public)]
pub struct Transfer {
    #[primary_key]
    #[auto_inc]
    pub transfer_id: u64,
    #[index(btree)]
    pub owner: Identity,
    pub device_id: u64,
    pub world_id: u32,
    pub composition: Vec<WaveSample>,
    /// Spire ids, in order (at least one).
    pub route: Vec<u32>,
    /// The start (player position), each route sphere, then the device position.
    pub waypoints: Vec<Vec3>,
    /// One per waypoint; the first is the send time.
    pub arrival_times: Vec<Timestamp>,
    /// Index of the next waypoint to be reached.
    pub next_waypoint: u32,
}

/// One-shot at a transfer's next waypoint arrival.
#[spacetimedb::table(accessor = transfer_step, scheduled(advance_transfer))]
pub struct TransferStep {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub transfer_id: u64,
}

// ---- Helpers --------------------------------------------------------------------------

fn arr(v: &Vec3) -> V3 { [v.x, v.y, v.z] }
fn to_samples(c: &[WaveSample]) -> Vec<Sample> { c.iter().map(Sample::from).collect() }
fn to_wave(c: &[Sample]) -> Vec<WaveSample> { c.iter().map(WaveSample::from).collect() }

fn name_of(ctx: &ReducerContext, id: Identity) -> String {
    ctx.db.player().identity().find(id).and_then(|p| p.name).unwrap_or_else(|| id.to_string())
}

fn spire_label(ctx: &ReducerContext, spire_id: u32) -> String {
    match ctx.db.spire().spire_id().find(spire_id) {
        Some(s) => format!("{:?}({spire_id})", s.direction),
        None => format!("?({spire_id})"),
    }
}

fn route_label(ctx: &ReducerContext, route: &[u32]) -> String {
    route.iter().map(|&id| spire_label(ctx, id)).collect::<Vec<_>>().join(" → ")
}

fn player_world_id(ctx: &ReducerContext, who: Identity) -> Result<(u32, Vec3), String> {
    let p = ctx.db.player().identity().find(who).ok_or("No player row for this identity (join first)")?;
    let w = ctx
        .db
        .world()
        .by_coords()
        .filter((p.world.x, p.world.y, p.world.z))
        .next()
        .ok_or("Your world does not exist")?;
    Ok((w.world_id, p.position))
}

fn schedule_step(ctx: &ReducerContext, transfer_id: u64, at: Timestamp) {
    ctx.db.transfer_step().insert(TransferStep {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Time(at),
        transfer_id,
    });
}

// ---- Reducers -------------------------------------------------------------------------

/// Places the caller's storage device at their position. Once per player.
#[spacetimedb::reducer]
pub fn place_storage(ctx: &ReducerContext) -> Result<(), String> {
    let sender = ctx.sender();
    let (world_id, position) = player_world_id(ctx, sender)?;
    if ctx.db.storage_device().owner().find(sender).is_some() {
        return Err("You already have a storage device".into());
    }
    let d = ctx.db.storage_device().insert(StorageDevice {
        device_id: 0,
        owner: sender,
        world_id,
        position,
        composition: Vec::new(),
        reserved: Vec::new(),
        capacity_per_color: rules::DEVICE_CAPACITY_PER_COLOR,
        created_at: ctx.timestamp,
    });
    log::info!(
        "storage: {} placed device {} at ({:.1}, {:.1}, {:.1})",
        name_of(ctx, sender),
        d.device_id,
        position.x,
        position.y,
        position.z
    );
    Ok(())
}

/// Sends `composition` from the caller's inventory to their storage device. The whole
/// trip is planned now; see the module doc.
#[spacetimedb::reducer]
pub fn send_to_storage(ctx: &ReducerContext, composition: Vec<WaveSample>) -> Result<(), String> {
    let sender = ctx.sender();
    let send = wave::normalize(&to_samples(&composition));
    let n = wave::total(&send);
    if n == 0 {
        return Err("Nothing to send".into());
    }
    let (world_id, start) = player_world_id(ctx, sender)?;
    let device = ctx.db.storage_device().owner().find(sender).ok_or("You have no storage device")?;
    if device.world_id != world_id {
        return Err("Your storage device is in another world".into());
    }
    let inv = ctx.db.inventory().owner().find(sender).ok_or("You have no inventory")?;
    let inv_after = rules::subtract(&to_samples(&inv.composition), &send).map_err(|e| format!("Can't send: {e}"))?;
    let landed = to_samples(&device.composition);
    let reserved = to_samples(&device.reserved);
    rules::fits_capacity(&landed, &reserved, &send).map_err(|e| format!("Can't send: {e}"))?;

    // Route: nearest sphere to the player, nearest to the device, shortest path between.
    let spires: Vec<Spire> = ctx.db.spire().world_id().filter(world_id).collect();
    let positions: Vec<V3> = spires.iter().map(|s| arr(&s.sphere_position)).collect();
    let from = rules::nearest(&positions, arr(&start)).ok_or("Your world has no spires")?;
    let to = rules::nearest(&positions, arr(&device.position)).ok_or("Your world has no spires")?;
    let path = rules::shortest_path(&positions, from, to).ok_or("No route to your storage device")?;
    let route: Vec<u32> = path.iter().map(|&i| spires[i].spire_id).collect();

    let mut waypoints = vec![start];
    waypoints.extend(path.iter().map(|&i| spires[i].sphere_position));
    waypoints.push(device.position);
    let wp: Vec<V3> = waypoints.iter().map(arr).collect();
    let arrival_times: Vec<Timestamp> = rules::arrival_offsets_ms(&wp, SPHERE_DWELL_MS)
        .into_iter()
        .map(|ms| ctx.timestamp + TimeDuration::from(Duration::from_millis(ms)))
        .collect();

    // Commit: inventory loses it now, device reserves it, transfer and first step.
    let total_after = wave::total(&inv_after);
    ctx.db.inventory().owner().update(Inventory {
        composition: to_wave(&inv_after),
        total_packets: total_after,
        ..inv
    });
    let mut new_reserved = reserved;
    new_reserved.extend(send.iter().copied());
    ctx.db.storage_device().device_id().update(StorageDevice {
        reserved: to_wave(&wave::normalize(&new_reserved)),
        ..device
    });
    let first_at = arrival_times[1];
    let eta_ms = (arrival_times.last().unwrap().to_micros_since_unix_epoch() - ctx.timestamp.to_micros_since_unix_epoch()) / 1000;
    let t = ctx.db.transfer().insert(Transfer {
        transfer_id: 0,
        owner: sender,
        device_id: device.device_id,
        world_id,
        composition: to_wave(&send),
        route: route.clone(),
        waypoints,
        arrival_times,
        next_waypoint: 1,
    });
    schedule_step(ctx, t.transfer_id, first_at);
    log::info!(
        "transfer: {} sent {} as transfer {} to device {}, route {}, arrives in {} ms; inventory now {}",
        name_of(ctx, sender),
        wave::describe(&send),
        t.transfer_id,
        t.device_id,
        route_label(ctx, &route),
        eta_ms,
        total_after
    );
    Ok(())
}

// ---- Steps ----------------------------------------------------------------------------

#[spacetimedb::reducer]
pub fn advance_transfer(ctx: &ReducerContext, step: TransferStep) {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("advance_transfer: ignored call from {} (scheduler only)", ctx.sender());
        return;
    }
    let Some(t) = ctx.db.transfer().transfer_id().find(step.transfer_id) else {
        log::warn!("advance_transfer: transfer {} not found; skipped", step.transfer_id);
        return;
    };
    let i = t.next_waypoint as usize;
    let last = t.waypoints.len().saturating_sub(1);
    if i == 0 || i > last || t.arrival_times.len() != t.waypoints.len() || t.route.len() + 2 != t.waypoints.len() {
        log::error!("advance_transfer: transfer {} is malformed (next {i}, {} waypoints); deleted", t.transfer_id, t.waypoints.len());
        ctx.db.transfer().transfer_id().delete(t.transfer_id);
        return;
    }
    let late_ms = (ctx.timestamp.to_micros_since_unix_epoch() - t.arrival_times[i].to_micros_since_unix_epoch()) / 1000;

    if i < last {
        // A sphere: charge its tunnel with matching packets, then schedule the next step.
        let spire_id = t.route[i - 1];
        charge_tunnel(ctx, spire_id, &to_samples(&t.composition), t.transfer_id, late_ms);
        let next_at = t.arrival_times[i + 1];
        ctx.db.transfer().transfer_id().update(Transfer { next_waypoint: t.next_waypoint + 1, ..t });
        schedule_step(ctx, step.transfer_id, next_at);
    } else {
        deliver(ctx, t, late_ms);
    }
}

fn charge_tunnel(ctx: &ReducerContext, spire_id: u32, composition: &[Sample], transfer_id: u64, late_ms: i64) {
    let (Some(s), Some(tn)) = (ctx.db.spire().spire_id().find(spire_id), ctx.db.tunnel().spire_id().find(spire_id)) else {
        log::warn!("transfer {transfer_id}: spire or tunnel {spire_id} missing; no charge");
        return;
    };
    let add = rules::charge_for(composition, s.direction.tunnel_frequency());
    let before = tn.charge;
    if add > 0.0 {
        let charge = rules::apply_charge(tn.charge, add);
        let status = if tn.status == TunnelStatus::Inactive { TunnelStatus::Charging } else { tn.status };
        ctx.db.tunnel().spire_id().update(Tunnel { charge, status, ..tn });
        log::info!(
            "transfer {transfer_id}: at {} (+{late_ms} ms), tunnel {:.1} → {charge:.1} ({status:?})",
            spire_label(ctx, spire_id),
            before
        );
    } else {
        log::info!(
            "transfer {transfer_id}: at {} (+{late_ms} ms), no matching packets; tunnel stays {before:.1} ({:?})",
            spire_label(ctx, spire_id),
            tn.status
        );
    }
}

fn deliver(ctx: &ReducerContext, t: Transfer, late_ms: i64) {
    let comp = to_samples(&t.composition);
    match ctx.db.storage_device().device_id().find(t.device_id) {
        Some(d) => {
            let reserved = match rules::subtract(&to_samples(&d.reserved), &comp) {
                Ok(r) => r,
                Err(e) => {
                    log::error!("transfer {}: device {} reserved mismatch ({e}); reserved cleared for it", t.transfer_id, d.device_id);
                    to_samples(&d.reserved)
                        .into_iter()
                        .map(|mut s| {
                            s.count = s.count.saturating_sub(rules::count_of(&comp, s.frequency));
                            s
                        })
                        .collect()
                }
            };
            let mut landed = to_samples(&d.composition);
            landed.extend(comp.iter().copied());
            let landed = wave::normalize(&landed);
            let reserved = wave::normalize(&reserved);
            log::info!(
                "transfer {}: delivered {} to device {} (+{late_ms} ms); device holds {} ({} reserved)",
                t.transfer_id,
                wave::describe(&comp),
                d.device_id,
                wave::describe(&landed),
                wave::total(&reserved)
            );
            ctx.db.storage_device().device_id().update(StorageDevice {
                composition: to_wave(&landed),
                reserved: to_wave(&reserved),
                ..d
            });
        }
        None => log::error!("transfer {}: device {} not found; {} lost", t.transfer_id, t.device_id, wave::describe(&comp)),
    }
    ctx.db.transfer().transfer_id().delete(t.transfer_id);
}

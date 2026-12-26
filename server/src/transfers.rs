//! Slices 4, 5 and 5b: storage devices, streams, network transfers, cross-world routing, the
//! network fee and tunnel charging. Pure rules are in `transfer_rules` and `packet_path`.
//!
//! Slice 5b: `send_to_storage` and `charge_tunnel` start an `outbound_stream` (one per
//! player). One `stream_pulse` one-shot row, rescheduled to the next 2 s grid instant while
//! any stream exists, drives all streams: each pulse a stream emits up to
//! `STREAM_PACKETS_PER_PULSE` packets as one network transfer from the player's current
//! position and world, routed then. No route (or, for a charge, a full tunnel or another
//! world) stops the stream and returns the rest. `cancel_stream` does the same on request.
//!
//! A network transfer is planned in full when it is emitted: the route (spire ids, possibly
//! on several worlds), the waypoints with the world of each, and the arrival time at each
//! (`packet_path::timeline`: rise / arc / drop at 5 u/s, departures on the 2 s and 10 s
//! pulses). One `network_transfer_step` one-shot row is pending per transfer, at the next
//! waypoint's arrival time; each step schedules the following one. Transfers arriving at the
//! same node at the same instant are handled together, in transfer id (send) order, by the
//! first of their steps to run; the others' steps then find they are stale and do nothing.
//! Pooling (the same node, next node and departure) is derived by clients; rows never merge.
//!
//! - At every sphere (any world): `transfer_rules::network_fee` takes the tunnel's matching
//!   packets it still needs (`absorb_at`). The transfer shrinks, and so does what its
//!   destination has reserved for it. An emptied transfer ends there.
//! - Kind `Storage`, at the device: the rest moves from the device's `reserved` into its
//!   `composition`.
//! - Kind `Charge` (`charge_tunnel`): the route is one sphere; what the tunnel didn't take
//!   returns down to the player's inventory.
//!
//! Capacity is reserved when a stream starts: the inventory loses the composition at once
//! and its `reserved_packets` gains it (outbound packets still count against the 300 cap, so
//! a cancel can always return them); for Storage the device's `reserved` gains it too. A
//! Storage emission releases the inventory's share of that batch; a Charge transfer keeps it
//! until its leftovers return. Routing is built per transfer from the `spire` and `tunnel` rows; nothing is
//! cached.
//!
//! Migration note: 2.19 auto-migration can append a column only with a constant
//! `#[default(..)]` (and it disconnects all clients); a `Vec` column can't have one. Slice 5
//! needs the world of every waypoint, so transfers moved to the new `network_transfer` table.
//! The slice 4 `transfer` and `transfer_step` tables are kept unchanged and unused.

use spacetimedb::rand::Rng;
use spacetimedb::{Identity, ReducerContext, ScheduleAt, SpacetimeType, Table, Timestamp};

use crate::geom::V3;
use crate::living::{self, inventory_room};
use crate::living_rules;
use crate::mining::{inventory, Inventory};
use crate::sources::WaveSample;
use crate::packet_path::{self as path, PULSE_SHORT_MS, STREAM_PACKETS_PER_PULSE};
use crate::transfer_rules::{self as rules, Node};
use crate::wave::{self, Sample};
use crate::world::{self as worlds, spire, tunnel, world, Spire, TunnelStatus};
use crate::{player, Vec3};

// ---- Tables ---------------------------------------------------------------------------

/// A player's storage device. One per player, on the world where it was placed.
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

/// Slice 4 transfer table. Kept unchanged (2.19 can't add the per-waypoint world column to
/// it); no longer written. See `NetworkTransfer`.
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
    pub route: Vec<u32>,
    pub waypoints: Vec<Vec3>,
    pub arrival_times: Vec<Timestamp>,
    pub next_waypoint: u32,
}

/// Slice 4 schedule. Kept unchanged; no longer written.
#[spacetimedb::table(accessor = transfer_step, scheduled(advance_transfer))]
pub struct TransferStep {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub transfer_id: u64,
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum TransferKind {
    /// To the owner's storage device.
    Storage,
    /// Up to a tunnel (`charge_tunnel`); leftovers return to the owner's inventory.
    Charge,
}

/// Packets moving through the network. Planned in full at send; deleted on delivery (or when
/// fees use it up). Clients draw it along `waypoints`, reaching waypoint i on world
/// `waypoint_worlds[i]` at `arrival_times[i]`. A leg whose two waypoints are on different
/// worlds is a tunnel crossing.
#[spacetimedb::table(accessor = network_transfer, public)]
pub struct NetworkTransfer {
    #[primary_key]
    #[auto_inc]
    pub transfer_id: u64,
    #[index(btree)]
    pub owner: Identity,
    pub kind: TransferKind,
    /// Destination device (Storage); `None` for Charge.
    pub device_id: Option<u64>,
    pub composition: Vec<WaveSample>,
    /// Spire ids, in order (at least one). Spire ids are global, so each also names a world.
    pub route: Vec<u32>,
    /// The start, each route sphere, then the end (device, or the player for Charge).
    pub waypoints: Vec<Vec3>,
    /// The world id of each waypoint.
    pub waypoint_worlds: Vec<u32>,
    /// One per waypoint; the first is the send time.
    pub arrival_times: Vec<Timestamp>,
    /// Index of the next waypoint to be reached.
    pub next_waypoint: u32,
}

/// One-shot at a network transfer's next waypoint arrival.
#[spacetimedb::table(accessor = network_transfer_step, scheduled(advance_network_transfer))]
pub struct NetworkTransferStep {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
    pub transfer_id: u64,
}

/// A player's send in progress (slice 5b): what is still to leave, a few packets per pulse.
/// One per player; deleted when empty, stopped or cancelled.
#[spacetimedb::table(accessor = outbound_stream, public)]
pub struct OutboundStream {
    #[primary_key]
    pub owner: Identity,
    pub kind: TransferKind,
    /// Storage: the destination device.
    pub device_id: Option<u64>,
    /// Charge: the tunnel's spire.
    pub spire_id: Option<u32>,
    /// Packets not yet emitted, normalized.
    pub remaining: Vec<WaveSample>,
    /// Packets the stream started with.
    pub total_packets: u32,
    /// Transfers emitted so far.
    pub transfers_emitted: u32,
    pub created_at: Timestamp,
}

/// One-shot at the next 2 s grid instant while any stream exists; drives all streams.
#[spacetimedb::table(accessor = stream_pulse, scheduled(pulse_streams))]
pub struct StreamPulse {
    #[primary_key]
    #[auto_inc]
    pub scheduled_id: u64,
    pub scheduled_at: ScheduleAt,
}

/// M1a: where a device stream goes: another device of the same owner, or a tunnel (charge).
#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum DeviceTarget {
    Device(u64),
    Tunnel(u32),
}

/// M1a: a storage device sending (`send_from_storage`): what is still to leave, up to
/// `device_stream_per_pulse` packets per pulse. One per device. The packets left the device's
/// `composition` into its `reserved` when the stream started.
#[spacetimedb::table(accessor = device_stream, public)]
pub struct DeviceStream {
    #[primary_key]
    pub device_id: u64,
    #[index(btree)]
    pub owner: Identity,
    pub target: DeviceTarget,
    /// Packets not yet emitted, normalized.
    pub remaining: Vec<WaveSample>,
    pub total_packets: u32,
    pub transfers_emitted: u32,
    pub created_at: Timestamp,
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
        Some(s) => format!("{}({spire_id})@w{}", s.direction, s.world_id),
        None => format!("?({spire_id})"),
    }
}

fn route_label(ctx: &ReducerContext, route: &[u32]) -> String {
    route.iter().map(|&id| spire_label(ctx, id)).collect::<Vec<_>>().join(" → ")
}

/// The caller's world id and position.
pub fn player_world(ctx: &ReducerContext, who: Identity) -> Result<(u32, Vec3), String> {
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
    ctx.db.network_transfer_step().insert(NetworkTransferStep {
        scheduled_id: 0,
        scheduled_at: ScheduleAt::Time(at),
        transfer_id,
    });
}

/// The cross-world graph from the spire and tunnel rows: every sphere of every world, and
/// one link per Active tunnel to the opposite tunnel on its linked world.
struct Graph {
    spires: Vec<Spire>,
    nodes: Vec<Node>,
    links: Vec<(usize, usize)>,
}

impl Graph {
    fn build(ctx: &ReducerContext) -> Graph {
        let spires: Vec<Spire> = ctx.db.spire().iter().collect();
        let nodes = spires.iter().map(|s| Node { world: s.world_id, pos: arr(&s.sphere_position) }).collect();
        let index_of = |world_id: u32, d: worlds::Direction| spires.iter().position(|s| s.world_id == world_id && s.direction == d);
        let mut links = Vec::new();
        for (i, s) in spires.iter().enumerate() {
            let Some(t) = ctx.db.tunnel().spire_id().find(s.spire_id) else { continue };
            if t.status != TunnelStatus::Active {
                continue;
            }
            let Some(w) = t.connected_world_id else { continue };
            if let Some(j) = index_of(w, s.direction.opposite()) {
                if i < j {
                    links.push((i, j));
                } else if !links.contains(&(j, i)) {
                    links.push((j, i));
                }
            }
        }
        Graph { spires, nodes, links }
    }

    fn nearest_on(&self, world_id: u32, p: V3) -> Option<usize> {
        let idx: Vec<usize> = (0..self.nodes.len()).filter(|&i| self.nodes[i].world == world_id).collect();
        let positions: Vec<V3> = idx.iter().map(|&i| self.nodes[i].pos).collect();
        rules::nearest(&positions, p).map(|k| idx[k])
    }
}

fn ms_of(t: Timestamp) -> u64 { (t.to_micros_since_unix_epoch() / 1000).max(0) as u64 }
fn ts_of(ms: u64) -> Timestamp { Timestamp::from_micros_since_unix_epoch(ms as i64 * 1000) }

/// Inserts a network transfer emitted at `emit_ms` and its first step, after the caller has
/// committed the reservations. The timeline is `packet_path::timeline`. Returns the row.
#[allow(clippy::too_many_arguments)]
fn launch(
    ctx: &ReducerContext,
    owner: Identity,
    kind: TransferKind,
    device_id: Option<u64>,
    send: &[Sample],
    route: Vec<u32>,
    waypoints: Vec<(u32, Vec3)>,
    emit_ms: u64,
) -> NetworkTransfer {
    let wp: Vec<(u32, V3)> = waypoints.iter().map(|(w, p)| (*w, arr(p))).collect();
    let arrival_times: Vec<Timestamp> = path::timeline(&wp, emit_ms).into_iter().map(ts_of).collect();
    let first_at = arrival_times[1];
    let t = ctx.db.network_transfer().insert(NetworkTransfer {
        transfer_id: 0,
        owner,
        kind,
        device_id,
        composition: to_wave(send),
        route,
        waypoints: waypoints.iter().map(|(_, p)| *p).collect(),
        waypoint_worlds: waypoints.iter().map(|(w, _)| *w).collect(),
        arrival_times,
        next_waypoint: 1,
    });
    schedule_step(ctx, t.transfer_id, first_at);
    t
}

/// "emit 12:00:04.000; dep 04.000 → +G(1)@w1 05.800; dep 10.000 → ...": the planned
/// departures (derived as arrival − leg time) and arrivals, seconds within the minute.
fn plan_label(ctx: &ReducerContext, t: &NetworkTransfer) -> String {
    let wp: Vec<(u32, V3)> = t.waypoints.iter().zip(&t.waypoint_worlds).map(|(p, w)| (*w, arr(p))).collect();
    let arrivals: Vec<u64> = t.arrival_times.iter().map(|x| ms_of(*x)).collect();
    let sec = |ms: u64| format!("{:02}.{:03}", (ms / 1000) % 60, ms % 1000);
    let n = wp.len();
    let mut out = format!("emit {}", sec(arrivals[0]));
    for i in 0..n - 1 {
        let to = if i + 2 == n {
            match t.kind {
                TransferKind::Storage => "device".to_string(),
                TransferKind::Charge => "player".to_string(),
            }
        } else {
            spire_label(ctx, t.route[i])
        };
        out += &format!("; dep {} → {to} {}", sec(path::departure_ms(&wp, &arrivals, i)), sec(arrivals[i + 1]));
    }
    out
}

// ---- Reducers -------------------------------------------------------------------------

/// Places the caller's storage device at their position on their world. Once per player.
#[spacetimedb::reducer]
pub fn place_storage(ctx: &ReducerContext) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let (world_id, position) = player_world(ctx, sender)?;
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
        "storage: {} placed device {} on world {world_id} at ({:.1}, {:.1}, {:.1})",
        name_of(ctx, sender),
        d.device_id,
        position.x,
        position.y,
        position.z
    );
    Ok(())
}

/// Starts a stream of `composition` from the caller's inventory to their storage device, on
/// any world a path of Active tunnels reaches. The packets leave the inventory now; the
/// device reserves room for all of them. See the module doc.
#[spacetimedb::reducer]
pub fn send_to_storage(ctx: &ReducerContext, composition: Vec<WaveSample>) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let send = wave::normalize(&to_samples(&composition));
    let n = wave::total(&send);
    if n == 0 {
        return Err("Nothing to send".into());
    }
    if ctx.db.outbound_stream().owner().find(sender).is_some() {
        return Err("You are already sending (cancel the stream first)".into());
    }
    let (world_id, start) = player_world(ctx, sender)?;
    let device = ctx.db.storage_device().owner().find(sender).ok_or("You have no storage device")?;
    let inv = ctx.db.inventory().owner().find(sender).ok_or("You have no inventory")?;
    let inv_after = rules::subtract(&to_samples(&inv.composition), &send).map_err(|e| format!("Can't send: {e}"))?;
    let landed = to_samples(&device.composition);
    let reserved = to_samples(&device.reserved);
    rules::fits_capacity(&landed, &reserved, &send).map_err(|e| format!("Can't send: {e}"))?;
    let g = Graph::build(ctx);
    let route = storage_route(&g, world_id, start, &device)
        .ok_or("Can't send: no route to your storage device (no Active tunnel path between the worlds)")?;

    let total_after = wave::total(&inv_after);
    ctx.db.inventory().owner().update(Inventory {
        composition: to_wave(&inv_after),
        total_packets: total_after,
        reserved_packets: inv.reserved_packets.saturating_add(n),
        ..inv
    });
    let mut new_reserved = reserved;
    new_reserved.extend(send.iter().copied());
    let device_id = device.device_id;
    ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&wave::normalize(&new_reserved)), ..device });
    start_stream(ctx, sender, TransferKind::Storage, Some(device_id), None, &send);
    log::info!(
        "stream: {} started sending {} to device {device_id} ({} transfers of up to {STREAM_PACKETS_PER_PULSE}), route now {}; inventory now {total_after}",
        name_of(ctx, sender),
        wave::describe(&send),
        n.div_ceil(STREAM_PACKETS_PER_PULSE),
        route_label(ctx, &route.iter().map(|&i| g.spires[i].spire_id).collect::<Vec<_>>())
    );
    Ok(())
}

/// Starts a stream of the caller's inventory packets for the tunnel of `spire_id` up to its
/// sphere. M1a final: no range check; the tunnel must be on the caller's current world. The
/// stream carries only what's needed (`transfer_rules::charge_send`: the packets the tunnel
/// would take; no fee nodes on the way, so no margin). Each emitted transfer goes up, the
/// tunnel takes what it needs, and the rest comes back down to where the caller stood at
/// emission.
#[spacetimedb::reducer]
pub fn charge_tunnel(ctx: &ReducerContext, spire_id: u32) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    if ctx.db.outbound_stream().owner().find(sender).is_some() {
        return Err("You are already sending (cancel the stream first)".into());
    }
    let (world_id, _) = player_world(ctx, sender)?;
    let s = ctx.db.spire().spire_id().find(spire_id).ok_or_else(|| format!("No spire {spire_id}"))?;
    if s.world_id != world_id {
        return Err("That tunnel is on another world".into());
    }
    let Some(freq) = s.direction.tunnel_frequency() else {
        return Err("White tunnels can't be charged yet".into());
    };
    let t = ctx.db.tunnel().spire_id().find(spire_id).ok_or("No tunnel row")?;
    if t.charge >= rules::CHARGE_MAX {
        return Err(format!("The {} tunnel is already full", s.direction));
    }
    let inv = ctx.db.inventory().owner().find(sender).ok_or("You have no inventory")?;
    let have = to_samples(&inv.composition);
    // Send what the tunnel would take now (growth: matching only; an Active link: any
    // non-complement, best efficiency first). Leftovers still return.
    let active = t.status == TunnelStatus::Active;
    let send = rules::charge_send(&have, Some(freq), active, t.charge, living::tuning(ctx).harmonic_w3, &[], STREAM_PACKETS_PER_PULSE);
    let n = wave::total(&send);
    if n == 0 {
        return Err(if active {
            format!("You have no packets that can charge the {} link (complements can't)", s.direction)
        } else {
            format!("You have no packets of the {} tunnel's color (a tunnel that isn't Active takes its own color only)", s.direction)
        });
    }
    let inv_after = rules::subtract(&have, &send)?;
    let total_after = wave::total(&inv_after);
    ctx.db.inventory().owner().update(Inventory {
        composition: to_wave(&inv_after),
        total_packets: total_after,
        reserved_packets: inv.reserved_packets.saturating_add(n),
        ..inv
    });
    start_stream(ctx, sender, TransferKind::Charge, None, Some(spire_id), &send);
    log::info!(
        "stream: {} started charging {} (charge {:.1}) with {} ({} transfers of up to {STREAM_PACKETS_PER_PULSE})",
        name_of(ctx, sender),
        spire_label(ctx, spire_id),
        t.charge,
        wave::describe(&send),
        n.div_ceil(STREAM_PACKETS_PER_PULSE)
    );
    Ok(())
}

/// Stops the caller's stream: what hasn't left returns to the inventory, and the device's
/// reservation for it is released. Transfers already emitted complete.
#[spacetimedb::reducer]
pub fn cancel_stream(ctx: &ReducerContext) -> Result<(), String> {
    let st = ctx.db.outbound_stream().owner().find(ctx.sender()).ok_or("You have no stream")?;
    end_stream(ctx, st, "cancelled");
    Ok(())
}

/// Route (node indices) from the node nearest `start` on `world_id` to the node nearest the device.
fn storage_route(g: &Graph, world_id: u32, start: Vec3, device: &StorageDevice) -> Option<Vec<usize>> {
    let from = g.nearest_on(world_id, arr(&start))?;
    let to = g.nearest_on(device.world_id, arr(&device.position))?;
    rules::route(&g.nodes, &g.links, from, to)
}

fn start_stream(ctx: &ReducerContext, owner: Identity, kind: TransferKind, device_id: Option<u64>, spire_id: Option<u32>, send: &[Sample]) {
    ctx.db.outbound_stream().insert(OutboundStream {
        owner,
        kind,
        device_id,
        spire_id,
        remaining: to_wave(send),
        total_packets: wave::total(send),
        transfers_emitted: 0,
        created_at: ctx.timestamp,
    });
    ensure_pulse(ctx);
}

fn ensure_pulse(ctx: &ReducerContext) {
    if ctx.db.stream_pulse().count() == 0 {
        schedule_pulse(ctx);
    }
}

/// The next stream pulse at the next 2 s grid instant after now.
fn schedule_pulse(ctx: &ReducerContext) {
    let at = path::next_pulse(ms_of(ctx.timestamp) + 1, PULSE_SHORT_MS);
    ctx.db.stream_pulse().insert(StreamPulse { scheduled_id: 0, scheduled_at: ScheduleAt::Time(ts_of(at)) });
}

/// Ends a stream: the remaining packets go back to the inventory (out of its reserved count),
/// and a Storage stream's device reservation for them is released.
fn end_stream(ctx: &ReducerContext, st: OutboundStream, reason: &str) {
    let rest = to_samples(&st.remaining);
    let n = wave::total(&rest);
    if n > 0 {
        if let Some(inv) = ctx.db.inventory().owner().find(st.owner) {
            let mut merged = to_samples(&inv.composition);
            merged.extend(rest.iter().copied());
            let merged = wave::normalize(&merged);
            ctx.db.inventory().owner().update(Inventory {
                total_packets: wave::total(&merged),
                composition: to_wave(&merged),
                reserved_packets: inv.reserved_packets.saturating_sub(n),
                ..inv
            });
        }
        if st.kind == TransferKind::Storage {
            if let Some(d) = st.device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)) {
                let reserved = shrink(&to_samples(&d.reserved), &rest);
                ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
            }
        }
    }
    log::info!(
        "stream: {} {reason} after {} transfers ({} of {} sent); {} returned to the inventory",
        name_of(ctx, st.owner),
        st.transfers_emitted,
        st.total_packets - n,
        st.total_packets,
        if n == 0 { "nothing".to_string() } else { wave::describe(&rest) }
    );
    ctx.db.outbound_stream().owner().delete(st.owner);
}

/// Every 2 s pulse: each stream emits its next batch. Never fails because of one stream.
#[spacetimedb::reducer]
pub fn pulse_streams(ctx: &ReducerContext, _pulse: StreamPulse) {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("pulse_streams: ignored call from {} (scheduler only)", ctx.sender());
        return;
    }
    // The grid instant this pulse belongs to (the scheduler is never early).
    let emit_ms = ms_of(ctx.timestamp) / PULSE_SHORT_MS * PULSE_SHORT_MS;
    let mut streams: Vec<OutboundStream> = ctx.db.outbound_stream().iter().collect();
    streams.sort_by_key(|s| s.created_at);
    let mut device_streams: Vec<DeviceStream> = ctx.db.device_stream().iter().collect();
    device_streams.sort_by_key(|s| s.created_at);
    let g = if streams.iter().any(|s| s.kind == TransferKind::Storage) || !device_streams.is_empty() {
        Some(Graph::build(ctx))
    } else {
        None
    };
    for st in streams {
        emit_from(ctx, st, g.as_ref(), emit_ms);
    }
    let per_pulse = living::tuning(ctx).device_stream_per_pulse.max(1);
    if let Some(g) = g.as_ref() {
        for ds in device_streams {
            emit_from_device(ctx, ds, g, emit_ms, per_pulse);
        }
    }
    if ctx.db.outbound_stream().count() + ctx.db.device_stream().count() > 0 {
        schedule_pulse(ctx);
    }
}

fn emit_from(ctx: &ReducerContext, st: OutboundStream, g: Option<&Graph>, emit_ms: u64) {
    let (world_id, pos) = match player_world(ctx, st.owner) {
        Ok(x) => x,
        Err(e) => return end_stream(ctx, st, &format!("stopped ({e})")),
    };
    let remaining = to_samples(&st.remaining);
    let (route, waypoints) = match st.kind {
        TransferKind::Storage => {
            let Some(d) = st.device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)) else {
                return end_stream(ctx, st, "stopped (device not found)");
            };
            let Some(g) = g else { return };
            let Some(p) = storage_route(g, world_id, pos, &d) else {
                return end_stream(ctx, st, "stopped (no route to the device)");
            };
            let mut wp = vec![(world_id, pos)];
            wp.extend(p.iter().map(|&i| (g.spires[i].world_id, g.spires[i].sphere_position)));
            wp.push((d.world_id, d.position));
            (p.iter().map(|&i| g.spires[i].spire_id).collect::<Vec<_>>(), wp)
        }
        TransferKind::Charge => {
            let Some(s) = st.spire_id.and_then(|id| ctx.db.spire().spire_id().find(id)) else {
                return end_stream(ctx, st, "stopped (spire not found)");
            };
            if s.world_id != world_id {
                return end_stream(ctx, st, "stopped (left the tunnel's world)");
            }
            if ctx.db.tunnel().spire_id().find(s.spire_id).is_none_or(|t| t.charge >= rules::CHARGE_MAX) {
                return end_stream(ctx, st, &format!("stopped ({} tunnel full)", s.direction));
            }
            (vec![s.spire_id], vec![(world_id, pos), (world_id, s.sphere_position), (world_id, pos)])
        }
    };
    let (batch, rest) = path::stream_batch(&remaining, STREAM_PACKETS_PER_PULSE);
    let n = wave::total(&batch);
    if n == 0 {
        return end_stream(ctx, st, "finished");
    }
    if st.kind == TransferKind::Storage {
        // These packets left the player: the inventory's outbound reservation shrinks.
        if let Some(inv) = ctx.db.inventory().owner().find(st.owner) {
            ctx.db.inventory().owner().update(Inventory { reserved_packets: inv.reserved_packets.saturating_sub(n), ..inv });
        }
    }
    let t = launch(ctx, st.owner, st.kind, st.device_id, &batch, route, waypoints, emit_ms);
    let k = st.transfers_emitted + 1;
    log::info!(
        "stream: {} emitted transfer {} (#{k}, {}), route {}; {}",
        name_of(ctx, st.owner),
        t.transfer_id,
        wave::describe(&batch),
        route_label(ctx, &t.route),
        plan_label(ctx, &t)
    );
    if rest.is_empty() {
        let done = OutboundStream { remaining: Vec::new(), transfers_emitted: k, ..st };
        end_stream(ctx, done, "finished");
    } else {
        ctx.db.outbound_stream().owner().update(OutboundStream { remaining: to_wave(&rest), transfers_emitted: k, ..st });
    }
}

// ---- Steps ----------------------------------------------------------------------------

/// Slice 4 schedule, kept for the unchanged table: removes any stray row.
#[spacetimedb::reducer]
pub fn advance_transfer(ctx: &ReducerContext, step: TransferStep) {
    if ctx.sender() != ctx.database_identity() {
        return;
    }
    if ctx.db.transfer().transfer_id().delete(step.transfer_id) {
        log::warn!("advance_transfer: removed legacy transfer {}", step.transfer_id);
    }
}

#[spacetimedb::reducer]
pub fn advance_network_transfer(ctx: &ReducerContext, step: NetworkTransferStep) {
    if ctx.sender() != ctx.database_identity() {
        log::warn!("advance_network_transfer: ignored call from {} (scheduler only)", ctx.sender());
        return;
    }
    let Some(t) = ctx.db.network_transfer().transfer_id().find(step.transfer_id) else {
        // Used up at a node while handled with its group, or delivered.
        log::debug!("advance_network_transfer: transfer {} already gone; skipped", step.transfer_id);
        return;
    };
    if !well_formed(&t) {
        log::error!("advance_network_transfer: transfer {} is malformed; deleted", t.transfer_id);
        ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
        return;
    }
    let i = t.next_waypoint as usize;
    let n = t.waypoints.len();
    // A step for an arrival already handled with its group is stale.
    if let ScheduleAt::Time(at) = step.scheduled_at {
        if at < t.arrival_times[i] {
            return;
        }
    }

    if i < n - 1 {
        // A node: every transfer arriving at this node at this instant, in send order.
        let spire_id = t.route[i - 1];
        let at = t.arrival_times[i];
        let mut group: Vec<NetworkTransfer> = ctx
            .db
            .network_transfer()
            .iter()
            .filter(|x| {
                let j = x.next_waypoint as usize;
                well_formed(x) && j + 1 < x.waypoints.len() && x.route[j - 1] == spire_id && x.arrival_times[j] == at
            })
            .collect();
        group.sort_by_key(|x| x.transfer_id);
        if group.len() > 1 {
            log::info!(
                "node {}: {} transfers arrive together ({}); fees in send order",
                spire_label(ctx, spire_id),
                group.len(),
                group.iter().map(|x| x.transfer_id.to_string()).collect::<Vec<_>>().join(", ")
            );
        }
        for x in group {
            at_node(ctx, x);
        }
    } else {
        let late_ms = (ctx.timestamp.to_micros_since_unix_epoch() - t.arrival_times[i].to_micros_since_unix_epoch()) / 1000;
        match t.kind {
            TransferKind::Storage => deliver(ctx, t, late_ms),
            TransferKind::Charge => return_leftovers(ctx, t, late_ms),
        }
    }
}

fn well_formed(t: &NetworkTransfer) -> bool {
    let i = t.next_waypoint as usize;
    let n = t.waypoints.len();
    i > 0 && i < n && t.arrival_times.len() == n && t.waypoint_worlds.len() == n && t.route.len() + 2 == n
}

/// A transfer reaching the node of its next waypoint: the network fee, then on to the next
/// waypoint (or used up).
fn at_node(ctx: &ReducerContext, t: NetworkTransfer) {
    let i = t.next_waypoint as usize;
    let spire_id = t.route[i - 1];
    let late_ms = (ctx.timestamp.to_micros_since_unix_epoch() - t.arrival_times[i].to_micros_since_unix_epoch()) / 1000;
    let comp = to_samples(&t.composition);
    // A Charge transfer's target is the middle of its route (player: the only node; device:
    // route out, target, route back). Every other node takes the network fee.
    let mode = if t.kind == TransferKind::Charge && i - 1 == (t.route.len() - 1) / 2 {
        Absorb::Direct
    } else {
        Absorb::Fee { first_node: i == 1, crossed: t.waypoint_worlds[i] != t.waypoint_worlds[i - 1] }
    };
    let absorbed = absorb_at(ctx, spire_id, &comp, t.transfer_id, late_ms, mode);
    if !absorbed.is_empty() {
        release_reservation(ctx, &t, &absorbed);
    }
    let remaining = rules::subtract(&comp, &absorbed).unwrap_or_default();
    if remaining.is_empty() {
        log::info!("transfer {}: used up at {}", t.transfer_id, spire_label(ctx, spire_id));
        ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
        return;
    }
    let next_at = t.arrival_times[i + 1];
    let id = t.transfer_id;
    ctx.db.network_transfer().transfer_id().update(NetworkTransfer {
        composition: to_wave(&remaining),
        next_waypoint: t.next_waypoint + 1,
        ..t
    });
    schedule_step(ctx, id, next_at);
}

/// What a node does to a transfer reaching it.
#[derive(Clone, Copy, Debug)]
enum Absorb {
    /// The network fee (M1a), at a node that isn't a Charge transfer's target.
    Fee { first_node: bool, crossed: bool },
    /// Direct charging, at a Charge transfer's target.
    Direct,
}

/// One node: runs `network_fee` or `direct_charge` against its tunnel, writes the charge
/// through `world::set_charge` (both ends of a link; `Inactive` → `Charging` on growth;
/// activation at 100), and returns the absorbed packets.
fn absorb_at(ctx: &ReducerContext, spire_id: u32, comp: &[Sample], transfer_id: u64, late_ms: i64, mode: Absorb) -> Vec<Sample> {
    let (Some(s), Some(tn)) = (ctx.db.spire().spire_id().find(spire_id), ctx.db.tunnel().spire_id().find(spire_id)) else {
        log::warn!("transfer {transfer_id}: spire or tunnel {spire_id} missing; no fee");
        return Vec::new();
    };
    let tuning = living::tuning(ctx);
    let active = tn.status == TunnelStatus::Active;
    let freq = s.direction.tunnel_frequency();
    let (fee, what) = match mode {
        Absorb::Fee { first_node, crossed } => {
            let rate = rules::fee_rate(first_node, crossed, tuning.fee_first_node, tuning.fee_later_node, tuning.fee_world_crossing);
            let draw: f32 = ctx.rng().gen_range(0.0..1.0);
            (rules::network_fee(comp, freq, active, tn.charge, rate, tuning.harmonic_w3, draw), format!("fee (rate {rate:.2})"))
        }
        Absorb::Direct => (rules::direct_charge(comp, freq, active, tn.charge, tuning.harmonic_w3), "direct charge".to_string()),
    };
    let before = tn.charge;
    if fee.absorbed.is_empty() {
        log::info!(
            "transfer {transfer_id}: at {} (+{late_ms} ms), {what}: 0 taken; tunnel {before:.2} ({:?})",
            spire_label(ctx, spire_id),
            tn.status
        );
        return fee.absorbed;
    }
    let status = if tn.status == TunnelStatus::Inactive { TunnelStatus::Charging } else { tn.status };
    worlds::set_charge(ctx, spire_id, fee.new_charge, Some(status));
    log::info!(
        "transfer {transfer_id}: at {} (+{late_ms} ms), {what}: {} taken; tunnel {before:.2} → {:.2} ({status:?}); {} continues",
        spire_label(ctx, spire_id),
        wave::describe(&fee.absorbed),
        fee.new_charge,
        if fee.remaining.is_empty() { "nothing".to_string() } else { wave::describe(&fee.remaining) }
    );
    if fee.new_charge >= rules::CHARGE_MAX && !active {
        worlds::activate_tunnel(ctx, spire_id);
    }
    fee.absorbed
}

/// Shrinks what the transfer's destination has reserved by `absorbed`.
fn release_reservation(ctx: &ReducerContext, t: &NetworkTransfer, absorbed: &[Sample]) {
    match t.kind {
        TransferKind::Storage => {
            let Some(d) = t.device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)) else { return };
            let reserved = shrink(&to_samples(&d.reserved), absorbed);
            ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
        }
        TransferKind::Charge => match t.device_id {
            // From a device: the source device holds the packets as reserved until they return.
            Some(id) => {
                let Some(d) = ctx.db.storage_device().device_id().find(id) else { return };
                let reserved = shrink(&to_samples(&d.reserved), absorbed);
                ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
            }
            None => {
                let Some(inv) = ctx.db.inventory().owner().find(t.owner) else { return };
                let n = wave::total(absorbed);
                ctx.db.inventory().owner().update(Inventory { reserved_packets: inv.reserved_packets.saturating_sub(n), ..inv });
            }
        },
    }
}

/// `from` minus `take`, never failing: counts saturate at zero (logged if they would not).
fn shrink(from: &[Sample], take: &[Sample]) -> Vec<Sample> {
    match rules::subtract(from, take) {
        Ok(r) => r,
        Err(e) => {
            log::error!("reserved mismatch ({e}); clamped at zero");
            let out: Vec<Sample> = from
                .iter()
                .map(|s| Sample { count: s.count.saturating_sub(rules::count_of(take, s.frequency)), ..*s })
                .collect();
            wave::normalize(&out)
        }
    }
}

fn deliver(ctx: &ReducerContext, t: NetworkTransfer, late_ms: i64) {
    let comp = to_samples(&t.composition);
    match t.device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)) {
        Some(d) => {
            let reserved = shrink(&to_samples(&d.reserved), &comp);
            let mut landed = to_samples(&d.composition);
            landed.extend(comp.iter().copied());
            let landed = wave::normalize(&landed);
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
        None => log::error!("transfer {}: device {:?} not found; {} lost", t.transfer_id, t.device_id, wave::describe(&comp)),
    }
    ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
}

fn return_leftovers(ctx: &ReducerContext, t: NetworkTransfer, late_ms: i64) {
    let comp = to_samples(&t.composition);
    let n = wave::total(&comp);
    if let Some(id) = t.device_id {
        // From a device: back into it (the packets were held as reserved there).
        match ctx.db.storage_device().device_id().find(id) {
            Some(d) => {
                let reserved = shrink(&to_samples(&d.reserved), &comp);
                let mut landed = to_samples(&d.composition);
                landed.extend(comp.iter().copied());
                let landed = wave::normalize(&landed);
                log::info!(
                    "charge: transfer {} returned {} to device {id} (+{late_ms} ms); device holds {}",
                    t.transfer_id,
                    if n == 0 { "nothing".to_string() } else { wave::describe(&comp) },
                    wave::describe(&landed)
                );
                ctx.db.storage_device().device_id().update(StorageDevice { composition: to_wave(&landed), reserved: to_wave(&reserved), ..d });
            }
            None => log::error!("charge: transfer {} device {id} not found; {} lost", t.transfer_id, wave::describe(&comp)),
        }
        ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
        return;
    }
    match ctx.db.inventory().owner().find(t.owner) {
        Some(inv) => {
            let mut merged = to_samples(&inv.composition);
            merged.extend(comp.iter().copied());
            let merged = wave::normalize(&merged);
            let total = wave::total(&merged);
            let reserved = inv.reserved_packets.saturating_sub(n);
            log::info!(
                "charge: transfer {} returned {} to {} (+{late_ms} ms); inventory {total} + {reserved} reserved",
                t.transfer_id,
                wave::describe(&comp),
                name_of(ctx, t.owner)
            );
            ctx.db.inventory().owner().update(Inventory {
                composition: to_wave(&merged),
                total_packets: total,
                reserved_packets: reserved,
                ..inv
            });
        }
        None => log::error!("charge: transfer {} owner has no inventory; {} lost", t.transfer_id, wave::describe(&comp)),
    }
    ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
}

// ---- Storage as a sender (M1a) --------------------------------------------------------

/// Node index of a spire in the graph.
fn node_of(g: &Graph, spire_id: u32) -> Option<usize> {
    g.spires.iter().position(|s| s.spire_id == spire_id)
}

/// Route and waypoints of one device-stream transfer, or why there is none.
#[allow(clippy::type_complexity)]
fn device_plan(ctx: &ReducerContext, g: &Graph, src: &StorageDevice, target: DeviceTarget) -> Result<(Vec<u32>, Vec<(u32, Vec3)>), String> {
    let from = g.nearest_on(src.world_id, arr(&src.position)).ok_or("the device's world has no spheres")?;
    match target {
        DeviceTarget::Device(id) => {
            let d = ctx.db.storage_device().device_id().find(id).ok_or("target device not found")?;
            let to = g.nearest_on(d.world_id, arr(&d.position)).ok_or("the target's world has no spheres")?;
            let p = rules::route(&g.nodes, &g.links, from, to).ok_or("no route to the target device")?;
            let mut wp = vec![(src.world_id, src.position)];
            wp.extend(p.iter().map(|&i| (g.spires[i].world_id, g.spires[i].sphere_position)));
            wp.push((d.world_id, d.position));
            Ok((p.iter().map(|&i| g.spires[i].spire_id).collect(), wp))
        }
        DeviceTarget::Tunnel(spire_id) => {
            let to = node_of(g, spire_id).ok_or("no such spire")?;
            let p = rules::route(&g.nodes, &g.links, from, to).ok_or("no route to the tunnel")?;
            // Out to the target, then back the same way: the target is the middle of the route.
            let mut full = p.clone();
            full.extend(p[..p.len() - 1].iter().rev());
            let mut wp = vec![(src.world_id, src.position)];
            wp.extend(full.iter().map(|&i| (g.spires[i].world_id, g.spires[i].sphere_position)));
            wp.push((src.world_id, src.position));
            Ok((full.iter().map(|&i| g.spires[i].spire_id).collect(), wp))
        }
    }
}

/// M1a: starts a device stream of `composition` from the caller's device `device_id` to
/// another device of theirs or to a tunnel (charged by the direct-charging rules at the
/// target; leftovers return to the device). The owner can be anywhere. M1a final: a tunnel
/// target must be on the device's own world, and the stream carries only what's needed: of
/// `composition`, the packets the tunnel would take plus a worst-case margin for the fees at
/// the nodes before it (`transfer_rules::charge_send`); the rest stays in the device. Up to
/// `device_stream_per_pulse` packets leave per 2 s pulse, with the same routing, path and fee
/// as player transfers.
#[spacetimedb::reducer]
pub fn send_from_storage(ctx: &ReducerContext, device_id: u64, composition: Vec<WaveSample>, target: DeviceTarget) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let src = ctx.db.storage_device().device_id().find(device_id).ok_or_else(|| format!("No device {device_id}"))?;
    if src.owner != sender {
        return Err("That device isn't yours".into());
    }
    if ctx.db.device_stream().device_id().find(device_id).is_some() {
        return Err("That device is already sending (cancel its stream first)".into());
    }
    let mut send = wave::normalize(&to_samples(&composition));
    if wave::total(&send) == 0 {
        return Err("Nothing to send".into());
    }
    rules::subtract(&to_samples(&src.composition), &send).map_err(|e| format!("Can't send: {e}"))?;
    let tuning = living::tuning(ctx);
    let w3 = tuning.harmonic_w3;
    let g = Graph::build(ctx);
    match target {
        DeviceTarget::Device(id) => {
            if id == device_id {
                return Err("A device can't send to itself".into());
            }
            let d = ctx.db.storage_device().device_id().find(id).ok_or_else(|| format!("No device {id}"))?;
            if d.owner != sender {
                return Err("You can only send to your own devices (trade comes later)".into());
            }
            rules::fits_capacity(&to_samples(&d.composition), &to_samples(&d.reserved), &send).map_err(|e| format!("Can't send: {e}"))?;
        }
        DeviceTarget::Tunnel(spire_id) => {
            let s = ctx.db.spire().spire_id().find(spire_id).ok_or_else(|| format!("No spire {spire_id}"))?;
            if s.world_id != src.world_id {
                return Err("A device can only charge tunnels on its own world (ship to a device there first)".into());
            }
            let t = ctx.db.tunnel().spire_id().find(spire_id).ok_or("No tunnel row")?;
            let freq = s.direction.tunnel_frequency().ok_or("White tunnels can't be charged yet")?;
            if t.charge >= rules::CHARGE_MAX {
                return Err(format!("The {} tunnel is already full", s.direction));
            }
            // Fee nodes: the route's nodes before the target (same world, so no crossing).
            let (route, _) = device_plan(ctx, &g, &src, target).map_err(|e| format!("Can't send: {e}"))?;
            let out = &route[..route.len().div_ceil(2).saturating_sub(1)];
            let rates: Vec<f32> = out
                .iter()
                .enumerate()
                .filter_map(|(i, id)| {
                    let nt = ctx.db.tunnel().spire_id().find(*id)?;
                    (nt.status == TunnelStatus::Active && nt.charge < rules::CHARGE_MAX)
                        .then(|| rules::fee_rate(i == 0, false, tuning.fee_first_node, tuning.fee_later_node, tuning.fee_world_crossing))
                })
                .collect();
            let useful = rules::charge_send(&send, Some(freq), t.status == TunnelStatus::Active, t.charge, w3, &rates, tuning.device_stream_per_pulse);
            if useful.is_empty() {
                return Err(if t.status == TunnelStatus::Active {
                    "None of these packets can charge that link (complements can't)".into()
                } else {
                    "A tunnel that isn't Active takes its own color only".into()
                });
            }
            send = useful;
        }
    }
    device_plan(ctx, &g, &src, target).map_err(|e| format!("Can't send: {e}"))?;
    let n = wave::total(&send);
    let after = rules::subtract(&to_samples(&src.composition), &send).map_err(|e| format!("Can't send: {e}"))?;

    let mut reserved = to_samples(&src.reserved);
    reserved.extend(send.iter().copied());
    ctx.db.storage_device().device_id().update(StorageDevice { composition: to_wave(&after), reserved: to_wave(&wave::normalize(&reserved)), ..src });
    if let DeviceTarget::Device(id) = target {
        if let Some(d) = ctx.db.storage_device().device_id().find(id) {
            let mut r = to_samples(&d.reserved);
            r.extend(send.iter().copied());
            ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&wave::normalize(&r)), ..d });
        }
    }
    ctx.db.device_stream().insert(DeviceStream {
        device_id,
        owner: sender,
        target,
        remaining: to_wave(&send),
        total_packets: n,
        transfers_emitted: 0,
        created_at: ctx.timestamp,
    });
    ensure_pulse(ctx);
    log::info!(
        "device stream: {} started device {device_id} → {} with {}",
        name_of(ctx, sender),
        target_label(ctx, target),
        wave::describe(&send)
    );
    Ok(())
}

/// M1a: stops a device stream: what hasn't left returns to the device. Transfers already
/// emitted complete.
#[spacetimedb::reducer]
pub fn cancel_device_stream(ctx: &ReducerContext, device_id: u64) -> Result<(), String> {
    let ds = ctx.db.device_stream().device_id().find(device_id).ok_or("That device has no stream")?;
    if ds.owner != ctx.sender() {
        return Err("That device isn't yours".into());
    }
    end_device_stream(ctx, ds, "cancelled");
    Ok(())
}

fn target_label(ctx: &ReducerContext, target: DeviceTarget) -> String {
    match target {
        DeviceTarget::Device(id) => format!("device {id}"),
        DeviceTarget::Tunnel(spire_id) => spire_label(ctx, spire_id),
    }
}

/// Ends a device stream: the remaining packets go back from `reserved` into `composition`;
/// a device target's reservation for them is released.
fn end_device_stream(ctx: &ReducerContext, ds: DeviceStream, reason: &str) {
    let rest = to_samples(&ds.remaining);
    let n = wave::total(&rest);
    if n > 0 {
        if let Some(d) = ctx.db.storage_device().device_id().find(ds.device_id) {
            let reserved = shrink(&to_samples(&d.reserved), &rest);
            let mut landed = to_samples(&d.composition);
            landed.extend(rest.iter().copied());
            ctx.db.storage_device().device_id().update(StorageDevice {
                composition: to_wave(&wave::normalize(&landed)),
                reserved: to_wave(&reserved),
                ..d
            });
        }
        release_target(ctx, ds.target, &rest);
    }
    log::info!(
        "device stream: device {} → {} {reason} after {} transfers ({} of {} sent); {} back in the device",
        ds.device_id,
        target_label(ctx, ds.target),
        ds.transfers_emitted,
        ds.total_packets - n,
        ds.total_packets,
        if n == 0 { "nothing".to_string() } else { wave::describe(&rest) }
    );
    ctx.db.device_stream().device_id().delete(ds.device_id);
}

/// Releases a device target's reservation for `packets`.
fn release_target(ctx: &ReducerContext, target: DeviceTarget, packets: &[Sample]) {
    if let DeviceTarget::Device(id) = target {
        if let Some(d) = ctx.db.storage_device().device_id().find(id) {
            let reserved = shrink(&to_samples(&d.reserved), packets);
            ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
        }
    }
}

fn emit_from_device(ctx: &ReducerContext, ds: DeviceStream, g: &Graph, emit_ms: u64, per_pulse: u32) {
    let Some(src) = ctx.db.storage_device().device_id().find(ds.device_id) else {
        log::warn!("device stream: device {} not found; stream dropped", ds.device_id);
        release_target(ctx, ds.target, &to_samples(&ds.remaining));
        ctx.db.device_stream().device_id().delete(ds.device_id);
        return;
    };
    if let DeviceTarget::Tunnel(spire_id) = ds.target {
        if ctx.db.tunnel().spire_id().find(spire_id).is_none_or(|t| t.charge >= rules::CHARGE_MAX) {
            return end_device_stream(ctx, ds, "stopped (tunnel full)");
        }
    }
    let (route, waypoints) = match device_plan(ctx, g, &src, ds.target) {
        Ok(x) => x,
        Err(e) => return end_device_stream(ctx, ds, &format!("stopped ({e})")),
    };
    let (batch, rest) = path::stream_batch(&to_samples(&ds.remaining), per_pulse);
    let n = wave::total(&batch);
    if n == 0 {
        return end_device_stream(ctx, ds, "finished");
    }
    let (kind, device_id) = match ds.target {
        DeviceTarget::Device(id) => {
            // These packets left the source: its reservation for them is released.
            let reserved = shrink(&to_samples(&src.reserved), &batch);
            ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..src });
            (TransferKind::Storage, Some(id))
        }
        // Held as reserved at the source until the leftovers return.
        DeviceTarget::Tunnel(_) => (TransferKind::Charge, Some(ds.device_id)),
    };
    let t = launch(ctx, ds.owner, kind, device_id, &batch, route, waypoints, emit_ms);
    let k = ds.transfers_emitted + 1;
    log::info!(
        "device stream: device {} emitted transfer {} (#{k}, {}) → {}, route {}",
        ds.device_id,
        t.transfer_id,
        wave::describe(&batch),
        target_label(ctx, ds.target),
        route_label(ctx, &t.route)
    );
    if rest.is_empty() {
        let done = DeviceStream { remaining: Vec::new(), transfers_emitted: k, ..ds };
        end_device_stream(ctx, done, "finished");
    } else {
        ctx.db.device_stream().device_id().update(DeviceStream { remaining: to_wave(&rest), transfers_emitted: k, ..ds });
    }
}

// ---- Collapse (M1a; called from `living::collapse`) -----------------------------------

/// What `collapse_traffic` ended, and the refunds still to apply (after devices and players
/// have moved).
#[derive(Default)]
pub struct CollapseTraffic {
    pub streams: u32,
    pub transfers: u32,
    pub lost: u32,
    pub refunds: Vec<(Identity, Vec<Sample>)>,
}

fn on_world(ctx: &ReducerContext, spire_id: u32, world_id: u32) -> bool {
    ctx.db.spire().spire_id().find(spire_id).is_some_and(|s| s.world_id == world_id)
}

fn device_on(ctx: &ReducerContext, device_id: Option<u64>, world_id: u32) -> bool {
    device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)).is_some_and(|d| d.world_id == world_id)
}

/// Ends the streams and transfers that touch `world_id`, releasing their reservations.
/// Device streams from a device on the world return to it without penalty (the device's own
/// penalty follows). Everything else loses `penalty` and is returned as refunds.
pub fn collapse_traffic(ctx: &ReducerContext, world_id: u32, penalty: f32) -> CollapseTraffic {
    let mut c = CollapseTraffic::default();
    let Some(w) = ctx.db.world().world_id().find(world_id) else { return c };
    let coords = w.coords();
    let refund = |c: &mut CollapseTraffic, owner: Identity, packets: &[Sample]| {
        let (kept, lost) = living_rules::apply_penalty(packets, penalty);
        c.lost += wave::total(&lost);
        if !kept.is_empty() {
            c.refunds.push((owner, kept));
        }
    };

    // Device streams.
    let streams: Vec<DeviceStream> = ctx.db.device_stream().iter().collect();
    for ds in streams {
        let from_here = device_on(ctx, Some(ds.device_id), world_id);
        let to_here = match ds.target {
            DeviceTarget::Device(id) => device_on(ctx, Some(id), world_id),
            DeviceTarget::Tunnel(spire_id) => on_world(ctx, spire_id, world_id),
        };
        if from_here {
            end_device_stream(ctx, ds, "stopped (its world collapsed)");
            c.streams += 1;
        } else if to_here {
            let rest = to_samples(&ds.remaining);
            if let Some(d) = ctx.db.storage_device().device_id().find(ds.device_id) {
                let reserved = shrink(&to_samples(&d.reserved), &rest);
                ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
            }
            release_target(ctx, ds.target, &rest);
            refund(&mut c, ds.owner, &rest);
            log::info!("device stream: device {} → {} stopped (target's world collapsed)", ds.device_id, target_label(ctx, ds.target));
            ctx.db.device_stream().device_id().delete(ds.device_id);
            c.streams += 1;
        }
    }

    // Player streams.
    let streams: Vec<OutboundStream> = ctx.db.outbound_stream().iter().collect();
    for st in streams {
        let owner_here = ctx.db.player().identity().find(st.owner).is_some_and(|p| p.world == coords);
        let target_here = match st.kind {
            TransferKind::Storage => device_on(ctx, st.device_id, world_id),
            TransferKind::Charge => st.spire_id.is_some_and(|id| on_world(ctx, id, world_id)),
        };
        if !(owner_here || target_here) {
            continue;
        }
        let rest = to_samples(&st.remaining);
        let n = wave::total(&rest);
        if let Some(inv) = ctx.db.inventory().owner().find(st.owner) {
            ctx.db.inventory().owner().update(Inventory { reserved_packets: inv.reserved_packets.saturating_sub(n), ..inv });
        }
        if st.kind == TransferKind::Storage {
            if let Some(d) = st.device_id.and_then(|id| ctx.db.storage_device().device_id().find(id)) {
                let reserved = shrink(&to_samples(&d.reserved), &rest);
                ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&reserved), ..d });
            }
        }
        refund(&mut c, st.owner, &rest);
        log::info!("stream: {} stopped (world collapsed); {} refunded with the penalty", name_of(ctx, st.owner), wave::describe(&rest));
        ctx.db.outbound_stream().owner().delete(st.owner);
        c.streams += 1;
    }

    // Transfers whose remaining route touches the world.
    let transfers: Vec<NetworkTransfer> = ctx
        .db
        .network_transfer()
        .iter()
        .filter(|t| well_formed(t) && t.waypoint_worlds[t.next_waypoint as usize - 1..].contains(&world_id))
        .collect();
    for t in transfers {
        let comp = to_samples(&t.composition);
        release_reservation(ctx, &t, &comp);
        refund(&mut c, t.owner, &comp);
        ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
        c.transfers += 1;
    }
    c
}

/// Counts from `move_devices_to`.
pub struct MovedDevices {
    pub devices: u32,
    pub lost: u32,
}

/// Moves every device on `world_id` to `to_world` (near its north pole, like a new player),
/// keeping its contents minus `penalty`; reservations are dropped.
pub fn move_devices_to(ctx: &ReducerContext, world_id: u32, to_world: u32, penalty: f32) -> MovedDevices {
    let mut m = MovedDevices { devices: 0, lost: 0 };
    let devices: Vec<StorageDevice> = ctx.db.storage_device().world_id().filter(world_id).collect();
    for d in devices {
        let (kept, lost) = living_rules::apply_penalty(&to_samples(&d.composition), penalty);
        m.lost += wave::total(&lost);
        if !d.reserved.is_empty() {
            log::warn!("collapse: device {} still had {} reserved; dropped", d.device_id, wave::describe(&to_samples(&d.reserved)));
        }
        let (position, _) = crate::spawn_pose(ctx);
        log::info!(
            "collapse: device {} of {} moved to world {to_world}: kept {}, lost {}",
            d.device_id,
            name_of(ctx, d.owner),
            wave::describe(&kept),
            wave::describe(&lost)
        );
        ctx.db.storage_device().device_id().update(StorageDevice {
            world_id: to_world,
            position,
            composition: to_wave(&kept),
            reserved: Vec::new(),
            ..d
        });
        m.devices += 1;
    }
    m
}

/// Counts from `apply_refunds`.
pub struct Refunded {
    pub accepted: u32,
    pub overflow: u32,
}

/// Refunds to each owner's device (capped by its capacity) or, with no device, to the
/// inventory (capped by the 300 limit). Overflow is lost.
pub fn apply_refunds(ctx: &ReducerContext, refunds: Vec<(Identity, Vec<Sample>)>) -> Refunded {
    let mut r = Refunded { accepted: 0, overflow: 0 };
    for (owner, packets) in refunds {
        if let Some(d) = ctx.db.storage_device().owner().find(owner) {
            let (acc, over) = living_rules::fit_device(&to_samples(&d.composition), &to_samples(&d.reserved), &packets);
            r.accepted += wave::total(&acc);
            r.overflow += wave::total(&over);
            let mut landed = to_samples(&d.composition);
            landed.extend(acc.iter().copied());
            ctx.db.storage_device().device_id().update(StorageDevice { composition: to_wave(&wave::normalize(&landed)), ..d });
        } else if let Some(inv) = ctx.db.inventory().owner().find(owner) {
            let (acc, over) = living_rules::fit_inventory(inventory_room(&inv), &packets);
            r.accepted += wave::total(&acc);
            r.overflow += wave::total(&over);
            let mut merged = to_samples(&inv.composition);
            merged.extend(acc.iter().copied());
            let merged = wave::normalize(&merged);
            ctx.db.inventory().owner().update(Inventory { total_packets: wave::total(&merged), composition: to_wave(&merged), ..inv });
        } else {
            r.overflow += wave::total(&packets);
        }
    }
    r
}

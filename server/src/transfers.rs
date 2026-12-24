//! Slices 4 and 5: storage devices, network transfers, cross-world routing, the network fee
//! and direct tunnel charging. Pure rules are in `transfer_rules`.
//!
//! A network transfer is planned in full when it is sent: the route (spire ids, possibly on
//! several worlds), the waypoints with the world of each, and the arrival time at each. One
//! `network_transfer_step` one-shot row is pending per transfer, at the next waypoint's
//! arrival time; each step schedules the following one.
//!
//! - At every sphere (any world): `transfer_rules::network_fee` takes the tunnel's matching
//!   packets it still needs (`absorb_at`). The transfer shrinks, and so does what its
//!   destination has reserved for it. An emptied transfer ends there.
//! - Kind `Storage`, at the device: the rest moves from the device's `reserved` into its
//!   `composition`.
//! - Kind `Charge` (`charge_tunnel`): the route is one sphere; what the tunnel didn't take
//!   returns down to the player's inventory.
//!
//! Capacity is reserved at send: the inventory loses the composition at once; the device's
//! `reserved` (Storage) or the inventory's `reserved_packets` (Charge, for the return leg)
//! gains it. Routing is built per transfer from the `spire` and `tunnel` rows; nothing is
//! cached.
//!
//! Migration note: 2.19 auto-migration can append a column only with a constant
//! `#[default(..)]` (and it disconnects all clients); a `Vec` column can't have one. Slice 5
//! needs the world of every waypoint, so transfers moved to the new `network_transfer` table.
//! The slice 4 `transfer` and `transfer_step` tables are kept unchanged and unused.

use std::time::Duration;

use spacetimedb::{Identity, ReducerContext, ScheduleAt, SpacetimeType, Table, TimeDuration, Timestamp};

use crate::geom::V3;
use crate::mining::{inventory, Inventory};
use crate::sources::WaveSample;
use crate::transfer_rules::{self as rules, Node, SPHERE_DWELL_MS};
use crate::wave::{self, Sample};
use crate::world::{self as worlds, spire, tunnel, world, Spire, Tunnel, TunnelStatus};
use crate::world_rules;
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

// ---- Helpers --------------------------------------------------------------------------

fn arr(v: &Vec3) -> V3 { [v.x, v.y, v.z] }
fn to_samples(c: &[WaveSample]) -> Vec<Sample> { c.iter().map(Sample::from).collect() }
fn to_wave(c: &[Sample]) -> Vec<WaveSample> { c.iter().map(WaveSample::from).collect() }

fn name_of(ctx: &ReducerContext, id: Identity) -> String {
    ctx.db.player().identity().find(id).and_then(|p| p.name).unwrap_or_else(|| id.to_string())
}

fn spire_label(ctx: &ReducerContext, spire_id: u32) -> String {
    match ctx.db.spire().spire_id().find(spire_id) {
        Some(s) => format!("{:?}({spire_id})@w{}", s.direction, s.world_id),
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

/// Inserts a network transfer and its first step, after the caller has committed the
/// inventory and destination reservations. Returns the row.
fn launch(
    ctx: &ReducerContext,
    owner: Identity,
    kind: TransferKind,
    device_id: Option<u64>,
    send: &[Sample],
    route: Vec<u32>,
    waypoints: Vec<(u32, Vec3)>,
) -> NetworkTransfer {
    let wp: Vec<(u32, V3)> = waypoints.iter().map(|(w, p)| (*w, arr(p))).collect();
    let arrival_times: Vec<Timestamp> = rules::arrival_offsets_ms(&wp, SPHERE_DWELL_MS)
        .into_iter()
        .map(|ms| ctx.timestamp + TimeDuration::from(Duration::from_millis(ms)))
        .collect();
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

fn eta_ms(ctx: &ReducerContext, t: &NetworkTransfer) -> i64 {
    (t.arrival_times.last().unwrap().to_micros_since_unix_epoch() - ctx.timestamp.to_micros_since_unix_epoch()) / 1000
}

// ---- Reducers -------------------------------------------------------------------------

/// Places the caller's storage device at their position on their world. Once per player.
#[spacetimedb::reducer]
pub fn place_storage(ctx: &ReducerContext) -> Result<(), String> {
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

/// Sends `composition` from the caller's inventory to their storage device, on any world a
/// path of Active tunnels reaches. The whole trip is planned now; see the module doc.
#[spacetimedb::reducer]
pub fn send_to_storage(ctx: &ReducerContext, composition: Vec<WaveSample>) -> Result<(), String> {
    let sender = ctx.sender();
    let send = wave::normalize(&to_samples(&composition));
    if wave::total(&send) == 0 {
        return Err("Nothing to send".into());
    }
    let (world_id, start) = player_world(ctx, sender)?;
    let device = ctx.db.storage_device().owner().find(sender).ok_or("You have no storage device")?;
    let inv = ctx.db.inventory().owner().find(sender).ok_or("You have no inventory")?;
    let inv_after = rules::subtract(&to_samples(&inv.composition), &send).map_err(|e| format!("Can't send: {e}"))?;
    let landed = to_samples(&device.composition);
    let reserved = to_samples(&device.reserved);
    rules::fits_capacity(&landed, &reserved, &send).map_err(|e| format!("Can't send: {e}"))?;

    let g = Graph::build(ctx);
    let from = g.nearest_on(world_id, arr(&start)).ok_or("Your world has no spires")?;
    let to = g.nearest_on(device.world_id, arr(&device.position)).ok_or("Your device's world has no spires")?;
    let path = rules::route(&g.nodes, &g.links, from, to)
        .ok_or("Can't send: no route to your storage device (no Active tunnel path between the worlds)")?;
    let route: Vec<u32> = path.iter().map(|&i| g.spires[i].spire_id).collect();
    let mut waypoints = vec![(world_id, start)];
    waypoints.extend(path.iter().map(|&i| (g.spires[i].world_id, g.spires[i].sphere_position)));
    waypoints.push((device.world_id, device.position));

    // Commit: inventory loses it now, device reserves it, transfer and first step.
    let total_after = wave::total(&inv_after);
    ctx.db.inventory().owner().update(Inventory { composition: to_wave(&inv_after), total_packets: total_after, ..inv });
    let mut new_reserved = reserved;
    new_reserved.extend(send.iter().copied());
    let device_id = device.device_id;
    ctx.db.storage_device().device_id().update(StorageDevice { reserved: to_wave(&wave::normalize(&new_reserved)), ..device });
    let t = launch(ctx, sender, TransferKind::Storage, Some(device_id), &send, route, waypoints);
    log::info!(
        "transfer: {} sent {} as transfer {} to device {device_id}, route {}, arrives in {} ms; inventory now {total_after}",
        name_of(ctx, sender),
        wave::describe(&send),
        t.transfer_id,
        route_label(ctx, &t.route),
        eta_ms(ctx, &t)
    );
    Ok(())
}

/// Sends the caller's inventory packets matching the tunnel of `spire_id` up to its sphere.
/// The caller must be on that world, within `TRAVEL_RANGE` of the surface point under it.
/// At the sphere `network_fee` takes what the tunnel needs; the rest comes back down to the
/// caller's inventory.
#[spacetimedb::reducer]
pub fn charge_tunnel(ctx: &ReducerContext, spire_id: u32) -> Result<(), String> {
    let sender = ctx.sender();
    let (world_id, start) = player_world(ctx, sender)?;
    let s = ctx.db.spire().spire_id().find(spire_id).ok_or_else(|| format!("No spire {spire_id}"))?;
    if s.world_id != world_id {
        return Err("That tunnel is on another world".into());
    }
    if !world_rules::in_travel_range(arr(&start), s.direction.signs()) {
        return Err(format!("Stand within {} of the point under the {:?} tunnel", world_rules::TRAVEL_RANGE, s.direction));
    }
    let Some(freq) = s.direction.tunnel_frequency() else {
        return Err("White tunnels can't be charged yet".into());
    };
    let t = ctx.db.tunnel().spire_id().find(spire_id).ok_or("No tunnel row")?;
    if t.charge >= rules::CHARGE_MAX {
        return Err(format!("The {:?} tunnel is already full", s.direction));
    }
    let inv = ctx.db.inventory().owner().find(sender).ok_or("You have no inventory")?;
    let have = to_samples(&inv.composition);
    let send: Vec<Sample> = have.iter().filter(|x| wave::same_mode(x.frequency, freq)).copied().collect();
    let n = wave::total(&send);
    if n == 0 {
        return Err(format!("You have no packets of the {:?} tunnel's color", s.direction));
    }
    let inv_after = rules::subtract(&have, &send)?;
    let total_after = wave::total(&inv_after);
    ctx.db.inventory().owner().update(Inventory {
        composition: to_wave(&inv_after),
        total_packets: total_after,
        reserved_packets: inv.reserved_packets.saturating_add(n),
        ..inv
    });
    let waypoints = vec![(world_id, start), (world_id, s.sphere_position), (world_id, start)];
    let tr = launch(ctx, sender, TransferKind::Charge, None, &send, vec![spire_id], waypoints);
    log::info!(
        "charge: {} sent {} up to {} (charge {:.1}) as transfer {}, back in {} ms",
        name_of(ctx, sender),
        wave::describe(&send),
        spire_label(ctx, spire_id),
        t.charge,
        tr.transfer_id,
        eta_ms(ctx, &tr)
    );
    Ok(())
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
        log::warn!("advance_network_transfer: transfer {} not found; skipped", step.transfer_id);
        return;
    };
    let i = t.next_waypoint as usize;
    let n = t.waypoints.len();
    if i == 0
        || i >= n
        || t.arrival_times.len() != n
        || t.waypoint_worlds.len() != n
        || t.route.len() + 2 != n
    {
        log::error!("advance_network_transfer: transfer {} is malformed (next {i}, {n} waypoints); deleted", t.transfer_id);
        ctx.db.network_transfer().transfer_id().delete(t.transfer_id);
        return;
    }
    let late_ms = (ctx.timestamp.to_micros_since_unix_epoch() - t.arrival_times[i].to_micros_since_unix_epoch()) / 1000;

    if i < n - 1 {
        // A sphere: the network fee, then on to the next waypoint.
        let spire_id = t.route[i - 1];
        let comp = to_samples(&t.composition);
        let absorbed = absorb_at(ctx, spire_id, &comp, t.transfer_id, late_ms);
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
        ctx.db.network_transfer().transfer_id().update(NetworkTransfer {
            composition: to_wave(&remaining),
            next_waypoint: t.next_waypoint + 1,
            ..t
        });
        schedule_step(ctx, step.transfer_id, next_at);
    } else {
        match t.kind {
            TransferKind::Storage => deliver(ctx, t, late_ms),
            TransferKind::Charge => return_leftovers(ctx, t, late_ms),
        }
    }
}

/// The network fee at one sphere: runs `network_fee` against its tunnel, updates the tunnel
/// (charge, `Inactive` → `Charging`, activation at 100), and returns the absorbed packets.
fn absorb_at(ctx: &ReducerContext, spire_id: u32, comp: &[Sample], transfer_id: u64, late_ms: i64) -> Vec<Sample> {
    let (Some(s), Some(tn)) = (ctx.db.spire().spire_id().find(spire_id), ctx.db.tunnel().spire_id().find(spire_id)) else {
        log::warn!("transfer {transfer_id}: spire or tunnel {spire_id} missing; no fee");
        return Vec::new();
    };
    let fee = rules::network_fee(comp, s.direction.tunnel_frequency(), tn.charge);
    let before = tn.charge;
    if fee.absorbed.is_empty() {
        log::info!(
            "transfer {transfer_id}: at {} (+{late_ms} ms), fee 0; tunnel {before:.1} ({:?})",
            spire_label(ctx, spire_id),
            tn.status
        );
        return fee.absorbed;
    }
    let status = if tn.status == TunnelStatus::Inactive { TunnelStatus::Charging } else { tn.status };
    ctx.db.tunnel().spire_id().update(Tunnel { charge: fee.new_charge, status, ..tn });
    log::info!(
        "transfer {transfer_id}: at {} (+{late_ms} ms), fee {} absorbed; tunnel {before:.1} → {:.1} ({status:?}); {} continues",
        spire_label(ctx, spire_id),
        wave::describe(&fee.absorbed),
        fee.new_charge,
        if fee.remaining.is_empty() { "nothing".to_string() } else { wave::describe(&fee.remaining) }
    );
    if fee.new_charge >= rules::CHARGE_MAX {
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
        TransferKind::Charge => {
            let Some(inv) = ctx.db.inventory().owner().find(t.owner) else { return };
            let n = wave::total(absorbed);
            ctx.db.inventory().owner().update(Inventory { reserved_packets: inv.reserved_packets.saturating_sub(n), ..inv });
        }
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

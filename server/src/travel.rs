//! Slice 5: travel between worlds through linked Active tunnels. Pure rules are in
//! `world_rules`.

use spacetimedb::ReducerContext;

use crate::mining;
use crate::transfers::player_world;
use crate::world::{spire, tunnel, world, world_name, TunnelStatus};
use crate::world_rules;
use crate::{player, Player, Quat, Vec3};

/// Moves the caller through the tunnel of `spire_id`: it must be on the caller's world,
/// Active and linked, and the caller must stand within `TRAVEL_RANGE` of the surface point
/// under it. The caller arrives on the linked world near the opposite tunnel
/// (`world_rules::arrival_pose`). Their mining session ends; the inventory travels with them.
#[spacetimedb::reducer]
pub fn travel(ctx: &ReducerContext, spire_id: u32) -> Result<(), String> {
    crate::admin::require_may_act(ctx)?;
    let sender = ctx.sender();
    let (world_id, pos) = player_world(ctx, sender)?;
    let s = ctx.db.spire().spire_id().find(spire_id).ok_or_else(|| format!("No spire {spire_id}"))?;
    if s.world_id != world_id {
        return Err("That tunnel is on another world".into());
    }
    let t = ctx.db.tunnel().spire_id().find(spire_id).ok_or("No tunnel row")?;
    let (TunnelStatus::Active, Some(target_id)) = (t.status, t.connected_world_id) else {
        return Err(format!("The {:?} tunnel is not open ({:?}, charge {:.1})", s.direction, t.status, t.charge));
    };
    let here = [pos.x, pos.y, pos.z];
    if !world_rules::in_travel_range(here, s.direction.signs()) {
        let a = world_rules::travel_anchor(s.direction.signs());
        let d = crate::geom::length(crate::geom::sub(here, a));
        return Err(format!(
            "Stand within {} of the point under the {:?} tunnel ({d:.1} away)",
            world_rules::TRAVEL_RANGE,
            s.direction
        ));
    }
    let target = ctx.db.world().world_id().find(target_id).ok_or("The linked world does not exist")?;
    let arrive_dir = s.direction.opposite();
    let (p, q) = world_rules::arrival_pose(arrive_dir.signs());

    mining::end_session_of(ctx, sender, "traveled to another world");
    let me = ctx.db.player().identity().find(sender).ok_or("No player row")?;
    let name = me.name.clone().unwrap_or_default();
    let from = me.world;
    ctx.db.player().identity().update(Player {
        world: target.coords(),
        position: Vec3 { x: p[0], y: p[1], z: p[2] },
        rotation: Quat { x: q[0], y: q[1], z: q[2], w: q[3] },
        ..me
    });
    log::info!(
        "travel: {name} went through {:?}({spire_id}) from {} to {}, arriving near {arrive_dir:?} at ({:.1}, {:.1}, {:.1})",
        s.direction,
        world_name(from),
        world_name(target.coords()),
        p[0],
        p[1],
        p[2]
    );
    Ok(())
}

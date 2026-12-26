# Prompt: M1a part 1 — server and bots (storage sender, decay, collapse, maintenance fee)

Date: 2026-12-25
**Run after M0 is committed** (this builds on `admin.rs`, `server_config`, `bot_account`, the gate helper and the bot session loop).
Design: `design/m1a-living-world.md` (source of truth). Plan: `design/plan.md` (M1a).
Report to: `.claude/reports/2026-12-25-m1a-server-bots-report.md`

## Scope

Server and bots. No client changes (part 2 follows the report). Harmonics, shared link charge, decay, isolation and collapse, the new fee, the new direct-charging rule, storage as a sender, the tuning table, the keeper bot loop.

## Rules

- Same as earlier prompts: 2.19 patterns in root `CLAUDE.md`; pure logic in SpacetimeDB-free modules with host tests; per-item error isolation in scheduled reducers (never return `Err` for one bad item); one rule, one function.
- **Migration:** new tables only. Publish without wiping.
- **No world data edits.** Fast tests use `set_tuning` (Local/Test only), never SQL.
- **No new accounts.** Roster Bot1–Bot10 plus QAI.
- New gameplay reducers use the M0 gate helper.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Pure rules** (host tests for each):
   - `efficiency(packet_freq, tunnel_freq, w3)` per design §1 (white tunnel → 0).
   - Fee per design §3: rate by node position and world crossing, quota (the stochastic rounding takes a uniform draw as input so tests are deterministic), best-efficiency-first take, complements skipped, capped by deficit; returns taken packets, remaining, new charge. Replace the old matching-only rule in `network_fee`.
   - Direct charge per design §4 (growth: matching only; maintenance: any non-complement at efficiency).
   - Decay step: new charge from old charge, state, rate and elapsed time.
   - Reachability: given worlds and Active links, the set connected to Genesis.
   - Collapse refund: composition minus penalty (per color, rounded so the owner loses the fraction).

2. **Tuning table** `tuning` (public singleton) with every default from the design; admin-only `set_tuning` refused unless the environment is `Local` or `Test`. Rules read from it (missing row = defaults).

3. **Shared link charge:** every write to an Active link's charge writes both rows. Write the one helper and route all charge writes through it (fee, direct charge, decay, activation).

4. **Decay schedule** (60 s one-shot, self-rescheduling, owner-only check): Active links and charging tunnels per design §2. At 0 a link breaks (both rows Inactive, 0, unlinked), then run the reachability check.

5. **Isolation and collapse:** `world_state` table; isolation on losing the path to Genesis with `collapse_at`; back to Active if the path returns; a one-shot at `collapse_at` runs the collapse per design §6 (one function). Re-forming a link into a Collapsed world reactivates the same world id and reseeds its sources. Log counts.

6. **Storage as a sender:** `device_stream` table; `send_from_storage(device_id, composition, target)` (own device or a tunnel); up to `S_d` packets per 2 s pulse on the existing pulse; same routing, path and fee; `cancel_device_stream(device_id)`. Reservations as for player sends.

7. **Publish and bindings** (local, no wipe). Report the state right after publish: links and charges, World 6 Forward, World 8.

8. **Bots:** `--Keeper` loop per design §8 (QAI runs with it by default); spawns use `send_from_storage` when their device is full. Bots read `tuning` for thresholds they need.

9. **Checks** (record evidence; normal tuning unless stated):
   1. Host tests pass (list counts).
   2. A cross-node send pays the fee only at nodes whose link is below 100; complements pass free; the charge added matches the efficiency. Show one transfer's step log.
   3. Direct charging: a Charging tunnel refuses off-color; an Active link accepts off-color at the right efficiency.
   4. `send_from_storage` from a full roster device to a link (only one device per owner exists today, so device → device is covered by unit tests). Show the stream and the delivered charge.
   5. **Fast collapse run:** `set_tuning` to fast values (e.g. Active decay 600/h, isolation 2 min). Watch World 8 (0,2,0): its link to World 2 breaks, World 8 goes Isolated, then Collapsed; devices move to Genesis with the penalty; players there move. Then re-form the link by direct charging with the matching color (use a roster bot or QAI, or ask Jim) and show World 8 reactivated with fresh sources. If re-forming isn't practical without editing data, say so and skip that part. **Restore normal tuning afterwards** and show it.
   6. **Keeper run:** normal tuning, QAI with `--Keeper` plus 4 roster spawns, at least 1 h (longer if you can; the 24 h run is for the cloud milestone). Record every Genesis link's charge every 10 min, each device's fill, and QAI's time split (mining, storing, charging). Genesis links must stay Active.
   Ask Jim before the fast collapse run, since it collapses World 8 for real on the local database (it can be re-formed).

10. **Clean up.** Stop what you started except SpacetimeDB; leave QAI running with `--Keeper` and say so.

11. **Commit and push** if the checks pass: server, bots, bindings, `design/m1a-living-world.md`, this prompt, root `CLAUDE.md` (decay, fee, harmonics, tuning, collapse rules in brief). Subject: `M1a part 1: decay, collapse, maintenance fee, storage sender`. Then the report, commit, push.

## Report

Write `.claude/reports/2026-12-25-m1a-server-bots-report.md` with: tables and reducers; each pure rule and its tests; where the shared-charge helper is used; the fee and charging logs; the collapse run (counts moved, refunded, lost; timeline); the keeper run table and QAI's time split, with the observed upkeep versus the design's 900 packets per hour; anything that looks out of balance; notes for the client part (what to show for decay, isolation, collapse, device streams); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: checks pass/fail, keeper run held Genesis yes/no, pushed yes/no.

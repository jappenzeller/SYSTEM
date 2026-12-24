using System.Numerics;
using SpacetimeDB;
using SpacetimeDB.Types;

namespace SystemBots;

/// <summary>
/// The store step of the bot loop, used by <see cref="Miner"/> when the inventory is full.
/// Slice 4: places the bot's storage device if it has none. Slice 5b: starts a stream of what
/// fits in the device (1000 per color, landed + reserved); if nothing fits, walks to the
/// nearest non-full tunnel of the bot's color on its current world and starts a charge stream.
/// Either way it waits until the stream has ended and every packet in flight is back before
/// the next action. Logs stream start and end, each emitted transfer with its planned
/// arrival times, the fee at each node, deliveries and returns.
/// </summary>
public sealed class Storer
{
    /// <summary>TestFarStorage: the bot sends once it is this close to the point under the far spire.</summary>
    const float FarArrive = 15f;
    /// <summary>After a failed send or charge, wait this long before trying again.</summary>
    const double RetryAfter = 30.0;
    const uint DeviceCapacity = 1000;

    readonly DbConnection _conn;
    readonly Identity _me;
    readonly BotConfig _config;
    readonly Action<string> _log;
    readonly float _crystal;

    bool _placePending;
    bool _placedTwice;
    bool _sendPending;
    double _retryAt;
    Vector3? _farTarget;
    string _farName = "";
    uint? _chargeTarget;
    bool _noTunnelLogged;
    bool _storeNowDone;
    bool _chargeFirstDone;
    double? _cancelAt;
    bool _cancelled;

    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static double Now => Clock.Elapsed.TotalSeconds;

    public Storer(DbConnection conn, Identity me, BotConfig config, Action<string> log, float crystal)
    {
        _conn = conn;
        _me = me;
        _config = config;
        _log = log;
        _crystal = crystal;

        conn.Reducers.OnPlaceStorage += ctx =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _placePending = false;
            if (ctx.Event.Status is Status.Failed(var r)) _log($"place_storage failed: {r}");
        };
        conn.Reducers.OnCancelStream += ctx =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _log(ctx.Event.Status is Status.Failed(var r) ? $"cancel_stream failed: {r}" : "cancel_stream committed.");
        };
        conn.Db.OutboundStream.OnInsert += (_, st) =>
        {
            if (st.Owner != _me) return;
            _log($"Stream started: {st.Kind}, {st.TotalPackets} packets ({Frequencies.Describe(st.Remaining)}), target {(st.DeviceId is ulong d ? $"device {d}" : SpireName(st.SpireId ?? 0))}.");
            if (_config.TestCancelAfter > 0 && !_cancelled && _cancelAt is null)
            {
                _cancelAt = Now + _config.TestCancelAfter;
                _log($"TestCancelAfter: will cancel in {_config.TestCancelAfter:F0} s.");
            }
        };
        conn.Db.OutboundStream.OnDelete += (_, st) =>
        {
            if (st.Owner != _me) return;
            _sendPending = false;
            _log("Stream ended (see the server log for counts); waiting for its transfers to finish.");
        };
        conn.Reducers.OnSendToStorage += (ctx, comp) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _sendPending = false;
                _log($"send_to_storage({Frequencies.Describe(comp)}) failed: {r}. Retrying in {RetryAfter:F0} s.");
                _retryAt = Now + RetryAfter;
            }
        };
        conn.Reducers.OnChargeTunnel += (ctx, spireId) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _chargeTarget = null;
                _log($"charge_tunnel({SpireName(spireId)}) failed: {r}. Retrying in {RetryAfter:F0} s.");
                _retryAt = Now + RetryAfter;
            }
        };
        conn.Db.StorageDevice.OnInsert += (_, d) =>
        {
            if (d.Owner != _me) return;
            _log($"Storage device {d.DeviceId} placed on world {d.WorldId} at ({d.Position.X:F1}, {d.Position.Y:F1}, {d.Position.Z:F1}).");
            if (_config.TestPlaceTwice && !_placedTwice)
            {
                _placedTwice = true;
                _log("TestPlaceTwice: calling place_storage again, expecting \"already have a storage device\".");
                _conn.Reducers.PlaceStorage();
            }
        };
        conn.Db.StorageDevice.OnUpdate += (_, o, n) =>
        {
            if (n.Owner != _me) return;
            _log($"Device {n.DeviceId}: holds {Total(n.Composition)} ({Frequencies.Describe(n.Composition)}), reserved {Total(n.Reserved)}.");
        };
        conn.Db.NetworkTransfer.OnInsert += (_, t) =>
        {
            if (t.Owner != _me) return;
            var eta = (t.ArrivalTimes[^1].MicrosecondsSinceUnixEpoch - t.ArrivalTimes[0].MicrosecondsSinceUnixEpoch) / 1e6;
            var worlds = string.Join(",", t.WaypointWorlds);
            var times = string.Join(", ", t.ArrivalTimes.Select(a => DateTimeOffset.FromUnixTimeMilliseconds(a.MicrosecondsSinceUnixEpoch / 1000).ToString("HH:mm:ss.fff")));
            _log($"{t.Kind} transfer {t.TransferId}: {Frequencies.Describe(t.Composition)}, route {RouteText(t.Route)}, waypoint worlds [{worlds}], planned arrivals [{times}], done in {eta:F1} s.");
        };
        conn.Db.NetworkTransfer.OnUpdate += (_, o, n) =>
        {
            if (n.Owner != _me) return;
            var i = (int)o.NextWaypoint;
            var spireId = o.Route[i - 1];
            var planned = DateTimeOffset.FromUnixTimeMilliseconds(o.ArrivalTimes[i].MicrosecondsSinceUnixEpoch / 1000);
            var lateMs = (DateTimeOffset.UtcNow - planned).TotalMilliseconds;
            var before = Total(o.Composition);
            var after = Total(n.Composition);
            _log($"Transfer {n.TransferId} reached {SpireName(spireId)} (seen {lateMs:F0} ms after plan): fee {before - after}, carries {after}; tunnel {TunnelText(spireId)}.");
        };
        conn.Db.NetworkTransfer.OnDelete += (_, t) =>
        {
            if (t.Owner != _me) return;
            if (t.Kind == TransferKind.Charge) _chargeTarget = null;
            _log($"Transfer {t.TransferId} ended carrying {Frequencies.Describe(t.Composition)}. Route tunnels now: {string.Join(", ", t.Route.Select(id => $"{SpireName(id)} {TunnelText(id)}"))}.");
        };
        conn.Db.Tunnel.OnUpdate += (_, o, n) =>
        {
            if (o.Status != TunnelStatus.Active && n.Status == TunnelStatus.Active)
                _log($"Activation seen: {SpireName(n.SpireId)} is Active, linked to world {n.ConnectedWorldId}.");
        };
        conn.Db.World.OnInsert += (_, w) => _log($"World created: {BotWorld.Name(w)} (id {w.WorldId}).");
    }

    /// <summary>
    /// Call when the inventory is full. Returns true while storing or charging is in progress
    /// (the miner should not mine), false when there is nothing to do here.
    /// </summary>
    public bool Update(SphereWalker walker, float dt, Inventory inv)
    {
        if (_cancelAt is double at && Now >= at && !_cancelled)
        {
            _cancelled = true;
            _log("TestCancelAfter: calling cancel_stream.");
            _conn.Reducers.CancelStream();
        }
        if (_conn.Db.OutboundStream.Owner.Find(_me) is not null) return true; // stream still emitting
        if (OwnTransfersInFlight()) return true;       // wait until every emitted transfer has ended
        if (inv.ReservedPackets > 0) return true;      // let flights (or a charge return) land first
        if (inv.TotalPackets == 0) { _storeNowDone = true; return false; }
        if (_sendPending || Now < _retryAt) return true;

        var device = _conn.Db.StorageDevice.Owner.Find(_me);
        if (device is null)
        {
            if (_config.StorageNear.Length > 0 && StepToNamedSpire(walker, dt, _config.StorageNear)) return true;
            if (!_placePending)
            {
                _placePending = true;
                _log($"Inventory full ({inv.TotalPackets}); no storage device, calling place_storage.");
                _conn.Reducers.PlaceStorage();
            }
            return true;
        }

        if (_config.TestChargeFirst && !_chargeFirstDone) return Charge(walker, dt, inv);
        var fits = Fitting(device, inv);
        if (fits.Count > 0) return Send(walker, dt, device, fits);
        return Charge(walker, dt, inv);
    }

    /// <summary>StoreNow: true until the first store step has started (or there was nothing to store).</summary>
    public bool WantsStoreNow(Inventory inv) => _config.StoreNow && !_storeNowDone && inv.TotalPackets > 0;

    /// <summary>A stream of ours is emitting, or one of our transfers is still on its way.</summary>
    public bool Busy => _conn.Db.OutboundStream.Owner.Find(_me) is not null || OwnTransfersInFlight();

    bool OwnTransfersInFlight() => _conn.Db.NetworkTransfer.Owner.Filter(_me).Any();

    /// <summary>The part of the inventory that fits in the device (per color: 1000 − landed − reserved).</summary>
    List<WaveSample> Fitting(StorageDevice d, Inventory inv) => inv.Composition
        .Select(s => new WaveSample(s.Frequency, s.Amplitude, s.Phase,
            Math.Min(s.Count, (uint)Math.Max(0, (long)DeviceCapacity - Count(d.Composition, s.Frequency) - Count(d.Reserved, s.Frequency)))))
        .Where(s => s.Count > 0)
        .ToList();

    bool Send(SphereWalker walker, float dt, StorageDevice device, List<WaveSample> send)
    {
        if (_config.TestFarStorage)
        {
            if (_farTarget is null)
            {
                var home = NearestSpire(BotWorld.Pos(device.Position), device.WorldId);
                var far = _conn.Db.Spire.WorldId.Filter(device.WorldId)
                    .Where(s => s.SpireId != home && BotWorld.IsCardinal(s.Direction))
                    .OrderBy(s => Vector3.Distance(BotWorld.Pos(s.SpherePosition), BotWorld.Pos(device.Position)))
                    .FirstOrDefault();
                if (far is not null)
                {
                    _farTarget = BotWorld.Anchor(far);
                    _farName = $"{far.Direction}({far.SpireId})";
                    _log($"TestFarStorage: walking to the {_farName} area before sending, {Vector3.Distance(walker.Position, _farTarget.Value):F0} away.");
                }
            }
            if (_farTarget is Vector3 t && Vector3.Distance(walker.Position, t) > FarArrive)
            {
                walker.StepToward(t, _config.WalkSpeed, dt);
                return true;
            }
        }
        _sendPending = true;
        _storeNowDone = true;
        _log($"Starting a stream to device {device.DeviceId} (world {device.WorldId}) of what fits: {Frequencies.Describe(send)}.");
        _conn.Reducers.SendToStorage(send);
        _farTarget = null;
        return true;
    }

    bool Charge(SphereWalker walker, float dt, Inventory inv)
    {
        var world = BotWorld.Current(_conn, _me);
        if (world is null) return true;
        Spire? target = _chargeTarget is uint id ? _conn.Db.Spire.SpireId.Find(id) : null;
        if (target is null || !NotFullOfMyColor(target))
        {
            target = _conn.Db.Spire.WorldId.Filter(world.WorldId)
                .Where(NotFullOfMyColor)
                .OrderBy(s => Vector3.Distance(walker.Position, BotWorld.Anchor(s)))
                .FirstOrDefault();
            if (target is null)
            {
                if (!_noTunnelLogged) _log($"Device full and no non-full {Frequencies.Name(_crystal)} tunnel on {BotWorld.Name(world)}; idling.");
                _noTunnelLogged = true;
                return true;
            }
            _noTunnelLogged = false;
            _chargeTarget = target.SpireId;
            _log($"Device full; walking to {SpireName(target.SpireId)} (tunnel {TunnelText(target.SpireId)}) to charge it, {Vector3.Distance(walker.Position, BotWorld.Anchor(target)):F0} away.");
        }
        var anchor = BotWorld.Anchor(target);
        if (Vector3.Distance(walker.Position, anchor) > BotWorld.UseRange)
        {
            walker.StepToward(anchor, _config.WalkSpeed, dt);
            return true;
        }
        _chargeFirstDone = true;
        _log($"Calling charge_tunnel({SpireName(target.SpireId)}) with {Frequencies.Describe(inv.Composition)}; tunnel {TunnelText(target.SpireId)}.");
        _conn.Reducers.ChargeTunnel(target.SpireId);
        return true;
    }

    bool NotFullOfMyColor(Spire s)
    {
        var f = BotWorld.TunnelFrequency(s.Direction);
        if (f is null || !Frequencies.SameMode(f.Value, _crystal)) return false;
        return _conn.Db.Tunnel.SpireId.Find(s.SpireId) is Tunnel t && t.Charge < 100f;
    }

    /// <summary>Walks to the point under the named spire of the current world. True while walking.</summary>
    bool StepToNamedSpire(SphereWalker walker, float dt, string direction)
    {
        var world = BotWorld.Current(_conn, _me);
        if (world is null || !Enum.TryParse<Direction>(direction, out var d)) return false;
        var s = _conn.Db.Spire.WorldId.Filter(world.WorldId).FirstOrDefault(x => x.Direction == d);
        if (s is null) return false;
        var anchor = BotWorld.Anchor(s);
        if (Vector3.Distance(walker.Position, anchor) <= FarArrive) return false;
        walker.StepToward(anchor, _config.WalkSpeed, dt);
        return true;
    }

    uint NearestSpire(Vector3 p, uint worldId) => _conn.Db.Spire.WorldId.Filter(worldId)
        .OrderBy(s => Vector3.Distance(BotWorld.Pos(s.SpherePosition), p))
        .Select(s => s.SpireId)
        .FirstOrDefault();

    string SpireName(uint id) => _conn.Db.Spire.SpireId.Find(id) is Spire s ? $"{s.Direction}({id})@w{s.WorldId}" : $"?({id})";

    string RouteText(List<uint> route) => string.Join(" → ", route.Select(SpireName));

    string TunnelText(uint id) => _conn.Db.Tunnel.SpireId.Find(id) is Tunnel t ? $"{t.Charge:F1} {t.Status}" : "?";

    static uint Total(List<WaveSample> c) => (uint)c.Sum(w => (long)w.Count);

    static uint Count(List<WaveSample> c, float f) => (uint)c.Where(w => Frequencies.SameMode(w.Frequency, f)).Sum(w => (long)w.Count);
}

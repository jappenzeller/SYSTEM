using System.Numerics;
using SpacetimeDB;
using SpacetimeDB.Types;

namespace SystemBots;

/// <summary>
/// Slice 4 bot behavior, used by <see cref="Miner"/> when the inventory is full: places the
/// bot's storage device where it stands if it has none, sends the whole landed inventory
/// to it, then lets the miner go back to mining. With TestFarStorage the bot first walks
/// to another cardinal spire's area so the route crosses several spheres. Logs placement,
/// each send with its route, each sphere step's tunnel charge, and each delivery.
/// </summary>
public sealed class Storer
{
    /// <summary>TestFarStorage: the bot sends once it is this close to the point under the far spire.</summary>
    const float FarArrive = 15f;
    /// <summary>After a failed send, wait this long before trying again.</summary>
    const double RetryAfter = 30.0;

    readonly DbConnection _conn;
    readonly Identity _me;
    readonly BotConfig _config;
    readonly Action<string> _log;

    bool _placePending;
    bool _placedTwice;
    bool _sendPending;
    double _retryAt;
    Vector3? _farTarget;
    string _farName = "";
    readonly Dictionary<ulong, Transfer> _mine = new();

    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static double Now => Clock.Elapsed.TotalSeconds;

    public Storer(DbConnection conn, Identity me, BotConfig config, Action<string> log)
    {
        _conn = conn;
        _me = me;
        _config = config;
        _log = log;

        conn.Reducers.OnPlaceStorage += ctx =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _placePending = false;
            if (ctx.Event.Status is Status.Failed(var r)) _log($"place_storage failed: {r}");
        };
        conn.Reducers.OnSendToStorage += (ctx, comp) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _sendPending = false;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _log($"send_to_storage({Frequencies.Describe(comp)}) failed: {r}. Retrying in {RetryAfter:F0} s.");
                _retryAt = Now + RetryAfter;
            }
        };
        conn.Db.StorageDevice.OnInsert += (_, d) =>
        {
            if (d.Owner != _me) return;
            _log($"Storage device {d.DeviceId} placed at ({d.Position.X:F1}, {d.Position.Y:F1}, {d.Position.Z:F1}), nearest spire {SpireName(NearestSpire(Pos(d.Position)))}.");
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
        conn.Db.Transfer.OnInsert += (_, t) =>
        {
            if (t.Owner != _me) return;
            _mine[t.TransferId] = t;
            var eta = (t.ArrivalTimes[^1].MicrosecondsSinceUnixEpoch - t.ArrivalTimes[0].MicrosecondsSinceUnixEpoch) / 1e6;
            _log($"Transfer {t.TransferId} sent: {Frequencies.Describe(t.Composition)}, route {RouteText(t.Route)}, {t.Waypoints.Count} waypoints, delivery in {eta:F1} s.");
        };
        conn.Db.Transfer.OnUpdate += (_, o, n) =>
        {
            if (n.Owner != _me) return;
            _mine[n.TransferId] = n;
            // Waypoint o.NextWaypoint (a sphere) was just reached.
            var i = (int)o.NextWaypoint;
            var spireId = o.Route[i - 1];
            var planned = DateTimeOffset.FromUnixTimeMilliseconds(o.ArrivalTimes[i].MicrosecondsSinceUnixEpoch / 1000);
            var lateMs = (DateTimeOffset.UtcNow - planned).TotalMilliseconds;
            _log($"Transfer {n.TransferId} reached {SpireName(spireId)} (planned {planned:HH:mm:ss.fff} UTC, seen {lateMs:F0} ms later); tunnel {TunnelText(spireId)}.");
        };
        conn.Db.Transfer.OnDelete += (_, t) =>
        {
            if (t.Owner != _me) return;
            _mine.Remove(t.TransferId);
            _log($"Transfer {t.TransferId} delivered: {Frequencies.Describe(t.Composition)}. Route tunnels now: {string.Join(", ", t.Route.Select(id => $"{SpireName(id)} {TunnelText(id)}"))}.");
        };
    }

    /// <summary>
    /// Call when the inventory is full. Returns true while storing is in progress (the miner
    /// should not mine), false when there is nothing to do here.
    /// </summary>
    public bool Update(SphereWalker walker, float dt, Inventory inv)
    {
        if (inv.ReservedPackets > 0) return true; // let the flights land first
        if (inv.TotalPackets == 0) return false;

        var device = _conn.Db.StorageDevice.Owner.Find(_me);
        if (device is null)
        {
            if (!_placePending)
            {
                _placePending = true;
                _log($"Inventory full ({inv.TotalPackets}); no storage device, calling place_storage.");
                _conn.Reducers.PlaceStorage();
            }
            return true;
        }

        if (_sendPending || Now < _retryAt) return true;

        if (_config.TestFarStorage)
        {
            if (_farTarget is null)
            {
                var home = NearestSpire(Pos(device.Position));
                var far = _conn.Db.Spire.Iter()
                    .Where(s => s.SpireId != home && IsCardinal(s.Direction))
                    .OrderBy(s => Vector3.Distance(Pos(s.SpherePosition), Pos(device.Position)))
                    .FirstOrDefault();
                if (far is not null)
                {
                    _farTarget = Vector3.Normalize(Pos(far.SpherePosition)) * 301f;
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
        _log($"Sending the whole inventory to device {device.DeviceId}: {Frequencies.Describe(inv.Composition)}.");
        _conn.Reducers.SendToStorage(inv.Composition);
        _farTarget = null;
        return true;
    }

    static bool IsCardinal(Direction d) => d is Direction.North or Direction.South or Direction.East
        or Direction.West or Direction.Forward or Direction.Back;

    uint NearestSpire(Vector3 p) => _conn.Db.Spire.Iter()
        .OrderBy(s => Vector3.Distance(Pos(s.SpherePosition), p))
        .Select(s => s.SpireId)
        .FirstOrDefault();

    string SpireName(uint id) => _conn.Db.Spire.SpireId.Find(id) is Spire s ? $"{s.Direction}({id})" : $"?({id})";

    string RouteText(List<uint> route) => string.Join(" → ", route.Select(SpireName));

    string TunnelText(uint id) => _conn.Db.Tunnel.SpireId.Find(id) is Tunnel t ? $"{t.Charge:F1} {t.Status}" : "?";

    static uint Total(List<WaveSample> c) => (uint)c.Sum(w => (long)w.Count);

    static Vector3 Pos(Vec3 v) => new(v.X, v.Y, v.Z);
}
